using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed class SettingsForm : Form {
    public ApiProfile Profile { get; private set; }
    readonly bool firstRun;
    readonly Func<string, bool> nameTaken;

    readonly DialogHeader header = new DialogHeader();
    readonly TextField nameField = new TextField();
    readonly Label lblName = MakeLabel("配置名称", 9f, true, Ui.Body);
    readonly TextField urlField = new TextField();
    readonly TextField keyField = new TextField();
    readonly TextField modelField = new TextField();
    readonly FlatButton reveal = new FlatButton("显示", FlatButton.Kind.Ghost);
    readonly FlatButton fetchModels = new FlatButton("获取可用模型", FlatButton.Kind.Secondary);
    readonly FlatButton test = new FlatButton("测试连接", FlatButton.Kind.Secondary);
    readonly FlatButton save = new FlatButton("保存", FlatButton.Kind.Primary);
    readonly FlatButton cancel = new FlatButton("取消", FlatButton.Kind.Ghost);
    readonly Label result = new Label { AutoEllipsis = true };
    readonly ToolTip resultTip = new ToolTip();
    readonly ContextMenuStrip modelMenu = new ContextMenuStrip {
        BackColor = Ui.Card,
        Font = Ui.F(9.5f),
        ShowImageMargin = false,
        Renderer = new ToolStripProfessionalRenderer(new MenuPalette()),
        Padding = new Padding(0, Ui.S(6), 0, Ui.S(6))
    };
    readonly InfoBanner banner = new InfoBanner();
    readonly Label lblUrl = MakeLabel("API 地址", 9f, true, Ui.Body);
    readonly Label lblKey = MakeLabel("API Key", 9f, true, Ui.Body);
    readonly Label lblModel = MakeLabel("模型", 9f, true, Ui.Body);
    readonly Label urlHint = MakeLabel("填写服务商提供的 OpenAI 兼容 API 地址", 8.5f, false, Ui.Muted);
    readonly Label keyHint = MakeLabel("使用 Windows 加密保存在本机，调用时用于服务商鉴权", 8.5f, false, Ui.Muted);
    readonly Divider divider = new Divider();

    static Label MakeLabel(string text, float size, bool bold, Color color) {
        return new Label {
            Text = text, AutoSize = true, Font = Ui.F(size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color, BackColor = Ui.Card
        };
    }

    public SettingsForm(ApiProfile current, bool firstRun, Func<string, bool> nameTaken = null) {
        Profile = current.Copy();
        this.firstRun = firstRun;
        this.nameTaken = nameTaken;
        Text = "设置 · API 与模型";
        Font = Ui.F(9f);
        BackColor = Ui.Card;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        var area = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(Ui.S(550), area.Width - Ui.S(24)), Math.Min(Ui.S(476), area.Height - Ui.S(42)));
        AutoScroll = true;
        AutoScrollMinSize = new Size(0, Ui.S(476));
        DoubleBuffered = true;

        header.Title = firstRun ? "新增 API 配置" : "编辑 API 配置";
        Text = header.Title;
        if (firstRun) header.Sub = "填写 API 地址、密钥和模型";
        Controls.Add(header);

        nameField.Text = Profile.Name ?? "";
        nameField.Box.MaxLength = 64;
        urlField.Text = Profile.BaseUrl ?? "";
        keyField.Password = true;
        keyField.Text = Profile.Key ?? "";
        modelField.Text = Profile.Model ?? "";

        reveal.Font = Ui.F(8.8f, FontStyle.Bold);
        reveal.ForeColor = Ui.Muted;
        reveal.Click += delegate {
            bool show = keyField.Password;
            keyField.Password = !show;
            reveal.Text = show ? "隐藏" : "显示";
            keyField.Box.Focus();
            keyField.Box.SelectionStart = keyField.Box.TextLength;
        };

        fetchModels.Click += async delegate { await FetchModelsAsync(); };
        test.Click += async delegate { await TestAsync(); };

        result.AutoSize = false;
        result.Font = Ui.F(8.8f);
        result.ForeColor = Ui.Muted;
        result.BackColor = Ui.Card;
        result.TextAlign = ContentAlignment.MiddleLeft;
        result.Text = "";

        banner.Message = "会议声音只在你电脑上转写成文字，只有文字会发送给上面的模型服务。";
        banner.Icon = IconKind.Spark;

        foreach (var hint in new[] { urlHint, keyHint }) {
            hint.AutoSize = false;
            hint.AutoEllipsis = true;
            resultTip.SetToolTip(hint, hint.Text);
        }

        save.Click += delegate { SaveAndClose(); };
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

        Controls.AddRange(new Control[] {
            lblName, nameField, lblUrl, urlField, urlHint, lblKey, keyField, reveal, keyHint,
            lblModel, modelField, fetchModels, divider, test, result, banner, save, cancel
        });

        reveal.BringToFront();
        AcceptButton = save;
        CancelButton = cancel;
        Shown += delegate {
            KeyPreview = true;
            if (firstRun) nameField.Box.Focus();
        };
    }

    protected override void OnLayout(LayoutEventArgs e) {
        base.OnLayout(e);
        if (header == null) return;
        int margin = Ui.S(24);
        int width = ClientSize.Width - margin * 2;
        int labelWidth = Ui.S(92);
        int fieldX = margin + labelWidth;
        int fieldWidth = width - labelWidth;
        int scrollY = AutoScrollPosition.Y;
        int fetchWidth = Ui.S(133);
        header.SetBounds(0, scrollY, ClientSize.Width, Ui.S(64));

        lblName.Location = new Point(margin, Ui.S(90) + scrollY);
        nameField.SetBounds(fieldX, Ui.S(79) + scrollY, fieldWidth, Ui.S(36));
        lblUrl.Location = new Point(margin, Ui.S(144) + scrollY);
        urlField.SetBounds(fieldX, Ui.S(133) + scrollY, fieldWidth, Ui.S(36));
        urlHint.SetBounds(fieldX, Ui.S(173) + scrollY, fieldWidth, Ui.S(20));

        lblKey.Location = new Point(margin, Ui.S(222) + scrollY);
        keyField.RightInset = 66;
        keyField.SetBounds(fieldX, Ui.S(210) + scrollY, fieldWidth, Ui.S(36));
        reveal.SetBounds(margin + width - Ui.S(61), Ui.S(214) + scrollY, Ui.S(54), Ui.S(28));
        reveal.BackColor = Ui.Content;
        keyHint.SetBounds(fieldX, Ui.S(250) + scrollY, fieldWidth, Ui.S(20));

        lblModel.Location = new Point(margin, Ui.S(288) + scrollY);
        modelField.SetBounds(fieldX, Ui.S(277) + scrollY, fieldWidth - fetchWidth - Ui.S(8), Ui.S(36));
        fetchModels.SetBounds(margin + width - fetchWidth, Ui.S(277) + scrollY, fetchWidth, Ui.S(36));
        banner.SetBounds(margin, Ui.S(330) + scrollY, width, Ui.S(44));
        divider.SetBounds(margin, Ui.S(391) + scrollY, width, 1);
        test.SetBounds(margin, Ui.S(408) + scrollY, Ui.S(96), Ui.S(38));
        save.SetBounds(margin + width - Ui.S(92), Ui.S(408) + scrollY, Ui.S(92), Ui.S(38));
        cancel.SetBounds(save.Left - Ui.S(78), save.Top, Ui.S(70), save.Height);
        int statusX = test.Right + Ui.S(8);
        result.SetBounds(statusX, test.Top, Math.Max(0, cancel.Left - Ui.S(8) - statusX), test.Height);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }

    bool ValidateFields(out string error, bool requireModel = true) {
        if (string.IsNullOrWhiteSpace(urlField.Text)) { error = "请填写 API 地址"; return false; }
        if (string.IsNullOrWhiteSpace(keyField.Text)) { error = "请填写 API Key"; return false; }
        if (requireModel && string.IsNullOrWhiteSpace(modelField.Text)) { error = "请填写模型名称"; return false; }
        error = "";
        return true;
    }

    void SetResult(string text, Color color) {
        result.ForeColor = color;
        result.Text = text;
        resultTip.SetToolTip(result, text);
    }

    async Task TestAsync() {
        string error;
        if (!ValidateFields(out error)) { SetResult(error, Ui.RedText); return; }
        test.Enabled = false;
        test.Text = "测试中…";
        SetResult("正在连接 " + MinutesApi.NormalizeBase(urlField.Text) + " …", Ui.Muted);
        try {
            using (var client = new MinutesApi(urlField.Text, keyField.Text, modelField.Text)) {
                var message = await client.TestAsync();
                if (!IsDisposed) SetResult("✓ " + message + "，可以保存了。", Ui.GreenText);
            }
        } catch (Exception ex) {
            if (!IsDisposed) SetResult("✕ " + ex.Message, Ui.RedText);
        } finally {
            if (!IsDisposed) {
                test.Enabled = true;
                test.Text = "测试连接";
            }
        }
    }

    async Task FetchModelsAsync() {
        string error;
        if (!ValidateFields(out error, false)) { SetResult(error, Ui.RedText); return; }
        fetchModels.Enabled = false;
        fetchModels.Text = "获取中…";
        string address = urlField.Text;
        string key = keyField.Text;
        try {
            using (var client = new MinutesApi(address, key, "")) {
                var models = await client.ListModelsAsync();
                if (IsDisposed) return;
                if (address != urlField.Text || key != keyField.Text) {
                    SetResult("API 地址或密钥已修改，请重新获取模型。", Ui.Muted);
                    return;
                }
                if (models.Count == 0) {
                    SetResult("服务没有返回可用模型，请手动填写模型名称。", Ui.AmberText);
                    return;
                }
                modelMenu.Close();
                while (modelMenu.Items.Count > 0) modelMenu.Items[0].Dispose();
                foreach (var id in models) {
                    var item = new ToolStripMenuItem(id) {
                        ForeColor = id == modelField.Text ? Ui.Indigo : Ui.Body,
                        Padding = new Padding(Ui.S(12), Ui.S(5), Ui.S(12), Ui.S(5))
                    };
                    item.Click += delegate {
                        modelField.Text = id;
                        SetResult("已选择模型 " + id + "，建议测试一次。", Ui.Muted);
                    };
                    modelMenu.Items.Add(item);
                }
                SetResult("共找到 " + models.Count + " 个模型，点击选择。", Ui.GreenText);
                modelMenu.Show(fetchModels, new Point(0, fetchModels.Height + Ui.S(2)));
            }
        } catch (Exception ex) {
            if (!IsDisposed) SetResult("✕ " + ex.Message, Ui.RedText);
        } finally {
            if (!IsDisposed) {
                fetchModels.Enabled = true;
                fetchModels.Text = "获取可用模型";
            }
        }
    }

    void SaveAndClose() {
        string error;
        if (!ValidateFields(out error)) { SetResult(error, Ui.RedText); return; }
        if (string.IsNullOrWhiteSpace(nameField.Text)) { SetResult("请填写配置名称", Ui.RedText); return; }
        var name = nameField.Text.Trim();
        if (nameTaken != null && nameTaken(name)) { SetResult("已有同名配置，请换一个名称", Ui.RedText); return; }
        Profile.Name = name;
        Profile.BaseUrl = MinutesApi.NormalizeBase(urlField.Text);
        Profile.Key = keyField.Text.Trim();
        Profile.Model = modelField.Text.Trim();
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            modelMenu.Dispose();
            resultTip.Dispose();
        }
        base.Dispose(disposing);
    }
}

