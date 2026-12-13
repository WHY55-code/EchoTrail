using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

public sealed class ApiProfilesForm : Form {
    public AppSettings Settings { get; private set; }

    readonly Panel cards = new Panel { AutoScroll = true, BackColor = Ui.Card };
    readonly Dropdown minutesApi = new Dropdown("选择纪要生成 API");
    readonly Label imageStatus = new Label { AutoEllipsis = true };
    readonly FlatButton testImage = new FlatButton("检测图片", FlatButton.Kind.Secondary);
    CancellationTokenSource imageCheck;
    readonly Dropdown screenApi = new Dropdown("选择默认截屏 API");
    readonly ToolTip toolTip = new ToolTip();
    readonly FlatButton add = new FlatButton("新增配置", FlatButton.Kind.Secondary);
    readonly FlatButton save = new FlatButton("保存", FlatButton.Kind.Primary);
    readonly FlatButton cancel = new FlatButton("取消", FlatButton.Kind.Ghost);

    public ApiProfilesForm(AppSettings current) {
        Settings = current.Copy();
        Text = "设置 · API 配置";
        Font = Ui.F(9f);
        BackColor = Ui.Card;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        var workArea = Screen.PrimaryScreen.WorkingArea;
        int width = Math.Min(Ui.S(650), workArea.Width - 24);
        int height = Settings.ApiProfiles.Count > 2 ? 537 : 455;
        ClientSize = new Size(width, Math.Min(Ui.S(height), workArea.Height - 56));

        var header = new DialogHeader {
            Title = "API 配置",
            Sub = "分别选择纪要生成和截屏识别的模型"
        };
        header.SetBounds(0, 0, ClientSize.Width, Ui.S(64));

        int columnWidth = (ClientSize.Width - Ui.S(62)) / 2;
        int rightColumn = Ui.S(38) + columnWidth;
        var minutesLabel = MakeLabel("纪要使用", 10f, Ui.Ink, true);
        minutesLabel.SetBounds(Ui.S(24), Ui.S(80), columnWidth, Ui.S(22));
        minutesApi.AccessibleName = "纪要使用 API";
        minutesApi.SetBounds(Ui.S(24), Ui.S(106), columnWidth, Ui.S(34));
        minutesApi.SelectionChanged += delegate {
            var profile = minutesApi.SelectedValue as ApiProfile;
            if (profile == null) return;
            Settings.ActiveApiProfileId = profile.Id;
            ReloadProfiles();
        };

        var screenLabel = MakeLabel("识屏使用", 10f, Ui.Ink, true);
        screenLabel.SetBounds(rightColumn, Ui.S(80), columnWidth, Ui.S(22));
        screenApi.AccessibleName = "识屏使用 API";
        screenApi.SetBounds(rightColumn, Ui.S(106), columnWidth, Ui.S(34));
        screenApi.SelectionChanged += delegate {
            var profile = screenApi.SelectedValue as ApiProfile;
            Settings.ScreenApiProfileId = profile == null ? "" : profile.Id;
            ReloadProfileCards();
            CheckImage();
        };
        testImage.SetBounds(rightColumn, Ui.S(150), Ui.S(83), Ui.S(30));
        imageStatus.TextAlign = ContentAlignment.MiddleLeft;
        imageStatus.SetBounds(testImage.Right + Ui.S(9), testImage.Top, Math.Max(1, columnWidth - Ui.S(92)), testImage.Height);
        testImage.Click += delegate { CheckImage(); };

        var sectionDivider = new Divider();
        sectionDivider.SetBounds(Ui.S(24), Ui.S(193), ClientSize.Width - Ui.S(48), 1);
        var heading = MakeLabel("已保存的配置", 11f, Ui.Ink, true);
        heading.SetBounds(Ui.S(24), Ui.S(204), Ui.S(180), Ui.S(36));
        add.SetBounds(ClientSize.Width - Ui.S(136), Ui.S(204), Ui.S(112), Ui.S(36));
        add.Click += delegate { EditProfile(null); };

        int footerTop = ClientSize.Height - Ui.S(68);
        cards.SetBounds(Ui.S(24), Ui.S(250), ClientSize.Width - Ui.S(48), Math.Max(Ui.S(40), footerTop - Ui.S(262)));
        var divider = new Divider();
        divider.SetBounds(Ui.S(24), footerTop, ClientSize.Width - Ui.S(48), 1);

        cancel.SetBounds(ClientSize.Width - Ui.S(218), footerTop + Ui.S(14), Ui.S(80), Ui.S(40));
        save.SetBounds(ClientSize.Width - Ui.S(128), footerTop + Ui.S(14), Ui.S(104), Ui.S(40));
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
        save.Click += delegate {
            try {
                SettingsStore.Save(Settings);
                DialogResult = DialogResult.OK;
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message, "保存 API 配置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        CancelButton = cancel;
        Controls.AddRange(new Control[] { header, minutesLabel, minutesApi, screenLabel, screenApi, imageStatus, testImage, sectionDivider, heading, add, cards, divider, cancel, save });
        ReloadProfiles();
        SetImageStatus(screenApi.SelectedValue == null ? "选择配置后自动检测" : "点击检测验证图片输入", Ui.Muted);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }

    static Label MakeLabel(string text, float size, Color color, bool bold = false) {
        return new Label {
            Text = text, Font = Ui.F(size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color, BackColor = Color.Transparent,
            AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
        };
    }

    void ReloadProfiles(string focusId = null) {
        var configured = Settings.ApiProfiles.FindAll(profile => profile.IsConfigured);
        minutesApi.SetOptions(configured, profile => profile.Name);
        minutesApi.SelectedValue = Settings.ActiveApiProfile;
        minutesApi.Enabled = configured.Count > 0;
        var screenProfile = configured.Find(profile => profile.Id == Settings.ScreenApiProfileId);
        configured.Insert(0, null);
        screenApi.SetOptions(configured, profile => profile == null ? "截图时选择" : profile.Name);
        screenApi.SelectedValue = screenProfile;
        testImage.Enabled = screenProfile != null && imageCheck == null;
        ReloadProfileCards(focusId);
    }

    void ReloadProfileCards(string focusId = null) {
        int scrollY = -cards.AutoScrollPosition.Y;
        cards.SuspendLayout();
        cards.AutoScrollPosition = Point.Empty;
        while (cards.Controls.Count > 0) cards.Controls[0].Dispose();
        Card target = null;
        int gap = Ui.S(5);
        int cardHeight = Ui.S(64);
        int rowCount = Settings.ApiProfiles.Count;
        int scrollbar = rowCount * cardHeight + Math.Max(0, rowCount - 1) * gap > cards.Height
            ? SystemInformation.VerticalScrollBarWidth : 0;
        int width = cards.Width - scrollbar;
        if (Settings.ApiProfiles.Count == 0) {
            var empty = new Card { Radius = Ui.S(7), Shadow = false };
            empty.SetBounds(0, 0, cards.Width - SystemInformation.VerticalScrollBarWidth, Ui.S(100));
            var title = MakeLabel("还没有 API 配置", 11f, Ui.Ink, true);
            title.SetBounds(Ui.S(16), Ui.S(19), empty.Width - Ui.S(32), Ui.S(24));
            var hint = MakeLabel("点击「新增配置」添加 API 地址、Key 和模型。", 9f, Ui.Muted);
            hint.SetBounds(Ui.S(16), Ui.S(49), empty.Width - Ui.S(32), Ui.S(22));
            empty.Controls.AddRange(new Control[] { title, hint });
            cards.Controls.Add(empty);
        } else {
            for (int i = 0; i < Settings.ApiProfiles.Count; i++) {
                var profile = Settings.ApiProfiles[i];
                var card = CreateProfileCard(profile, width, cardHeight);
                card.Location = new Point(0, i * (cardHeight + gap));
                cards.Controls.Add(card);
                if (profile.Id == focusId) target = card;
            }
        }
        cards.ResumeLayout(true);
        cards.AutoScrollPosition = new Point(0, scrollY);
        if (target != null) cards.ScrollControlIntoView(target);
    }

    void SetImageStatus(string text, Color color) {
        imageStatus.Text = text;
        imageStatus.ForeColor = color;
        toolTip.SetToolTip(imageStatus, text);
    }

    async void CheckImage() {
        if (imageCheck != null) imageCheck.Cancel();
        var profile = screenApi.SelectedValue as ApiProfile;
        testImage.Enabled = false;
        if (profile == null) {
            imageCheck = null;
            SetImageStatus("选择配置后自动检测", Ui.Muted);
            return;
        }

        using (var check = new CancellationTokenSource(TimeSpan.FromSeconds(25))) {
            imageCheck = check;
            SetImageStatus("正在检测图片输入…", Ui.Muted);
            try {
                string code = new Random().Next(100000, 1000000).ToString();
                using (var client = new MinutesApi(profile.BaseUrl, profile.Key, profile.Model)) {
                    string result = await client.ReadImageTestAsync(CreateTestImage(code), check.Token);
                    if (IsDisposed || imageCheck != check) return;
                    if (Regex.IsMatch(result, @"(?<![0-9])" + code + @"(?![0-9])"))
                        SetImageStatus("已验证支持图片输入", Ui.GreenText);
                    else
                        SetImageStatus("未能识别测试图，图片输入待确认", Ui.AmberText);
                }
            } catch (Exception ex) {
                if (IsDisposed || imageCheck != check) return;
                SetImageStatus(check.IsCancellationRequested ? "检测超时，可重试" : "检测未通过 · " + ex.Message, Ui.AmberText);
            } finally {
                if (!IsDisposed && imageCheck == check) {
                    imageCheck = null;
                    testImage.Enabled = screenApi.SelectedValue != null;
                }
            }
        }
    }

    static byte[] CreateTestImage(string code) {
        using (var picture = new Bitmap(400, 180))
        using (var graphics = Graphics.FromImage(picture))
        using (var font = new Font("Arial", 64, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var data = new MemoryStream()) {
            graphics.Clear(Color.White);
            Ui.Text(graphics, code, font, Color.Black, new RectangleF(0, 0, picture.Width, picture.Height),
                StringAlignment.Center, StringAlignment.Center);
            picture.Save(data, ImageFormat.Jpeg);
            return data.ToArray();
        }
    }

    Card CreateProfileCard(ApiProfile profile, int width, int height) {
        bool usedForMinutes = profile.Id == Settings.ActiveApiProfileId;
        bool usedForScreen = profile.IsConfigured && profile.Id == Settings.ScreenApiProfileId;
        var card = new Card { Size = new Size(width, height), Radius = Ui.S(7), Shadow = false };
        if (usedForMinutes || usedForScreen) card.BorderColor = Ui.Indigo;

        int inset = Ui.S(12);
        int actions = width - inset - Ui.S(126);
        int textWidth = actions - inset - Ui.S(8);
        string name = string.IsNullOrWhiteSpace(profile.Name) ? "未命名配置" : profile.Name;
        var title = MakeLabel(name, 10.5f, Ui.Ink, true);
        title.SetBounds(inset, Ui.S(7), textWidth, Ui.S(24));
        toolTip.SetToolTip(title, name);
        card.Controls.Add(title);
        if (usedForMinutes || usedForScreen) {
            string roles = usedForMinutes && usedForScreen ? "纪要使用 · 识屏使用"
                : usedForMinutes ? "纪要使用" : "识屏使用";
            var current = MakeLabel(roles, 8.5f, Ui.Indigo, true);
            int roleWidth = Ui.S(usedForMinutes && usedForScreen ? 127 : 64);
            current.TextAlign = ContentAlignment.MiddleRight;
            current.SetBounds(actions - Ui.S(8) - roleWidth, Ui.S(8), roleWidth, Ui.S(22));
            title.Width = Math.Max(1, current.Left - inset - Ui.S(6));
            card.Controls.Add(current);
        }

        string model = string.IsNullOrWhiteSpace(profile.Model) ? "未设置模型" : profile.Model;
        string details = string.IsNullOrWhiteSpace(profile.BaseUrl) ? model : model + "  ·  " + profile.BaseUrl;
        var description = MakeLabel(details, 8.8f, Ui.Muted);
        description.SetBounds(inset, Ui.S(33), textWidth, Ui.S(21));
        toolTip.SetToolTip(description, details);

        var edit = new FlatButton("编辑", FlatButton.Kind.Secondary) { AccessibleName = "编辑 " + name, BoldText = false };
        edit.SetBounds(actions, Ui.S(16), Ui.S(60), Ui.S(29));
        edit.Click += delegate { EditProfile(profile); };
        var remove = new FlatButton("删除", FlatButton.Kind.Ghost) { AccessibleName = "删除 " + name, BoldText = false };
        remove.SetBounds(edit.Right + Ui.S(6), edit.Top, edit.Width, edit.Height);
        remove.Click += delegate { RemoveProfile(profile); };
        card.Controls.AddRange(new Control[] { description, edit, remove });
        return card;
    }

    void EditProfile(ApiProfile profile) {
        var current = profile ?? new ApiProfile();
        using (var editor = new SettingsForm(current, profile == null,
                name => Settings.ApiProfiles.Exists(other => other.Id != current.Id
                    && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))) {
            if (editor.ShowDialog(this) != DialogResult.OK) return;
            var updated = editor.Profile;
            if (profile == null) Settings.ApiProfiles.Add(updated);
            else Settings.ApiProfiles[Settings.ApiProfiles.IndexOf(profile)] = updated;
            if (Settings.ActiveApiProfile == null) Settings.ActiveApiProfileId = updated.Id;
            ReloadProfiles(updated.Id);
            if (updated.Id == Settings.ScreenApiProfileId) CheckImage();
        }
    }

    void RemoveProfile(ApiProfile profile) {
        if (MessageBox.Show(this, "删除「" + profile.Name + "」？", "API 配置",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Settings.ApiProfiles.Remove(profile);
        bool wasScreen = Settings.ScreenApiProfileId == profile.Id;
        if (wasScreen) Settings.ScreenApiProfileId = "";
        if (Settings.ActiveApiProfileId == profile.Id) {
            Settings.ActiveApiProfileId = Settings.ApiProfiles.Count == 0 ? "" : Settings.ApiProfiles[0].Id;
        }
        ReloadProfiles();
        if (wasScreen) CheckImage();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            if (imageCheck != null) imageCheck.Cancel();
            toolTip.Dispose();
        }
        base.Dispose(disposing);
    }
}
