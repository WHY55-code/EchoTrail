using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class LocalSpeech {
    Process captions;
    readonly object previewLock = new object();

    public bool CanPreview {
        get {
            if (!Monitor.TryEnter(gate)) return false;
            try { return !disposed; } finally { Monitor.Exit(gate); }
        }
    }

    public void ClosePreview() {
        lock (previewLock) {
            if (captions == null) return;
            try { if (!captions.HasExited) captions.Kill(); } catch { }
            captions.Dispose();
            captions = null;
        }
    }

    // Never queue preview work behind a final transcription.
    public string[] Preview(long key, byte[] remote, byte[] mic) {
        lock (previewLock) {
            if (!CanPreview) return null;
            if (captions == null) {
                var start = new ProcessStartInfo {
                    FileName = Path.Combine(dir, "python.exe"), WorkingDirectory = dir,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true,
                    Arguments = "-u -X utf8 -I -c \"import sys,base64;exec(base64.b64decode(sys.stdin.readline()))\""
                };
                start.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
                captions = Process.Start(start);
                using (var resource = typeof(LocalSpeech).Assembly.GetManifestResourceStream("preview.py"))
                using (var bytes = new MemoryStream()) {
                    resource.CopyTo(bytes);
                    captions.StandardInput.WriteLine(Convert.ToBase64String(bytes.ToArray()));
                }
                if (ReadLine(captions.StandardOutput, 15000) != "READY") throw new IOException("预览模型启动失败");
            }
            if (!Monitor.TryEnter(gate)) return null;
            try {
                if (disposed) return null;
                captions.StandardInput.WriteLine(json.Serialize(new object[] { key, new [] {
                    Convert.ToBase64String(remote), Convert.ToBase64String(mic) } }));
                var result = ReadLine(captions.StandardOutput, 1500);
                if (result == null) throw new IOException("预览超时");
                return json.Deserialize<string[]>(result);
            } finally { Monitor.Exit(gate); }
        }
    }
}

public sealed partial class MainForm {
    readonly ToggleSwitch previewToggle = new ToggleSwitch();
    readonly SortedDictionary<long,string> drafts = new SortedDictionary<long,string>();
    long finalizedThrough = -1, silentThrough = -1;
    int draftStart = -1;
    int previewBusy;
    volatile bool showPreview;
    int remotePos, micPos;
    long bufferKey = -1;

    void SetupPreview() {
        previewToggle.Text = "实时预览";
        previewToggle.Compact = true;
        previewToggle.Dock = DockStyle.Top;
        controlHints.SetToolTip(previewToggle, "正文中的浅色文字会自动修订。仅定稿写入纪要和导出文件。");
        previewToggle.Checked = cfg.InlinePreview;
        previewToggle.CheckedChanged += delegate { cfg.InlinePreview = previewToggle.Checked; };
        transcriptHost.Controls.Add(previewToggle);
    }

    string FinalText {
        get {
            string text = transcriptBox.Text;
            return draftStart < 0 ? text : text.Substring(0, draftStart);
        }
    }

    void BeginPreview() {
        drafts.Clear();
        draftStart = -1;
        bufferKey = finalizedThrough = silentThrough = -1;
        showPreview = previewToggle.Checked;
    }

    void EndPreview() {
        showPreview = false;
        if (speech != null && previewToggle.Checked) {
            var engine = speech;
            Task.Run(delegate { engine.ClosePreview(); });
        }
    }

    void RenderDrafts() {
        draftStart = drafts.Count == 0 ? -1 : transcriptBox.TextLength;
        foreach (var pair in drafts) {
            string stamp = TimeSpan.FromTicks(pair.Key).ToString(@"hh\:mm\:ss");
            string prefix = transcriptBox.TextLength == 0 ? "" : "\n";
            AppendRun(transcriptBox, prefix + "[" + stamp + "]  " + pair.Value, Ui.F(10.2f), Ui.Muted);
        }
        transcriptEmpty.Visible = transcriptBox.TextLength == 0;
    }

