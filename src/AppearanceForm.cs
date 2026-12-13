using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

public sealed class AppearanceForm : Form {
    AppearanceOption selectedOption;
    bool selecting;

    public AppearanceForm(string current, Func<string, bool> applyAppearance) {
        string currentId = AppearancePalette.Find(current).Id;
        Text = "设置 · 外观";
        Font = Ui.F(9f);
        BackColor = Ui.Page;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(Ui.S(484), Ui.S(177));

        var label = new Label { Text = "配色", ForeColor = Ui.Ink, Font = Ui.F(10f, FontStyle.Bold) };
        label.SetBounds(Ui.S(20), Ui.S(12), Ui.S(90), Ui.S(22));
        var hint = new Label { Text = "选择后立即应用", ForeColor = Ui.Muted, Font = Ui.F(9f) };
        hint.SetBounds(Ui.S(20), Ui.S(139), Ui.S(220), Ui.S(24));
        Controls.AddRange(new Control[] { label, hint });

        int index = 0;
        foreach (var palette in AppearancePalette.Options) {
            var option = new AppearanceOption(palette);
            option.SetBounds(Ui.S(20 + index * 90), Ui.S(41), Ui.S(84), Ui.S(85));
            Controls.Add(option);
            if (palette.Id == currentId) {
                selectedOption = option;
                option.Checked = true;
            }
            option.CheckedChanged += delegate {
                if (!option.Checked || selecting || option == selectedOption) return;
                selecting = true;
                try {
                    if (applyAppearance(palette.Id)) {
                        selectedOption = option;
                        BackColor = Ui.Page;
                        label.ForeColor = Ui.Ink;
                        hint.ForeColor = Ui.Muted;
                        Ui.ApplyTitleBar(Handle);
                        Invalidate(true);
                    } else {
                        selectedOption.Checked = true;
                    }
                } finally {
                    selecting = false;
                }
            };
            index++;
        }
    }

    protected override bool ProcessDialogKey(Keys keyData) {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessDialogKey(keyData);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }

    sealed class AppearanceOption : RadioButton {
        readonly AppearancePalette palette;

        public AppearanceOption(AppearancePalette palette) {
            this.palette = palette;
            Text = palette.Name;
            AccessibleName = palette.Name;
            Appearance = Appearance.Button;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            CheckedChanged += delegate { Invalidate(); };
            GotFocus += delegate { Invalidate(); };
            LostFocus += delegate { Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(1, 1, Width - 2, Height - 2);
            Ui.FillRound(g, rect, Ui.S(9), Checked ? Ui.SoftIndigo : Ui.Card);
            Ui.StrokeRound(g, rect, Ui.S(9), Checked || Focused ? Ui.Indigo : Ui.Line, Checked ? 2f : 1f);
            var sample = new RectangleF(Ui.S(12), Ui.S(9), Width - Ui.S(24), Ui.S(38));
            using (var brush = new LinearGradientBrush(sample, palette.HeaderStart, palette.HeaderEnd, 0f))
            using (var path = Ui.RoundPath(sample, Ui.S(5))) g.FillPath(brush, path);
            Ui.StrokeRound(g, sample, Ui.S(5), palette.Line, 1f);
            TextRenderer.DrawText(g, Text, Ui.F(9f, Checked ? FontStyle.Bold : FontStyle.Regular), new Rectangle(0, Ui.S(51), Width, Ui.S(27)),
                Ui.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Checked) Ui.DrawIcon(g, IconKind.Check,
                new RectangleF(Width - Ui.S(32), Ui.S(19), Ui.S(15), Ui.S(15)), palette.HeaderInk);
        }
    }
}
