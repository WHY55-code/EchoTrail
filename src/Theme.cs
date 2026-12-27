using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public enum IconKind {
    None, Play, Stop, Sound, Sliders, Copy, Download, Check, Spark, Mic,
    Refresh, Dot, Eye, EyeOff, Close, ChevronDown, ArrowUpRight, ChevronUp
}

/// <summary>Design tokens and GDI+ helpers shared by every control.</summary>
public static class Ui {
    public static float Scale = 1f;

    public static AppearancePalette Palette { get; private set; }
    static Ui() { UseAppearance(null); }

    public static void UseAppearance(string id) { Palette = AppearancePalette.Find(id); }

    public static Color Page { get { return Palette.Page; } }
    public static Color Card { get { return Palette.Card; } }
    public static Color Content { get { return Palette.Content; } }
    public static Color Ink { get { return Palette.Ink; } }
    public static Color Body { get { return Palette.Body; } }
    public static Color Muted { get { return Palette.Muted; } }
    public static Color Faint { get { return Palette.Muted; } }
    public static Color Line { get { return Palette.Line; } }
    public static Color Indigo { get { return Palette.Accent; } }
    public static Color IndigoDark { get { return Palette.Accent; } }
    public static Color Violet { get { return Palette.PrimaryEnd; } }
    public static Color SoftIndigo { get { return Palette.Soft; } }
    public static Color MainChrome {
        get {
            return Palette.Id == "black" || Palette.Id == "white" ? Card : SoftIndigo;
        }
    }
    public static readonly Color Green = FromHex("#10B981");
    public static Color GreenText { get { return Palette.Dark ? FromHex("#65E1AE") : FromHex("#047857"); } }
    public static readonly Color Amber = FromHex("#F59E0B");
    public static Color AmberText { get { return Palette.Dark ? FromHex("#FFCB78") : FromHex("#B45309"); } }
    public static readonly Color Red = FromHex("#EF4444");
    public static Color RedText { get { return Palette.Dark ? FromHex("#FFAFC1") : FromHex("#B91C1C"); } }
    public static Color SoftRed { get { return Palette.Dark ? FromHex("#381C25") : FromHex("#FEF2F2"); } }

    static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
    static string family;

    public static string Family {
        get {
            if (family == null) {
                try {
                    using (var collection = new InstalledFontCollection()) {
                        foreach (var item in collection.Families) {
                            if (item.Name == "Microsoft YaHei UI") { family = item.Name; break; }
                        }
                    }
                } catch {
                }
                if (family == null) family = "Microsoft YaHei";
            }
            return family;
        }
    }

    public static Font F(float size) { return F(size, FontStyle.Regular); }

