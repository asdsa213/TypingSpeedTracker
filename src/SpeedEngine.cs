using System;
using System.Collections.Generic;

namespace TypingSpeedTracker
{
    public enum KeyCategory
    {
        Ignore = 0,
        TextInput = 1,
        Backspace = 2
    }

    /// <summary>
    /// 核心打字速度统计引擎（纯内存聚合，绝不记录输入内容）。
    /// 设计要点：
    /// 1. 排除 Ctrl/Alt/Win 快捷键组合与长按重复连击；
    /// 2. 两次按键间隔 <= 3.0 秒归为同一个“连续打字片段”，超时自动结算且发呆时间绝不计入打字时长；
    /// 3. 过滤零星误按与游戏单键狂点（要求单段 >= 10 次有效按键、时长 >= 2.0 秒、至少 4 种不同键、且退格占比 < 50%）；
    /// 4. 5 秒滑动窗口（至少 12 键且跨度 >= 2.5 秒）计算真实的持续最高速度，过滤掉瞬时毛刺与宏输入（上限 1200 KPM）。
    /// </summary>
    public class SpeedEngine
    {
        public const double BurstIdleTimeoutSeconds = 3.0;
        public const int MinValidKeysPerBurst = 10;
        public const double MinDurationSecondsPerBurst = 2.0;
        public const int MinDistinctKeysPerBurst = 4;
        public const double MaxPlausibleKpm = 1200.0; // 每秒 20 键以上视为粘贴宏/扫码枪，予以过滤

        public const double PeakWindowSeconds = 5.0;
        public const int PeakWindowMinKeys = 12;
        public const double PeakWindowMinSpanSeconds = 2.5;
        public const double KeyRepeatStaleTimeoutSeconds = 1.2;

        private readonly object _sync = new object();
        private readonly StatsDatabase _db;
        private readonly Dictionary<int, double> _pressedKeys = new Dictionary<int, double>();

        private bool _isPaused;
        private bool _isDirty;

        // 当前进行中的打字片段状态（仅临时统计，结算后立刻清空，不落盘任何键值）
        private bool _burstActive;
        private DateTime _burstStartLocal;
        private DateTime _burstLastLocal;
        private double _burstStartMono;
        private double _burstLastMono;
        private int _burstTextKeys;
        private int _burstBackspaces;
        private readonly HashSet<int> _burstDistinctKeys = new HashSet<int>();
        private readonly Queue<double> _peakWindowTimes = new Queue<double>();
        private double _burstPeakKpm;

        private BurstSummary _lastCompletedBurst;

        public event Action StatsUpdated;

        public SpeedEngine(StatsDatabase db)
        {
            _db = db ?? new StatsDatabase();
        }

        public bool IsPaused
        {
            get
            {
                lock (_sync)
                {
                    return _isPaused;
                }
            }
            set
            {
                bool shouldNotify = false;
                lock (_sync)
                {
                    if (_isPaused != value)
                    {
                        if (value)
                        {
                            // 暂停前结算当前片段并清空按键按下态
                            FlushBurstLocked();
                            _pressedKeys.Clear();
                        }
                        _isPaused = value;
                        shouldNotify = true;
                    }
                }
                if (shouldNotify)
                {
                    RaiseStatsUpdated();
                }
            }
        }

        public SpeedUnit PreferredUnit
        {
            get
            {
                lock (_sync)
                {
                    return _db.PreferredUnit;
                }
            }
            set
            {
                lock (_sync)
                {
                    if (_db.PreferredUnit != value)
                    {
                        _db.PreferredUnit = value;
                        _isDirty = true;
                    }
                }
                RaiseStatsUpdated();
            }
        }

        public bool IsDirty
        {
            get
            {
                lock (_sync)
                {
                    return _isDirty;
                }
            }
        }

        public static KeyCategory ClassifyVirtualKey(int vkCode, bool modifierHeld)
        {
            if (modifierHeld)
            {
                return KeyCategory.Ignore;
            }

            if (vkCode == 0x08) // VK_BACK
            {
                return KeyCategory.Backspace;
            }

            // A - Z
            if (vkCode >= 0x41 && vkCode <= 0x5A)
            {
                return KeyCategory.TextInput;
            }

            // 0 - 9 (主键盘)
            if (vkCode >= 0x30 && vkCode <= 0x39)
            {
                return KeyCategory.TextInput;
            }

            // 小键盘数字与常用算术符号
            if (vkCode >= 0x60 && vkCode <= 0x6F)
            {
                return KeyCategory.TextInput;
            }

            // 空格、回车
            if (vkCode == 0x20 || vkCode == 0x0D)
            {
                return KeyCategory.TextInput;
            }

            // 标点符号 OEM 键
            if ((vkCode >= 0xBA && vkCode <= 0xC0) ||
                (vkCode >= 0xDB && vkCode <= 0xDF) ||
                vkCode == 0xE2)
            {
                return KeyCategory.TextInput;
            }

            return KeyCategory.Ignore;
        }

