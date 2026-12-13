using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public sealed class PlaybackLine {
    public int Milliseconds;
    public string Text;
    public override string ToString() { return Text; }
}

sealed class PlaybackForm : Form {
    readonly TrackBar seek = new TrackBar { TickStyle = TickStyle.None };
    readonly Label elapsed = new Label();
    readonly Label recordingTitle = new Label { AutoEllipsis = true };
    readonly ListBox transcript = new ListBox();
    readonly FlatButton play = new FlatButton("播放", FlatButton.Kind.Primary);
    readonly FlatButton open = new FlatButton("打开录音", FlatButton.Kind.Secondary);
    readonly ContextMenuStrip folderMenu = new ContextMenuStrip();
    readonly Timer timer = new Timer { Interval = 200 };
    readonly IList<string> recordingDirectories;
    readonly IList<string> minutesDirectories;
    WavePlayback player;
    bool updating, dragging, resumeAfterDrag;
    int lineIndex = -1;

    public PlaybackForm(string path, IList<PlaybackLine> lines, int? start,
            IList<string> recordings = null, IList<string> minutes = null) {
        recordingDirectories = recordings == null || recordings.Count == 0
            ? new[] { SettingsStore.DefaultRecordingFolder, SettingsStore.DraftFolder } : recordings;
        minutesDirectories = minutes ?? new[] { SettingsStore.DraftFolder };
        var availableDirectories = new List<string>();
        foreach (string directory in recordingDirectories) if (Directory.Exists(directory)) availableDirectories.Add(directory);
        string defaultDirectory = availableDirectories.Count > 0 ? availableDirectories[0] : recordingDirectories[0];
        Text = "原声回放";
        Font = Ui.F(9f);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Ui.Card;
        var area = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(Ui.S(650), area.Width - Ui.S(24)), Math.Min(Ui.S(450), area.Height - Ui.S(48)));
        MinimumSize = new Size(Ui.S(480), Ui.S(280));
        recordingTitle.Text = "没有找到已保存的录音";
        recordingTitle.Font = Ui.F(13f, FontStyle.Bold);
        recordingTitle.ForeColor = Ui.Ink;
        recordingTitle.TextAlign = ContentAlignment.MiddleLeft;
        recordingTitle.SetBounds(Ui.S(20), Ui.S(8), ClientSize.Width - Ui.S(152), Ui.S(50));
        recordingTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        var playbackDivider = new Divider();
        playbackDivider.SetBounds(Ui.S(20), Ui.S(62), ClientSize.Width - Ui.S(40), 1);
        playbackDivider.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        play.SetBounds(Ui.S(20), Ui.S(76), Ui.S(85), Ui.S(37));
        play.Click += delegate {
            UsePlayer(delegate {
                if (player.Playing) player.Pause();
                else player.PlayFrom(seek.Value >= seek.Maximum ? 0 : seek.Value);
                RefreshPosition();
            });
        };
        open.SetBounds(ClientSize.Width - Ui.S(122), Ui.S(14), Ui.S(102), Ui.S(37));
        open.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        open.Click += delegate { ChooseRecording(defaultDirectory); };
        if (availableDirectories.Count > 1) {
            var folders = new FlatButton("录音目录", FlatButton.Kind.Secondary);
            folders.SetBounds(open.Left - Ui.S(106), open.Top, Ui.S(98), open.Height);
            folders.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            recordingTitle.Width = folders.Left - recordingTitle.Left - Ui.S(8);
            foreach (var directory in availableDirectories) {
                var item = new ToolStripMenuItem(directory.Replace("&", "&&"));
                item.Click += delegate { ChooseRecording(directory); };
                folderMenu.Items.Add(item);
            }
            folderMenu.Font = Ui.F(9f);
            folderMenu.ForeColor = Ui.Ink;
            folderMenu.BackColor = Ui.Card;
            folderMenu.Renderer = new ToolStripProfessionalRenderer(new MenuPalette());
            folders.Click += delegate { folderMenu.Show(folders, new Point(0, folders.Height)); };
            Controls.Add(folders);
        }

        seek.AccessibleName = "回放进度";
        seek.SetBounds(Ui.S(251), Ui.S(80), ClientSize.Width - Ui.S(271), Ui.S(32));
        seek.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        seek.MouseDown += delegate {
            UsePlayer(delegate {
                dragging = true;
                resumeAfterDrag = player.Playing;
                if (resumeAfterDrag) player.Pause();
            });
        };
        seek.MouseUp += delegate {
            if (!dragging) return;
            dragging = false;
            UsePlayer(delegate { MovePlayback(resumeAfterDrag); });
        };
        seek.Scroll += delegate {
            if (dragging) elapsed.Text = Format(seek.Value) + " / " + Format(seek.Maximum);
            else UsePlayer(delegate { MovePlayback(player.Playing); });
        };
        elapsed.TextAlign = ContentAlignment.MiddleCenter;
        elapsed.ForeColor = Ui.Ink;
        elapsed.Text = "00:00:00 / 00:00:00";
        elapsed.SetBounds(Ui.S(111), play.Top, Ui.S(135), play.Height);