    public static Font F(float size, FontStyle style) {
        var key = size.ToString("0.##") + "/" + (int)style;
        Font cached;
        if (FontCache.TryGetValue(key, out cached)) return cached;
        Font font;
        try {
            font = new Font(Family, size, style, GraphicsUnit.Point);
        } catch {
            font = new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Point);
        }
        FontCache[key] = font;
        return font;
    }

    public static readonly Font NumFont = new Font("Consolas", 25f, FontStyle.Bold, GraphicsUnit.Point);

    public static int S(int value) { return (int)Math.Round(value * Scale); }
    public static float SF(float value) { return value * Scale; }

    public static Color FromHex(string hex) { return ColorTranslator.FromHtml(hex); }
    public static Color Alpha(Color color, int alpha) { return Color.FromArgb(alpha, color); }

    public static GraphicsPath RoundPath(RectangleF rect, float radius) {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d <= 0.5f) { path.AddRectangle(rect); return path; }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRound(Graphics g, RectangleF rect, float radius, Color color) {
        using (var path = RoundPath(rect, radius))
        using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
    }

    public static void StrokeRound(Graphics g, RectangleF rect, float radius, Color color, float width) {
        using (var path = RoundPath(rect, radius))
        using (var pen = new Pen(color, width)) g.DrawPath(pen, path);
    }

    public static void DrawField(Graphics g, Rectangle bounds, Color fill, bool active) {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        // Keep both edges on pixel boundaries, entirely inside the control.
        int thickness = active ? 2 : 1;
        int radius = S(10);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        FillRound(g, bounds, radius, active ? Indigo : Line);
        bounds.Inflate(-thickness, -thickness);
        if (bounds.Width > 0 && bounds.Height > 0)
            FillRound(g, bounds, radius - thickness, fill);
        g.Restore(state);
    }

    public static void Gradient(Graphics g, RectangleF rect, Color from, Color to, float angle) {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        using (var brush = new LinearGradientBrush(rect, from, to, angle)) g.FillRectangle(brush, rect);
    }

    public static void Text(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment horizontal, StringAlignment vertical) {
        using (var format = new StringFormat {
            Alignment = horizontal, LineAlignment = vertical,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap
        })
        using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, rect, format);
    }

    public static void DrawIcon(Graphics g, IconKind kind, RectangleF r, Color color) {
        if (kind == IconKind.None) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = r.Width, h = r.Height, x = r.X, y = r.Y;
        float stroke = Math.Max(1.4f, SF(1.7f));
        using (var pen = new Pen(color, stroke)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            using (var brush = new SolidBrush(color)) {
                switch (kind) {
                    case IconKind.Play: {
                        var p = new GraphicsPath();
                        p.AddPolygon(new[] {
                            new PointF(x + w * 0.22f, y + h * 0.14f),
                            new PointF(x + w * 0.22f, y + h * 0.86f),
                            new PointF(x + w * 0.84f, y + h * 0.5f)
                        });
                        g.FillPath(brush, p);
                        p.Dispose();
                        break;
                    }
                    case IconKind.Stop:
                        FillRound(g, new RectangleF(x + w * 0.2f, y + h * 0.2f, w * 0.6f, h * 0.6f), SF(3), color);
                        break;
                    case IconKind.Sound: {
                        var p = new GraphicsPath();
                        p.AddPolygon(new[] {
                            new PointF(x + w * 0.1f, y + h * 0.38f),
                            new PointF(x + w * 0.34f, y + h * 0.38f),
                            new PointF(x + w * 0.56f, y + h * 0.16f),
                            new PointF(x + w * 0.56f, y + h * 0.84f),
                            new PointF(x + w * 0.34f, y + h * 0.62f),
                            new PointF(x + w * 0.1f, y + h * 0.62f)
                        });
                        g.FillPath(brush, p);
                        p.Dispose();
                        g.DrawArc(pen, x + w * 0.54f, y + h * 0.3f, w * 0.34f, h * 0.4f, -55, 110);
                        g.DrawArc(pen, x + w * 0.62f, y + h * 0.18f, w * 0.34f, h * 0.64f, -50, 100);
                        break;
                    }
                    case IconKind.Sliders:
                        g.DrawLine(pen, x + w * 0.1f, y + h * 0.28f, x + w * 0.9f, y + h * 0.28f);
                        g.DrawLine(pen, x + w * 0.1f, y + h * 0.5f, x + w * 0.9f, y + h * 0.5f);
                        g.DrawLine(pen, x + w * 0.1f, y + h * 0.72f, x + w * 0.9f, y + h * 0.72f);
                        g.FillEllipse(brush, x + w * 0.58f - SF(3.2f), y + h * 0.28f - SF(3.2f), SF(6.4f), SF(6.4f));
                        g.FillEllipse(brush, x + w * 0.3f - SF(3.2f), y + h * 0.5f - SF(3.2f), SF(6.4f), SF(6.4f));
                        g.FillEllipse(brush, x + w * 0.7f - SF(3.2f), y + h * 0.72f - SF(3.2f), SF(6.4f), SF(6.4f));
                        break;
                    case IconKind.Copy:
                        using (var p = RoundPath(new RectangleF(x + w * 0.3f, y + h * 0.3f, w * 0.58f, h * 0.58f), SF(3)))
                            g.DrawPath(pen, p);
                        using (var p = RoundPath(new RectangleF(x + w * 0.12f, y + h * 0.12f, w * 0.58f, h * 0.58f), SF(3)))
                            g.DrawPath(pen, p);
                        break;
                    case IconKind.Download:
                        g.DrawLine(pen, x + w * 0.5f, y + h * 0.14f, x + w * 0.5f, y + h * 0.6f);
                        g.DrawLine(pen, x + w * 0.28f, y + h * 0.4f, x + w * 0.5f, y + h * 0.63f);
                        g.DrawLine(pen, x + w * 0.72f, y + h * 0.4f, x + w * 0.5f, y + h * 0.63f);
                        g.DrawLine(pen, x + w * 0.16f, y + h * 0.84f, x + w * 0.84f, y + h * 0.84f);
                        break;
                    case IconKind.Check:
                        g.DrawLine(pen, x + w * 0.18f, y + h * 0.54f, x + w * 0.42f, y + h * 0.78f);
                        g.DrawLine(pen, x + w * 0.42f, y + h * 0.78f, x + w * 0.84f, y + h * 0.24f);
                        break;
                    case IconKind.Spark: {
                        var p = new GraphicsPath();
                        p.AddPolygon(new[] {
                            new PointF(x + w * 0.5f, y + h * 0.05f),
                            new PointF(x + w * 0.62f, y + h * 0.38f),
                            new PointF(x + w * 0.95f, y + h * 0.5f),
                            new PointF(x + w * 0.62f, y + h * 0.62f),
                            new PointF(x + w * 0.5f, y + h * 0.95f),
                            new PointF(x + w * 0.38f, y + h * 0.62f),
                            new PointF(x + w * 0.05f, y + h * 0.5f),
                            new PointF(x + w * 0.38f, y + h * 0.38f)
                        });
                        g.FillPath(brush, p);
                        p.Dispose();
                        break;
                    }
                    case IconKind.Mic:
                        using (var p = RoundPath(new RectangleF(x + w * 0.34f, y + h * 0.1f, w * 0.32f, h * 0.46f), w * 0.16f))
                            g.DrawPath(pen, p);
                        g.DrawArc(pen, x + w * 0.22f, y + h * 0.36f, w * 0.56f, h * 0.36f, 0, 180);
                        g.DrawLine(pen, x + w * 0.5f, y + h * 0.72f, x + w * 0.5f, y + h * 0.88f);
                        g.DrawLine(pen, x + w * 0.34f, y + h * 0.88f, x + w * 0.66f, y + h * 0.88f);
                        break;
                    case IconKind.Refresh:
                        g.DrawArc(pen, x + w * 0.15f, y + h * 0.15f, w * 0.7f, h * 0.7f, -60, 280);
                        g.DrawLine(pen, x + w * 0.78f, y + h * 0.08f, x + w * 0.78f, y + h * 0.3f);
                        g.DrawLine(pen, x + w * 0.78f, y + h * 0.08f, x + w * 0.56f, y + h * 0.08f);
                        break;
                    case IconKind.Dot:
                        g.FillEllipse(brush, x + w * 0.28f, y + h * 0.28f, w * 0.44f, h * 0.44f);
                        break;
                    case IconKind.Eye:
                        g.DrawEllipse(pen, x + w * 0.1f, y + h * 0.28f, w * 0.8f, h * 0.44f);
                        g.FillEllipse(brush, x + w * 0.42f, y + h * 0.42f, w * 0.16f, h * 0.16f);
                        break;
                    case IconKind.EyeOff:
                        g.DrawArc(pen, x + w * 0.1f, y + h * 0.28f, w * 0.8f, h * 0.44f, 200, 140);
                        g.DrawLine(pen, x + w * 0.18f, y + h * 0.82f, x + w * 0.82f, y + h * 0.18f);
                        break;
                    case IconKind.Close:
                        g.DrawLine(pen, x + w * 0.24f, y + h * 0.24f, x + w * 0.76f, y + h * 0.76f);
                        g.DrawLine(pen, x + w * 0.76f, y + h * 0.24f, x + w * 0.24f, y + h * 0.76f);
                        break;
                    case IconKind.ChevronUp:
                        g.DrawLine(pen, x + w * 0.24f, y + h * 0.6f, x + w * 0.5f, y + h * 0.36f);
                        g.DrawLine(pen, x + w * 0.76f, y + h * 0.6f, x + w * 0.5f, y + h * 0.36f);
                        break;
                    case IconKind.ChevronDown:
                        g.DrawLine(pen, x + w * 0.24f, y + h * 0.4f, x + w * 0.5f, y + h * 0.64f);
                        g.DrawLine(pen, x + w * 0.76f, y + h * 0.4f, x + w * 0.5f, y + h * 0.64f);
                        break;
                    case IconKind.ArrowUpRight:
                        g.DrawLine(pen, x + w * 0.24f, y + h * 0.76f, x + w * 0.76f, y + h * 0.24f);
                        g.DrawLine(pen, x + w * 0.4f, y + h * 0.24f, x + w * 0.76f, y + h * 0.24f);
                        g.DrawLine(pen, x + w * 0.76f, y + h * 0.24f, x + w * 0.76f, y + h * 0.6f);
                        break;
                }
            }
        }
    }

    public static void EnableDoubleBuffer(Control control) {
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(control, true, null);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void ApplyTitleBar(IntPtr handle) {
        try {
            int dark = Palette.Dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0) {
                DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            }
            if (Palette.Id == "white" || Palette.Id == "black") {
                int caption = ColorTranslator.ToWin32(Page);
                int text = ColorTranslator.ToWin32(Ink);
                DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
                DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
            } else {
                int systemColor = -1;
                DwmSetWindowAttribute(handle, 35, ref systemColor, sizeof(int));
                DwmSetWindowAttribute(handle, 36, ref systemColor, sizeof(int));
            }
        } catch (DllNotFoundException) {
        } catch (EntryPointNotFoundException) {
        }
    }
}