        public void OnKeyDown(int vkCode, bool modifierHeld, double monoSeconds, DateTime localNow)
        {
            bool changed = false;

            lock (_sync)
            {
                if (_isPaused)
                {
                    return;
                }

                // 防长按连击重复触发（如长按空格/退格产生每秒 30 次伪造按键）
                double prevDownMono;
                if (_pressedKeys.TryGetValue(vkCode, out prevDownMono))
                {
                    if (monoSeconds - prevDownMono < KeyRepeatStaleTimeoutSeconds)
                    {
                        // 刷新最后重复时间，维持“正在长按中”状态，直到真正松手
                        _pressedKeys[vkCode] = monoSeconds;
                        return;
                    }
                }
                _pressedKeys[vkCode] = monoSeconds;

                KeyCategory category = ClassifyVirtualKey(vkCode, modifierHeld);
                if (category == KeyCategory.Ignore)
                {
                    return;
                }

                // 记录原始总按键数（哪怕很短的按键也记在原始计数里，方便用户知道后台确实在工作）
                string todayKey = localNow.ToString("yyyy-MM-dd");
                DayStat today = _db.GetOrCreateDay(todayKey);
                today.TotalRawKeystrokes++;
                _isDirty = true;

                // 若距离上次按键超过空闲阈值，或跨自然日，先结算上一段
                if (_burstActive)
                {
                    double gap = monoSeconds - _burstLastMono;
                    bool crossedMidnight = _burstLastLocal.Date != localNow.Date;
                    if (gap > BurstIdleTimeoutSeconds || gap < 0 || crossedMidnight)
                    {
                        if (FlushBurstLocked())
                        {
                            changed = true;
                        }
                    }
                }

                if (!_burstActive)
                {
                    _burstActive = true;
                    _burstStartMono = monoSeconds;
                    _burstStartLocal = localNow;
                    _burstLastMono = monoSeconds;
                    _burstLastLocal = localNow;
                    _burstTextKeys = 0;
                    _burstBackspaces = 0;
                    _burstDistinctKeys.Clear();
                    _peakWindowTimes.Clear();
                    _burstPeakKpm = 0.0;
                }
                else
                {
                    _burstLastMono = monoSeconds;
                    _burstLastLocal = localNow;
                }

                if (category == KeyCategory.TextInput)
                {
                    _burstTextKeys++;
                    _burstDistinctKeys.Add(vkCode);

                    // 维护 5 秒滑动窗口，计算持续峰值速度
                    _peakWindowTimes.Enqueue(monoSeconds);
                    while (_peakWindowTimes.Count > 0 && (monoSeconds - _peakWindowTimes.Peek()) > PeakWindowSeconds)
                    {
                        _peakWindowTimes.Dequeue();
                    }

                    if (_burstDistinctKeys.Count >= MinDistinctKeysPerBurst && _peakWindowTimes.Count >= PeakWindowMinKeys)
                    {
                        double windowSpan = monoSeconds - _peakWindowTimes.Peek();
                        if (windowSpan >= PeakWindowMinSpanSeconds)
                        {
                            double candidateKpm = (_peakWindowTimes.Count - 1) / windowSpan * 60.0;
                            if (candidateKpm <= MaxPlausibleKpm && candidateKpm > _burstPeakKpm)
                            {
                                _burstPeakKpm = candidateKpm;
                            }
                        }
                    }
                }
                else if (category == KeyCategory.Backspace)
                {
                    _burstBackspaces++;
                }
            }

            if (changed)
            {
                RaiseStatsUpdated();
            }
        }

        public void OnKeyUp(int vkCode)
        {
            lock (_sync)
            {
                _pressedKeys.Remove(vkCode);
            }
        }