public sealed class DialogHeader : Control {
    public string Title = "";
    public string Sub = "";

    public DialogHeader() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (var brush = new SolidBrush(Ui.SoftIndigo)) g.FillRectangle(brush, ClientRectangle);
        using (var pen = new Pen(Ui.Line)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        bool hasSubtitle = !string.IsNullOrEmpty(Sub);
        Ui.Text(g, Title, Ui.F(15f, FontStyle.Bold), Ui.Ink,
            new RectangleF(Ui.S(24), hasSubtitle ? Ui.S(7) : 0, Math.Max(1, Width - Ui.S(48)), hasSubtitle ? Ui.S(28) : Height),
            StringAlignment.Near, StringAlignment.Center);
        if (hasSubtitle) {
            Ui.Text(g, Sub, Ui.F(9f), Ui.Muted,
                new RectangleF(Ui.S(24), Ui.S(36), Math.Max(1, Width - Ui.S(48)), Ui.S(19)), StringAlignment.Near, StringAlignment.Center);
        }
    }
}

public sealed class InfoBanner : Control {
    public string Message = "";
    public IconKind Icon = IconKind.Spark;

    public InfoBanner() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        Ui.FillRound(g, rect, Ui.S(10), Ui.Content);
        Ui.StrokeRound(g, rect, Ui.S(10), Ui.Line, 1f);
        Ui.DrawIcon(g, Icon, new RectangleF(Ui.S(14), Height / 2f - Ui.S(8), Ui.S(16), Ui.S(16)), Ui.Indigo);
        TextRenderer.DrawText(g, Message, Ui.F(8.8f), new Rectangle(Ui.S(40), 0, Width - Ui.S(54), Height),
            Ui.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
    }
}

public sealed class Divider : Control {
    public Divider() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
        Height = 1;
    }

    protected override void OnPaint(PaintEventArgs e) {
        using (var pen = new Pen(Ui.Line, 1f)) e.Graphics.DrawLine(pen, 0, 0, Width, 0);
    }
}