public class Card : Panel {
    public int Radius = 14;
    public bool Shadow = true;
    public Color CardColor = Ui.Card;
    public Color BorderColor = Ui.Line;

    public Card() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
    }

    protected override void OnPaintBackground(PaintEventArgs e) {
        e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Page);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 3.5f);
        if (Shadow) {
            using (var path = Ui.RoundPath(new RectangleF(rect.X, rect.Y + 2.5f, rect.Width, rect.Height), Radius))
            using (var brush = new SolidBrush(Color.FromArgb(12, 15, 23, 42))) g.FillPath(brush, path);
        }
        Ui.FillRound(g, rect, Radius, CardColor);
        Ui.StrokeRound(g, rect, Radius, BorderColor, 1f);
    }
}

public sealed class FlatButton : Control, IButtonControl {
    public enum Kind { Primary, Secondary, Ghost, Danger, Soft, Glass, DangerSolid }
    Kind kind;
    bool hover, down;
    public IconKind Icon = IconKind.None;
    public int Radius = 10;
    public bool BoldText = true;

    public FlatButton(string text, Kind kind) {
        this.kind = kind;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = Ui.F(10f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        TabStop = true;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        Height = Ui.S(40);
    }

    public Kind ButtonKind { get { return kind; } set { kind = value; Invalidate(); } }

    public DialogResult DialogResult { get; set; }
    public void NotifyDefault(bool value) { }
    public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }

