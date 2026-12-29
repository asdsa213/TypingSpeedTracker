using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace TypingSpeedTracker
{
    public static class UiTheme
    {
        public static readonly Color WindowBg = Color.FromArgb(243, 246, 251);
        public static readonly Color CardBg = Color.White;
        public static readonly Color CardBorder = Color.FromArgb(226, 232, 240);
        public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);
        public static readonly Color TextSecondary = Color.FromArgb(100, 116, 139);
        public static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
        public static readonly Color GridLine = Color.FromArgb(236, 240, 246);

        public static readonly Color AccentPrimary = Color.FromArgb(79, 70, 229);     // 靛蓝（平均速度）
        public static readonly Color AccentPrimarySoft = Color.FromArgb(238, 242, 255);
        public static readonly Color AccentPeak = Color.FromArgb(16, 185, 129);       // 翡翠绿（最高速度）
        public static readonly Color AccentWarn = Color.FromArgb(245, 158, 11);       // 琥珀黄（暂停/提示）
        public static readonly Color AccentDanger = Color.FromArgb(239, 68, 68);
        public static readonly Color TooltipBg = Color.FromArgb(242, 15, 23, 42);

        public const string FontFamilyName = "Microsoft YaHei UI";

        public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float r = Math.Min(radius, Math.Min(rect.Width / 2f, rect.Height / 2f));
            if (r <= 0.1f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>
    /// 圆角卡片容器（双缓冲，消除 WinForms 闪烁）。
    /// </summary>
    public class RoundedCardPanel : Panel
    {
        public int CornerRadius { get; set; }

        public RoundedCardPanel()
        {
            CornerRadius = 12;
            DoubleBuffered = true;
            BackColor = UiTheme.WindowBg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(Parent != null ? Parent.BackColor : UiTheme.WindowBg))
            {
                e.Graphics.FillRectangle(bg, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            RectangleF rect = new RectangleF(1f, 1f, Width - 3f, Height - 3f);
            using (GraphicsPath path = UiTheme.CreateRoundedRect(rect, CornerRadius))
            using (SolidBrush fill = new SolidBrush(UiTheme.CardBg))
            using (Pen border = new Pen(UiTheme.CardBorder, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }
    }

    /// <summary>
    /// 顶部的核心 KPI 指标卡片（自绘高清晰排版）。
    /// </summary>
    public class MetricCard : Control
    {
        private string _title = string.Empty;
        private string _mainValue = "0";
        private string _unitText = string.Empty;
        private string _subText = string.Empty;
        private Color _accentColor = UiTheme.AccentPrimary;
        private Color _subTextColor = UiTheme.TextSecondary;

        public MetricCard()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Margin = new Padding(6);
        }

        public void SetData(string title, string mainValue, string unitText, string subText, Color accentColor, Color subTextColor)
        {
            _title = title ?? string.Empty;
            _mainValue = mainValue ?? "0";
            _unitText = unitText ?? string.Empty;
            _subText = subText ?? string.Empty;
            _accentColor = accentColor;
            _subTextColor = subTextColor;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush bg = new SolidBrush(Parent != null ? Parent.BackColor : UiTheme.WindowBg))
            {
                g.FillRectangle(bg, ClientRectangle);
            }

            RectangleF rect = new RectangleF(1f, 1f, Width - 3f, Height - 3f);
            using (GraphicsPath path = UiTheme.CreateRoundedRect(rect, 12f))
            using (SolidBrush fill = new SolidBrush(UiTheme.CardBg))
            using (Pen border = new Pen(UiTheme.CardBorder, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            float scale = g.DpiY / 96f;
            float leftPad = 14f * scale;
            float barW = 4f * scale;
            float barH = 16f * scale;
            float barTop = 14f * scale;

            // 左侧小色条装饰
            RectangleF bar = new RectangleF(leftPad, barTop, barW, barH);
            using (GraphicsPath barPath = UiTheme.CreateRoundedRect(bar, 2f * scale))
            using (SolidBrush barBrush = new SolidBrush(_accentColor))
            {
                g.FillPath(barBrush, barPath);
            }

            float left = 25f * scale;
            float rightMargin = 12f * scale;
            float availWidth = Math.Max(40f, Width - left - rightMargin);
            float mainFontPt = _mainValue.Length >= 7 ? 15.5f : 18.5f;

            using (Font titleFont = new Font(UiTheme.FontFamilyName, 9.0f, FontStyle.Regular))
            using (Font valueFont = new Font(UiTheme.FontFamilyName, mainFontPt, FontStyle.Bold))
            using (Font unitFont = new Font(UiTheme.FontFamilyName, 9.0f, FontStyle.Regular))
            using (Font subFont = new Font(UiTheme.FontFamilyName, 8.2f, FontStyle.Regular))
            using (SolidBrush titleBrush = new SolidBrush(UiTheme.TextSecondary))
            using (SolidBrush valueBrush = new SolidBrush(UiTheme.TextPrimary))
            using (SolidBrush unitBrush = new SolidBrush(UiTheme.TextMuted))
            using (SolidBrush subBrush = new SolidBrush(_subTextColor))
            {
                SizeF titleSz = g.MeasureString("测", titleFont);
                SizeF subSz = g.MeasureString("测", subFont);
                float titleY = barTop + (barH - titleSz.Height) / 2f;
                g.DrawString(_title, titleFont, titleBrush, new RectangleF(left, titleY, availWidth, titleSz.Height + 4f));

                float subY = Height - subSz.Height - 11f * scale;
                SizeF valSize = g.MeasureString(_mainValue, valueFont);
                float midTop = titleY + titleSz.Height + 2f * scale;
                float midSpace = Math.Max(0f, subY - midTop);
                float valueY = midTop + Math.Max(0f, (midSpace - valSize.Height) / 2f);
                g.DrawString(_mainValue, valueFont, valueBrush, left - 2f * scale, valueY);

                if (!string.IsNullOrEmpty(_unitText))
                {
                    SizeF unitSz = g.MeasureString(_unitText, unitFont);
                    float unitX = left - 2f * scale + valSize.Width + 2f * scale;
                    float unitY = valueY + valSize.Height - unitSz.Height - 3f * scale;
                    if (unitX + unitSz.Width <= Width - 8f * scale)
                    {
                        g.DrawString(_unitText, unitFont, unitBrush, unitX, unitY);
                    }
                }

                StringFormat sf = new StringFormat();
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(_subText, subFont, subBrush, new RectangleF(left, subY, availWidth, subSz.Height + 4f), sf);
            }
        }
    }

    public class TrendPointItem
    {
        public string Date { get; set; }
        public string ShortLabel { get; set; }
        public string WeekdayText { get; set; }
        public bool HasData { get; set; }
        public double AverageKpm { get; set; }
        public double PeakKpm { get; set; }
        public double ActiveSeconds { get; set; }
        public long ValidKeystrokes { get; set; }
        public int BurstCount { get; set; }
    }

    /// <summary>
    /// 每日打字速度双折线图（平均速度渐变面积线 + 当日最高速度虚线），支持悬停详情与点击选中日期。
    /// </summary>
    public class DailyTrendChart : Control
    {
        private List<TrendPointItem> _points = new List<TrendPointItem>();
        private SpeedUnit _unit = SpeedUnit.Kpm;
        private string _selectedDate = string.Empty;
        private int _hoverIndex = -1;
        private Point _mousePos = Point.Empty;

        public event Action<string> DateSelected;

        public DailyTrendChart()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public void SetData(List<TrendPointItem> points, SpeedUnit unit, string selectedDate)
        {
            _points = points ?? new List<TrendPointItem>();
            _unit = unit;
            _selectedDate = selectedDate ?? string.Empty;
            if (_hoverIndex >= _points.Count)
            {
                _hoverIndex = -1;
            }
            Invalidate();
        }

        private RectangleF GetPlotArea(float dpiScale)
        {
            float padLeft = 48f * dpiScale;
            float padRight = 22f * dpiScale;
            float padTop = 16f * dpiScale;
            float padBottom = 32f * dpiScale;
            return new RectangleF(
                padLeft,
                padTop,
                Math.Max(40f, Width - padLeft - padRight),
                Math.Max(40f, Height - padTop - padBottom));
        }

        private float GetDpiScale()
        {
            using (Graphics g = CreateGraphics())
            {
                return g.DpiY / 96f;
            }
        }

        private float GetXForIndex(int idx, RectangleF plot)
        {
            if (_points.Count <= 1)
            {
                return plot.Left + plot.Width / 2f;
            }
            return plot.Left + (plot.Width * idx / (_points.Count - 1));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mousePos = e.Location;
            if (_points.Count == 0)
            {
                if (_hoverIndex != -1)
                {
                    _hoverIndex = -1;
                    Invalidate();
                }
                return;
            }

            RectangleF plot = GetPlotArea(GetDpiScale());
            if (e.X < plot.Left - 14 || e.X > plot.Right + 14 || e.Y < plot.Top - 10 || e.Y > plot.Bottom + 16)
            {
                if (_hoverIndex != -1)
                {
                    _hoverIndex = -1;
                    Invalidate();
                }
                return;
            }

            int nearest = 0;
            float minDist = float.MaxValue;
            for (int i = 0; i < _points.Count; i++)
            {
                float px = GetXForIndex(i, plot);
                float dist = Math.Abs(e.X - px);
                if (dist < minDist)
                {
                    minDist = dist;
                    nearest = i;
                }
            }

            if (nearest != _hoverIndex)
            {
                _hoverIndex = nearest;
                Invalidate();
            }
            else
            {
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (_hoverIndex >= 0 && _hoverIndex < _points.Count)
            {
                string clickedDate = _points[_hoverIndex].Date;
                _selectedDate = clickedDate;
                Invalidate();
                Action<string> handler = DateSelected;
                if (handler != null)
                {
                    handler(clickedDate);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            g.Clear(UiTheme.CardBg);

            float dpiScale = g.DpiY / 96f;
            RectangleF plot = GetPlotArea(dpiScale);
            bool hasAnyData = _points.Any(p => p.HasData);

            if (_points.Count == 0 || !hasAnyData)
            {
                DrawEmptyState(g, plot);
                return;
            }

            double maxVal = 0.0;
            foreach (TrendPointItem p in _points)
            {
                if (!p.HasData) continue;
                double avg = SpeedFormatHelper.ConvertSpeed(p.AverageKpm, _unit);
                double peak = SpeedFormatHelper.ConvertSpeed(p.PeakKpm, _unit);
                if (avg > maxVal) maxVal = avg;
                if (peak > maxVal) maxVal = peak;
            }

            double niceMax = CalculateNiceUpperBound(maxVal);
            int gridLines = 4;

            using (Pen gridPen = new Pen(UiTheme.GridLine, 1f))
            using (Font axisFont = new Font(UiTheme.FontFamilyName, 8.2f))
            using (SolidBrush axisBrush = new SolidBrush(UiTheme.TextMuted))
            {
                SizeF axisSample = g.MeasureString("00-00", axisFont);
                StringFormat rightAlign = new StringFormat();
                rightAlign.Alignment = StringAlignment.Far;
                rightAlign.LineAlignment = StringAlignment.Center;

                for (int i = 0; i <= gridLines; i++)
                {
                    float ratio = (float)i / gridLines;
                    float y = plot.Bottom - plot.Height * ratio;
                    g.DrawLine(gridPen, plot.Left, y, plot.Right, y);

                    double tickVal = niceMax * ratio;
                    string tickLabel = Math.Round(tickVal).ToString("0", CultureInfo.InvariantCulture);
                    g.DrawString(tickLabel, axisFont, axisBrush, new RectangleF(2f, y - axisSample.Height / 2f, plot.Left - 10f * dpiScale, axisSample.Height + 2f), rightAlign);
                }

                // X 轴标签（自动稀疏避免文字重叠）
                float minSlot = Math.Max(52f * dpiScale, axisSample.Width + 14f * dpiScale);
                int maxLabels = Math.Max(2, (int)(plot.Width / minSlot));
                int step = Math.Max(1, (int)Math.Ceiling((double)_points.Count / maxLabels));

                StringFormat centerAlign = new StringFormat();
                centerAlign.Alignment = StringAlignment.Center;

                for (int i = 0; i < _points.Count; i++)
                {
                    bool isLast = (i == _points.Count - 1);
                    if (i % step != 0 && !isLast) continue;
                    if (isLast && _points.Count > 1 && ((_points.Count - 1) % step) != 0 && ((_points.Count - 1) % step) < step * 0.5)
                    {
                        continue;
                    }
                    float x = GetXForIndex(i, plot);
                    float lblW = Math.Max(50f * dpiScale, axisSample.Width + 8f);
                    g.DrawString(_points[i].ShortLabel, axisFont, axisBrush, new RectangleF(x - lblW / 2f, plot.Bottom + 6f * dpiScale, lblW, axisSample.Height + 4f), centerAlign);
                }
            }

            // 选中日期淡蓝竖线背景
            for (int i = 0; i < _points.Count; i++)
            {
                if (string.Equals(_points[i].Date, _selectedDate, StringComparison.Ordinal))
                {
                    float sx = GetXForIndex(i, plot);
                    using (Pen selPen = new Pen(Color.FromArgb(90, UiTheme.AccentPrimary), 1.5f))
                    {
                        selPen.DashStyle = DashStyle.Dot;
                        g.DrawLine(selPen, sx, plot.Top, sx, plot.Bottom);
                    }
                    break;
                }
            }

            // 按连续有数据段分别绘制折线和渐变填充（没打字的天自然断开，不画假数据）
            DrawSeries(g, plot, niceMax, false); // 先画最高速度虚线
            DrawSeries(g, plot, niceMax, true);  // 再画平均速度渐变面积与主实线

            // 鼠标悬停引导线与详情卡片
            if (_hoverIndex >= 0 && _hoverIndex < _points.Count)
            {
                TrendPointItem item = _points[_hoverIndex];
                float hx = GetXForIndex(_hoverIndex, plot);

                using (Pen guidePen = new Pen(Color.FromArgb(140, 100, 116, 139), 1f))
                {
                    guidePen.DashStyle = DashStyle.Dash;
                    g.DrawLine(guidePen, hx, plot.Top, hx, plot.Bottom);
                }

                if (item.HasData)
                {
                    float yAvg = ValueToY(SpeedFormatHelper.ConvertSpeed(item.AverageKpm, _unit), niceMax, plot);
                    float yPeak = ValueToY(SpeedFormatHelper.ConvertSpeed(item.PeakKpm, _unit), niceMax, plot);

                    DrawHighlightDot(g, hx, yPeak, UiTheme.AccentPeak, 5.5f);
                    DrawHighlightDot(g, hx, yAvg, UiTheme.AccentPrimary, 6.0f);
                }

                DrawTooltip(g, plot, hx, item);
            }
        }

        private void DrawSeries(Graphics g, RectangleF plot, double niceMax, bool isAvgSeries)
        {
            List<List<PointF>> segments = new List<List<PointF>>();
            List<PointF> current = null;

            for (int i = 0; i < _points.Count; i++)
            {
                TrendPointItem p = _points[i];
                if (!p.HasData)
                {
                    if (current != null && current.Count > 0)
                    {
                        segments.Add(current);
                        current = null;
                    }
                    continue;
                }

                double rawKpm = isAvgSeries ? p.AverageKpm : p.PeakKpm;
                double val = SpeedFormatHelper.ConvertSpeed(rawKpm, _unit);
                float x = GetXForIndex(i, plot);
                float y = ValueToY(val, niceMax, plot);

                if (current == null)
                {
                    current = new List<PointF>();
                }
                current.Add(new PointF(x, y));
            }
            if (current != null && current.Count > 0)
            {
                segments.Add(current);
            }

            Color lineColor = isAvgSeries ? UiTheme.AccentPrimary : UiTheme.AccentPeak;

            foreach (List<PointF> seg in segments)
            {
                if (isAvgSeries && seg.Count >= 2)
                {
                    using (GraphicsPath area = new GraphicsPath())
                    {
                        area.AddLines(seg.ToArray());
                        area.AddLine(seg[seg.Count - 1].X, seg[seg.Count - 1].Y, seg[seg.Count - 1].X, plot.Bottom);
                        area.AddLine(seg[seg.Count - 1].X, plot.Bottom, seg[0].X, plot.Bottom);
                        area.CloseFigure();

                        RectangleF gradRect = new RectangleF(plot.Left, plot.Top, plot.Width, plot.Height);
                        using (LinearGradientBrush grad = new LinearGradientBrush(
                            gradRect,
                            Color.FromArgb(60, lineColor),
                            Color.FromArgb(4, lineColor),
                            LinearGradientMode.Vertical))
                        {
                            g.FillPath(grad, area);
                        }
                    }
                }

                if (seg.Count >= 2)
                {
                    using (Pen pen = new Pen(lineColor, isAvgSeries ? 2.4f : 1.7f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        if (!isAvgSeries)
                        {
                            pen.DashPattern = new float[] { 4f, 3f };
                        }
                        g.DrawLines(pen, seg.ToArray());
                    }
                }

                float radius = isAvgSeries ? 3.8f : 3.0f;
                bool showAllDots = _points.Count <= 35 || seg.Count == 1;
                if (showAllDots)
                {
                    foreach (PointF pt in seg)
                    {
                        using (SolidBrush outer = new SolidBrush(Color.White))
                        using (SolidBrush inner = new SolidBrush(lineColor))
                        {
                            g.FillEllipse(outer, pt.X - radius - 1.2f, pt.Y - radius - 1.2f, (radius + 1.2f) * 2f, (radius + 1.2f) * 2f);
                            g.FillEllipse(inner, pt.X - radius, pt.Y - radius, radius * 2f, radius * 2f);
                        }
                    }
                }
            }
        }

        private void DrawHighlightDot(Graphics g, float x, float y, Color color, float r)
        {
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(55, color)))
            using (SolidBrush white = new SolidBrush(Color.White))
            using (SolidBrush core = new SolidBrush(color))
            {
                g.FillEllipse(halo, x - r - 4f, y - r - 4f, (r + 4f) * 2f, (r + 4f) * 2f);
                g.FillEllipse(white, x - r - 1.5f, y - r - 1.5f, (r + 1.5f) * 2f, (r + 1.5f) * 2f);
                g.FillEllipse(core, x - r, y - r, r * 2f, r * 2f);
            }
        }

        private void DrawTooltip(Graphics g, RectangleF plot, float anchorX, TrendPointItem item)
        {
            string unitLabel = SpeedFormatHelper.GetUnitLabel(_unit);
            List<string> lines = new List<string>();
            lines.Add(string.Format("{0}  {1}", item.Date, item.WeekdayText));
            if (item.HasData)
            {
                lines.Add(string.Format("平均速度：{0} {1}", SpeedFormatHelper.FormatSpeed(item.AverageKpm, _unit), unitLabel));
                lines.Add(string.Format("当日最高：{0} {1}", SpeedFormatHelper.FormatSpeed(item.PeakKpm, _unit), unitLabel));
                lines.Add(string.Format("有效时长：{0}（{1} 段）", SpeedFormatHelper.FormatDuration(item.ActiveSeconds), item.BurstCount));
                lines.Add(string.Format("有效按键：{0:N0} 次", item.ValidKeystrokes));
            }
            else
            {
                lines.Add("当日暂无有效打字记录");
            }

            using (Font headFont = new Font(UiTheme.FontFamilyName, 9f, FontStyle.Bold))
            using (Font bodyFont = new Font(UiTheme.FontFamilyName, 8.5f, FontStyle.Regular))
            {
                float dpiScale = g.DpiY / 96f;
                float maxW = 0f;
                float lineH = 0f;
                for (int i = 0; i < lines.Count; i++)
                {
                    SizeF sz = g.MeasureString(lines[i], i == 0 ? headFont : bodyFont);
                    if (sz.Width > maxW) maxW = sz.Width;
                    if (sz.Height > lineH) lineH = sz.Height;
                }

                lineH += 3f * dpiScale;
                float padX = 12f * dpiScale;
                float padY = 8f * dpiScale;
                float boxW = maxW + padX * 2f;
                float boxH = padY * 2f + lines.Count * lineH;

                float bx = anchorX + 14f * dpiScale;
                if (bx + boxW > plot.Right)
                {
                    bx = anchorX - boxW - 14f * dpiScale;
                }
                if (bx < plot.Left)
                {
                    bx = plot.Left;
                }
                float by = Math.Max(plot.Top + 4f, Math.Min(plot.Bottom - boxH - 4f, _mousePos.Y - boxH / 2f));

                RectangleF boxRect = new RectangleF(bx, by, boxW, boxH);
                using (GraphicsPath path = UiTheme.CreateRoundedRect(boxRect, 8f * dpiScale))
                using (SolidBrush bg = new SolidBrush(UiTheme.TooltipBg))
                {
                    g.FillPath(bg, path);
                }

                for (int i = 0; i < lines.Count; i++)
                {
                    Font f = i == 0 ? headFont : bodyFont;
                    Color c = Color.White;
                    if (i == 1) c = Color.FromArgb(165, 180, 252);
                    else if (i == 2) c = Color.FromArgb(110, 231, 183);
                    else if (i >= 3) c = Color.FromArgb(203, 213, 225);

                    using (SolidBrush tb = new SolidBrush(c))
                    {
                        g.DrawString(lines[i], f, tb, bx + padX, by + padY + i * lineH);
                    }
                }
            }
        }

        private void DrawEmptyState(Graphics g, RectangleF plot)
        {
            using (Font titleFont = new Font(UiTheme.FontFamilyName, 11f, FontStyle.Bold))
            using (Font descFont = new Font(UiTheme.FontFamilyName, 9f, FontStyle.Regular))
            using (SolidBrush titleBrush = new SolidBrush(UiTheme.TextSecondary))
            using (SolidBrush descBrush = new SolidBrush(UiTheme.TextMuted))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;

                float midY = plot.Top + plot.Height / 2f;
                g.DrawString("后台已开始静默记录，暂无历史曲线", titleFont, titleBrush, new RectangleF(plot.Left, midY - 26f, plot.Width, 24f), sf);
                g.DrawString("平时正常打字（连续输入 10 键以上且持续 2 秒），停止 3 秒后会自动记录到这里", descFont, descBrush, new RectangleF(plot.Left, midY + 4f, plot.Width, 24f), sf);
            }
        }

        private static float ValueToY(double val, double niceMax, RectangleF plot)
        {
            if (niceMax <= 0.001) return plot.Bottom;
            double clamped = Math.Max(0.0, Math.Min(niceMax, val));
            return (float)(plot.Bottom - (clamped / niceMax) * plot.Height);
        }

        private static double CalculateNiceUpperBound(double maxVal)
        {
            if (maxVal <= 10.0) return 20.0;
            double padded = maxVal * 1.15;
            double magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(padded)));
            double normalized = padded / magnitude;
            double nice;
            if (normalized <= 1.2) nice = 1.2;
            else if (normalized <= 1.5) nice = 1.5;
            else if (normalized <= 2.0) nice = 2.0;
            else if (normalized <= 2.5) nice = 2.5;
            else if (normalized <= 3.0) nice = 3.0;
            else if (normalized <= 4.0) nice = 4.0;
            else if (normalized <= 5.0) nice = 5.0;
            else if (normalized <= 6.0) nice = 6.0;
            else if (normalized <= 8.0) nice = 8.0;
            else nice = 10.0;
            return nice * magnitude;
        }
    }

    /// <summary>
    /// 单日 24 小时速度分布柱状图。
    /// </summary>
    public class HourlyBarChart : Control
    {
        private DayStat _day;
        private SpeedUnit _unit = SpeedUnit.Kpm;
        private int _hoverHour = -1;

        public HourlyBarChart()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public void SetData(DayStat day, SpeedUnit unit)
        {
            _day = day;
            _unit = unit;
            Invalidate();
        }

        private RectangleF GetPlotArea(float dpiScale)
        {
            float padLeft = 40f * dpiScale;
            float padRight = 14f * dpiScale;
            float padTop = 12f * dpiScale;
            float padBottom = 28f * dpiScale;
            return new RectangleF(padLeft, padTop, Math.Max(40f, Width - padLeft - padRight), Math.Max(40f, Height - padTop - padBottom));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float dpiScale = 1f;
            using (Graphics g = CreateGraphics())
            {
                dpiScale = g.DpiY / 96f;
            }
            RectangleF plot = GetPlotArea(dpiScale);
            if (e.X < plot.Left || e.X > plot.Right || e.Y < plot.Top || e.Y > plot.Bottom)
            {
                if (_hoverHour != -1)
                {
                    _hoverHour = -1;
                    Invalidate();
                }
                return;
            }

            int hour = (int)((e.X - plot.Left) / (plot.Width / 24f));
            hour = Math.Max(0, Math.Min(23, hour));
            if (hour != _hoverHour)
            {
                _hoverHour = hour;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverHour != -1)
            {
                _hoverHour = -1;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(UiTheme.CardBg);

            float dpiScale = g.DpiY / 96f;
            RectangleF plot = GetPlotArea(dpiScale);
            double maxSpeed = 0.0;
            bool anyHour = false;

            if (_day != null)
            {
                for (int h = 0; h < 24; h++)
                {
                    double spd = SpeedFormatHelper.ConvertSpeed(_day.GetHourAverageKpm(h), _unit);
                    if (spd > 0.01) anyHour = true;
                    if (spd > maxSpeed) maxSpeed = spd;
                }
            }

            if (!anyHour)
            {
                using (Font f = new Font(UiTheme.FontFamilyName, 9f))
                using (SolidBrush b = new SolidBrush(UiTheme.TextMuted))
                {
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("所选日期暂无分时段数据", f, b, plot, sf);
                }
                return;
            }

            double upper = Math.Max(20.0, Math.Ceiling(maxSpeed * 1.15 / 10.0) * 10.0);

            using (Pen gridPen = new Pen(UiTheme.GridLine, 1f))
            using (Font axisFont = new Font(UiTheme.FontFamilyName, 7.8f))
            using (SolidBrush axisBrush = new SolidBrush(UiTheme.TextMuted))
            {
                SizeF axisSz = g.MeasureString("00", axisFont);
                StringFormat rightAlign = new StringFormat();
                rightAlign.Alignment = StringAlignment.Far;
                rightAlign.LineAlignment = StringAlignment.Center;

                for (int i = 0; i <= 3; i++)
                {
                    float ratio = i / 3f;
                    float y = plot.Bottom - plot.Height * ratio;
                    g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
                    string lbl = Math.Round(upper * ratio).ToString("0", CultureInfo.InvariantCulture);
                    g.DrawString(lbl, axisFont, axisBrush, new RectangleF(2f, y - axisSz.Height / 2f, plot.Left - 8f * dpiScale, axisSz.Height + 2f), rightAlign);
                }

                float slotW = plot.Width / 24f;
                float barW = Math.Max(4f, slotW * 0.62f);

                StringFormat centerAlign = new StringFormat();
                centerAlign.Alignment = StringAlignment.Center;

                for (int h = 0; h < 24; h++)
                {
                    float cx = plot.Left + slotW * (h + 0.5f);
                    double spd = SpeedFormatHelper.ConvertSpeed(_day.GetHourAverageKpm(h), _unit);
                    if (spd > 0.01)
                    {
                        float barH = Math.Max(3f, (float)((spd / upper) * plot.Height));
                        RectangleF barRect = new RectangleF(cx - barW / 2f, plot.Bottom - barH, barW, barH);
                        Color barColor = (h == _hoverHour) ? UiTheme.AccentPeak : UiTheme.AccentPrimary;
                        using (GraphicsPath bp = UiTheme.CreateRoundedRect(barRect, 3f))
                        using (SolidBrush bb = new SolidBrush(barColor))
                        {
                            g.FillPath(bb, bp);
                        }
                    }

                    if (h % 4 == 0 || h == 23)
                    {
                        float lblW = Math.Max(22f * dpiScale, axisSz.Width + 6f);
                        g.DrawString(string.Format("{0:00}", h), axisFont, axisBrush, new RectangleF(cx - lblW / 2f, plot.Bottom + 5f * dpiScale, lblW, axisSz.Height + 2f), centerAlign);
                    }
                }
            }

            if (_hoverHour >= 0 && _hoverHour < 24 && _day != null)
            {
                double kpm = _day.GetHourAverageKpm(_hoverHour);
                long keys = _day.HourlyKeys != null ? _day.HourlyKeys[_hoverHour] : 0;
                double secs = _day.HourlyActiveSeconds != null ? _day.HourlyActiveSeconds[_hoverHour] : 0.0;
                string tip = kpm > 0.05
                    ? string.Format("{0:00}:00-{0:00}:59  均速 {1} {2} · {3:N0} 键 · {4}",
                        _hoverHour,
                        SpeedFormatHelper.FormatSpeed(kpm, _unit),
                        SpeedFormatHelper.GetUnitLabel(_unit),
                        keys,
                        SpeedFormatHelper.FormatDuration(secs))
                    : string.Format("{0:00}:00-{0:00}:59  无记录", _hoverHour);

                using (Font f = new Font(UiTheme.FontFamilyName, 8.2f))
                {
                    SizeF sz = g.MeasureString(tip, f);
                    float boxH = sz.Height + 8f * dpiScale;
                    RectangleF box = new RectangleF(plot.Right - sz.Width - 16f * dpiScale, plot.Top + 2f, sz.Width + 14f * dpiScale, boxH);
                    if (box.Left < plot.Left) box.X = plot.Left;
                    using (GraphicsPath p = UiTheme.CreateRoundedRect(box, 6f * dpiScale))
                    using (SolidBrush bg = new SolidBrush(UiTheme.TooltipBg))
                    using (SolidBrush fg = new SolidBrush(Color.White))
                    {
                        g.FillPath(bg, p);
                        g.DrawString(tip, f, fg, box.X + 7f * dpiScale, box.Y + 4f * dpiScale);
                    }
                }
            }
        }
    }
}