    // Change only the uncommitted suffix and keep reading position in the fixed prefix.
    void ReplaceTail(Action commit) {
        bool paint = transcriptBox.IsHandleCreated && transcriptBox.Visible;
        bool follow = IsNearBottom(transcriptBox);
        int selection = transcriptBox.SelectionStart, length = transcriptBox.SelectionLength;
        POINT scroll = new POINT();
        bool restore = paint && (!follow || length > 0) && GetScroll(transcriptBox, out scroll);
        if (paint) SetRedraw(transcriptBox, false);
        try {
            if (draftStart >= 0) {
                transcriptBox.Select(draftStart, transcriptBox.TextLength - draftStart);
                // RichEdit ignores deletion in read-only mode. Restore it before processing messages.
                transcriptBox.ReadOnly = false;
                try { transcriptBox.SelectedText = ""; transcriptBox.ClearUndo(); }
                finally { transcriptBox.ReadOnly = true; }
                draftStart = -1;
            }
            if (commit != null) commit();
            RenderDrafts();
            if (restore) {
                int at = Math.Min(selection, transcriptBox.TextLength);
                transcriptBox.Select(at, Math.Min(length, transcriptBox.TextLength - at));
                SetScroll(transcriptBox, scroll);
            } else if (follow) {
                transcriptBox.Select(transcriptBox.TextLength, 0);
                transcriptBox.ScrollToCaret();
            }
        } finally {
            if (paint) SetRedraw(transcriptBox, true);
        }
    }

    void ShowDraft(long key, string text) {
        string old;
        if (!showPreview || key <= Math.Max(finalizedThrough, silentThrough) || string.IsNullOrWhiteSpace(text)
            || (drafts.TryGetValue(key, out old) && old == text)) return;
        drafts[key] = text;
        ReplaceTail(null);
    }

    string CommitSegment(Segment segment, List<SpeechLine> lines) {
        long key = segment.From.Ticks;
        finalizedThrough = Math.Max(finalizedThrough, key);
        drafts.Remove(key);
        if (draftStart < 0) return lines.Count == 0 ? "" : AppendTranscript(segment, lines);
        string added = "";
        ReplaceTail(delegate {
            if (lines.Count > 0) added = AppendTranscript(segment, lines);
        });
        return added;
    }

    // Only consume whole 10 ms blocks. Unsent audio stays in the capture buffer.
    static byte[] PreviewAudio(MemoryStream track, int pos) {
        int blocks = ((int)track.Length - pos) / 882;
        var bytes = new byte[blocks * 320];
        var source = track.GetBuffer();
        for (int i = 0, j = 0; i < bytes.Length; i += 2) {
            int end = (i / 2 + 1) * 441 / 160;
            int count = end - j, sum = 0;
            for (; j < end; j++) sum += BitConverter.ToInt16(source, pos + j * 2);
            int value = sum / count;
            bytes[i] = (byte)value;
            bytes[i+1] = (byte)(value >> 8);
        }
        return bytes;
    }

    void FeedPreview(MemoryStream remote, MemoryStream mic, long key) {
        if (!showPreview || Volatile.Read(ref previewBusy) != 0) return;
        if (key != bufferKey) {
            bufferKey = key;
            remotePos = micPos = 0;
        }
        if (Math.Max(remote.Length - remotePos, mic.Length - micPos) < 8820) return;
        if (!Speech.CanPreview) return;
        var a = PreviewAudio(remote, remotePos);
        var b = PreviewAudio(mic, micPos);
        var session = speakerSession;
        var engine = Speech;
        Interlocked.Exchange(ref previewBusy, 1);
        Task.Run(delegate {
            try {
                var result = engine.Preview(key, a, b);
                if (result == null || session != speakerSession) return;
                remotePos += a.Length / 320 * 882;
                micPos += b.Length / 320 * 882;
                OnUi(delegate {
                    if (!showPreview || paused || session != speakerSession) return;
                    var text = result[0].Length == 0 ? "" : "会议 · " + result[0];
                    if (result[1].Length > 0) text += (text.Length > 0 ? "\n" : "") + "麦克风 · " + result[1];
                    if (text.Length == 0) return;
                    ShowDraft(key, LocalSpeech.CleanTranscript(text));
                });
            } catch (Exception ex) {
                AppLog.Warn("实时预览已停用", ex);
                engine.ClosePreview();
                OnUi(delegate {
                    if (session != speakerSession || !showPreview) return;
                    showPreview = false;
                    saveHint.Text = "预览不可用，继续正常转写";
                });
            } finally { Interlocked.Exchange(ref previewBusy, 0); }
        });
    }

    void ClearPreview(long key) {
        silentThrough = Math.Max(silentThrough, key);
        if (drafts.Remove(key)) ReplaceTail(null);
    }
}
