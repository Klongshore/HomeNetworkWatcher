using System.Drawing.Drawing2D;
using HomeNetworkWatcher.Core.Bandwidth;
using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.App.Ui;

/// <summary>Per-minute download and upload for the last hour, drawn as two lines.</summary>
internal sealed class TrafficChart : Control
{
    private IReadOnlyList<TimelinePoint> _points = [];

    public TrafficChart()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = SystemColors.Window;
    }

    public void SetData(IReadOnlyList<TimelinePoint> points)
    {
        _points = points;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var font = Font;
        var plot = new Rectangle(70, 24, Math.Max(10, Width - 90), Math.Max(10, Height - 52));
        using var axis = new Pen(SystemColors.ControlDark);
        using var grid = new Pen(Color.FromArgb(40, SystemColors.ControlDark)) { DashStyle = DashStyle.Dot };
        using var text = new SolidBrush(SystemColors.GrayText);
        g.DrawString("Whole PC, per minute, last hour", font, text, plot.Left, 4);

        var max = Math.Max(1, _points.Count == 0 ? 1 : _points.Max(p => Math.Max(p.Downloaded, p.Uploaded)));
        for (var i = 0; i <= 4; i++)
        {
            var y = plot.Bottom - (plot.Height * i / 4f);
            g.DrawLine(grid, plot.Left, y, plot.Right, y);
            var label = Units.Bytes(max * i / 4.0);
            var size = g.MeasureString(label, font);
            g.DrawString(label, font, text, plot.Left - size.Width - 4, y - (size.Height / 2));
        }

        g.DrawLine(axis, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        if (_points.Count < 2)
        {
            return;
        }

        PointF At(int i, long v) => new(plot.Left + (plot.Width * i / (float)(_points.Count - 1)), plot.Bottom - (plot.Height * v / (float)max));

        using var down = new Pen(Color.FromArgb(30, 110, 200), 2f);
        using var up = new Pen(Color.FromArgb(220, 120, 30), 2f);
        g.DrawLines(down, _points.Select((p, i) => At(i, p.Downloaded)).ToArray());
        g.DrawLines(up, _points.Select((p, i) => At(i, p.Uploaded)).ToArray());

        foreach (var i in new[] { 0, _points.Count / 2, _points.Count - 1 })
        {
            var label = _points[i].Minute.ToString("HH:mm");
            var size = g.MeasureString(label, font);
            g.DrawString(label, font, text, At(i, 0).X - (size.Width / 2), plot.Bottom + 4);
        }

        g.DrawLine(down, plot.Right - 190, 12, plot.Right - 170, 12);
        g.DrawString("Download", font, text, plot.Right - 166, 4);
        g.DrawLine(up, plot.Right - 90, 12, plot.Right - 70, 12);
        g.DrawString("Upload", font, text, plot.Right - 66, 4);
    }
}

/// <summary>Devices online after each scan, with the unknown ones shaded.</summary>
internal sealed class PresenceChart : Control
{
    private IReadOnlyList<PresencePoint> _points = [];
    private TimeSpan _span = TimeSpan.FromHours(24);

    public PresenceChart()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = SystemColors.Window;
    }

    public void SetData(IReadOnlyList<PresencePoint> points, TimeSpan span)
    {
        _points = points;
        _span = span;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var font = Font;
        var plot = new Rectangle(40, 24, Math.Max(10, Width - 60), Math.Max(10, Height - 52));
        using var axis = new Pen(SystemColors.ControlDark);
        using var text = new SolidBrush(SystemColors.GrayText);
        var end = DateTimeOffset.Now;
        var start = end - _span;
        var points = _points.Where(p => p.Time >= start).OrderBy(p => p.Time).ToList();
        g.DrawString($"Devices online, last {(_span.TotalDays >= 1 ? $"{_span.TotalDays:0} days" : $"{_span.TotalHours:0} hours")} (orange: not marked as known)", font, text, plot.Left, 4);
        g.DrawLine(axis, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        g.DrawLine(axis, plot.Left, plot.Top, plot.Left, plot.Bottom);
        var max = Math.Max(1, points.Count == 0 ? 1 : points.Max(p => p.Online));
        g.DrawString(max.ToString(), font, text, 4, plot.Top - 6);
        g.DrawString("0", font, text, 4, plot.Bottom - 12);

        var startLabel = start.ToString("yyyy-MM-dd HH:mm");
        g.DrawString(startLabel, font, text, plot.Left, plot.Bottom + 4);
        var endLabel = end.ToString("yyyy-MM-dd HH:mm");
        g.DrawString(endLabel, font, text, plot.Right - g.MeasureString(endLabel, font).Width, plot.Bottom + 4);
        if (points.Count == 0)
        {
            return;
        }

        float X(DateTimeOffset t) => plot.Left + (float)((t - start).TotalSeconds / _span.TotalSeconds * plot.Width);
        float Y(int v) => plot.Bottom - (plot.Height * v / (float)max);

        using var all = new SolidBrush(Color.FromArgb(120, 30, 110, 200));
        using var unknown = new SolidBrush(Color.FromArgb(200, 230, 130, 30));
        for (var i = 0; i < points.Count; i++)
        {
            var x0 = X(points[i].Time);
            var x1 = i + 1 < points.Count ? X(points[i + 1].Time) : Math.Min(plot.Right, x0 + 3);
            if (x1 - x0 > plot.Width / 12f)
            {
                x1 = x0 + 3; // a gap in scans (PC asleep): don't stretch the bar across it
            }

            var w = Math.Max(1, x1 - x0);
            g.FillRectangle(all, x0, Y(points[i].Online), w, plot.Bottom - Y(points[i].Online));
            g.FillRectangle(unknown, x0, Y(points[i].UnknownOnline), w, plot.Bottom - Y(points[i].UnknownOnline));
        }
    }
}
