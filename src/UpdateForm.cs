using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class MainForm {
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
        header.CheckUpdate.Click += delegate {
            manual = true;
            scheduled = false;
            if (UpdateBusy) {
                scheduled = true;
                header.CheckUpdate.Text = "等待空闲";
                header.ShowUpdateDialog(() => MessageBox.Show(this,"会议、声音测试或整理结束后将自动检查更新。","EchoTrail " + Release.Current));
            } else if (!checking && available == null) CheckRelease();
        };
        header.VocabularyClicked += delegate {
            using (var dialog = new TermForm(cfg, demoMode)) dialog.ShowDialog(this);
        };
        settingsCard.Controls.Add(daily);
    }
    void LayoutUpdateRow(int y) {
        daily.SetBounds(Ui.S(12), y, settingsCard.Width - Ui.S(24), Ui.S(28));
    }
    internal void ScheduleUpdateCheck() {
        scheduled = !cfg.DisableUpdateChecks && Release.Due(Release.CachePath,false);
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
        header.CheckUpdate.Text = "检查更新";
        header.ShowUpdateDialog(() => ShowRelease(release));
    }

    void ShowRelease(Release release) {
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
        header.CheckUpdate.Enabled = false;
        header.CheckUpdate.Text = "检查中…";
        try {
            var result = await Release.Latest();
            if (IsDisposed || closing || (!manual && cfg.DisableUpdateChecks)) return;
            available = result.Target > Release.Current ? result : null;
            if (manual && available == null && !UpdateBusy) {
                string info = result.Target == Release.Current ? "当前已是最新正式版。" :
                    "当前版本 "+Release.Current+" 高于线上正式版 "+result.Target+"，无需更新。";
                header.ShowUpdateDialog(() => MessageBox.Show(this,info,"EchoTrail " + Release.Current));
            }
        } catch (Exception ex) {
            AppLog.Warn("检查更新失败",ex);
            if (manual && !IsDisposed && !UpdateBusy)
                header.ShowUpdateDialog(() => MessageBox.Show(this,Release.Unavailable,"检查更新失败"));
        } finally {
            checking = false;
            if (available == null) manual = false;
            if (!IsDisposed) {
                header.CheckUpdate.Enabled = true;
                header.CheckUpdate.RefreshHover();
                header.CheckUpdate.Text = available == null ? "检查更新" : "发现新版";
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
                AppLog.Warn("准备更新失败",ex);
                string reason = ex is System.Net.Http.HttpRequestException || ex is OperationCanceledException
                    ? "暂时无法下载更新，请检查网络连接或稍后重试。" : ex.Message;
                MessageBox.Show(this,reason,"更新失败，原版本未更改");
                apply.Enabled=later.Enabled=true;
                apply.Text="重试安装";
            }
        };
    }
}