    const TextFormatFlags CenteredText = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
    Font TextFont { get { return BoldText ? Ui.F(10f, FontStyle.Bold) : Ui.F(10f); } }
    int IconSlot { get { return Icon == IconKind.None ? 0 : Ui.S(16) + Ui.S(8); } }

    public override Size GetPreferredSize(Size proposedSize) {
        var measured = TextRenderer.MeasureText(Text, TextFont, Size.Empty, CenteredText);
        return new Size(measured.Width + IconSlot + Ui.S(18), Math.Max(Height, measured.Height + Ui.S(6)));
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var header = Parent as HeaderBar;
        bool highlight = header != null && header.OpenButton == this || hover && Enabled;
        bool outline = header == null ? Focused && Enabled : highlight;
        Color textColor;
        switch (kind) {
            case Kind.Primary: {
                textColor = Enabled ? Ui.Palette.PrimaryInk : Ui.Muted;
                if (Enabled) {
                    using (var brush = new LinearGradientBrush(rect, Ui.Indigo, Ui.Palette.PrimaryEnd, 20f))
                    using (var path = Ui.RoundPath(rect, Radius)) g.FillPath(brush, path);
                    if (hover || down) Ui.FillRound(g, rect, Radius, Ui.Alpha(textColor, down ? 36 : 17));
                } else {
                    Ui.FillRound(g, rect, Radius, Ui.Content);
                    Ui.StrokeRound(g, rect, Radius, Ui.Line, 1f);
                }
                break;
            }
            case Kind.Secondary:
                Ui.FillRound(g, rect, Radius, hover && Enabled ? Ui.SoftIndigo : Ui.Card);
                Ui.StrokeRound(g, rect, Radius, hover && Enabled ? Ui.Indigo : Ui.Line, 1f);
                textColor = Enabled ? Ui.Ink : Ui.Faint;
                break;
            case Kind.Soft:
                Ui.FillRound(g, rect, Radius, hover && Enabled ? Ui.SoftIndigo : Ui.Content);
                textColor = Enabled ? Ui.Indigo : Ui.Faint;
                break;
            case Kind.DangerSolid:
                Ui.FillRound(g, rect, Radius, Enabled ? Ui.FromHex(hover ? "#9D3039" : "#B63D42") : Ui.Card);
                textColor = Enabled ? Color.White : Ui.Faint;
                break;
            case Kind.Danger:
                Ui.FillRound(g, rect, Radius, hover && Enabled ? Ui.SoftRed : Ui.Card);
                Ui.StrokeRound(g, rect, Radius, Enabled ? Ui.RedText : Ui.Line, 1f);
                textColor = Enabled ? Ui.RedText : Ui.Faint;
                break;
            case Kind.Ghost:
                Ui.FillRound(g, rect, Radius, highlight ? Ui.SoftIndigo : Color.Transparent);
                textColor = Enabled ? Ui.Muted : Ui.Faint;
                break;
            default: {
                bool sky = Ui.Palette.Id == "light-blue";
                textColor = sky ? Ui.Ink : Ui.Palette.HeaderInk;
                var fill = sky ? (hover ? Ui.SoftIndigo : Ui.Card) : Ui.Alpha(textColor, hover ? 64 : 32);
                Ui.FillRound(g, rect, Radius, fill);
                Ui.StrokeRound(g, rect, Radius, Ui.Alpha(textColor, hover ? 165 : 105), 1f);
                break;
            }
        }
        var font = TextFont;
        var textBounds = ClientRectangle;
        textBounds.Inflate(-Ui.S(3), 0);
        int desiredTextWidth = TextRenderer.MeasureText(g, Text, font, Size.Empty, CenteredText).Width + Ui.S(2);
        if (Icon != IconKind.None) {
            int iconSize = Ui.S(16);
            int iconSlot = IconSlot;
            int textWidth = Math.Min(desiredTextWidth, Math.Max(0, textBounds.Width - iconSlot));
            int groupLeft = (Width - iconSlot - textWidth) / 2;
            Ui.DrawIcon(g, Icon, new RectangleF(groupLeft, (Height - iconSize) / 2f, iconSize, iconSize), textColor);
            textBounds.X = groupLeft + iconSlot;
            textBounds.Width = textWidth;
        }
        if (textBounds.Width > 0) {
            var flags = CenteredText;
            if (textBounds.Width < desiredTextWidth) flags |= TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, Text, font, textBounds, textColor, flags);
        }
        if (outline) {
            using (var path = Ui.RoundPath(new RectangleF(2.5f, 2.5f, Width - 5f, Height - 5f), Math.Max(2, Radius - 2)))
            using (var pen = new Pen(Color.FromArgb(kind == Kind.Primary ? 90 : 60, kind == Kind.Primary ? Ui.Palette.PrimaryInk : textColor), 1f)) g.DrawPath(pen, path);
        }
    }

    internal void RefreshHover() {
        hover = IsHandleCreated && ClientRectangle.Contains(PointToClient(MousePosition));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { if (down) { down = false; Invalidate(); } base.OnMouseUp(e); }
    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
}

/// <summary>Rounded text input shell with focus ring.</summary>
public sealed class TextField : Panel {
    public readonly TextBox Box;
    bool focused;
    public int RightInset = 14;

