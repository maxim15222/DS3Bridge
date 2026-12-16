using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DS3Bridge.App;

internal sealed class GamepadPreview : Control
{
    private static readonly Color Ink = Color.FromArgb(17, 24, 39);
    private static readonly Color Muted = Color.FromArgb(100, 116, 139);
    private static readonly Color Line = Color.FromArgb(226, 232, 240);
    private static readonly Color SoftFill = Color.FromArgb(241, 245, 249);
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);

    private readonly Font _sectionFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    private readonly Font _smallFont = new("Segoe UI", 7.5f);
    private readonly Font _pillFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    private readonly Font _faceFont = new("Segoe UI", 11f, FontStyle.Bold);
    private readonly Font _arrowFont = new("Segoe UI", 8f, FontStyle.Bold);
    private readonly Font _badgeFont = new("Segoe UI", 7.5f, FontStyle.Bold);

    private bool _connected;
    private uint _slot;
    private uint _packet;
    private XInputApi.Gamepad _pad;

    public GamepadPreview()
    {
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Color.FromArgb(245, 247, 251);
        TabStop = false;
    }

    public void UpdateState(bool connected, uint slot, XInputApi.Gamepad pad, uint packet)
    {
        if (_connected == connected &&
            _slot == slot &&
            _packet == packet &&
            PadEquals(_pad, pad))
            return;

        _connected = connected;
        _slot = slot;
        _pad = pad;
        _packet = packet;
        Invalidate();
    }

    private static bool PadEquals(XInputApi.Gamepad a, XInputApi.Gamepad b)
        => a.Buttons == b.Buttons &&
           a.LeftTrigger == b.LeftTrigger &&
           a.RightTrigger == b.RightTrigger &&
           a.LeftX == b.LeftX &&
           a.LeftY == b.LeftY &&
           a.RightX == b.RightX &&
           a.RightY == b.RightY;

    private bool Pressed(ushort mask) => _connected && (_pad.Buttons & mask) != 0;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(BackColor);

        DrawCard(g);
        DrawTopRow(g);
        DrawTriggers(g);
        DrawSticks(g);
        DrawDpad(g);
        DrawFaceButtons(g);
        DrawBadge(g);
        DrawFooter(g);
    }

    private void DrawCard(Graphics g)
    {
        using var path = RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 20f);
        using var fill = new SolidBrush(Color.White);
        using var border = new Pen(Line, 1.2f);
        g.FillPath(fill, path);
        g.DrawPath(border, path);
    }

    private void DrawTopRow(Graphics g)
    {
        float top = 24f;
        DrawPill(g, new RectangleF(40f, top, 100f, 34f), "LB", Pressed(XInputApi.LeftShoulder));
        DrawPill(g, new RectangleF(Width - 140f, top, 100f, 34f), "RB", Pressed(XInputApi.RightShoulder));

        float center = Width / 2f;
        DrawPill(g, new RectangleF(center - 94f, top + 2f, 82f, 30f), "Back", Pressed(XInputApi.Back));
        DrawPill(g, new RectangleF(center + 12f, top + 2f, 82f, 30f), "Start", Pressed(XInputApi.Start));
    }

    private void DrawTriggers(Graphics g)
    {
        DrawTrigger(g, 40f, "LT", _pad.LeftTrigger);
        DrawTrigger(g, Width - 240f, "RT", _pad.RightTrigger);
    }

    private void DrawTrigger(Graphics g, float x, string name, byte value)
    {
        bool active = _connected && value > 0;
        float width = 200f;

        DrawText(g, $"{name}  {value}", _smallFont, active ? Ink : Muted,
            new RectangleF(x, 64f, width, 16f), StringAlignment.Near);

        var bar = new RectangleF(x, 82f, width, 14f);
        using (var path = RoundedRect(bar, bar.Height / 2f))
        using (var fill = new SolidBrush(Color.FromArgb(238, 242, 247)))
        using (var border = new Pen(Color.FromArgb(215, 222, 232), 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        if (!active) return;

        var filled = new RectangleF(bar.X, bar.Y, Math.Max(2f, bar.Width * value / 255f), bar.Height);
        using (var path = RoundedRect(filled, filled.Height / 2f))
        using (var fill = new SolidBrush(Accent))
            g.FillPath(fill, path);
    }

    private void DrawSticks(Graphics g)
    {
        DrawStick(g, new PointF(Width * 0.21f, Height * 0.42f), 52f,
            "Левый стик", "L3", _pad.LeftX, _pad.LeftY, Pressed(XInputApi.LeftThumb));
        DrawStick(g, new PointF(Width * 0.82f, Height * 0.67f), 50f,
            "Правый стик", "R3", _pad.RightX, _pad.RightY, Pressed(XInputApi.RightThumb));
    }

    private void DrawStick(
        Graphics g,
        PointF center,
        float radius,
        string title,
        string pressName,
        short xValue,
        short yValue,
        bool pressed)
    {
        DrawPill(g, new RectangleF(center.X - 20f, center.Y - radius - 26f, 40f, 19f), pressName, pressed);

        var outer = new RectangleF(center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
        using (var fill = new SolidBrush(_connected ? Color.FromArgb(248, 250, 252) : Color.FromArgb(250, 251, 253)))
        using (var border = new Pen(Color.FromArgb(203, 213, 225), 1.4f))
        {
            g.FillEllipse(fill, outer);
            g.DrawEllipse(border, outer);
        }

        if (_connected)
        {
            using var axis = new Pen(Color.FromArgb(226, 232, 240), 1f);
            float tick = radius * 0.55f;
            g.DrawLine(axis, center.X - tick, center.Y, center.X + tick, center.Y);
            g.DrawLine(axis, center.X, center.Y - tick, center.X, center.Y + tick);
        }

        if (pressed)
        {
            using var ring = new Pen(Accent, 3f);
            g.DrawEllipse(ring, center.X - radius - 3f, center.Y - radius - 3f,
                radius * 2f + 6f, radius * 2f + 6f);
        }

        float nx = Math.Clamp(xValue / 32767f, -1f, 1f);
        float ny = Math.Clamp(yValue / 32767f, -1f, 1f);
        float reach = radius * 0.58f;
        var dotCenter = new PointF(center.X + nx * reach, center.Y - ny * reach);

        using (var shadow = new SolidBrush(Color.FromArgb(35, 15, 23, 42)))
            g.FillEllipse(shadow, dotCenter.X - 22f, dotCenter.Y - 20f, 44f, 44f);
        using (var dot = new SolidBrush(_connected ? Color.FromArgb(51, 65, 85) : Color.FromArgb(203, 213, 225)))
            g.FillEllipse(dot, dotCenter.X - 18f, dotCenter.Y - 18f, 36f, 36f);

        DrawCentered(g, title, _sectionFont, _connected ? Ink : Muted,
            new RectangleF(center.X - 90f, center.Y + radius + 6f, 180f, 17f));
        DrawCentered(g, $"X {xValue}  Y {yValue}", _smallFont, Muted,
            new RectangleF(center.X - 90f, center.Y + radius + 23f, 180f, 16f));
    }

    private void DrawDpad(Graphics g)
    {
        float cx = Width * 0.37f;
        float cy = Height * 0.72f;
        const float thickness = 34f;
        const float length = 58f;

        DrawDpadArm(g, new RectangleF(cx - thickness / 2f, cy - length, thickness, length),
            "▲", Pressed(XInputApi.DPadUp));
        DrawDpadArm(g, new RectangleF(cx - thickness / 2f, cy, thickness, length),
            "▼", Pressed(XInputApi.DPadDown));
        DrawDpadArm(g, new RectangleF(cx - length, cy - thickness / 2f, length, thickness),
            "◀", Pressed(XInputApi.DPadLeft));
        DrawDpadArm(g, new RectangleF(cx, cy - thickness / 2f, length, thickness),
            "▶", Pressed(XInputApi.DPadRight));

        using (var path = RoundedRect(new RectangleF(cx - thickness / 2f, cy - thickness / 2f,
                   thickness, thickness), 6f))
        using (var fill = new SolidBrush(Color.FromArgb(226, 232, 240)))
            g.FillPath(fill, path);

        DrawCentered(g, "D-pad", _sectionFont, Ink,
            new RectangleF(cx - 80f, cy + length + 5f, 160f, 17f));
    }

    private void DrawDpadArm(Graphics g, RectangleF rect, string arrow, bool active)
    {
        using (var path = RoundedRect(rect, 7f))
        using (var fill = new SolidBrush(active ? Color.FromArgb(51, 65, 85) : SoftFill))
        using (var border = new Pen(active ? Color.FromArgb(51, 65, 85) : Line, 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        DrawCentered(g, arrow, _arrowFont, active ? Color.White : Color.FromArgb(148, 163, 184), rect);
    }

    private void DrawFaceButtons(Graphics g)
    {
        float cx = Width * 0.68f;
        float cy = Height * 0.36f;
        const float offset = 40f;
        const float radius = 25f;

        DrawFaceButton(g, cx, cy - offset, radius, "Y", Pressed(XInputApi.Y), Color.FromArgb(245, 158, 11));
        DrawFaceButton(g, cx + offset, cy, radius, "B", Pressed(XInputApi.B), Color.FromArgb(239, 68, 68));
        DrawFaceButton(g, cx, cy + offset, radius, "A", Pressed(XInputApi.A), Color.FromArgb(16, 185, 129));
        DrawFaceButton(g, cx - offset, cy, radius, "X", Pressed(XInputApi.X), Color.FromArgb(59, 130, 246));
    }

    private void DrawFaceButton(Graphics g, float cx, float cy, float radius, string label, bool active, Color baseColor)
    {
        var rect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);

        if (active)
        {
            using var glow = new SolidBrush(Color.FromArgb(38, baseColor));
            g.FillEllipse(glow, cx - radius - 4f, cy - radius - 4f,
                radius * 2f + 8f, radius * 2f + 8f);
        }

        Color fillColor = active ? baseColor : Blend(baseColor, Color.White, 0.78f);
        Color borderColor = active ? Blend(baseColor, Color.Black, 0.15f) : Blend(baseColor, Color.White, 0.45f);
        Color textColor = active ? Color.White : Blend(baseColor, Color.Black, 0.3f);

        using (var fill = new SolidBrush(fillColor))
        using (var border = new Pen(borderColor, active ? 2f : 1.2f))
        {
            g.FillEllipse(fill, rect);
            g.DrawEllipse(border, rect);
        }

        DrawCentered(g, label, _faceFont, textColor, rect);
    }

    private void DrawBadge(Graphics g)
    {
        float cx = Width * 0.50f;
        float cy = Height * 0.47f;
        const float radius = 31f;
        var rect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);

        using (var fill = new SolidBrush(Color.FromArgb(248, 250, 252)))
        using (var border = new Pen(Line, 1.2f))
        {
            g.FillEllipse(fill, rect);
            g.DrawEllipse(border, rect);
        }

        DrawCentered(g, "XBOX", _badgeFont, Color.FromArgb(148, 163, 184),
            new RectangleF(cx - radius, cy - 10f, radius * 2f, 15f));
        DrawCentered(g, "360", _badgeFont, Color.FromArgb(148, 163, 184),
            new RectangleF(cx - radius, cy + 3f, radius * 2f, 15f));
    }

    private void DrawFooter(Graphics g)
    {
        if (_connected)
        {
            DrawText(g, $"XInput · слот {_slot}", _smallFont, Muted,
                new RectangleF(24f, Height - 28f, 260f, 16f), StringAlignment.Near);
            DrawText(g, $"пакет {_packet}", _smallFont, Muted,
                new RectangleF(Width - 220f, Height - 28f, 196f, 16f), StringAlignment.Far);
        }
        else
        {
            DrawCentered(g, "Виртуальный геймпад не найден", _sectionFont, Color.FromArgb(185, 28, 28),
                new RectangleF(20f, Height - 33f, Width - 40f, 22f));
        }
    }

    private void DrawPill(Graphics g, RectangleF rect, string text, bool active)
    {
        using var path = RoundedRect(rect, rect.Height / 2f);
        using var fill = new SolidBrush(active ? Accent : SoftFill);
        using var border = new Pen(active ? Accent : Color.FromArgb(215, 222, 232), 1.2f);
        g.FillPath(fill, path);
        g.DrawPath(border, path);
        DrawCentered(g, text, _pillFont, active ? Color.White : Muted, rect);
    }

    private static void DrawCentered(Graphics g, string text, Font font, Color color, RectangleF rect)
        => DrawText(g, text, font, color, rect, StringAlignment.Center);

    private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment alignment)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = alignment,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        g.DrawString(text, font, brush, rect, format);
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0f || rect.Width <= 0f || rect.Height <= 0f)
        {
            path.AddRectangle(rect);
            return path;
        }

        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    private static Color Blend(Color a, Color b, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            255,
            (int)Math.Round(a.R + (b.R - a.R) * amount),
            (int)Math.Round(a.G + (b.G - a.G) * amount),
            (int)Math.Round(a.B + (b.B - a.B) * amount));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sectionFont.Dispose();
            _smallFont.Dispose();
            _pillFont.Dispose();
            _faceFont.Dispose();
            _arrowFont.Dispose();
            _badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
