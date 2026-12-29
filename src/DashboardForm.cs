using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TypingSpeedTracker
{
    public class DashboardForm : Form
    {
        private readonly SpeedEngine _engine;
        private readonly string _dataDir;
        private readonly string _executablePath;
        private readonly Action _saveNowAction;
        private readonly Action<bool> _toggleAutoStartAction;
        private readonly Action _togglePauseAction;

        private Label _statusBadge;
        private Button _btnUnitKpm;
        private Button _btnUnitWpm;
        private Button _btnRange7;
        private Button _btnRange30;
        private Button _btnRangeAll;
        private Button _btnExport;
        private Button _btnOpenData;

        private MetricCard _cardTodayAvg;
        private MetricCard _cardTodayPeak;
        private MetricCard _cardTodayTime;
        private MetricCard _cardAllAvg;

        private DailyTrendChart _trendChart;
        private Label _hourlyTitleLabel;
        private HourlyBarChart _hourlyChart;
        private DataGridView _historyGrid;

        private Label _footerInfoLabel;
        private CheckBox _chkAutoStart;
        private Button _btnPause;

        private int _rangeDays = 30; // 7, 30, 0(全部)
        private string _selectedDate = string.Empty;
        private bool _suppressGridSelect;
        private bool _suppressAutoStartEvent;
        private bool _allowRealClose;
        private readonly float _dpiScale;

        private readonly Timer _uiRefreshTimer;

        public DashboardForm(
            SpeedEngine engine,
            string dataDir,
            string executablePath,
            Action saveNowAction,
            Action<bool> toggleAutoStartAction,
            Action togglePauseAction)
        {
            _engine = engine;
            _dataDir = dataDir;
            _executablePath = executablePath;
            _saveNowAction = saveNowAction;
            _toggleAutoStartAction = toggleAutoStartAction;
            _togglePauseAction = togglePauseAction;

            using (Graphics g = CreateGraphics())
            {
                _dpiScale = Math.Max(1.0f, g.DpiY / 96f);
            }

            Text = "打字速度记录器 — 每日统计看板";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;

            Rectangle workArea = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : new Rectangle(0, 0, 1920, 1080);
            int targetW = Math.Min((int)(workArea.Width * 0.90), S(1120));
            int targetH = Math.Min((int)(workArea.Height * 0.88), S(740));
            Size = new Size(targetW, targetH);
            MinimumSize = new Size(Math.Min(targetW, S(940)), Math.Min(targetH, S(620)));
            BackColor = UiTheme.WindowBg;
            Font = new Font(UiTheme.FontFamilyName, 9f);
            DoubleBuffered = true;

            BuildLayout();

            _uiRefreshTimer = new Timer();
            _uiRefreshTimer.Interval = 2000;
            _uiRefreshTimer.Tick += delegate
            {
                if (Visible && WindowState != FormWindowState.Minimized)
                {
                    RefreshDashboard();
                }
            };
            _uiRefreshTimer.Start();
        }

        public void AllowRealClose()
        {
            _allowRealClose = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (_uiRefreshTimer != null)
            {
                _uiRefreshTimer.Stop();
                _uiRefreshTimer.Dispose();
            }
            base.OnFormClosing(e);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.Padding = new Padding(S(14), S(10), S(14), S(10));
            root.BackColor = UiTheme.WindowBg;

            root.RowStyles.Add(new RowStyle(SizeType.Absolute, S(48)));    // 顶部栏
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, S(124)));   // KPI 卡片行
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));       // 每日趋势主图
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));       // 底部双栏
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, S(40)));    // 底部状态与快捷设置

            // 1. 顶部栏
            Panel header = BuildHeaderPanel();
            root.Controls.Add(header, 0, 0);

            // 2. KPI 卡片行
            TableLayoutPanel kpiRow = new TableLayoutPanel();
            kpiRow.Dock = DockStyle.Fill;
            kpiRow.ColumnCount = 4;
            kpiRow.RowCount = 1;
            kpiRow.Margin = new Padding(0, S(2), 0, S(4));
            for (int i = 0; i < 4; i++)
            {
                kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            }

            _cardTodayAvg = new MetricCard { Dock = DockStyle.Fill, Margin = new Padding(S(5)) };
            _cardTodayPeak = new MetricCard { Dock = DockStyle.Fill, Margin = new Padding(S(5)) };
            _cardTodayTime = new MetricCard { Dock = DockStyle.Fill, Margin = new Padding(S(5)) };
            _cardAllAvg = new MetricCard { Dock = DockStyle.Fill, Margin = new Padding(S(5)) };

            kpiRow.Controls.Add(_cardTodayAvg, 0, 0);
            kpiRow.Controls.Add(_cardTodayPeak, 1, 0);
            kpiRow.Controls.Add(_cardTodayTime, 2, 0);
            kpiRow.Controls.Add(_cardAllAvg, 3, 0);
            root.Controls.Add(kpiRow, 0, 1);

            // 3. 每日趋势主图卡片
            RoundedCardPanel trendCard = new RoundedCardPanel();
            trendCard.Dock = DockStyle.Fill;
            trendCard.Margin = new Padding(S(5), S(4), S(5), S(6));
            trendCard.Padding = new Padding(S(16), S(12), S(16), S(10));

            TableLayoutPanel trendInner = new TableLayoutPanel();
            trendInner.Dock = DockStyle.Fill;
            trendInner.ColumnCount = 1;
            trendInner.RowCount = 2;
            trendInner.BackColor = UiTheme.CardBg;
            trendInner.RowStyles.Add(new RowStyle(SizeType.Absolute, S(30)));
            trendInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Panel trendHeader = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBg };
            FlowLayoutPanel trendLeft = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                WrapContents = false,
                BackColor = UiTheme.CardBg,
                Padding = new Padding(0, 2, 0, 0)
            };
            Label trendTitle = new Label
            {
                Text = "每日打字速度趋势",
                Font = new Font(UiTheme.FontFamilyName, 10.5f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                Margin = new Padding(0, 0, 14, 0)
            };
            Label legendAvg = new Label
            {
                Text = "━━ 每日平均速度",
                Font = new Font(UiTheme.FontFamilyName, 8.5f),
                ForeColor = UiTheme.AccentPrimary,
                AutoSize = true,
                Margin = new Padding(0, 3, 12, 0)
            };
            Label legendPeak = new Label
            {
                Text = "┄┄ 当日最高速度",
                Font = new Font(UiTheme.FontFamilyName, 8.5f),
                ForeColor = UiTheme.AccentPeak,
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 0)
            };
            trendLeft.Controls.Add(trendTitle);
            trendLeft.Controls.Add(legendAvg);
            trendLeft.Controls.Add(legendPeak);

            Label trendHint = new Label
            {
                Text = "悬停查看详情 · 点击切换下方时段",
                Font = new Font(UiTheme.FontFamilyName, 8.2f),
                ForeColor = UiTheme.TextMuted,
                AutoSize = true,
                Dock = DockStyle.Right,
                TextAlign = ContentAlignment.MiddleRight
            };
            trendHeader.Controls.Add(trendLeft);
            trendHeader.Controls.Add(trendHint);

            _trendChart = new DailyTrendChart { Dock = DockStyle.Fill };
            _trendChart.DateSelected += delegate (string date)
            {
                _selectedDate = date;
                RefreshDashboard();
            };

            trendInner.Controls.Add(trendHeader, 0, 0);
            trendInner.Controls.Add(_trendChart, 0, 1);
            trendCard.Controls.Add(trendInner);
            root.Controls.Add(trendCard, 0, 2);

            // 4. 底部双栏（左侧 24 小时柱图 + 右侧历史明细表）
            TableLayoutPanel bottomSplit = new TableLayoutPanel();
            bottomSplit.Dock = DockStyle.Fill;
            bottomSplit.ColumnCount = 2;
            bottomSplit.RowCount = 1;
            bottomSplit.Margin = new Padding(0, S(2), 0, S(2));
            bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));

            // 左侧分时段卡片
            RoundedCardPanel hourlyCard = new RoundedCardPanel();
            hourlyCard.Dock = DockStyle.Fill;
            hourlyCard.Margin = new Padding(S(5), S(4), S(5), S(4));
            hourlyCard.Padding = new Padding(S(16), S(12), S(16), S(10));

            TableLayoutPanel hourlyInner = new TableLayoutPanel();
            hourlyInner.Dock = DockStyle.Fill;
            hourlyInner.ColumnCount = 1;
            hourlyInner.RowCount = 2;
            hourlyInner.BackColor = UiTheme.CardBg;
            hourlyInner.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
            hourlyInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _hourlyTitleLabel = new Label
            {
                Text = "分时段速度分布（今日）",
                Font = new Font(UiTheme.FontFamilyName, 10f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _hourlyChart = new HourlyBarChart { Dock = DockStyle.Fill };
            hourlyInner.Controls.Add(_hourlyTitleLabel, 0, 0);
            hourlyInner.Controls.Add(_hourlyChart, 0, 1);
            hourlyCard.Controls.Add(hourlyInner);

            // 右侧历史明细表卡片
            RoundedCardPanel tableCard = new RoundedCardPanel();
            tableCard.Dock = DockStyle.Fill;
            tableCard.Margin = new Padding(S(5), S(4), S(5), S(4));
            tableCard.Padding = new Padding(S(16), S(12), S(16), S(12));

            TableLayoutPanel tableInner = new TableLayoutPanel();
            tableInner.Dock = DockStyle.Fill;
            tableInner.ColumnCount = 1;
            tableInner.RowCount = 2;
            tableInner.BackColor = UiTheme.CardBg;
            tableInner.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
            tableInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label tableTitle = new Label
            {
                Text = "每日历史明细（点击行查看当天时段分布）",
                Font = new Font(UiTheme.FontFamilyName, 10f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _historyGrid = BuildHistoryGrid();
            tableInner.Controls.Add(tableTitle, 0, 0);
            tableInner.Controls.Add(_historyGrid, 0, 1);
            tableCard.Controls.Add(tableInner);

            bottomSplit.Controls.Add(hourlyCard, 0, 0);
            bottomSplit.Controls.Add(tableCard, 1, 0);
            root.Controls.Add(bottomSplit, 0, 3);

            // 5. 底部状态与设置栏
            Panel footer = BuildFooterPanel();
            root.Controls.Add(footer, 0, 4);

            Controls.Add(root);
        }

        private Panel BuildHeaderPanel()
        {
            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.Margin = new Padding(S(5), 0, S(5), 0);

            FlowLayoutPanel leftBar = new FlowLayoutPanel();
            leftBar.Dock = DockStyle.Left;
            leftBar.AutoSize = true;
            leftBar.WrapContents = false;
            leftBar.Padding = new Padding(0, S(6), 0, 0);

            Label appTitle = new Label
            {
                Text = "打字速度记录器",
                Font = new Font(UiTheme.FontFamilyName, 13f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                AutoSize = true,
                Margin = new Padding(0, 0, S(10), 0)
            };

            _statusBadge = new Label
            {
                Text = "● 后台记录中",
                Font = new Font(UiTheme.FontFamilyName, 8.2f, FontStyle.Bold),
                ForeColor = UiTheme.AccentPeak,
                BackColor = Color.FromArgb(236, 253, 245),
                AutoSize = true,
                Padding = new Padding(S(7), S(3), S(7), S(3)),
                Margin = new Padding(0, S(4), 0, 0)
            };
            leftBar.Controls.Add(appTitle);
            leftBar.Controls.Add(_statusBadge);

            FlowLayoutPanel rightBar = new FlowLayoutPanel();
            rightBar.Dock = DockStyle.Right;
            rightBar.AutoSize = true;
            rightBar.FlowDirection = FlowDirection.LeftToRight;
            rightBar.WrapContents = false;
            rightBar.Padding = new Padding(0, S(7), 0, 0);

            _btnUnitKpm = CreatePillButton("键/分", true);
            _btnUnitWpm = CreatePillButton("词/分", false);
            _btnUnitKpm.Click += delegate
            {
                _engine.PreferredUnit = SpeedUnit.Kpm;
                _saveNowAction();
                RefreshDashboard();
            };
            _btnUnitWpm.Click += delegate
            {
                _engine.PreferredUnit = SpeedUnit.Wpm;
                _saveNowAction();
                RefreshDashboard();
            };

            Label sep1 = CreateSeparator();

            _btnRange7 = CreatePillButton("近 7 天", false);
            _btnRange30 = CreatePillButton("近 30 天", true);
            _btnRangeAll = CreatePillButton("全部", false);
            _btnRange7.Click += delegate { _rangeDays = 7; RefreshDashboard(); };
            _btnRange30.Click += delegate { _rangeDays = 30; RefreshDashboard(); };
            _btnRangeAll.Click += delegate { _rangeDays = 0; RefreshDashboard(); };

            Label sep2 = CreateSeparator();

            _btnExport = CreateActionButton("导出 CSV");
            _btnExport.Click += OnExportCsvClick;

            _btnOpenData = CreateActionButton("数据目录");
            _btnOpenData.Click += delegate
            {
                try
                {
                    Process.Start("explorer.exe", _dataDir);
                }
                catch
                {
                }
            };

            rightBar.Controls.Add(_btnUnitKpm);
            rightBar.Controls.Add(_btnUnitWpm);
            rightBar.Controls.Add(sep1);
            rightBar.Controls.Add(_btnRange7);
            rightBar.Controls.Add(_btnRange30);
            rightBar.Controls.Add(_btnRangeAll);
            rightBar.Controls.Add(sep2);
            rightBar.Controls.Add(_btnExport);
            rightBar.Controls.Add(_btnOpenData);

            header.Controls.Add(leftBar);
            header.Controls.Add(rightBar);
            return header;
        }

        private Panel BuildFooterPanel()
        {
            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.Margin = new Padding(S(5), S(2), S(5), 0);

            _footerInfoLabel = new Label
            {
                Text = "纯本地离线 · 仅统计速度与按键频次，绝不记录输入内容",
                Font = new Font(UiTheme.FontFamilyName, 8.3f),
                ForeColor = UiTheme.TextSecondary,
                AutoSize = true,
                Location = new Point(S(2), S(10))
            };

            FlowLayoutPanel rightFooter = new FlowLayoutPanel();
            rightFooter.Dock = DockStyle.Right;
            rightFooter.AutoSize = true;
            rightFooter.WrapContents = false;
            rightFooter.Padding = new Padding(0, S(4), 0, 0);

            _chkAutoStart = new CheckBox
            {
                Text = "开机自动静默启动",
                AutoSize = true,
                Font = new Font(UiTheme.FontFamilyName, 8.6f),
                ForeColor = UiTheme.TextPrimary,
                Margin = new Padding(0, S(5), S(12), 0),
                Cursor = Cursors.Hand
            };
            _chkAutoStart.CheckedChanged += delegate
            {
                if (_suppressAutoStartEvent) return;
                _toggleAutoStartAction(_chkAutoStart.Checked);
            };

            _btnPause = CreateActionButton("暂停记录");
            _btnPause.Margin = new Padding(0, S(1), 0, 0);
            _btnPause.Click += delegate
            {
                _togglePauseAction();
                RefreshDashboard();
            };

            rightFooter.Controls.Add(_chkAutoStart);
            rightFooter.Controls.Add(_btnPause);

            footer.Controls.Add(_footerInfoLabel);
            footer.Controls.Add(rightFooter);
            return footer;
        }

        private DataGridView BuildHistoryGrid()
        {
            DataGridView grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.BackgroundColor = UiTheme.CardBg;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = UiTheme.GridLine;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.EnableHeadersVisualStyles = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.RowTemplate.Height = S(32);
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = S(34);
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;

            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 252);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.TextSecondary;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(UiTheme.FontFamilyName, 8.3f, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;

            grid.DefaultCellStyle.BackColor = UiTheme.CardBg;
            grid.DefaultCellStyle.ForeColor = UiTheme.TextPrimary;
            grid.DefaultCellStyle.Font = new Font(UiTheme.FontFamilyName, 8.6f);
            grid.DefaultCellStyle.SelectionBackColor = UiTheme.AccentPrimarySoft;
            grid.DefaultCellStyle.SelectionForeColor = UiTheme.AccentPrimary;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(251, 252, 254);

            grid.Columns.Add("Date", "日期");
            grid.Columns.Add("AvgSpeed", "平均速度");
            grid.Columns.Add("PeakSpeed", "最高速度");
            grid.Columns.Add("Duration", "有效时长");
            grid.Columns.Add("Keys", "有效按键");
            grid.Columns.Add("BackspaceRate", "退格率");

            grid.Columns["Date"].FillWeight = 20;
            grid.Columns["AvgSpeed"].FillWeight = 17;
            grid.Columns["PeakSpeed"].FillWeight = 17;
            grid.Columns["Duration"].FillWeight = 16;
            grid.Columns["Keys"].FillWeight = 16;
            grid.Columns["BackspaceRate"].FillWeight = 14;

            grid.SelectionChanged += delegate
            {
                if (_suppressGridSelect) return;
                if (grid.SelectedRows.Count > 0)
                {
                    object tagVal = grid.SelectedRows[0].Tag;
                    if (tagVal is string)
                    {
                        _selectedDate = (string)tagVal;
                        RefreshChartsOnly();
                    }
                }
            };

            return grid;
        }

        private Button CreatePillButton(string text, bool active)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.MinimumSize = new Size(0, S(30));
            btn.FlatStyle = FlatStyle.Flat;
            btn.Cursor = Cursors.Hand;
            btn.Font = new Font(UiTheme.FontFamilyName, 8.4f, FontStyle.Regular);
            btn.Padding = new Padding(S(6), S(2), S(6), S(2));
            btn.Margin = new Padding(S(2), 0, S(2), 0);
            ApplyPillStyle(btn, active);
            return btn;
        }

        private static void ApplyPillStyle(Button btn, bool active)
        {
            if (active)
            {
                btn.BackColor = UiTheme.AccentPrimary;
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderColor = UiTheme.AccentPrimary;
                btn.FlatAppearance.BorderSize = 1;
            }
            else
            {
                btn.BackColor = UiTheme.CardBg;
                btn.ForeColor = UiTheme.TextSecondary;
                btn.FlatAppearance.BorderColor = UiTheme.CardBorder;
                btn.FlatAppearance.BorderSize = 1;
            }
        }

        private Button CreateActionButton(string text)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.MinimumSize = new Size(0, S(30));
            btn.FlatStyle = FlatStyle.Flat;
            btn.BackColor = UiTheme.CardBg;
            btn.ForeColor = UiTheme.TextPrimary;
            btn.FlatAppearance.BorderColor = UiTheme.CardBorder;
            btn.FlatAppearance.BorderSize = 1;
            btn.Cursor = Cursors.Hand;
            btn.Font = new Font(UiTheme.FontFamilyName, 8.4f);
            btn.Padding = new Padding(S(6), S(2), S(6), S(2));
            btn.Margin = new Padding(S(3), 0, 0, 0);
            return btn;
        }

        private Label CreateSeparator()
        {
            return new Label
            {
                Text = "|",
                ForeColor = UiTheme.CardBorder,
                AutoSize = true,
                Margin = new Padding(S(5), S(6), S(5), 0)
            };
        }

        public void SyncAutoStartCheckbox(bool enabled)
        {
            _suppressAutoStartEvent = true;
            _chkAutoStart.Checked = enabled;
            _suppressAutoStartEvent = false;
        }

        public void RefreshDashboard()
        {
            StatsDatabase db = _engine.SnapshotDatabase(false);
            SpeedUnit unit = db.PreferredUnit;
            string unitLabel = SpeedFormatHelper.GetUnitLabel(unit);

            // 更新状态徽章与按钮样式
            bool paused = _engine.IsPaused;
            if (paused)
            {
                _statusBadge.Text = "● 已暂停记录";
                _statusBadge.ForeColor = UiTheme.AccentWarn;
                _statusBadge.BackColor = Color.FromArgb(255, 251, 235);
                _btnPause.Text = "恢复记录";
            }
            else
            {
                _statusBadge.Text = "● 后台记录中";
                _statusBadge.ForeColor = UiTheme.AccentPeak;
                _statusBadge.BackColor = Color.FromArgb(236, 253, 245);
                _btnPause.Text = "暂停记录";
            }

            ApplyPillStyle(_btnUnitKpm, unit == SpeedUnit.Kpm);
            ApplyPillStyle(_btnUnitWpm, unit == SpeedUnit.Wpm);
            ApplyPillStyle(_btnRange7, _rangeDays == 7);
            ApplyPillStyle(_btnRange30, _rangeDays == 30);
            ApplyPillStyle(_btnRangeAll, _rangeDays == 0);

            SyncAutoStartCheckbox(AutoStartManager.IsEnabled());

            List<DayStat> allDays = db.GetSortedDays();
            List<DayStat> validDays = allDays.Where(d => d.ActiveSeconds > 0.01 && d.ValidKeystrokes > 0).ToList();

            string todayKey = DateTime.Now.ToString("yyyy-MM-dd");
            string yesterdayKey = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");

            DayStat todayStat;
            db.Days.TryGetValue(todayKey, out todayStat);
            DayStat yesterdayStat;
            db.Days.TryGetValue(yesterdayKey, out yesterdayStat);

            if (string.IsNullOrEmpty(_selectedDate))
            {
                _selectedDate = (todayStat != null && todayStat.ActiveSeconds > 0.01)
                    ? todayKey
                    : (validDays.Count > 0 ? validDays[validDays.Count - 1].Date : todayKey);
            }

            // 1. 填充四张 KPI 卡片
            double todayAvgKpm = todayStat != null ? todayStat.AverageKpm : 0.0;
            double todayPeakKpm = todayStat != null ? todayStat.PeakKpm : 0.0;
            double todaySecs = todayStat != null ? todayStat.ActiveSeconds : 0.0;
            long todayKeys = todayStat != null ? todayStat.ValidKeystrokes : 0;
            int todayBursts = todayStat != null ? todayStat.BurstCount : 0;

            string todayCompareText;
            Color todayCompareColor = UiTheme.TextSecondary;
            if (todayAvgKpm <= 0.05)
            {
                long rawToday = todayStat != null ? todayStat.TotalRawKeystrokes : 0;
                todayCompareText = rawToday > 0
                    ? string.Format("今日已侦测 {0} 次零星按键，尚无完整片段", rawToday)
                    : "正常打字连续 10 键以上后自动出现";
            }
            else if (yesterdayStat != null && yesterdayStat.AverageKpm > 0.05)
            {
                double diff = SpeedFormatHelper.ConvertSpeed(todayAvgKpm - yesterdayStat.AverageKpm, unit);
                string sign = diff >= 0 ? "+" : "";
                todayCompareText = string.Format("较昨日 {0}{1:0.#} {2}", sign, diff, unitLabel);
                todayCompareColor = diff >= 0 ? UiTheme.AccentPeak : UiTheme.AccentDanger;
            }
            else
            {
                todayCompareText = unit == SpeedUnit.Kpm
                    ? string.Format("约合 {0} 词/分 (WPM)", SpeedFormatHelper.FormatSpeed(todayAvgKpm, SpeedUnit.Wpm))
                    : string.Format("约合 {0} 键/分 (KPM)", SpeedFormatHelper.FormatSpeed(todayAvgKpm, SpeedUnit.Kpm));
            }

            _cardTodayAvg.SetData(
                "今日平均速度",
                SpeedFormatHelper.FormatSpeed(todayAvgKpm, unit),
                unitLabel,
                todayCompareText,
                UiTheme.AccentPrimary,
                todayCompareColor);

            double allTimePeak = validDays.Count > 0 ? validDays.Max(d => d.PeakKpm) : 0.0;
            _cardTodayPeak.SetData(
                "今日最高速度",
                SpeedFormatHelper.FormatSpeed(todayPeakKpm, unit),
                unitLabel,
                allTimePeak > 0.05
                    ? string.Format("历史最高 {0} {1}", SpeedFormatHelper.FormatSpeed(allTimePeak, unit), unitLabel)
                    : "5 秒持续打字滑窗峰值",
                UiTheme.AccentPeak,
                UiTheme.TextSecondary);

            _cardTodayTime.SetData(
                "今日有效打字时长",
                SpeedFormatHelper.FormatDuration(todaySecs),
                string.Empty,
                string.Format("有效按键 {0:N0} 次 · {1} 个打字片段", todayKeys, todayBursts),
                Color.FromArgb(14, 165, 233),
                UiTheme.TextSecondary);

            long totalKeysAll = validDays.Sum(d => d.ValidKeystrokes);
            double totalSecsAll = validDays.Sum(d => d.ActiveSeconds);
            double overallAvgKpm = totalSecsAll > 0.01 ? (totalKeysAll / (totalSecsAll / 60.0)) : 0.0;

            _cardAllAvg.SetData(
                "历史总体均速",
                SpeedFormatHelper.FormatSpeed(overallAvgKpm, unit),
                unitLabel,
                string.Format("已累计记录 {0} 天 · 共 {1:N0} 有效键", validDays.Count, totalKeysAll),
                Color.FromArgb(139, 92, 246),
                UiTheme.TextSecondary);

            // 2. 刷新趋势图与分时段图
            UpdateCharts(db, validDays, unit);

            // 3. 刷新历史明细表格
            _suppressGridSelect = true;
            _historyGrid.Rows.Clear();
            int selectedRowIdx = -1;
            List<DayStat> descDays = validDays.OrderByDescending(d => d.Date, StringComparer.Ordinal).ToList();
            for (int i = 0; i < descDays.Count; i++)
            {
                DayStat d = descDays[i];
                int rowIdx = _historyGrid.Rows.Add(
                    d.Date,
                    string.Format("{0} {1}", SpeedFormatHelper.FormatSpeed(d.AverageKpm, unit), unitLabel),
                    string.Format("{0} {1}", SpeedFormatHelper.FormatSpeed(d.PeakKpm, unit), unitLabel),
                    SpeedFormatHelper.FormatDuration(d.ActiveSeconds),
                    d.ValidKeystrokes.ToString("N0", CultureInfo.InvariantCulture),
                    string.Format("{0:0.0}%", d.BackspaceRate * 100.0));
                _historyGrid.Rows[rowIdx].Tag = d.Date;
                if (string.Equals(d.Date, _selectedDate, StringComparison.Ordinal))
                {
                    selectedRowIdx = rowIdx;
                }
            }
            if (selectedRowIdx >= 0 && selectedRowIdx < _historyGrid.Rows.Count)
            {
                _historyGrid.Rows[selectedRowIdx].Selected = true;
            }
            _suppressGridSelect = false;

            // 4. 刷新页脚状态
            BurstSummary lastBurst = _engine.GetLastCompletedBurst();
            if (lastBurst != null)
            {
                _footerInfoLabel.Text = string.Format(
                    "纯本地离线 · 仅统计速度不记录内容   |   最近一段({0:HH:mm:ss})：{1} {2}（持续 {3}）",
                    lastBurst.EndTime,
                    SpeedFormatHelper.FormatSpeed(lastBurst.AverageKpm, unit),
                    unitLabel,
                    SpeedFormatHelper.FormatDuration(lastBurst.ActiveSeconds));
            }
            else
            {
                _footerInfoLabel.Text = "纯本地离线 · 仅统计速度与按键频次，绝不记录输入内容   |   关闭窗口后继续在托盘静默运行";
            }
        }

        private void RefreshChartsOnly()
        {
            StatsDatabase db = _engine.SnapshotDatabase(false);
            List<DayStat> validDays = db.GetSortedDays().Where(d => d.ActiveSeconds > 0.01 && d.ValidKeystrokes > 0).ToList();
            UpdateCharts(db, validDays, db.PreferredUnit);
        }

        private void UpdateCharts(StatsDatabase db, List<DayStat> validDays, SpeedUnit unit)
        {
            List<TrendPointItem> trendPoints = BuildTrendPoints(db, validDays, _rangeDays);
            _trendChart.SetData(trendPoints, unit, _selectedDate);

            DayStat selectedDay = null;
            if (!string.IsNullOrEmpty(_selectedDate))
            {
                db.Days.TryGetValue(_selectedDate, out selectedDay);
            }
            string displayDate = string.IsNullOrEmpty(_selectedDate) ? DateTime.Now.ToString("yyyy-MM-dd") : _selectedDate;
            _hourlyTitleLabel.Text = string.Format("分时段速度分布（{0}）", displayDate);
            _hourlyChart.SetData(selectedDay, unit);
        }

        private static List<TrendPointItem> BuildTrendPoints(StatsDatabase db, List<DayStat> validDays, int rangeDays)
        {
            List<TrendPointItem> result = new List<TrendPointItem>();
            DateTime today = DateTime.Now.Date;

            if (rangeDays > 0)
            {
                DateTime start = today.AddDays(-(rangeDays - 1));
                for (int i = 0; i < rangeDays; i++)
                {
                    DateTime dt = start.AddDays(i);
                    string key = dt.ToString("yyyy-MM-dd");
                    DayStat stat;
                    db.Days.TryGetValue(key, out stat);
                    result.Add(CreateTrendPoint(dt, stat));
                }
            }
            else
            {
                if (validDays.Count == 0)
                {
                    return result;
                }

                DateTime firstDate;
                DateTime lastDate;
                if (!DateTime.TryParseExact(validDays[0].Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out firstDate))
                {
                    firstDate = today;
                }
                if (!DateTime.TryParseExact(validDays[validDays.Count - 1].Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out lastDate))
                {
                    lastDate = today;
                }
                if (today > lastDate) lastDate = today;

                int totalSpanDays = (int)(lastDate - firstDate).TotalDays + 1;
                if (totalSpanDays <= 90)
                {
                    for (int i = 0; i < totalSpanDays; i++)
                    {
                        DateTime dt = firstDate.AddDays(i);
                        string key = dt.ToString("yyyy-MM-dd");
                        DayStat stat;
                        db.Days.TryGetValue(key, out stat);
                        result.Add(CreateTrendPoint(dt, stat));
                    }
                }
                else
                {
                    foreach (DayStat stat in validDays)
                    {
                        DateTime dt;
                        if (!DateTime.TryParseExact(stat.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        {
                            continue;
                        }
                        result.Add(CreateTrendPoint(dt, stat));
                    }
                }
            }

            return result;
        }

        private static TrendPointItem CreateTrendPoint(DateTime dt, DayStat stat)
        {
            bool hasData = stat != null && stat.ActiveSeconds > 0.01 && stat.ValidKeystrokes > 0;
            return new TrendPointItem
            {
                Date = dt.ToString("yyyy-MM-dd"),
                ShortLabel = dt.ToString("MM-dd"),
                WeekdayText = GetChineseWeekday(dt.DayOfWeek),
                HasData = hasData,
                AverageKpm = hasData ? stat.AverageKpm : 0.0,
                PeakKpm = hasData ? stat.PeakKpm : 0.0,
                ActiveSeconds = hasData ? stat.ActiveSeconds : 0.0,
                ValidKeystrokes = hasData ? stat.ValidKeystrokes : 0,
                BurstCount = hasData ? stat.BurstCount : 0
            };
        }

        private static string GetChineseWeekday(DayOfWeek dow)
        {
            switch (dow)
            {
                case DayOfWeek.Monday: return "周一";
                case DayOfWeek.Tuesday: return "周二";
                case DayOfWeek.Wednesday: return "周三";
                case DayOfWeek.Thursday: return "周四";
                case DayOfWeek.Friday: return "周五";
                case DayOfWeek.Saturday: return "周六";
                default: return "周日";
            }
        }

        private void OnExportCsvClick(object sender, EventArgs e)
        {
            StatsDatabase db = _engine.SnapshotDatabase(false);
            List<DayStat> validDays = db.GetSortedDays().Where(d => d.ActiveSeconds > 0.01 || d.TotalRawKeystrokes > 0).ToList();
            if (validDays.Count == 0)
            {
                MessageBox.Show(this, "目前还没有可导出的打字统计记录。", "导出 CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出每日打字速度统计";
                dlg.Filter = "CSV 表格文件 (*.csv)|*.csv";
                dlg.FileName = string.Format("打字速度统计_{0:yyyyMMdd}.csv", DateTime.Now);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        StatsStorage.ExportCsv(dlg.FileName, validDays);
                        MessageBox.Show(this, "已成功导出到：\r\n" + dlg.FileName, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "导出失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }
    }
}
