using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class TermLibrary {
    internal static readonly string[] Names = { "人工智能", "计算机", "金融" };

    static readonly char[] Separators = "\r\n\t,，、;；".ToCharArray();

    internal static readonly string[] Layouts = Load();
    internal static readonly string[][] Defaults = Layouts.Select(layout => Parse(layout).ToArray()).ToArray();

    static string[] Load() {
        using (var reader = new StreamReader(typeof(TermLibrary).Assembly.GetManifestResourceStream("terms.txt"))) {
            var sections = Regex.Split(reader.ReadToEnd(), @"(?m)^\[[^\r\n]+\]\s*");
            return Names.Select((name, index) => sections[index + 1].Trim().Replace("\r", "")).ToArray();
        }
    }

    internal static IEnumerable<string> Parse(string text) {
        foreach (var raw in text.Split(Separators, StringSplitOptions.RemoveEmptyEntries)) {
            var word = Regex.Replace(raw.Trim(), @"\s+", " ");
            if (word.Length > 0) yield return word;
        }
    }

    internal static string Key(string word) {
        return word.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
    }

    internal static string[] Words(AppSettings settings, int index) {
        var edits = settings.TermOverrides;
        return edits == null || index >= edits.Length || edits[index] == null
            ? Defaults[index] : Parse(edits[index]).ToArray();
    }

    internal static string Display(AppSettings settings, int index) {
        var edits = settings.TermOverrides;
        var template = Layouts[index];
        if (edits == null || index >= edits.Length || edits[index] == null) return template;
        string saved = edits[index].Replace("\r", "");
        if (settings.GroupedTerms) return saved;

        // Older clients saved one term per line. Keep deletions and custom terms.
        var words = Parse(saved).ToArray();
        var remaining = new HashSet<string>(words);
        if (index == 1 && remaining.Contains("environment"))
            template = template.Replace("配置文件、YAML", "配置文件、YAML、environment");
        var grouped = Format(template, remaining.Remove);
        return (grouped + "\n" + string.Join("\n", words.Where(remaining.Contains))).Trim();
    }

    internal static string Format(string text, Func<string, bool> include) {
        var lines = new List<string>();
        foreach (var line in text.Split('\n')) {
            var row = Parse(line).Where(include).ToArray();
            if (row.Length > 0) lines.Add(string.Join("、", row));
            else if (line.Trim().Length == 0 && lines.Count > 0 && lines.Last() != "") lines.Add("");
        }
        return string.Join("\n", lines).Trim();
    }

    internal static string Hints(AppSettings settings, string current, string evidence) {
        if (settings.EnabledTerms == 0) return current;
        var search = new TermSearch(evidence, current);
        for (int i = 0; i < Names.Length; i++) {
            if ((settings.EnabledTerms & (1 << i)) != 0)
                search.AddPack(Words(settings, i), Defaults[i]);
        }
        var seen = new HashSet<string>();
        var result = new List<string>();
        int length = 0;
        foreach (var word in search.Candidates().Concat(Parse(current ?? ""))) {
            if (!seen.Add(Key(word)) || length + word.Length > 800) continue;
            result.Add(word);
            length += word.Length + 1;
        }
        return string.Join("、", result);
    }
}

internal sealed class TermForm : Form {
    readonly CheckBox[] enabled = new CheckBox[TermLibrary.Names.Length];
    readonly TextBox[] editors = new TextBox[TermLibrary.Names.Length];
    readonly Panel list = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
    readonly FlatButton[] toggles = new FlatButton[TermLibrary.Names.Length];
    readonly Label[] counts = new Label[TermLibrary.Names.Length];
    int expanded = -1;
    readonly Label feedback = new Label();
    readonly AppSettings settings;
    readonly bool demo;
    readonly HashSet<string>[] initial = new HashSet<string>[TermLibrary.Names.Length];