        var transcriptHeading = new Label {
            Text = "逐字稿", ForeColor = Ui.Ink, Font = Ui.F(10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft
        };
        transcriptHeading.SetBounds(Ui.S(20), Ui.S(126), Ui.S(110), Ui.S(26));

        transcript.BackColor = Ui.Card;
        transcript.ForeColor = Ui.Body;
        transcript.BorderStyle = BorderStyle.FixedSingle;
        transcript.HorizontalScrollbar = true;
        transcript.IntegralHeight = false;
        transcript.AccessibleName = "逐字稿";
        transcript.DrawMode = DrawMode.OwnerDrawFixed;
        transcript.ItemHeight = Ui.S(34);
        transcript.DrawItem += DrawTranscriptLine;
        transcript.SetBounds(Ui.S(20), Ui.S(156), ClientSize.Width - Ui.S(40), ClientSize.Height - Ui.S(176));
        transcript.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        transcript.SelectedIndexChanged += delegate {
            if (updating || transcript.SelectedItem == null) return;
            var line = (PlaybackLine)transcript.SelectedItem;
            UsePlayer(delegate { player.PlayFrom(line.Milliseconds); RefreshPosition(); });
        };
        transcript.DoubleClick += delegate {
            var line = transcript.SelectedItem as PlaybackLine;
            if (line != null) UsePlayer(delegate { player.PlayFrom(line.Milliseconds); });
        };
        Controls.AddRange(new Control[] { recordingTitle, playbackDivider, play, open, seek, elapsed, transcriptHeading, transcript });
        timer.Tick += delegate { if (!dragging) UsePlayer(RefreshPosition); };
        Shown += delegate {
            if (!string.IsNullOrEmpty(path)) {
                LoadRecording(path, lines, start);
            } else {
                string latest = FindLatestRecording(recordingDirectories);
                if (latest != null) LoadRecording(latest, null, null);
            }
        };
        play.Enabled = seek.Enabled = false;
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
    }

    static string TranscriptText(PlaybackLine line) {
        string stamp = "[" + Format(line.Milliseconds) + "]";
        return line.Text.StartsWith(stamp, StringComparison.Ordinal)
            ? line.Text.Substring(stamp.Length).TrimStart() : line.Text;
    }

