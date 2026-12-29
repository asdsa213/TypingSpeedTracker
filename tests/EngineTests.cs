using System;
using System.IO;
using System.Linq;
using TypingSpeedTracker;

internal static class EngineTests
{
    private static int _passed;
    private static int _failed;

    private static void Main()
    {
        Run("基础匀速打字测速准确(无偏)", TestSteadyTypingSpeed);
        Run("停顿超过3秒发呆时间绝不计入打字时长", TestIdlePauseExcluded);
        Run("长按按键自动重复连击被自动过滤", TestKeyHoldRepeatIgnored);
        Run("Ctrl/Alt/Win 快捷键组合被过滤", TestShortcutsIgnored);
        Run("零星误按与游戏单键狂点不污染打字速度", TestNoiseAndSingleKeySpamIgnored);
        Run("5秒滑窗峰值速度与防宏保护", TestPeakSpeedAndMacroProtection);
        Run("跨午夜打字自动拆分归属自然日", TestCrossMidnightSplit);
        Run("JSON 原子读写与备份恢复、CSV 导出无损", TestStorageRoundTripAndCsv);

        Console.WriteLine();
        Console.WriteLine(string.Format("测试完成: 通过 {0}, 失败 {1}", _passed, _failed));
        if (_failed > 0)
        {
            Environment.Exit(1);
        }
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
        }
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception(msg);
    }

    private static void AssertNear(double actual, double expected, double tol, string msg)
    {
        if (Math.Abs(actual - expected) > tol)
        {
            throw new Exception(string.Format("{0}: 期望 {1:0.##}, 实际 {2:0.##}", msg, expected, actual));
        }
    }

    private static void PressAndRelease(SpeedEngine engine, int vk, bool mod, double t, DateTime local)
    {
        engine.OnKeyDown(vk, mod, t, local);
        engine.OnKeyUp(vk);
    }

    private static void TestSteadyTypingSpeed()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        DateTime day = new DateTime(2026, 12, 29, 10, 0, 0);

        // 匀速每秒 4 键（240 KPM = 48 WPM），敲 21 下，间隔 0.25 秒，跨度 5.0 秒
        int[] keys = { 0x41, 0x42, 0x43, 0x44, 0x45, 0x20 };
        for (int i = 0; i < 21; i++)
        {
            double t = 10.0 + i * 0.25;
            PressAndRelease(engine, keys[i % keys.Length], false, t, day.AddSeconds(i * 0.25));
        }

        // 3.5 秒后空闲结算
        bool flushed = engine.CheckIdleFlush(10.0 + 5.0 + 3.5);
        Assert(flushed, "应当在停顿 3.5 秒后自动结算");

        DayStat stat = engine.SnapshotDatabase(false).Days["2026-12-29"];
        Assert(stat.ValidKeystrokes == 21, "有效按键应为 21");
        Assert(stat.BurstCount == 1, "片段数应为 1");
        AssertNear(stat.AverageKpm, 240.0, 0.5, "均速应精确为 240 KPM");
        AssertNear(SpeedFormatHelper.ConvertSpeed(stat.AverageKpm, SpeedUnit.Wpm), 48.0, 0.2, "换算 WPM 应为 48");
        AssertNear(stat.PeakKpm, 240.0, 1.0, "峰值速度应接近 240 KPM");
        Assert(stat.HourlyKeys[10] == 21, "10 点小时分布应记入 21 键");
    }

    private static void TestIdlePauseExcluded()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        DateTime day = new DateTime(2026, 12, 29, 14, 0, 0);
        int[] keys = { 0x48, 0x45, 0x4C, 0x4F, 0x20, 0x57 };

        // 第一段：15 键，间隔 0.2s (300 KPM)
        for (int i = 0; i < 15; i++)
        {
            double t = i * 0.2;
            PressAndRelease(engine, keys[i % keys.Length], false, t, day.AddSeconds(t));
        }

        // 发呆 60 秒！然后打第二段：15 键，间隔 0.2s (300 KPM)
        for (int i = 0; i < 15; i++)
        {
            double t = 65.0 + i * 0.2;
            PressAndRelease(engine, keys[i % keys.Length], false, t, day.AddSeconds(t));
        }

        engine.ForceFlush();
        DayStat stat = engine.SnapshotDatabase(false).Days["2026-12-29"];
        Assert(stat.BurstCount == 2, "发呆 60 秒后应分成 2 段");
        Assert(stat.ValidKeystrokes == 30, "总有效键应为 30");
        AssertNear(stat.ActiveSeconds, 6.0, 0.2, "有效时长应仅约 6 秒而非 68 秒");
        AssertNear(stat.AverageKpm, 300.0, 1.0, "发呆时间绝不能拉低均速");
    }

    private static void TestKeyHoldRepeatIgnored()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        DateTime day = new DateTime(2026, 12, 29, 15, 0, 0);

        // 长按 'A' 键不松手，系统连发 50 次 WM_KEYDOWN（每 0.05 秒一次）
        for (int i = 0; i < 50; i++)
        {
            engine.OnKeyDown(0x41, false, i * 0.05, day.AddSeconds(i * 0.05));
        }
        engine.OnKeyUp(0x41);
        engine.ForceFlush();

        DayStat stat = engine.SnapshotDatabase(false).Days["2026-12-29"];
        Assert(stat.TotalRawKeystrokes == 1, "长按连击只应算 1 次按键，实际: " + stat.TotalRawKeystrokes);
        Assert(stat.ValidKeystrokes == 0, "单次按键不应构成有效打字片段");
    }

    private static void TestShortcutsIgnored()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        DateTime day = new DateTime(2026, 12, 29, 16, 0, 0);

        // 连续按 20 次 Ctrl+C / Ctrl+V / Alt+Tab
        int[] keys = { 0x43, 0x56, 0x58, 0x5A, 0x53 };
        for (int i = 0; i < 20; i++)
        {
            PressAndRelease(engine, keys[i % keys.Length], true, i * 0.2, day.AddSeconds(i * 0.2));
        }
        engine.ForceFlush();

        StatsDatabase snap = engine.SnapshotDatabase(false);
        Assert(snap.Days.Count == 0, "快捷键组合不应被记入打字记录");
    }

    private static void TestNoiseAndSingleKeySpamIgnored()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        DateTime day = new DateTime(2026, 12, 29, 17, 0, 0);

        // 游戏狂点 WAS 三个键共 30 次（只有 3 种不同键）
        int[] gameKeys = { 0x57, 0x41, 0x53 };
        for (int i = 0; i < 30; i++)
        {
            PressAndRelease(engine, gameKeys[i % gameKeys.Length], false, i * 0.15, day.AddSeconds(i * 0.15));
        }
        engine.ForceFlush();

        DayStat stat = engine.SnapshotDatabase(false).Days["2026-12-29"];
        Assert(stat.ValidKeystrokes == 0 && stat.BurstCount == 0, "少于 4 种不同键的游戏按键狂点不应污染打字速度");
    }

    private static void TestPeakSpeedAndMacroProtection()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        DateTime day = new DateTime(2026, 12, 29, 18, 0, 0);
        int[] keys = { 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x20 };

        // 前半段慢打（150 KPM，每 0.4s 一键，敲 10 下），后半段冲刺（360 KPM，每 1/6 秒一键，持续 5.5 秒共 34 下）
        double t = 0.0;
        for (int i = 0; i < 10; i++)
        {
            PressAndRelease(engine, keys[i % keys.Length], false, t, day.AddSeconds(t));
            t += 0.4;
        }
        for (int i = 0; i < 34; i++)
        {
            PressAndRelease(engine, keys[i % keys.Length], false, t, day.AddSeconds(t));
            t += (1.0 / 6.0);
        }
        engine.ForceFlush();

        DayStat stat = engine.SnapshotDatabase(false).Days["2026-12-29"];
        Assert(stat.PeakKpm > stat.AverageKpm + 40.0, "滑窗峰值应显著高于整段均速");
        AssertNear(stat.PeakKpm, 360.0, 5.0, "5 秒滑窗峰值速度应准确反映 360 KPM 冲刺段");

        // 模拟宏/扫码枪极速输入（2000 KPM）应被过滤
        double tMacro = 100.0;
        for (int i = 0; i < 30; i++)
        {
            PressAndRelease(engine, keys[i % keys.Length], false, tMacro + i * 0.03, day.AddSeconds(tMacro + i * 0.03));
        }
        engine.ForceFlush();
        DayStat afterMacro = engine.SnapshotDatabase(false).Days["2026-12-29"];
        Assert(afterMacro.BurstCount == 1, "超人类极限 2000 KPM 宏输入应被过滤");
    }

    private static void TestCrossMidnightSplit()
    {
        StatsDatabase db = new StatsDatabase();
        SpeedEngine engine = new SpeedEngine(db);
        int[] keys = { 0x41, 0x42, 0x43, 0x44, 0x45, 0x20 };

        DateTime beforeMidnight = new DateTime(2026, 12, 29, 23, 59, 55);
        for (int i = 0; i < 15; i++)
        {
            double t = i * 0.25;
            PressAndRelease(engine, keys[i % keys.Length], false, t, beforeMidnight.AddSeconds(t));
        }

        DateTime afterMidnight = new DateTime(2026, 12, 30, 0, 0, 1);
        for (int i = 0; i < 15; i++)
        {
            double t = 6.0 + i * 0.25;
            PressAndRelease(engine, keys[i % keys.Length], false, t, afterMidnight.AddSeconds(i * 0.25));
        }

        engine.ForceFlush();
        StatsDatabase snap = engine.SnapshotDatabase(false);
        Assert(snap.Days.ContainsKey("2026-12-29") && snap.Days["2026-12-29"].ValidKeystrokes == 15, "29日应有 15 键");
        Assert(snap.Days.ContainsKey("2026-12-30") && snap.Days["2026-12-30"].ValidKeystrokes == 15, "30日应有 15 键");
    }

    private static void TestStorageRoundTripAndCsv()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "TypingSpeedTracker_Test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string jsonPath = StatsStorage.GetDatabasePath(tmpDir);
            StatsDatabase db = new StatsDatabase();
            db.PreferredUnit = SpeedUnit.Wpm;
            DayStat d = db.GetOrCreateDay("2026-12-29");
            d.ValidKeystrokes = 1234;
            d.Backspaces = 56;
            d.TotalRawKeystrokes = 1400;
            d.ActiveSeconds = 321.5;
            d.BurstCount = 18;
            d.PeakKpm = 312.75;
            d.HourlyKeys[9] = 500;
            d.HourlyActiveSeconds[9] = 120.0;

            StatsStorage.Save(jsonPath, db);
            // 二次保存生成 .bak
            d.ValidKeystrokes = 2345;
            StatsStorage.Save(jsonPath, db);

            StatsDatabase loaded = StatsStorage.Load(jsonPath);
            Assert(loaded.PreferredUnit == SpeedUnit.Wpm, "偏好单位应还原为 WPM");
            Assert(loaded.Days.ContainsKey("2026-12-29"), "应包含 2026-12-29");
            DayStat ld = loaded.Days["2026-12-29"];
            Assert(ld.ValidKeystrokes == 2345, "ValidKeystrokes 应还原");
            Assert(ld.Backspaces == 56, "Backspaces 应还原");
            AssertNear(ld.PeakKpm, 312.75, 0.05, "PeakKpm 应还原");
            Assert(ld.HourlyKeys[9] == 500, "小时键数应还原");

            // 模拟主文件损坏，验证自动从 .bak 恢复
            File.WriteAllText(jsonPath, "{ broken json");
            StatsDatabase recovered = StatsStorage.Load(jsonPath);
            Assert(recovered.Days.ContainsKey("2026-12-29") && recovered.Days["2026-12-29"].ValidKeystrokes == 1234, "主文件损坏时应从 .bak 恢复");

            // 验证 CSV 导出（带 UTF-8 BOM）
            string csvPath = Path.Combine(tmpDir, "export.csv");
            StatsStorage.ExportCsv(csvPath, loaded.GetSortedDays());
            byte[] rawBytes = File.ReadAllBytes(csvPath);
            Assert(rawBytes.Length > 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF, "CSV 应带 UTF-8 BOM 防 Excel 乱码");
            string csvText = File.ReadAllText(csvPath);
            Assert(csvText.Contains("2026-12-29") && csvText.Contains("2345"), "CSV 应包含导出数据");
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); }
            catch { }
        }
    }
}
