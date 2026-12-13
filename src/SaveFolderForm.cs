using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

sealed class SaveFolderForm : Form {
    public SaveFolderForm(string minutesDirectory, string recordingDirectory, Func<string, string, bool> apply) {
        Text = "设置会议保存目录";
        Font = Ui.F(9.5f);
        BackColor = Ui.Card;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new Size(Ui.S(490), Ui.S(282));

        int margin = Ui.S(20);
        int width = ClientSize.Width - margin * 2;
        var heading = new DialogHeader { Title = "会议保存目录" };
        heading.SetBounds(0, 0, ClientSize.Width, Ui.S(55));
        var message = new Label {
            Text = "纪要和逐字稿自动保存。开启「保存原声」时，录音保存到录音目录。",
            ForeColor = Ui.Body
        };
        message.SetBounds(margin, Ui.S(68), width, Ui.S(36));
        Controls.AddRange(new Control[] { heading, message });
        var minutes = AddDirectoryRow("纪要目录", minutesDirectory, margin, Ui.S(111), width);
        var recording = AddDirectoryRow("录音目录", recordingDirectory, margin, Ui.S(170), width);

        var confirm = new FlatButton("使用以上目录", FlatButton.Kind.Primary);
        confirm.SetBounds(ClientSize.Width - margin - Ui.S(131), Ui.S(229), Ui.S(131), Ui.S(37));
        confirm.Click += delegate {
            if (apply(minutes.Text, recording.Text)) DialogResult = DialogResult.OK;
        };
        Controls.Add(confirm);
        AcceptButton = confirm;
        ActiveControl = confirm;
    }

    TextBox AddDirectoryRow(string title, string directory, int x, int y, int width) {
        var label = new Label { Text = title, ForeColor = Ui.Ink };
        label.SetBounds(x, y, width, Ui.S(20));
        var path = new TextBox { ReadOnly = true, BackColor = Ui.Content, ForeColor = Ui.Ink, Text = directory };
        path.AccessibleName = title;
        path.SetBounds(x, y + Ui.S(22), width - Ui.S(98), Ui.S(27));
        var choose = new FlatButton("更改…", FlatButton.Kind.Secondary) { AccessibleName = "更改" + title };
        choose.SetBounds(x + width - Ui.S(88), path.Top, Ui.S(88), Ui.S(27));
        choose.Click += delegate {
            string selected = ChooseDirectory(this, path.Text, title);
            if (selected != null) path.Text = selected;
        };
        Controls.AddRange(new Control[] { label, path, choose });
        return path;
    }

    internal static string ChooseDirectory(IWin32Window owner, string current, string title) {
        using (var picker = new FolderBrowserDialog {
            Description = "选择" + title,
            SelectedPath = Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ShowNewFolderButton = true
        }) {
            return picker.ShowDialog(owner) == DialogResult.OK ? picker.SelectedPath : null;
        }
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }
}