    public TextField() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = Ui.S(44);
        Box = new TextBox {
            BorderStyle = BorderStyle.None,
            Font = Ui.F(10.5f),
            BackColor = Ui.Content,
            ForeColor = Ui.Ink,
            Multiline = false,
            AutoSize = false,
            WordWrap = false,
            TabStop = true
        };
        Box.GotFocus += delegate { focused = true; Invalidate(); };
        Box.LostFocus += delegate { focused = false; Invalidate(); };
        Controls.Add(Box);
    }

    public override string Text {
        get { return Box.Text; }
        set { Box.Text = value; }
    }

    public bool Password {
        get { return Box.UseSystemPasswordChar; }
        set { Box.UseSystemPasswordChar = value; }
    }

    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        if (Box == null) return;
        int inset = Ui.S(14);
        int right = Ui.S(RightInset);
        int textHeight = Box.PreferredHeight;
        Box.SetBounds(inset, (Height - textHeight) / 2 - 1, Math.Max(10, Width - inset - right), textHeight);
    }

    protected override void OnPaint(PaintEventArgs e) {
        Ui.DrawField(e.Graphics, ClientRectangle, Ui.Content, focused);
    }
}

public sealed class MenuPalette : ProfessionalColorTable {
    public override Color MenuItemSelected { get { return Ui.SoftIndigo; } }
    public override Color MenuItemSelectedGradientBegin { get { return Ui.SoftIndigo; } }
    public override Color MenuItemSelectedGradientEnd { get { return Ui.SoftIndigo; } }
    public override Color MenuItemBorder { get { return Ui.SoftIndigo; } }
    public override Color SeparatorLight { get { return Ui.Line; } }
    public override Color SeparatorDark { get { return Ui.Line; } }
    public override Color MenuBorder { get { return Ui.Line; } }
    public override Color ToolStripDropDownBackground { get { return Ui.Card; } }
    public override Color ImageMarginGradientBegin { get { return Ui.Card; } }
    public override Color ImageMarginGradientMiddle { get { return Ui.Card; } }
    public override Color ImageMarginGradientEnd { get { return Ui.Card; } }
}

/// <summary>Select-one control that opens a styled popup menu.</summary>
public sealed class Dropdown : Control {
    string[] items = new string[0];
    object[] values;
    int selected = -1;
    bool hover;
    readonly string placeholder;
    ContextMenuStrip menu;
    bool menuNeedsItems = true;

    public Dropdown(string placeholder) {
        this.placeholder = placeholder;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Ui.Card;
        Height = Ui.S(38);
        Font = Ui.F(10f);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.ComboBox;
    }

    public event EventHandler SelectionChanged;

    public string[] Items {
        get { return items; }
        set {
            if (menu != null && menu.Visible) menu.Close();
            items = value ?? new string[0];
            values = null;
            if (selected >= items.Length) selected = items.Length - 1;
            menuNeedsItems = true;
            Invalidate();
        }
    }

    public int SelectedIndex {
        get { return selected; }
        set { selected = value; Invalidate(); }
    }

    public string SelectedItem {
        get { return selected >= 0 && selected < items.Length ? items[selected] : null; }
    }

    public object SelectedValue {
        get { return values != null && selected >= 0 && selected < values.Length ? values[selected] : null; }
        set { SelectedIndex = values == null ? -1 : Array.IndexOf(values, value); }
    }

    public void SetOptions<T>(IList<T> options, Func<T, string> label) {
        var names = new string[options.Count];
        var optionsByIndex = new object[options.Count];
        for (int i = 0; i < options.Count; i++) {
            names[i] = label(options[i]);
            optionsByIndex[i] = options[i];
        }
        Items = names;
        values = optionsByIndex;
    }