    void DrawTranscriptLine(object sender, DrawItemEventArgs e) {
        if (e.Index < 0 || e.Index >= transcript.Items.Count) return;
        var line = (PlaybackLine)transcript.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var brush = new SolidBrush(selected ? Ui.SoftIndigo : Ui.Card))
            e.Graphics.FillRectangle(brush, e.Bounds);
        var stamp = new Rectangle(e.Bounds.Left + Ui.S(10), e.Bounds.Top, Ui.S(76), e.Bounds.Height);
        var body = new Rectangle(e.Bounds.Left + Ui.S(89), e.Bounds.Top,
            Math.Max(1, Math.Max(e.Bounds.Width, transcript.HorizontalExtent) - Ui.S(100)), e.Bounds.Height);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
        TextRenderer.DrawText(e.Graphics, Format(line.Milliseconds), transcript.Font, stamp, Ui.Indigo, flags);
        TextRenderer.DrawText(e.Graphics, TranscriptText(line), transcript.Font, body, Ui.Body, flags);
        if ((e.State & DrawItemState.Focus) != 0)
            ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, Ui.Ink, selected ? Ui.SoftIndigo : Ui.Card);
    }

    internal static string FindLatestRecording(IEnumerable<string> directories) {
        FileInfo latest = null;
        foreach (string folder in directories) {
            if (!Directory.Exists(folder)) continue;
            try {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.wav")) {
                    if (!file.Name.StartsWith("EchoTrail-", StringComparison.OrdinalIgnoreCase)
                        && !file.Name.StartsWith("会议纪要-", StringComparison.Ordinal)) continue;
                    if (file.Length <= 44) continue;
                    if (latest == null || file.LastWriteTimeUtc > latest.LastWriteTimeUtc
                        || (file.LastWriteTimeUtc == latest.LastWriteTimeUtc
                            && string.CompareOrdinal(file.Name, latest.Name) > 0)) latest = file;
                }
            } catch (IOException ex) {
                AppLog.Warn("无法查找已保存的录音", ex);
            } catch (UnauthorizedAccessException ex) {
                AppLog.Warn("无法读取已保存的录音", ex);
            }
        }
        return latest == null ? null : latest.FullName;
    }

    void ChooseRecording(string directory) {
        using (var dialog = new OpenFileDialog {
            Title = "打开会议录音", Filter = "会议录音或纪要 (*.wav;*.md)|*.wav;*.md",
            InitialDirectory = directory
        }) {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (string.Equals(Path.GetExtension(dialog.FileName), ".md", StringComparison.OrdinalIgnoreCase)) {
                string wav = FindCompanion(dialog.FileName, ".wav", recordingDirectories);
                LoadRecording(wav, null, null, dialog.FileName);
            } else {
                LoadRecording(dialog.FileName, null, null);
            }
        }
    }

    internal static string FindCompanion(string path, string extension, IEnumerable<string> directories) {
        string alongside = Path.ChangeExtension(path, extension);
        if (File.Exists(alongside)) return alongside;
        string name = Path.GetFileName(alongside);
        foreach (var directory in directories) {
            string candidate = Path.Combine(directory, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    void LoadRecording(string path, IList<PlaybackLine> lines, int? start, string minutesPath = null) {
        try {
            if (!File.Exists(path)) throw new IOException("未找到和纪要同名的 WAV 文件。请从录音目录直接打开 WAV。");
            var entries = lines ?? ReadTranscript(minutesPath ?? FindCompanion(path, ".md", minutesDirectories));
            var next = new WavePlayback(path);
            if (player != null) player.Dispose();
            player = next;
            recordingTitle.Text = Path.GetFileNameWithoutExtension(path);
            lineIndex = -1;
            updating = true;
            try {
                transcript.Items.Clear();
                int extent = 0;
                foreach (var line in entries) {
                    transcript.Items.Add(line);
                    extent = Math.Max(extent, TextRenderer.MeasureText(TranscriptText(line), transcript.Font).Width);
                }
                transcript.HorizontalExtent = extent + Ui.S(105);
                seek.Maximum = Math.Max(1, player.Duration);
                seek.Value = 0;
                play.Enabled = seek.Enabled = true;
            } finally { updating = false; }
            if (start.HasValue) player.PlayFrom(start.Value);
            RefreshPosition();
            timer.Start();
        } catch (Exception ex) {
            MessageBox.Show(this, ex.Message, "无法打开录音", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static IList<PlaybackLine> ReadTranscript(string path) {
        var lines = new List<PlaybackLine>();
        if (!File.Exists(path)) return lines;
        bool inTranscript = false;
        foreach (var text in File.ReadLines(path)) {
            if (text == "## 逐字稿") { inTranscript = true; continue; }
            if (!inTranscript) continue;
            var match = Regex.Match(text, @"^\[(\d{2}:\d{2}:\d{2})\]");
            if (match.Success) lines.Add(new PlaybackLine { Milliseconds = ParseStamp(match.Groups[1].Value), Text = LocalSpeech.CleanTranscript(text) });
        }
        return lines;
    }

    public static int ParseStamp(string stamp) {
        int hours, minutes, seconds;
        var parts = (stamp ?? "").Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[0], out hours) || !int.TryParse(parts[1], out minutes)
            || !int.TryParse(parts[2], out seconds)) return 0;
        return ((hours * 60 + minutes) * 60 + seconds) * 1000;
    }

    void UsePlayer(Action operation) {
        if (player == null) return;
        try { operation(); }
        catch (IOException ex) {
            timer.Stop();
            player.Dispose();
            player = null;
            play.Enabled = seek.Enabled = false;
            MessageBox.Show(this, ex.Message, "原声回放中断", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void MovePlayback(bool playAfter) {
        if (playAfter) player.PlayFrom(seek.Value);
        else player.SeekTo(seek.Value);
        RefreshPosition();
    }

    void RefreshPosition() {
        int position = Math.Max(0, Math.Min(seek.Maximum, player.Position));
        seek.Value = position;
        play.Text = player.Playing ? "暂停" : "播放";
        elapsed.Text = Format(position) + " / " + Format(player.Duration);
        int index = transcript.Items.Count - 1;
        while (index >= 0 && ((PlaybackLine)transcript.Items[index]).Milliseconds > position) index--;
        if (index == lineIndex) return;
        lineIndex = index;
        updating = true;
        try { transcript.SelectedIndex = index; }
        finally { updating = false; }
    }

    static string Format(int milliseconds) {
        return TimeSpan.FromMilliseconds(milliseconds).ToString(@"hh\:mm\:ss");
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            timer.Dispose();
            folderMenu.Dispose();
            if (player != null) player.Dispose();
        }
        base.Dispose(disposing);
    }
}
