using System;
using System.Drawing;
using System.Windows.Forms;

sealed class SoundTestForm : Form {
    readonly Label heading = new Label();
    readonly TextBox detail = new TextBox();
    readonly LevelMeter meter = new LevelMeter();
    readonly FlatButton action = new FlatButton("取消", FlatButton.Kind.Primary);
    readonly Action stop;
    bool running;

    public SoundTestForm(string source, Action stop) {
        this.stop = stop;
        Text = "声音测试";
        Font = Ui.F(10f);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new Size(Ui.S(420), Ui.S(254));

        int margin = Ui.S(20);
        int width = ClientSize.Width - 2 * margin;
        heading.Font = Ui.F(13f, FontStyle.Bold);
        heading.TextAlign = ContentAlignment.MiddleLeft;
        heading.SetBounds(margin, Ui.S(14), width, Ui.S(29));

        detail.Multiline = detail.ReadOnly = detail.WordWrap = true;
        detail.ScrollBars = ScrollBars.Vertical;
        detail.BorderStyle = BorderStyle.None;
        detail.TabStop = false;
        detail.AccessibleName = "声音测试提示";
        detail.SetBounds(margin, Ui.S(54), width, Ui.S(81));

        meter.AccessibleName = "会议声音波形";
        meter.SetBounds(margin, Ui.S(141), width, Ui.S(43));

        var divider = new Divider();
        divider.SetBounds(margin, Ui.S(196), width, 1);
        action.SetBounds(ClientSize.Width - margin - Ui.S(104), Ui.S(207), Ui.S(104), Ui.S(34));
        action.Click += delegate { if (running) this.stop(); else Close(); };
        CancelButton = action;

        Controls.AddRange(new Control[] { heading, detail, meter, divider, action });
        SetMessage("正在连接音源", "正在查找" + source + "客户端…");
        ApplyAppearance();
    }

    public void StartListening(string source) {
        running = true;
        action.Text = "停止测试";
        SetMessage("声音测试中", "请播放" + source + "的会议声音，观察下方波形是否有变化。");
    }

    public void StopListening() {
        action.Enabled = false;
        SetMessage("正在停止测试", "正在结束声音采集…");
    }

    public void ShowResult(string title, string message) {
        running = false;
        action.Text = "关闭";
        action.Enabled = true;
        SetMessage(title, message);
    }

    public void PushLevel(float level) { meter.Push(level); }

    void SetMessage(string title, string message) {
        heading.Text = title;
        detail.Text = message;
        detail.Select(0, 0);
        detail.ScrollToCaret();
    }

    public void ApplyAppearance() {
        BackColor = action.BackColor = detail.BackColor = Ui.Card;
        heading.ForeColor = Ui.Ink;
        detail.ForeColor = Ui.Body;
        meter.BackColor = Ui.Content;
        if (IsHandleCreated) Ui.ApplyTitleBar(Handle);
        Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }
}