        /// <summary>
        /// 定时调用（例如每秒一次）：当用户停止打字超过 3 秒时自动结算当前片段。
        /// </summary>
        public bool CheckIdleFlush(double monoSeconds)
        {
            bool flushed = false;
            lock (_sync)
            {
                if (_burstActive && (monoSeconds - _burstLastMono) >= BurstIdleTimeoutSeconds)
                {
                    flushed = FlushBurstLocked();
                }
            }
            if (flushed)
            {
                RaiseStatsUpdated();
            }
            return flushed;
        }

        /// <summary>
        /// 强制结算当前未结束片段（用于程序退出、系统关机或打开面板实时刷新）。
        /// </summary>
        public bool ForceFlush()
        {
            bool flushed = false;
            lock (_sync)
            {
                flushed = FlushBurstLocked();
            }
            if (flushed)
            {
                RaiseStatsUpdated();
            }
            return flushed;
        }

        private bool FlushBurstLocked()
        {
            if (!_burstActive)
            {
                return false;
            }

            double rawSpan = _burstLastMono - _burstStartMono;
            int textKeys = _burstTextKeys;
            int backspaces = _burstBackspaces;
            int distinctCount = _burstDistinctKeys.Count;
            DateTime startLocal = _burstStartLocal;
            DateTime endLocal = _burstLastLocal;
            double peakCandidate = _burstPeakKpm;

            // 立即重置并清空临时键码集合
            _burstActive = false;
            _burstTextKeys = 0;
            _burstBackspaces = 0;
            _burstDistinctKeys.Clear();
            _peakWindowTimes.Clear();
            _burstPeakKpm = 0.0;

            int totalTypingKeys = textKeys + backspaces;
            if (textKeys < MinValidKeysPerBurst ||
                rawSpan < MinDurationSecondsPerBurst ||
                distinctCount < MinDistinctKeysPerBurst ||
                backspaces >= textKeys)
            {
                return false;
            }

            // 无偏有效时长估算：N 次敲击有 (N-1) 个时间间隔，按等比补足单次击键占时，
            // 使 ValidKeystrokes / (EffectiveSeconds / 60) 严格等于 (N - 1) / rawSpan * 60（按文本键计）。
            double effectiveSeconds = rawSpan * ((double)totalTypingKeys / (totalTypingKeys - 1));
            double burstAvgKpm = textKeys / (effectiveSeconds / 60.0);

            if (burstAvgKpm <= 0.0 || burstAvgKpm > MaxPlausibleKpm)
            {
                return false;
            }

            double effectivePeakKpm = peakCandidate;
            if (rawSpan >= PeakWindowMinSpanSeconds && burstAvgKpm > effectivePeakKpm)
            {
                effectivePeakKpm = burstAvgKpm;
            }

            string dateKey = startLocal.ToString("yyyy-MM-dd");
            DayStat day = _db.GetOrCreateDay(dateKey);
            day.ValidKeystrokes += textKeys;
            day.Backspaces += backspaces;
            day.ActiveSeconds += effectiveSeconds;
            day.BurstCount += 1;
            if (effectivePeakKpm > day.PeakKpm)
            {
                day.PeakKpm = effectivePeakKpm;
            }

            int hour = startLocal.Hour;
            if (hour >= 0 && hour < 24)
            {
                day.HourlyKeys[hour] += textKeys;
                day.HourlyActiveSeconds[hour] += effectiveSeconds;
            }

            _lastCompletedBurst = new BurstSummary
            {
                EndTime = endLocal,
                ValidKeystrokes = textKeys,
                Backspaces = backspaces,
                ActiveSeconds = effectiveSeconds,
                AverageKpm = burstAvgKpm,
                PeakKpm = effectivePeakKpm
            };

            _isDirty = true;
            return true;
        }

        public StatsDatabase SnapshotDatabase(bool clearDirty)
        {
            lock (_sync)
            {
                StatsDatabase copy = new StatsDatabase();
                copy.Version = _db.Version;
                copy.PreferredUnit = _db.PreferredUnit;
                foreach (KeyValuePair<string, DayStat> kv in _db.Days)
                {
                    copy.Days[kv.Key] = kv.Value.Clone();
                }
                if (clearDirty)
                {
                    _isDirty = false;
                }
                return copy;
            }
        }

        public BurstSummary GetLastCompletedBurst()
        {
            lock (_sync)
            {
                return _lastCompletedBurst;
            }
        }

        public bool IsCurrentlyTyping()
        {
            lock (_sync)
            {
                return _burstActive && !_isPaused;
            }
        }

        private void RaiseStatsUpdated()
        {
            Action handler = StatsUpdated;
            if (handler != null)
            {
                handler();
            }
        }
    }
}