    internal TermForm(AppSettings settings, bool demo) {
        this.settings = settings;
        this.demo = demo;
        Text = "术语库";
        Font = Ui.F(9.5f);
        BackColor = Ui.Card;
        ForeColor = Ui.Ink;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        Padding = new Padding(Ui.S(18), Ui.S(8), Ui.S(18), Ui.S(12));
        ClientSize = new Size(Ui.S(530), DialogHeight());
        MinimumSize = SizeFromClientSize(new Size(Ui.S(430), Ui.S(248)));
        for (int i = 0; i < editors.Length; i++) {
            int index = i;
            var words = TermLibrary.Words(settings, i);
            initial[i] = new HashSet<string>(words.Select(TermLibrary.Key));
            enabled[i] = new CheckBox {
                Text = TermLibrary.Names[i], AutoSize = true, Font = Ui.F(10f, FontStyle.Bold),
                Anchor = AnchorStyles.Left, Checked = (settings.EnabledTerms & (1 << i)) != 0
            };
            editors[i] = new TextBox {
                Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                AccessibleName = TermLibrary.Names[i] + "词表", Dock = DockStyle.Top,
                BackColor = Ui.Content, ForeColor = Ui.Ink, MaxLength = 0,
                Text = TermLibrary.Display(settings, i).Replace("\n", Environment.NewLine)
            };
            counts[i] = new Label {
                ForeColor = Ui.Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight
            };
            toggles[i] = new FlatButton("展开", FlatButton.Kind.Ghost) {
                Icon = IconKind.ChevronDown, Size = new Size(Ui.S(80), Ui.S(34)),
                Anchor = AnchorStyles.Right, AccessibleName = "展开" + TermLibrary.Names[i]
            };
            toggles[i].Click += delegate { Toggle(index); };
            var row = new TableLayoutPanel {
                Dock = DockStyle.Top, Height = Ui.S(52), ColumnCount = 3, RowCount = 1,
                TabIndex = i * 2, Padding = new Padding(Ui.S(5), 0, 0, 1)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(105)));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(94)));
            row.Controls.Add(enabled[i], 0, 0);
            row.Controls.Add(counts[i], 1, 0);
            row.Controls.Add(toggles[i], 2, 0);
            row.Paint += delegate(object sender, PaintEventArgs e) {
                var panel = (Panel)sender;
                using (var pen = new Pen(Ui.Line))
                    e.Graphics.DrawLine(pen, 0, panel.Height-1, panel.Width, panel.Height-1);
            };
            editors[i].Visible = false;
            editors[i].Height = Ui.S(194);
            editors[i].TabIndex = i * 2 + 1;
            list.Controls.Add(row);
            row.BringToFront();
            list.Controls.Add(editors[i]);
            editors[i].BringToFront();
            editors[i].TextChanged += delegate { Inspect(); };
            enabled[i].CheckedChanged += delegate { Inspect(); };
        }
        var messages = new Panel { Dock = DockStyle.Bottom, Height = Ui.S(50), AutoScroll = true };
        feedback.TextAlign = ContentAlignment.MiddleLeft;
        feedback.UseMnemonic = false;
        messages.Controls.Add(feedback);
        messages.SizeChanged += delegate { LayoutFeedback(messages); };
        feedback.TextChanged += delegate { LayoutFeedback(messages); };
        var actions = new FlowLayoutPanel {
            Dock = DockStyle.Bottom, Height = Ui.S(42), FlowDirection = FlowDirection.RightToLeft
        };
        var save = new FlatButton("保存", FlatButton.Kind.Primary) { Size = new Size(Ui.S(98), Ui.S(35)) };
        var cancel = new FlatButton("取消", FlatButton.Kind.Secondary) { Size = save.Size, DialogResult = DialogResult.Cancel };
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
        CancelButton = cancel;
        save.Click += delegate { SaveChanges(); };
        actions.Controls.AddRange(new Control[] { save, cancel });
        list.Resize += delegate { ResizeEditor(); };
        Controls.AddRange(new Control[] { list, messages, actions });
        Inspect();
    }

    void LayoutFeedback(Panel messages) {
        messages.AutoScrollPosition = Point.Empty;
        int width = Math.Max(1, messages.Width);
        int height = feedback.GetPreferredSize(new Size(width, 0)).Height;
        messages.Height = Math.Max(Ui.S(50), Math.Min(Ui.S(96), height + Ui.S(6)));
        if (height > messages.Height) {
            width = Math.Max(1, width - SystemInformation.VerticalScrollBarWidth);
            height = feedback.GetPreferredSize(new Size(width, 0)).Height;
        }
        feedback.Size = new Size(width, Math.Max(messages.Height, height));
    }

    int DialogHeight() {
        return Ui.S(116 + Math.Min(6, editors.Length) * 52 + (expanded >= 0 ? 194 : 0));
    }

    void ResizeEditor() {
        if (expanded >= 0)
            editors[expanded].Height = Math.Max(Ui.S(130), list.ClientSize.Height - Ui.S(52) * Math.Min(6, editors.Length) - Ui.S(4));
    }

    void Toggle(int index) {
        int previous = expanded;
        expanded = index == previous ? -1 : index;
        list.SuspendLayout();
        for (int i = 0; i < editors.Length; i++) {
            bool open = i == expanded;
            editors[i].Visible = open;
            toggles[i].Text = open ? "收起" : "展开";
            toggles[i].Icon = open ? IconKind.ChevronUp : IconKind.ChevronDown;
            toggles[i].AccessibleName = toggles[i].Text + TermLibrary.Names[i];
        }
        if (WindowState == FormWindowState.Normal && (previous < 0 || expanded < 0)) {
            var area = Screen.FromControl(this).WorkingArea;
            int height = Math.Min(DialogHeight(), area.Height - (Height - ClientSize.Height));
            if (expanded < 0 || height > ClientSize.Height) ClientSize = new Size(ClientSize.Width, height);
            if (Bottom > area.Bottom) Top = area.Bottom - Height;
        }
        ResizeEditor();
        list.ResumeLayout(true);
        list.ScrollControlIntoView(expanded >= 0 ? (Control)editors[index] : toggles[index].Parent);
    }

    string[] Inspect() {
        var edits = new string[editors.Length];
        var active = new HashSet<string>();
        var owners = new Dictionary<string, int>();
        var repeats = new List<string>();
        for (int i = 0; i < editors.Length; i++) {
            var unique = new Dictionary<string, string>();
            var layout = TermLibrary.Format(editors[i].Text, word => {
                string key = TermLibrary.Key(word);
                if (unique.ContainsKey(key)) {
                    repeats.Add(TermLibrary.Names[i] + "已经有「" + unique[key] + "」");
                    return false;
                }
                unique.Add(key, word);
                if (enabled[i].Checked) active.Add(key);
                int other;
                if (!owners.TryGetValue(key, out other)) owners[key] = i;
                else if (!initial[i].Contains(key) || !initial[other].Contains(key)) {
                    int existing = initial[i].Contains(key) ? i : other;
                    repeats.Add(TermLibrary.Names[existing] + "已经有「" + word + "」");
                }
                return true;
            });
            counts[i].Text = unique.Count + " 个术语";
            if (layout != TermLibrary.Layouts[i]) edits[i] = layout;
        }
        feedback.ForeColor = repeats.Count == 0 ? Ui.Body : (Ui.Palette.Dark ? Ui.Amber : Ui.AmberText);
        feedback.Text = "已启用 " + active.Count + " 个不同术语" +
            (repeats.Count == 0 ? "" : Environment.NewLine + repeats.Count + " 处重复，" + string.Join("，", repeats));
        return edits;
    }

    void SaveChanges() {
        var copy = settings.Copy();
        copy.TermOverrides = Inspect();
        copy.GroupedTerms = true;
        copy.EnabledTerms = 0;
        for (int i = 0; i < enabled.Length; i++)
            if (enabled[i].Checked) copy.EnabledTerms |= 1 << i;
        try {
            if (!demo) SettingsStore.Save(copy);
        } catch (IOException ex) {
            MessageBox.Show(this, ex.Message, "无法保存术语库", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        settings.EnabledTerms = copy.EnabledTerms;
        settings.TermOverrides = copy.TermOverrides;
        settings.GroupedTerms = copy.GroupedTerms;
        DialogResult = DialogResult.OK;
    }
}


