using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

sealed class ScreenSelection : Form {
    readonly Bitmap desktop;
    readonly Rectangle desktopBounds;
    Point origin;
    Rectangle selection;
    bool dragging;

    public ScreenSelection() {
        desktopBounds = SystemInformation.VirtualScreen;
        var captured = new Bitmap(desktopBounds.Width, desktopBounds.Height);
        try {
            using (var graphics = Graphics.FromImage(captured))
                graphics.CopyFromScreen(desktopBounds.Location, Point.Empty, desktopBounds.Size);
        } catch {
            captured.Dispose();
            throw;
        }
        desktop = captured;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = desktopBounds;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
        };
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
        if (e.Button != MouseButtons.Left) return;
        origin = e.Location;
        dragging = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        if (!dragging) return;
        selection = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(
            Math.Min(origin.X, e.X), Math.Min(origin.Y, e.Y),
            Math.Max(origin.X, e.X), Math.Max(origin.Y, e.Y)));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        if (e.Button != MouseButtons.Left || !dragging) return;
        dragging = false;
        if (selection.Width >= 12 && selection.Height >= 12) DialogResult = DialogResult.OK;
    }

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.DrawImageUnscaled(desktop, Point.Empty);
        using (var shade = new SolidBrush(Color.FromArgb(105, 0, 0, 0)))
        using (var outside = new Region(ClientRectangle)) {
            outside.Exclude(selection);
            e.Graphics.FillRegion(shade, outside);
        }
        if (selection.Width > 0) {
            using (var border = new Pen(Ui.Indigo, 2)) e.Graphics.DrawRectangle(border, selection);
        } else {
            var primary = Screen.FromPoint(Cursor.Position).Bounds;
            var hint = new Rectangle(primary.X - desktopBounds.X + 20, primary.Y - desktopBounds.Y + 20, 370, 36);
            using (var dark = new SolidBrush(Ui.Ink)) e.Graphics.FillRectangle(dark, hint);
            TextRenderer.DrawText(e.Graphics, "拖动框选要分析的区域 · Esc 取消",
                Ui.F(11f), hint, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public Bitmap CreateImage() {
        var scale = Math.Min(1.0, 1600.0 / Math.Max(selection.Width, selection.Height));
        var output = new Bitmap(Math.Max(1, (int)(selection.Width * scale)),
            Math.Max(1, (int)(selection.Height * scale)));
        using (var graphics = Graphics.FromImage(output)) {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(desktop, new Rectangle(Point.Empty, output.Size), selection, GraphicsUnit.Pixel);
        }
        return output;
    }

    protected override void Dispose(bool disposing) {
        if (disposing && desktop != null) desktop.Dispose();
        base.Dispose(disposing);
    }
}

sealed class ScreenAnalysisPreview : Form {
    readonly Dropdown profiles = new Dropdown("选择截屏识别 API");
    public ApiProfile Profile { get { return profiles.SelectedValue as ApiProfile; } }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }

    public ScreenAnalysisPreview(Image image, AppSettings settings) {
        AutoScaleMode = AutoScaleMode.None;
        Font = Ui.F(9f);
        BackColor = Ui.Card;
        Text = "截屏分析";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        var area = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(Ui.S(650), area.Width - Ui.S(24)), Math.Min(Ui.S(520), area.Height - Ui.S(48)));
        int margin = Ui.S(20), width = ClientSize.Width - 2 * margin, footer = ClientSize.Height - Ui.S(62);
        var header = new DialogHeader { Title = "截屏分析" };
        header.SetBounds(0, 0, ClientSize.Width, Ui.S(53));
        var preview = new PictureBox {
            Image = image, SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Ui.Content, BorderStyle = BorderStyle.FixedSingle
        };
        int fieldsY = footer - Ui.S(77);
        int previewTop = header.Bottom + Ui.S(12);
        preview.SetBounds(margin, previewTop, width, fieldsY - previewTop - Ui.S(12));
        var apiLabel = new Label {
            Text = "识屏 API", TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ui.Ink, Font = Ui.F(9.5f, FontStyle.Bold)
        };
        apiLabel.SetBounds(margin, fieldsY, Ui.S(86), Ui.S(33));
        profiles.AccessibleName = "截屏识别 API";
        profiles.SetBounds(apiLabel.Right, fieldsY, Math.Min(Ui.S(248), width - apiLabel.Width), Ui.S(33));

        var label = new Label { Text = "确认后发送所选区域，请选择支持图片输入的 API。",
            ForeColor = Ui.Body, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        label.SetBounds(margin, profiles.Bottom + Ui.S(7), width, Ui.S(24));
        var footerDivider = new Divider();
        footerDivider.SetBounds(margin, footer, width, 1);
        var configured = settings.ApiProfiles.FindAll(profile => profile.IsConfigured);
        profiles.SetOptions(configured, profile => profile.Name);
        profiles.SelectedValue = configured.Find(profile => profile.Id == settings.ScreenApiProfileId);
        var cancel = new FlatButton("取消", FlatButton.Kind.Ghost);
        cancel.SetBounds(ClientSize.Width - margin - Ui.S(206), footer + Ui.S(12), Ui.S(82), Ui.S(37));
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
        var send = new FlatButton("发送分析", FlatButton.Kind.Primary);
        send.SetBounds(ClientSize.Width - margin - Ui.S(116), cancel.Top, Ui.S(116), cancel.Height);
        send.Enabled = Profile != null;
        profiles.SelectionChanged += delegate { send.Enabled = Profile != null; };
        send.Click += delegate { DialogResult = DialogResult.OK; };
        CancelButton = cancel;
        Controls.AddRange(new Control[] { header, preview, apiLabel, profiles, label, footerDivider, cancel, send });
    }
}
