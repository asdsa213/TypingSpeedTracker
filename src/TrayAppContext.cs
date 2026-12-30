using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TypingSpeedTracker
{
    /// <summary>
    /// 后台托盘应用生命周期控制器：
    /// - 启动第 1 时间优先安装全局键盘钩子，不等待重型 UI 初始化；
    /// - 使用轻量级 NativeWindow 接收单实例唤起与 TaskbarCreated 广播（防止开机极速启动早于任务栏而丢图标）；
    /// - 托盘右键菜单与暂停图标按需懒加载，静默后自动修剪多余工作集内存。
    /// </summary>
    public sealed class TrayAppContext : ApplicationContext
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        private readonly string _dataDir;
        private readonly string _dbPath;
        private readonly string _exePath;
        private readonly Stopwatch _clock;
        private readonly SpeedEngine _engine;
        private readonly KeyboardHook _hook;
        private readonly int _uiThreadId;
        private readonly SynchronizationContext _uiSyncContext;

        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _trayMenu;
        private readonly System.Windows.Forms.Timer _idleCheckTimer;
        private readonly System.Windows.Forms.Timer _autoSaveTimer;
        private readonly System.Windows.Forms.Timer _postStartupTimer;
        private readonly MessageSinkWindow _messageSink;

        private ToolStripMenuItem _menuPause;
        private ToolStripMenuItem _menuAutoStart;
        private bool _menuBuilt;

        private Icon _activeIcon;
        private Icon _pausedIcon;
        private DashboardForm _dashboard;
        private bool _exiting;

        public TrayAppContext(string dataDir, string exePath, bool startSilent, bool showOnStart)
        {
            _dataDir = dataDir;
            _dbPath = StatsStorage.GetDatabasePath(dataDir);
            _exePath = exePath;
            _uiThreadId = Thread.CurrentThread.ManagedThreadId;

            // 1. 优先初始化测速引擎并第一时间安装键盘钩子，确保登录瞬间就开始无遗漏记录
            _clock = Stopwatch.StartNew();
            StatsDatabase db = StatsStorage.Load(_dbPath);
            _engine = new SpeedEngine(db);
            _hook = new KeyboardHook(_engine, _clock);
            _hook.Install();

            // 2. 创建零开销 NativeWindow 消息宿，接收单实例唤起与 TaskbarCreated（任务栏就绪/重启）
            _messageSink = new MessageSinkWindow(ShowDashboard, RestoreTrayIcon);

            // 确保当前 UI 线程已建立 WindowsFormsSynchronizationContext
            _uiSyncContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            // 3. 启动期只绘制 1 个活跃图标；右键菜单项与暂停图标延迟到真正点击时才创建
            _activeIcon = CreateTrayIcon(false);

            _trayMenu = new ContextMenuStrip();
            _trayMenu.Opening += OnTrayMenuOpening;

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _activeIcon;
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { ShowDashboard(); };
            UpdateTrayTooltip();

            _engine.StatsUpdated += OnEngineStatsUpdated;

            // 4. 定时器：每秒检查空闲片段结算，每 30 秒检查脏标志原子落盘
            _idleCheckTimer = new System.Windows.Forms.Timer();
            _idleCheckTimer.Interval = 1000;
            _idleCheckTimer.Tick += delegate
            {
                _engine.CheckIdleFlush(_clock.Elapsed.TotalSeconds);
            };
            _idleCheckTimer.Start();

            _autoSaveTimer = new System.Windows.Forms.Timer();
            _autoSaveTimer.Interval = 30000;
            _autoSaveTimer.Tick += delegate { SaveIfDirty(); };
            _autoSaveTimer.Start();

            // 5. 启动 3 秒后做非关键收尾：自动升级旧版 Run 启动项为零延迟计划任务 + 修剪静默内存
            _postStartupTimer = new System.Windows.Forms.Timer();
            _postStartupTimer.Interval = 3000;
            _postStartupTimer.Tick += delegate
            {
                _postStartupTimer.Stop();
                _postStartupTimer.Dispose();

                ThreadPool.QueueUserWorkItem(delegate
                {
                    AutoStartManager.MigrateLegacyRunKeyIfNeeded(_exePath);
                });

                if (_dashboard == null || !_dashboard.Visible)
                {
                    TrimWorkingSet();
                }
            };
            _postStartupTimer.Start();

            SystemEvents.SessionEnding += OnSessionEnding;

            if (showOnStart)
            {
                ShowDashboard();
            }
            else if (!startSilent)
            {
                _trayIcon.BalloonTipTitle = "打字速度记录器已在后台运行";
                _trayIcon.BalloonTipText = "平时静默记录每日打字速度（绝不记录内容），双击右下角图标随时查看统计。";
                _trayIcon.ShowBalloonTip(3500);
            }
        }

        private void OnTrayMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_menuBuilt)
            {
                _menuBuilt = true;

                ToolStripMenuItem openItem = new ToolStripMenuItem("查看打字速度统计");
                openItem.Font = new Font(openItem.Font, FontStyle.Bold);
                openItem.Click += delegate { ShowDashboard(); };

                _menuPause = new ToolStripMenuItem("暂停后台记录");
                _menuPause.Click += delegate { TogglePause(); };

                _menuAutoStart = new ToolStripMenuItem("开机自动静默启动");
                _menuAutoStart.CheckOnClick = false;
                _menuAutoStart.Click += delegate { SetAutoStart(!_menuAutoStart.Checked); };

                ToolStripMenuItem openDataItem = new ToolStripMenuItem("打开本地数据目录");
                openDataItem.Click += delegate
                {
                    try { Process.Start("explorer.exe", _dataDir); }
                    catch { }
                };

                ToolStripMenuItem exitItem = new ToolStripMenuItem("退出程序");
                exitItem.Click += delegate { ExitApplication(); };

                _trayMenu.Items.Add(openItem);
                _trayMenu.Items.Add(new ToolStripSeparator());
                _trayMenu.Items.Add(_menuPause);
                _trayMenu.Items.Add(_menuAutoStart);
                _trayMenu.Items.Add(openDataItem);
                _trayMenu.Items.Add(new ToolStripSeparator());
                _trayMenu.Items.Add(exitItem);
            }

            if (_menuPause != null)
            {
                _menuPause.Text = _engine.IsPaused ? "恢复后台记录" : "暂停后台记录";
            }
            if (_menuAutoStart != null)
            {
                _menuAutoStart.Checked = AutoStartManager.IsEnabled();
            }
        }

        private void RestoreTrayIcon()
        {
            if (_exiting || _trayIcon == null) return;
            try
            {
                _trayIcon.Visible = false;
                _trayIcon.Visible = true;
            }
            catch
            {
            }
        }

        private static void TrimWorkingSet()
        {
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
                }
            }
            catch
            {
            }
        }

        private void OnEngineStatsUpdated()
        {
            if (_exiting) return;
            if (Thread.CurrentThread.ManagedThreadId != _uiThreadId && _uiSyncContext != null)
            {
                try
                {
                    _uiSyncContext.Post(delegate { UpdateTrayTooltip(); }, null);
                }
                catch
                {
                }
            }
            else
            {
                UpdateTrayTooltip();
            }
        }

        private void UpdateTrayTooltip()
        {
            if (_trayIcon == null || _exiting) return;
            StatsDatabase db = _engine.SnapshotDatabase(false);
            string todayKey = DateTime.Now.ToString("yyyy-MM-dd");
            DayStat today;
            db.Days.TryGetValue(todayKey, out today);

            string text;
            if (_engine.IsPaused)
            {
                text = "打字速度记录器 (已暂停)";
            }
            else if (today != null && today.ActiveSeconds > 0.01)
            {
                text = string.Format(
                    "打字速度记录器\n今日均速: {0} {1}",
                    SpeedFormatHelper.FormatSpeed(today.AverageKpm, db.PreferredUnit),
                    SpeedFormatHelper.GetUnitLabel(db.PreferredUnit));
            }
            else
            {
                text = "打字速度记录器 (后台静默记录中)";
            }

            if (text.Length > 63)
            {
                text = text.Substring(0, 63);
            }
            _trayIcon.Text = text;
        }

        public void ShowDashboard()
        {
            if (_exiting) return;

            _engine.ForceFlush();
            SaveIfDirty();

            if (_dashboard == null || _dashboard.IsDisposed)
            {
                _dashboard = new DashboardForm(
                    _engine,
                    _dataDir,
                    _exePath,
                    SaveForce,
                    SetAutoStart,
                    TogglePause);
                _dashboard.Icon = _activeIcon;
                _dashboard.VisibleChanged += delegate
                {
                    if (!_dashboard.Visible)
                    {
                        TrimWorkingSet();
                    }
                };
            }

            _dashboard.RefreshDashboard();

            if (!_dashboard.Visible)
            {
                _dashboard.Show();
            }
            if (_dashboard.WindowState == FormWindowState.Minimized)
            {
                _dashboard.WindowState = FormWindowState.Normal;
            }
            _dashboard.BringToFront();
            _dashboard.Activate();
        }

        private void TogglePause()
        {
            bool nextPaused = !_engine.IsPaused;
            _engine.IsPaused = nextPaused;
            if (_menuPause != null)
            {
                _menuPause.Text = nextPaused ? "恢复后台记录" : "暂停后台记录";
            }
            if (nextPaused && _pausedIcon == null)
            {
                _pausedIcon = CreateTrayIcon(true);
            }
            _trayIcon.Icon = nextPaused ? _pausedIcon : _activeIcon;
            UpdateTrayTooltip();
            SaveIfDirty();
        }

        private void SetAutoStart(bool enable)
        {
            bool ok = AutoStartManager.SetEnabled(enable, _exePath);
            bool actual = AutoStartManager.IsEnabled();
            if (_menuAutoStart != null)
            {
                _menuAutoStart.Checked = actual;
            }
            if (_dashboard != null && !_dashboard.IsDisposed)
            {
                _dashboard.SyncAutoStartCheckbox(actual);
            }
            if (!ok)
            {
                MessageBox.Show(
                    "修改开机自启设置失败，请检查系统安全软件是否拦截了计划任务或启动项。",
                    "提示",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void SaveIfDirty()
        {
            if (!_engine.IsDirty) return;
            try
            {
                StatsDatabase snapshot = _engine.SnapshotDatabase(true);
                StatsStorage.Save(_dbPath, snapshot);
            }
            catch
            {
            }
        }

        private void SaveForce()
        {
            try
            {
                StatsDatabase snapshot = _engine.SnapshotDatabase(true);
                StatsStorage.Save(_dbPath, snapshot);
            }
            catch
            {
            }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            _engine.ForceFlush();
            SaveForce();
        }

        private void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;

            SystemEvents.SessionEnding -= OnSessionEnding;

            if (_idleCheckTimer != null) _idleCheckTimer.Stop();
            if (_autoSaveTimer != null) _autoSaveTimer.Stop();

            _hook.Dispose();
            _engine.ForceFlush();
            SaveForce();

            if (_dashboard != null && !_dashboard.IsDisposed)
            {
                _dashboard.AllowRealClose();
                _dashboard.Close();
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }

            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
            }

            if (_messageSink != null)
            {
                _messageSink.DestroyHandle();
            }

            if (_activeIcon != null) _activeIcon.Dispose();
            if (_pausedIcon != null) _pausedIcon.Dispose();

            ExitThread();
        }

        private static Icon CreateTrayIcon(bool paused)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color bg = paused ? Color.FromArgb(148, 163, 184) : Color.FromArgb(79, 70, 229);
                using (GraphicsPath rounded = UiTheme.CreateRoundedRect(new RectangleF(2f, 2f, 28f, 28f), 7f))
                using (SolidBrush bgBrush = new SolidBrush(bg))
                {
                    g.FillPath(bgBrush, rounded);
                }

                if (paused)
                {
                    using (SolidBrush white = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(white, 10, 9, 4, 14);
                        g.FillRectangle(white, 18, 9, 4, 14);
                    }
                }
                else
                {
                    using (Pen whitePen = new Pen(Color.White, 2.8f))
                    {
                        whitePen.StartCap = LineCap.Round;
                        whitePen.EndCap = LineCap.Round;
                        g.DrawLine(whitePen, 9f, 10f, 23f, 10f);
                        g.DrawLine(whitePen, 16f, 10f, 16f, 21f);
                    }
                    using (SolidBrush dotBg = new SolidBrush(Color.White))
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(16, 185, 129)))
                    {
                        g.FillEllipse(dotBg, 21, 21, 10, 10);
                        g.FillEllipse(dot, 22.5f, 22.5f, 7f, 7f);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        /// <summary>
        /// 零开销原生隐藏顶层窗口（替代完整 Form），用于接收单实例唤起和 TaskbarCreated 广播。
        /// </summary>
        private sealed class MessageSinkWindow : NativeWindow
        {
            private const int WS_EX_TOOLWINDOW = 0x00000080;
            private readonly Action _onShowRequested;
            private readonly Action _onTaskbarCreated;

            public MessageSinkWindow(Action onShowRequested, Action onTaskbarCreated)
            {
                _onShowRequested = onShowRequested;
                _onTaskbarCreated = onTaskbarCreated;

                CreateParams cp = new CreateParams();
                cp.Caption = "TypingSpeedTracker_MsgSink";
                cp.Style = 0;
                cp.ExStyle = WS_EX_TOOLWINDOW;
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == SingleInstanceGuard.ShowDashboardMessage)
                {
                    if (_onShowRequested != null)
                    {
                        _onShowRequested();
                    }
                    return;
                }
                if (m.Msg == SingleInstanceGuard.TaskbarCreatedMessage)
                {
                    if (_onTaskbarCreated != null)
                    {
                        _onTaskbarCreated();
                    }
                    return;
                }
                base.WndProc(ref m);
            }
        }
    }
}
