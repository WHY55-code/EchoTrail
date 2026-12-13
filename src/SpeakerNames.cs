using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

sealed class TranscriptLine {
    static readonly Regex SentenceEnding = new Regex(@"[。！？!?；;.…][”’」』）》】""')\]]*$");
    public string Stamp, Source, Text;
    public int LabelStart, LabelLength;
    public TimeSpan? End;
    public string SpeakerId { get { return SpeakerNames.IdFrom(Source); } }

    public bool CanContinue(string source, TimeSpan start) {
        if (!End.HasValue || Source != source || Source.EndsWith("多人发言", StringComparison.Ordinal)
            || SentenceEnding.IsMatch(Text)) return false;
        double gap = (start - End.Value).TotalSeconds;
        return gap >= -0.15 && gap <= 1.0;
    }

    public static string Continuation(string previous, string text) {
        if (previous.Length == 0 || text.Length == 0) return text;
        char last = previous[previous.Length - 1];
        char first = text[0];
        return last <= 0x024F && first <= 0x024F && char.IsLetterOrDigit(first)
            && (char.IsLetterOrDigit(last) || ",:;".IndexOf(last) >= 0) ? " " + text : text;
    }
}

sealed class SpeakerNames {
    static readonly Regex Speaker = new Regex(@"发言人 [1-9][0-9]{0,3}(?![0-9])");
    static readonly Regex Candidate = new Regex(@"^[\p{L}\p{Nd}·]{1,16}$");
    readonly Dictionary<string, string> manual = new Dictionary<string, string>();
    readonly Dictionary<string, string> inferred = new Dictionary<string, string>();

    public static string IdFrom(string source) {
        var match = Speaker.Match(source ?? "");
        return match.Success ? match.Value : null;
    }

    public void Clear() { manual.Clear(); inferred.Clear(); }
    public Dictionary<string, string> Confirmed() { return new Dictionary<string, string>(manual); }

    public string EditName(string id) {
        string name;
        if (manual.TryGetValue(id, out name) || inferred.TryGetValue(id, out name)) return name;
        return id;
    }

    public string Display(string id) {
        string name;
        if (manual.TryGetValue(id, out name)) return name;
        if (inferred.TryGetValue(id, out name)) return name + "（推测）";
        return id;
    }

    public void Rename(string id, string name) {
        manual[id] = string.IsNullOrWhiteSpace(name) ? id : name.Trim();
        inferred.Remove(id);
    }

    public bool Suggest(string id, string name, string stamp, ISet<string> seenSpeakers, string evidence) {
        if (!seenSpeakers.Contains(id) || manual.ContainsKey(id) || !Candidate.IsMatch(name)
            || name == "未知" || name == "某人" || name == "发言人") return false;
        bool grounded = false;
        foreach (var line in evidence.Split('\n')) {
            if (!line.StartsWith("[" + stamp + " ", StringComparison.Ordinal)) continue;
            int end = line.IndexOf(']');
            if (end >= 0 && line.IndexOf(name, end + 1, StringComparison.Ordinal) >= 0) {
                grounded = true;
                break;
            }
        }
        if (!grounded) return false;
        string previous;
        if (inferred.TryGetValue(id, out previous)) return false;
        inferred.Add(id, name);
        return true;
    }

    public string FormatSummary(string text) {
        return Regex.Replace(text ?? "", @"\[?(发言人 [1-9][0-9]{0,3})(?![0-9])\]?",
            match => Display(match.Groups[1].Value));
    }
}

sealed class SpeakerNameDialog : Form {
    readonly TextField input = new TextField();
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }

    public string SpeakerName { get { return input.Text.Trim(); } }

    public SpeakerNameDialog(string id, string current) {
        AutoScaleMode = AutoScaleMode.None;
        Text = "修改 " + id + " 的名字";
        Font = Ui.F(9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MaximizeBox = MinimizeBox = false;
        BackColor = Ui.Page;
        ClientSize = new Size(Ui.S(350), Ui.S(145));
        var label = new Label { Text = "发言人名字 · 留空恢复编号", ForeColor = Ui.Body };
        label.SetBounds(Ui.S(18), Ui.S(15), Ui.S(315), Ui.S(20));
        input.SetBounds(Ui.S(18), Ui.S(41), Ui.S(314), Ui.S(38));
        input.Box.MaxLength = 24;
        input.Text = current == id ? "" : current;
        var save = new FlatButton("保存", FlatButton.Kind.Primary);
        save.SetBounds(Ui.S(242), Ui.S(94), Ui.S(90), Ui.S(34));
        save.Click += delegate { DialogResult = DialogResult.OK; };
        var cancel = new FlatButton("取消", FlatButton.Kind.Ghost);
        cancel.SetBounds(Ui.S(154), Ui.S(94), Ui.S(78), Ui.S(34));
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
        AcceptButton = save;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { label, input, save, cancel });
        Shown += delegate { input.Box.Focus(); input.Box.SelectAll(); };
    }
}