    protected override bool IsInputKey(Keys keyData) {
        return (keyData & Keys.KeyCode) == Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space || e.KeyCode == Keys.F4) {
            OnClick(EventArgs.Empty);
            e.Handled = e.SuppressKeyPress = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnEnabledChanged(EventArgs e) {
        if (!Enabled && menu != null) menu.Close();
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e) {
        base.OnClick(e);
        if (!Enabled || items.Length == 0) return;
        Focus();
        if (menu == null) {
            menu = new ContextMenuStrip {
                BackColor = Ui.Card,
                Font = Ui.F(10f),
                ShowImageMargin = false,
                Renderer = new ToolStripProfessionalRenderer(new MenuPalette()),
                DropShadowEnabled = true,
                Padding = new Padding(0, Ui.S(6), 0, Ui.S(6))
            };
            menu.VisibleChanged += delegate { Invalidate(); };
        }
        if (menu.Visible) { menu.Close(); return; }
        menu.BackColor = Ui.Card;
        if (menuNeedsItems) PopulateMenu();
        foreach (ToolStripItem item in menu.Items) {
            if (!(item is ToolStripMenuItem)) continue;
            bool active = (int)item.Tag == selected;
            item.ForeColor = active ? Ui.Indigo : Ui.Body;
            item.Font = Ui.F(10f, active ? FontStyle.Bold : FontStyle.Regular);
        }
        menu.Show(this, new Point(0, Height + Ui.S(2)));
    }

    void PopulateMenu() {
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
        for (int i = 0; i < items.Length; i++) {
            int index = i;
            var item = new ToolStripMenuItem(items[i]) {
                Tag = index,
                Padding = new Padding(Ui.S(10), Ui.S(5), Ui.S(10), Ui.S(5))
            };
            item.Click += delegate {
                SelectedIndex = index;
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            };
            menu.Items.Add(item);
            if (i < items.Length - 1) menu.Items.Add(new ToolStripSeparator());
        }
        menuNeedsItems = false;
    }

    protected override void Dispose(bool disposing) {
        if (disposing && menu != null) {
            menu.Dispose();
            menu = null;
        }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool highlight = Enabled && (hover || (menu != null && menu.Visible));
        Ui.DrawField(g, ClientRectangle, highlight ? Ui.SoftIndigo : Ui.Content,
            highlight || (Focused && ShowFocusCues));
        var text = SelectedItem ?? placeholder;
        TextRenderer.DrawText(g, text, Font, new Rectangle(Ui.S(14), 0, Width - Ui.S(44), Height),
            SelectedItem == null || !Enabled ? Ui.Faint : Ui.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        Ui.DrawIcon(g, IconKind.ChevronDown, new RectangleF(Width - Ui.S(30), Height / 2f - Ui.S(7), Ui.S(16), Ui.S(14)), Ui.Muted);
    }
}

public sealed class ToggleSwitch : Control {
    bool isChecked, hover;
    float knob = 0f;
    readonly Timer animation;

    public ToggleSwitch() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = Ui.S(28);
        Font = Ui.F(9f);
        Cursor = Cursors.Hand;
        animation = new Timer { Interval = 15 };
        animation.Tick += delegate {
            float target = isChecked ? 1f : 0f;
            knob += (target - knob) * 0.35f;
            if (Math.Abs(target - knob) < 0.02f) { knob = target; animation.Stop(); }
            Invalidate();
        };
    }

    public bool Compact { get; set; }
    public event EventHandler CheckedChanged;

    public bool Checked {
        get { return isChecked; }
        set {
            if (isChecked == value) return;
            isChecked = value;
            animation.Start();
            if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int trackW = Ui.S(Compact ? 29 : 38), trackH = Ui.S(Compact ? 18 : 22);
        int trackX = Width - trackW, trackY = (Height - trackH) / 2;
        var track = new RectangleF(trackX, trackY, trackW, trackH);
        if (isChecked) {
            using (var brush = new LinearGradientBrush(track, Ui.Indigo, Ui.Violet, 20f))
            using (var path = Ui.RoundPath(track, trackH / 2f)) g.FillPath(brush, path);
        } else {
            Ui.FillRound(g, track, trackH / 2f, Ui.Line);
        }
        if (hover) {
            var outline = RectangleF.Inflate(track, -0.5f, -0.5f);
            var hoverColor = isChecked ? Ui.Palette.PrimaryInk : Ui.Indigo;
            Ui.StrokeRound(g, outline, outline.Height / 2f, Ui.Alpha(hoverColor, 125), 1f);
        }
        int knobSize = trackH - Ui.S(4);
        float knobX = trackX + Ui.S(2) + (trackW - knobSize - Ui.S(4)) * knob;
        using (var path = Ui.RoundPath(new RectangleF(knobX, trackY + Ui.S(2), knobSize, knobSize), knobSize / 2f)) {
            using (var brush = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                g.FillEllipse(brush, knobX, trackY + Ui.S(3), knobSize, knobSize);
            using (var brush = new SolidBrush(isChecked ? Ui.Palette.PrimaryInk : Ui.Ink)) g.FillPath(brush, path);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width - trackW - Ui.S(Compact ? 4 : 8), Height),
            isChecked ? Ui.Body : Ui.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

public sealed class LevelMeter : Control {
    readonly float[] history = new float[42];
    float target, smooth;
    readonly Timer timer;

    public LevelMeter() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = Ui.S(46);
        timer = new Timer { Interval = 33 };
        timer.Tick += delegate {
            smooth = smooth * 0.5f + target * 0.5f;
            target *= 0.9f;
            for (int i = 0; i < history.Length - 1; i++) history[i] = history[i + 1];
            history[history.Length - 1] = smooth;
            Invalidate();
        };
        timer.Start();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    public void Push(float level) {
        if (level > target) target = Math.Min(1f, level);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float gap = Ui.SF(2f);
        int count = Math.Max(1, Math.Min(history.Length, (int)((Width + gap) / (Ui.SF(2f) + gap))));
        float barW = Math.Max(2f, (Width - gap * (count - 1)) / count);
        for (int i = 0; i < count; i++) {
            float v = history[history.Length - count + i];
            float h = Math.Max(Ui.SF(3f), (float)(Math.Pow(v, 0.72) * Height));
            float x = i * (barW + gap);
            float y = Height - h;
            Color color;
            if (v < 0.05f) color = Ui.Line;
            else if (v < 0.45f) color = Blend(Ui.Line, Ui.Indigo, v / 0.45f);
            else color = Blend(Ui.Indigo, Ui.Violet, (v - 0.45f) / 0.55f);
            using (var path = Ui.RoundPath(new RectangleF(x, y, barW, h), Math.Min(barW / 2f, Ui.SF(3f))))
            using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
        }
    }

    static Color Blend(Color a, Color b, float t) {
        t = Math.Max(0f, Math.Min(1f, t));
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }
}

public sealed class SegmentedTabs : Control {
    string[] items = new string[0];
    int selected, hover = -1;

    public SegmentedTabs() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = Ui.S(38);
        Font = Ui.F(9.5f);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = "会议内容";
    }

    public event EventHandler SelectionChanged;

    public string[] Items {
        get { return items; }
        set { items = value ?? new string[0]; selected = 0; Invalidate(); }
    }

    public int SelectedIndex {
        get { return selected; }
        set {
            if (value < 0 || value >= items.Length || selected == value) return;
            selected = value;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }
    }

    int HitTest(Point p) {
        if (items.Length == 0 || Width <= 0) return -1;
        float w = (float)Width / items.Length;
        int index = (int)(p.X / w);
        return index < 0 || index >= items.Length ? -1 : index;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        int hit = HitTest(e.Location);
        if (hit != hover) { hover = hit; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseUp(MouseEventArgs e) {
        if (e.Button == MouseButtons.Left) {
            Focus();
            SelectedIndex = HitTest(e.Location);
        }
        base.OnMouseUp(e);
    }

    protected override bool IsInputKey(Keys keyData) {
        var key = keyData & Keys.KeyCode;
        return key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) {
            SelectedIndex += e.KeyCode == Keys.Left ? -1 : 1;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e) {
        if (items.Length == 0) return;
        var g = e.Graphics;
        float cell = (float)Width / items.Length;
        for (int i = 0; i < items.Length; i++) {
            var rect = Rectangle.Round(new RectangleF(i * cell, 0, cell, Height));
            bool active = i == selected;
            if (active) {
                int underlineHeight = Ui.S(Focused && ShowFocusCues ? 3 : 2);
                using (var brush = new SolidBrush(Ui.Indigo))
                    g.FillRectangle(brush, rect.Left + Ui.S(6), Height - underlineHeight, rect.Width - Ui.S(12), underlineHeight);
            }
            var color = active ? Ui.Indigo : (hover == i ? Ui.Body : Ui.Muted);
            TextRenderer.DrawText(g, items[i], Ui.F(9.5f, active ? FontStyle.Bold : FontStyle.Regular), rect, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }
}

/// <summary>Big status line with a live dot.</summary>
public sealed class StatusBlock : Control {
    public string Title = "";
    public string Sub = "";
    public Color DotColor = Ui.Green;
    public bool Pulse = false;

    public StatusBlock() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = Ui.S(52);
    }

    public void Set(string title, string sub, Color color, bool pulse) {
        Title = title;
        Sub = sub;
        DotColor = color;
        Pulse = pulse;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool hasDetail = !string.IsNullOrEmpty(Sub);
        float dot = Ui.SF(10f);
        float cx = dot / 2f + Ui.SF(2f), cy = hasDetail ? Ui.SF(13f) + dot / 2f : Height / 2f;
        if (Pulse) {
            double phase = (Environment.TickCount % 1600) / 1600.0;
            float ring = dot + (float)(phase * Ui.SF(14f));
            using (var brush = new SolidBrush(Color.FromArgb((int)(70 * (1 - phase)), DotColor)))
                g.FillEllipse(brush, cx - ring / 2f, cy - ring / 2f, ring, ring);
        }
        using (var brush = new SolidBrush(DotColor)) g.FillEllipse(brush, cx - dot / 2f, cy - dot / 2f, dot, dot);
        var titleBounds = new Rectangle(Ui.S(22), hasDetail ? Ui.S(2) : 0, Width - Ui.S(22), hasDetail ? Ui.S(24) : Height);
        TextRenderer.DrawText(g, Title, Ui.F(11.5f, FontStyle.Bold), titleBounds,
            Ui.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        if (hasDetail)
            TextRenderer.DrawText(g, Sub, Ui.F(8.8f), new Rectangle(Ui.S(22), Ui.S(26), Width - Ui.S(22), Ui.S(20)),
                Ui.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

public sealed class BusyBar : Control {
    readonly Timer timer;
    int offset;
    bool active;

    public BusyBar() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = Ui.S(3);
        timer = new Timer { Interval = 24 };
        timer.Tick += delegate { offset = (offset + Ui.S(6)) % Math.Max(1, Width); if (active) Invalidate(); };
        timer.Start();
    }

    public bool Active {
        get { return active; }
        set { active = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!active) { g.Clear(BackColor); return; }
        g.Clear(Ui.Line);
        int band = Math.Max(Ui.S(80), Width / 3);
        var rect = new Rectangle(offset - band, 0, band, Height);
        using (var brush = new LinearGradientBrush(new Rectangle(rect.X, 0, Math.Max(2, rect.Width), Height),
            Color.FromArgb(0, Ui.Indigo), Ui.Indigo, 0f)) {
            var blend = new ColorBlend(3);
            blend.Colors = new[] { Color.FromArgb(0, Ui.Indigo), Ui.Indigo, Color.FromArgb(0, Ui.Violet) };
            blend.Positions = new[] { 0f, 0.5f, 1f };
            brush.InterpolationColors = blend;
            g.FillRectangle(brush, rect);
        }
    }
}

public sealed class EmptyState : Control {
    public string Title = "";
    public IconKind Icon = IconKind.Spark;

    public EmptyState() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = Ui.S(68);
        int gap = Ui.S(16), titleHeight = Ui.S(26);
        float top = Math.Max(0, (Height - size - gap - titleHeight) / 2f);
        var circle = new RectangleF((Width - size) / 2f, top, size, size);
        using (var brush = new LinearGradientBrush(circle, Ui.SoftIndigo, Ui.Content, 45f))
        using (var path = new GraphicsPath()) {
            path.AddEllipse(circle);
            g.FillPath(brush, path);
        }
        Ui.DrawIcon(g, Icon, new RectangleF(circle.X + size * 0.28f, circle.Y + size * 0.28f, size * 0.44f, size * 0.44f), Ui.Indigo);
        var titleRect = new RectangleF(0, circle.Bottom + gap, Width, titleHeight);
        Ui.Text(g, Title, Ui.F(11.5f, FontStyle.Bold), Ui.Ink, titleRect, StringAlignment.Center, StringAlignment.Center);
    }
}

/// <summary>Main window title and settings shortcuts.</summary>
public sealed class HeaderBar : Control {
    internal readonly FlatButton Vocabulary = new FlatButton("术语库", FlatButton.Kind.Ghost);
    internal readonly FlatButton CheckUpdate = new FlatButton("检查更新", FlatButton.Kind.Ghost);
    readonly FlatButton[] actions;
    readonly FlatButton apiButton = new FlatButton("配置 API", FlatButton.Kind.Ghost);
    readonly FlatButton appearanceButton = new FlatButton("外观", FlatButton.Kind.Ghost);

    public HeaderBar() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        actions = new[] { CheckUpdate, Vocabulary, apiButton, appearanceButton };
        foreach (var button in actions) {
            button.BackColor = Color.Transparent;
            button.Radius = Ui.S(6);
            Controls.Add(button);
        }
        apiButton.Click += delegate { ShowFor(apiButton, ApiSettingsClicked); };
        appearanceButton.Click += delegate { ShowFor(appearanceButton, AppearanceClicked); };
        Vocabulary.Click += delegate { ShowFor(Vocabulary, VocabularyClicked); };
        Height = Ui.S(44);
    }

    internal FlatButton OpenButton { get; private set; }
    internal event EventHandler VocabularyClicked;

    void ShowFor(FlatButton button, EventHandler open) {
        if (open == null) return;
        OpenButton = button;
        button.Refresh();
        try {
            open(this, EventArgs.Empty);
        } finally {
            OpenButton = null;
            if (!IsDisposed) foreach (var action in actions) action.RefreshHover();
        }
    }

    internal void ShowUpdateDialog(Action show) {
        ShowFor(CheckUpdate, delegate { show(); });
    }

    public event EventHandler ApiSettingsClicked;
    public event EventHandler AppearanceClicked;

    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        if (actions == null) return;
        int inset = Ui.S(Width < Ui.S(500) ? 6 : 16);
        int reserved = Width < Ui.S(380) ? inset : Ui.S(Width < Ui.S(500) ? 48 : 150);
        int gap = Ui.S(Width < Ui.S(500) ? 2 : 6);
        int width = Math.Min(Ui.S(96), (Width - inset - reserved - gap * 3) / 4);
        int height = Ui.S(34);
        int left = Width - inset - width * 4 - gap * 3;
        foreach (var button in actions) {
            button.SetBounds(left, (Height - height) / 2, width, height);
            left += width + gap;
        }
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var brush = new SolidBrush(Ui.MainChrome)) g.FillRectangle(brush, ClientRectangle);
        using (var pen = new Pen(Ui.Line)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        if (actions[0].Left < Ui.S(44)) return;
        int logoSize = Ui.S(26);
        var logo = new RectangleF(Ui.S(12), (Height - logoSize) / 2f, logoSize, logoSize);
        Ui.FillRound(g, logo, Ui.S(6), Ui.Indigo);
        float[] heights = new[] { 0.34f, 0.58f, 0.78f, 0.5f };
        for (int i = 0; i < heights.Length; i++) {
            float bw = Ui.SF(2.5f);
            float bh = logo.Height * heights[i];
            float bx = logo.X + logo.Width / 2f - (heights.Length * bw + (heights.Length - 1) * Ui.SF(2.5f)) / 2f + i * (bw + Ui.SF(2.5f));
            Ui.FillRound(g, new RectangleF(bx, logo.Y + (logo.Height - bh) / 2f, bw, bh), bw / 2f, Ui.Palette.PrimaryInk);
        }
        int textX = (int)logo.Right + Ui.S(12);
        int textW = actions[0].Left - textX - Ui.S(8);
        if (textW < Ui.S(92)) return;
        Ui.Text(g, "EchoTrail", Ui.F(12f, FontStyle.Bold), Ui.Ink,
            new RectangleF(textX, 0, textW, Height), StringAlignment.Near, StringAlignment.Center);
    }

}
