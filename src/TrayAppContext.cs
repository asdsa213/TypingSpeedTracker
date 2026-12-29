using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TypingSpeedTracker
{
    /// <summary>
    /// 后台托盘应用生命周期控制器：
    /// - 静默驻留系统托盘，开机无窗口打扰；
    /// - 定时结算空闲打字片段并原子落盘；
    /// - 监听系统注销/关机与单实例唤起消息。
    /// </summary>
    public sealed class TrayAppContext : ApplicationContext
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly string _dataDir;
        private readonly string _dbPath;
        private readonly string _exePath;
        private readonly Stopwatch _clock;
        private readonly SpeedEngine _engine;
        private readonly KeyboardHook _hook;

        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _menuPause;
        private readonly ToolStripMenuItem _menuAutoStart;
        private readonly Timer _idleCheckTimer;
        private readonly Timer _autoSaveTimer;
        private readonly MessageReceiverForm _receiverForm;

        private Icon _activeIcon;
        private Icon _pausedIcon;
        private DashboardForm _dashboard;
        private bool _exiting;

        public TrayAppContext(string dataDir, string exePath, bool startSilent, bool showOnStart)
        {
            _dataDir = dataDir;
            _dbPath = StatsStorage.GetDatabasePath(dataDir);
            _exePath = exePath;

            _clock = Stopwatch.StartNew();
            StatsDatabase db = StatsStorage.Load(_dbPath);
            _engine = new SpeedEngine(db);
            _engine.StatsUpdated += OnEngineStatsUpdated;

            _hook = new KeyboardHook(_engine, _clock);
            _hook.Install();

            _activeIcon = CreateTrayIcon(false);
            _pausedIcon = CreateTrayIcon(true);

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem openItem = new ToolStripMenuItem("查看打字速度统计");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate { ShowDashboard(); };

            _menuPause = new ToolStripMenuItem("暂停后台记录");
            _menuPause.Click += delegate { TogglePause(); };

            _menuAutoStart = new ToolStripMenuItem("开机自动静默启动");
            _menuAutoStart.CheckOnClick = false;
            _menuAutoStart.Checked = AutoStartManager.IsEnabled();
            _menuAutoStart.Click += delegate { SetAutoStart(!_menuAutoStart.Checked); };

            ToolStripMenuItem openDataItem = new ToolStripMenuItem("打开本地数据目录");
            openDataItem.Click += delegate
            {
                try { Process.Start("explorer.exe", _dataDir); }
                catch { }
            };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出程序");
            exitItem.Click += delegate { ExitApplication(); };

            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_menuPause);
            menu.Items.Add(_menuAutoStart);
            menu.Items.Add(openDataItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _activeIcon;
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { ShowDashboard(); };
            UpdateTrayTooltip();

            // 隐藏顶层消息窗体，用于接收再次双击 exe 时的单实例唤起消息
            _receiverForm = new MessageReceiverForm(ShowDashboard);
            IntPtr ensureHandle = _receiverForm.Handle;
            if (ensureHandle == IntPtr.Zero)
            {
                // 仅确保句柄已创建
            }

            // 每秒检查是否停止打字满 3 秒以自动结算片段
            _idleCheckTimer = new Timer();
            _idleCheckTimer.Interval = 1000;
            _idleCheckTimer.Tick += delegate
            {
                _engine.CheckIdleFlush(_clock.Elapsed.TotalSeconds);
            };
            _idleCheckTimer.Start();

            // 每 30 秒检查一次脏标志并原子保存磁盘
            _autoSaveTimer = new Timer();
            _autoSaveTimer.Interval = 30000;
            _autoSaveTimer.Tick += delegate { SaveIfDirty(); };
            _autoSaveTimer.Start();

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

        private void OnEngineStatsUpdated()
        {
            if (_exiting) return;
            if (_receiverForm != null && !_receiverForm.IsDisposed && _receiverForm.InvokeRequired)
            {
                try
                {
                    _receiverForm.BeginInvoke((Action)UpdateTrayTooltip);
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
            if (_trayIcon == null) return;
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

            // WinForms NotifyIcon.Text 最长限制 63 字符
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
            _menuPause.Text = nextPaused ? "恢复后台记录" : "暂停后台记录";
            _trayIcon.Icon = nextPaused ? _pausedIcon : _activeIcon;
            UpdateTrayTooltip();
            SaveIfDirty();
        }

        private void SetAutoStart(bool enable)
        {
            bool ok = AutoStartManager.SetEnabled(enable, _exePath);
            bool actual = AutoStartManager.IsEnabled();
            _menuAutoStart.Checked = actual;
            if (_dashboard != null && !_dashboard.IsDisposed)
            {
                _dashboard.SyncAutoStartCheckbox(actual);
            }
            if (!ok)
            {
                MessageBox.Show(
                    "修改开机自启设置失败，请检查系统安全软件是否拦截了启动项。",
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

            if (_receiverForm != null && !_receiverForm.IsDisposed)
            {
                _receiverForm.Close();
                _receiverForm.Dispose();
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
                    // 白色字母 T + 底部迷你速度折线
                    using (Pen whitePen = new Pen(Color.White, 2.8f))
                    {
                        whitePen.StartCap = LineCap.Round;
                        whitePen.EndCap = LineCap.Round;
                        g.DrawLine(whitePen, 9f, 10f, 23f, 10f);
                        g.DrawLine(whitePen, 16f, 10f, 16f, 21f);
                    }
                    // 右下角翡翠绿在线指示点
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

        private sealed class MessageReceiverForm : Form
        {
            private readonly Action _onShowRequested;

            public MessageReceiverForm(Action onShowRequested)
            {
                _onShowRequested = onShowRequested;
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                Size = new Size(0, 0);
                Opacity = 0;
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
                base.WndProc(ref m);
            }
        }
    }
}
