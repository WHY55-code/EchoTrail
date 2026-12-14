using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class MainForm {
    readonly FlatButton checkUpdate = new FlatButton("检查更新", FlatButton.Kind.Secondary);
    readonly CheckBox daily = new CheckBox();
    bool scheduled, checking, manual;
    Release available;

    void BuildUpdateRow() {
        daily.Text = "每天首次启动检查更新";
        daily.Font = Ui.F(9,FontStyle.Regular);
        daily.ForeColor = Ui.Body;
        daily.BackColor = Ui.Card;
        daily.Checked = !cfg.DisableUpdateChecks;
        daily.CheckedChanged += delegate {
            if (daily.Checked == !cfg.DisableUpdateChecks) return;
            var copy = cfg.Copy();
            copy.DisableUpdateChecks = !daily.Checked;
            try {
                SettingsStore.Save(copy);
                cfg.DisableUpdateChecks = copy.DisableUpdateChecks;
                if (!daily.Checked) {
                    scheduled = false;
                    if (!manual) available = null;
                }
            } catch (Exception ex) {
                daily.Checked = !cfg.DisableUpdateChecks;
                MessageBox.Show(this,ex.Message);
            }
        };
        checkUpdate.Click += delegate {
            manual = true;
            scheduled = false;
            if (UpdateBusy) {
                scheduled = true;
                checkUpdate.Text = "等待空闲";
                MessageBox.Show(this,"会议、声音测试或整理结束后将自动检查更新。","EchoTrail " + Release.Current);
            } else if (!checking && available == null) CheckRelease();
        };
        settingsCard.Controls.AddRange(new Control[]{daily,checkUpdate});
    }
    void LayoutUpdateRow(int y) {
        checkUpdate.SetBounds(settingsCard.Width-Ui.S(113),y,Ui.S(101),Ui.S(28));
        daily.SetBounds(Ui.S(12),y,checkUpdate.Left-Ui.S(16),Ui.S(28));
    }
    internal void ScheduleUpdateCheck() {
        if (cfg.DisableUpdateChecks) return;
        try {
            string file = Path.Combine(SettingsStore.Folder,"last-update-check.txt");
            string today = DateTime.Today.ToString("yyyy-MM-dd");
            scheduled = !File.Exists(file) || File.ReadAllText(file) != today;
        } catch (Exception ex) { AppLog.Warn("读取更新日期失败",ex); scheduled = true; }
    }
    bool UpdateBusy {
        get { return closing || recording || testing || connecting || analyzingScreen || HasUnfinishedMinutes() || summaryBatchInFlight > 0; }
    }
    void PollUpdate() {
        if (checking || (!scheduled && available == null) || UpdateBusy || !Enabled || ActiveForm != this) return;
        if (available == null) { CheckRelease(); return; }
        var release = available;
        available = null;
        manual = false;
        scheduled = false;
        checkUpdate.Text = "检查更新";
        using (var dialog = new UpdateForm(release)) {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try {
                if (dirty) AutoSave();
                if (dirty || UpdateBusy) throw new IOException("请先保存纪要并等待会议处理结束，再安装更新。");
                release.Install(dialog.Helper);
                Close();
            } catch (Exception ex) { MessageBox.Show(this,ex.Message,"无法安装更新"); }
        }
    }
    async void CheckRelease() {
        scheduled = false;
        checking = true;
        checkUpdate.Enabled = false;
        checkUpdate.Text = "检查中…";
        try {
            try {
                Directory.CreateDirectory(SettingsStore.Folder);
                File.WriteAllText(Path.Combine(SettingsStore.Folder,"last-update-check.txt"),DateTime.Today.ToString("yyyy-MM-dd"));
            } catch (Exception ex) { AppLog.Warn("记录更新日期失败",ex); }
            var result = await Release.Latest();
            if (IsDisposed || closing || (!manual && cfg.DisableUpdateChecks)) return;
            available = result;
            if (manual && result == null && !UpdateBusy)
                MessageBox.Show(this,"当前已是最新正式版。","EchoTrail " + Release.Current);
        } catch (Exception ex) {
            AppLog.Warn("检查更新失败",ex);
            if (manual && !IsDisposed && !UpdateBusy) MessageBox.Show(this,ex.Message,"检查更新失败");
        } finally {
            checking = false;
            if (available == null) manual = false;
            if (!IsDisposed) {
                checkUpdate.Enabled = true;
                checkUpdate.Text = available == null ? "检查更新" : "发现新版";
            }
        }
    }
}

sealed class UpdateForm : Form {
    internal string Helper;
    bool downloading;
    public UpdateForm(Release release) {
        Text = "EchoTrail  " + Release.Current + "  →  " + release.Target;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Ui.S(468),Ui.S(350));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        BackColor = Ui.Card;
        Font = Ui.F(10,FontStyle.Regular);
        var notes = new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
            BackColor=Ui.Content,ForeColor=Ui.Ink,Text=(release.body ?? "暂无更新说明").Replace("\r\n","\n").Replace("\n","\r\n") };
        var progress = new ProgressBar();
        var later = new FlatButton("稍后",FlatButton.Kind.Secondary);
        var apply = new FlatButton("下载、安装并重启",FlatButton.Kind.Secondary);
        notes.SetBounds(Ui.S(18),Ui.S(18),Ui.S(432),Ui.S(232));
        progress.SetBounds(Ui.S(18),Ui.S(266),Ui.S(432),Ui.S(8));
        later.SetBounds(Ui.S(165),Ui.S(294),Ui.S(90),Ui.S(36));
        apply.SetBounds(Ui.S(265),Ui.S(294),Ui.S(185),Ui.S(36));
        Controls.AddRange(new Control[]{notes,progress,later,apply});
        later.Click += delegate { Close(); };
        FormClosing += delegate(object sender,FormClosingEventArgs e) { if (downloading) e.Cancel=true; };
        apply.Click += async delegate {
            downloading=true;
            apply.Enabled=later.Enabled=false;
            apply.Text="正在下载…";
            try {
                Helper = await release.Prepare(new Progress<int>(p => {
                    if (!downloading) return;
                    progress.Value=p;
                    apply.Text="正在下载 " + p + "%";
                }));
                downloading=false;
                DialogResult=DialogResult.OK;
            } catch (Exception ex) {
                downloading=false;
                MessageBox.Show(this,ex.Message,"更新失败，原版本未更改");
                apply.Enabled=later.Enabled=true;
                apply.Text="重试安装";
            }
        };
    }
}
