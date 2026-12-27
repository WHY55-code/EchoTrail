using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed class Segment {
    public byte[] Meeting, Mic;
    public TimeSpan From, To;
    public SpeechResult Remote, Local;
    public long QueuedAt;
}

public sealed partial class MainForm : Form {
    const int SegmentSeconds = 12;
    const int MaxPendingAudioSeconds = 240;
    static readonly int[] SummaryIntervals = { 30, 60, 120, 300 };
    static readonly string[] SummaryIntervalLabels = { "30 秒", "1 分钟", "2 分钟", "5 分钟" };
    const int ToggleGroupWidth = 340;
    const int FieldHeight = 28;
    const int ScreenHotkeyId = 0x4D01;
    const int WmHotkey = 0x0312;
    const uint ModControl = 0x0002, ModShift = 0x0004, ModNoRepeat = 0x4000;

    AppSettings cfg;
    MinutesApi api;
    LocalSpeech speech;

    readonly HeaderBar header = new HeaderBar();
    readonly Panel body = new Panel();
    readonly Card statusCard = new Card();
    readonly Card settingsCard = new Card();
    readonly Card contentCard = new Card();
    enum WindowLayout { SideBySide, Stacked }
    WindowLayout currentLayout;
    bool layoutReady, meetingOptionsOpen;
    readonly FlatButton meetingOptions = new FlatButton("会议设置", FlatButton.Kind.Secondary);
    readonly Label summaryHeading = new Label();
    readonly Label transcriptHeading = new Label();
    readonly Panel contentSeparator = new Panel();
    readonly Panel contentToolbarBackground = new Panel { TabStop = false };

    readonly StatusBlock statusBlock = new StatusBlock();
    readonly Label timerLabel = new Label();
    readonly Dropdown sourceSelector = new Dropdown("会议音源");
    MeetingSource SelectedSource { get { return (sourceSelector.SelectedValue as MeetingSource) ?? MeetingSource.Find(cfg.AudioSource); } }
    readonly LevelMeter meter = new LevelMeter();
    readonly FlatButton startButton = new FlatButton("开始记录", FlatButton.Kind.Primary);
    readonly FlatButton pauseButton = new FlatButton("暂停", FlatButton.Kind.Secondary);
    readonly FlatButton stopButton = new FlatButton("结束会议", FlatButton.Kind.DangerSolid);
    SoundTestForm soundTestWindow;
    readonly FlatButton testButton = new FlatButton("声音测试", FlatButton.Kind.Ghost);
    readonly FlatButton retryButton = new FlatButton("重试待处理", FlatButton.Kind.Soft);
    readonly ToggleSwitch micToggle = new ToggleSwitch();
    readonly ToggleSwitch pinToggle = new ToggleSwitch();
    readonly ToggleSwitch keepAudioToggle = new ToggleSwitch();
    readonly FlatButton playbackButton = new FlatButton("原声回放", FlatButton.Kind.Ghost);
    string recordingPath = "";
    string sessionSaveDirectory = "";
    string sessionRecordingDirectory = "";
    readonly Label saveFolderLabel = new Label { Text = "纪要目录" };
    readonly Label saveFolderPath = new Label { AutoEllipsis = true };
    readonly FlatButton changeFolder = new FlatButton("更改", FlatButton.Kind.Secondary);
    readonly FlatButton openFolder = new FlatButton("打开文件夹", FlatButton.Kind.Secondary);
    readonly Label recordingFolderLabel = new Label { Text = "录音目录" };
    readonly Label recordingFolderPath = new Label { AutoEllipsis = true };
    readonly FlatButton changeRecordingFolder = new FlatButton("更改", FlatButton.Kind.Secondary);
    readonly FlatButton openRecordingFolder = new FlatButton("打开文件夹", FlatButton.Kind.Secondary);

    readonly TextField titleField = new TextField();
    readonly Dropdown styleDropdown = new Dropdown("纪要风格");
    readonly Dropdown intervalDropdown = new Dropdown("滚动间隔");
    Label intervalLabel;
    TimeSpan nextSummaryAt;

    bool connecting;
    string meetingModel = "";

    readonly SegmentedTabs tabs = new SegmentedTabs();
    readonly Panel summaryHost = new Panel();
    readonly Panel transcriptHost = new Panel();
    readonly RichTextBox summaryBox = new RichTextBox();
    readonly RichTextBox transcriptBox = new RichTextBox();
    readonly EmptyState summaryEmpty = new EmptyState();
    readonly EmptyState transcriptEmpty = new EmptyState();
    readonly FlatButton screenButton = new FlatButton("截屏", FlatButton.Kind.Secondary);
    readonly List<string> screenNotes = new List<string>();
    bool analyzingScreen;
    bool screenHotkeyRegistered;
    readonly ToolTip controlHints = new ToolTip();
    readonly FlatButton copyButton = new FlatButton("复制", FlatButton.Kind.Secondary);
    readonly FlatButton exportButton = new FlatButton("导出 Markdown", FlatButton.Kind.Secondary);
    readonly Label exportProgress = new Label { Visible = false };
    readonly BusyBar busy = new BusyBar();
    readonly Divider bottomDivider = new Divider();
    readonly Label saveHint = new Label();
    readonly Label bottomStats = new Label();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 100 };

    // Capture state
    volatile bool halt;
    volatile bool paused;
    volatile bool wantMic;
    bool recording, draining, failed, testing, closing;
    bool meetingEndedByUser;
    bool dirty;
    int levelPeak;
    long lastSignal;
    string captureError = "";
    readonly Queue<Segment> pending = new Queue<Segment>();
    readonly Queue<string> summaryQueue = new Queue<string>();
    int summaryBatchInFlight;
    readonly Stopwatch summaryRequestClock = new Stopwatch();
    readonly Dictionary<string, int> transcriptOffsets = new Dictionary<string, int>();
    readonly List<string> transcriptStamps = new List<string>();
    readonly List<TranscriptLine> transcriptLines = new List<TranscriptLine>();
    readonly HashSet<string> seenSpeakers = new HashSet<string>();
    readonly SpeakerNames speakerNames = new SpeakerNames();
    string recentSpeakerContext = "";
    static readonly Regex SourceTime = new Regex(@"(?<open>（|\[|\()(?<stamp>\d{2}:\d{2}:\d{2})(?<close>）|\]|\))");
    bool transcribing;
    bool summaryBlocked;
    DateTime retryAfter;
    string summaryError = "";
    string speakerSession;
    bool speakerWarning;
    readonly Stopwatch clock = new Stopwatch();
    TimeSpan lastDuration = TimeSpan.Zero;
    DateTime startedAt = DateTime.Now;
    int segCount;
    string notes = "";
    string lastSavedPath = "";
    bool demoMode;

    public MainForm(AppSettings settings, bool demo) {
        cfg = settings;
        demoMode = demo;
        Text = "EchoTrail";
        Font = Ui.F(9f);
        BackColor = Ui.Page;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen.WorkingArea;
        int logicalWidth = Math.Min(1040, Math.Max(780, (int)(area.Width / Ui.Scale) - 24));
        int logicalHeight = Math.Min(660, Math.Max(560, (int)(area.Height / Ui.Scale) - 40));
        ClientSize = new Size(Ui.S(logicalWidth), Ui.S(logicalHeight));
        MinimumSize = new Size(Ui.S(352), Ui.S(590));
        Icon = AppIcon.Get();
        ApplySavedBounds();

        BuildUi();
        layoutReady = true;
        ApplySettings();
        LayoutUi();
        if (demo) LoadDemo();

        tick.Tick += delegate { OnTick(); };
        tick.Start();
        Shown += delegate {
            LayoutUi();
            if (!demo && (NeedSaveDirectories || !cfg.ApiConfigured))
                BeginInvoke((Action)ShowStartupSettings);
        };
    }

    void ApplySavedBounds() {
        if (cfg.WindowX >= 0 && cfg.WindowY >= 0) {
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            int width = Math.Min(Math.Max(cfg.WindowWidth, MinimumSize.Width), area.Width - Ui.S(16));
            int height = Math.Min(Math.Max(cfg.WindowHeight, MinimumSize.Height), area.Height - Ui.S(16));
            var target = new Rectangle(cfg.WindowX, cfg.WindowY, width, height);
            if (!area.IntersectsWith(target)) {
                StartPosition = FormStartPosition.CenterScreen;
            } else {
                Location = new Point(Math.Max(area.Left, Math.Min(target.X, area.Right - 200)), Math.Max(area.Top, Math.Min(target.Y, area.Bottom - 200)));
                ClientSize = new Size(width, height);
            }
        }
        if (cfg.Maximized) WindowState = FormWindowState.Maximized;
    }

    static Label MakeLabel(string text, float size, FontStyle style, Color color, ContentAlignment align) {
        return new Label {
            Text = text,
            AutoSize = false,
            Font = Ui.F(size, style),
            ForeColor = color,
            BackColor = Ui.Card,
            TextAlign = align,
            AutoEllipsis = false
        };
    }

    void BuildUi() {
        header.ApiSettingsClicked += delegate { OpenSettings(false); };
        header.AppearanceClicked += delegate { OpenAppearance(); };
        body.BackColor = Ui.Page;
        Controls.Add(body);
        Controls.Add(header);

        statusCard.Radius = settingsCard.Radius = contentCard.Radius = Ui.S(8);
        statusCard.Shadow = settingsCard.Shadow = contentCard.Shadow = false;
        body.Controls.AddRange(new Control[] { statusCard, settingsCard, contentCard });

        BuildStatusCard();
        BuildSettingsCard();
        BuildContentCard();
        ApplyCardColors();
    }

    void BuildStatusCard() {
        statusBlock.Title = "准备就绪";
        statusBlock.DotColor = Ui.Green;
        timerLabel.Text = "00:00:00";
        timerLabel.Font = Ui.NumFont;
        timerLabel.ForeColor = Ui.Ink;
        timerLabel.BackColor = Ui.Card;
        timerLabel.TextAlign = ContentAlignment.MiddleLeft;
        sourceSelector.AccessibleName = "会议音源";
        sourceSelector.SetOptions(MeetingSource.Sources, source => source.Name);
        sourceSelector.SelectionChanged += delegate {
            cfg.AudioSource = SelectedSource.Id;
            UpdateIdleStatus();
        };

        startButton.Icon = IconKind.Play;
        stopButton.Icon = IconKind.Stop;
        testButton.Icon = IconKind.Sound;
        testButton.Font = Ui.F(9.2f, FontStyle.Bold);
        retryButton.Icon = IconKind.Refresh;
        retryButton.Font = Ui.F(9.2f, FontStyle.Bold);
        retryButton.Visible = false;

        startButton.Click += async delegate { await StartRecording(); };
        pauseButton.Click += delegate {
            if (!recording || testing || halt) return;
            paused = !paused;
            if (paused) {
                clock.Stop();
                Interlocked.Exchange(ref levelPeak, 0);
            } else {
                Interlocked.Exchange(ref lastSignal, DateTime.UtcNow.Ticks);
                clock.Start();
            }
            SetMeetingStatus();
            UpdateControls();
        };
        stopButton.Click += delegate {
            if (!recording || halt) return;
            if (testing) {
                StopSoundTest();
                return;
            }
            if (MessageBox.Show(this, "结束后本次会议将收尾。如果稍后还要继续，请点「暂停」。",
                    "结束会议", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                    != DialogResult.OK) return;
            if (!recording || halt) return;
            halt = true;
            meetingEndedByUser = true;
            UpdateControls();
            SetMeetingStatus();
        };
        testButton.Click += async delegate { await StartSoundTest(); };
        retryButton.Click += delegate { Retry(); };

        micToggle.Text = "我的麦克风";
        micToggle.CheckedChanged += delegate { wantMic = micToggle.Checked; };
        pinToggle.Text = "窗口置顶";
        pinToggle.CheckedChanged += delegate { TopMost = pinToggle.Checked; };

        statusCard.Controls.AddRange(new Control[] {
            statusBlock, timerLabel, meter, startButton, pauseButton, stopButton, testButton, retryButton,
            meetingOptions, sourceSelector
        });
    }

    void BuildSettingsCard() {
        var title = MakeLabel("会议信息", 10.5f, FontStyle.Bold, Ui.Ink, ContentAlignment.MiddleLeft);
        var styleLabel = MakeLabel("纪要风格", 8.8f, FontStyle.Regular, Ui.Muted, ContentAlignment.MiddleLeft);
        titleField.Height = Ui.S(38);
        intervalLabel = MakeLabel("滚动间隔", 8.8f, FontStyle.Regular, Ui.Muted, ContentAlignment.MiddleLeft);
        intervalDropdown.AccessibleName = "滚动间隔";
        intervalDropdown.Items = SummaryIntervalLabels;
        intervalDropdown.SelectionChanged += delegate {
            cfg.SummaryIntervalSeconds = SummaryIntervals[intervalDropdown.SelectedIndex];
        };
        styleDropdown.Items = new[] { "标准纪要", "行动项优先", "极简摘要" };
        styleDropdown.SelectedIndex = 0;
        titleField.Box.TextChanged += delegate { cfg.Title = LocalSpeech.ToSimplifiedChinese(titleField.Text.Trim()); };
        styleDropdown.SelectionChanged += delegate { cfg.Style = styleDropdown.SelectedIndex; };

        keepAudioToggle.Text = "保存原声";
        keepAudioToggle.AccessibleName = "保存原声";
        keepAudioToggle.CheckedChanged += delegate { cfg.KeepAudio = keepAudioToggle.Checked; };

        meetingOptions.AccessibleName = "展开会议设置";
        meetingOptions.Icon = IconKind.Sliders;
        meetingOptions.Click += delegate {
            meetingOptionsOpen = !meetingOptionsOpen;
            meetingOptions.AccessibleName = meetingOptionsOpen ? "收起会议设置" : "展开会议设置";
            if (!meetingOptionsOpen) meetingOptions.Focus();
            LayoutUi();
        };
        foreach (Label folderLabel in new[] { saveFolderLabel, recordingFolderLabel }) {
            folderLabel.Font = Ui.F(9f, FontStyle.Bold);
            folderLabel.ForeColor = Ui.Ink;
            folderLabel.TextAlign = ContentAlignment.MiddleLeft;
        }
        foreach (Label folderPath in new[] { saveFolderPath, recordingFolderPath }) {
            folderPath.Font = Ui.F(9f);
            folderPath.ForeColor = Ui.Body;
            folderPath.TextAlign = ContentAlignment.MiddleLeft;
        }
        UpdateSaveFolderPaths();
        changeFolder.AccessibleName = "更改纪要目录";
        openFolder.AccessibleName = "打开纪要文件夹";
        changeRecordingFolder.AccessibleName = "更改录音目录";
        openRecordingFolder.AccessibleName = "打开录音文件夹";
        foreach (var button in new[] { changeFolder, changeRecordingFolder })
            controlHints.SetToolTip(button, "新目录从下一场会议开始使用");
        changeFolder.Click += delegate {
            string selected = SaveFolderForm.ChooseDirectory(this, cfg.MeetingDirectory, "纪要目录");
            if (selected != null) UpdateSaveDirectories(selected, null);
        };
        changeRecordingFolder.Click += delegate {
            string selected = SaveFolderForm.ChooseDirectory(this, cfg.RecordingDirectory, "录音目录");
            if (selected != null) UpdateSaveDirectories(null, selected);
        };
        openFolder.Click += delegate { OpenSaveFolder(cfg.MeetingDirectory); };
        openRecordingFolder.Click += delegate { OpenSaveFolder(cfg.RecordingDirectory); };

        BuildUpdateRow();
        settingsCard.Controls.AddRange(new Control[] {
            title, titleField, styleLabel, styleDropdown, intervalLabel, intervalDropdown, micToggle, keepAudioToggle, pinToggle,
            saveFolderLabel, saveFolderPath, changeFolder, openFolder,
            recordingFolderLabel, recordingFolderPath, changeRecordingFolder, openRecordingFolder
        });
        settingsCard.Tag = new[] { title, styleLabel };
    }

    bool NeedSaveDirectories {
        get { return string.IsNullOrWhiteSpace(cfg.SaveDirectory) || string.IsNullOrWhiteSpace(cfg.RecordingSaveDirectory); }
    }

    void ShowStartupSettings() {
        if (IsDisposed) return;
        if (NeedSaveDirectories) {
            using (var dialog = new SaveFolderForm(cfg.MeetingDirectory, cfg.RecordingDirectory, UpdateSaveDirectories))
                dialog.ShowDialog(this);
        }
        if (!IsDisposed && !cfg.ApiConfigured) OpenSettings(true);
    }

    bool UpdateSaveDirectories(string minutes, string recording) {
        string kind = "纪要";
        try {
            var updated = cfg.Copy();
            if (minutes != null) updated.SetMeetingDirectory(ValidateSaveDirectory(minutes));
            kind = "录音";
            if (recording != null) updated.SetRecordingDirectory(ValidateSaveDirectory(recording));
            kind = "会议";
            if (!demoMode) SettingsStore.Save(updated);
            cfg.SaveDirectory = updated.SaveDirectory;
            cfg.PreviousSaveDirectories = updated.PreviousSaveDirectories;
            cfg.RecordingSaveDirectory = updated.RecordingSaveDirectory;
            cfg.PreviousRecordingDirectories = updated.PreviousRecordingDirectories;
            UpdateSaveFolderPaths();
            return true;
        } catch (Exception ex) {
            MessageBox.Show(Form.ActiveForm ?? this, ex.Message, "无法设置" + kind + "保存目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    static string ValidateSaveDirectory(string directory) {
        string fullPath = new DirectoryInfo(directory).FullName;
        Directory.CreateDirectory(fullPath);
        string probe = Path.Combine(fullPath, Guid.NewGuid().ToString("N") + ".tmp");
        using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1, FileOptions.DeleteOnClose)) stream.WriteByte(0);
        return fullPath;
    }

    void UpdateSaveFolderPaths() {
        saveFolderPath.Text = cfg.MeetingDirectory;
        recordingFolderPath.Text = cfg.RecordingDirectory;
        controlHints.SetToolTip(saveFolderPath, saveFolderPath.Text);
        controlHints.SetToolTip(recordingFolderPath, recordingFolderPath.Text);
    }

    void OpenSaveFolder(string directory) {
        try {
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        } catch (Exception ex) {
            MessageBox.Show(this, ex.Message, "无法打开保存目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void BuildContentCard() {
        tabs.Items = new[] { "会议纪要", "逐字稿" };
        tabs.SelectionChanged += delegate { ShowTab(); };

        screenButton.Click += async delegate { await AnalyzeScreen(false); };
        copyButton.Icon = IconKind.Copy;
        copyButton.Font = Ui.F(9.2f, FontStyle.Bold);
        copyButton.Click += delegate { CopyCurrent(); };
        exportButton.Icon = IconKind.Download;
        exportButton.Font = Ui.F(9.2f, FontStyle.Bold);
        exportButton.Click += delegate { Export(); };
        exportProgress.Font = Ui.F(10f, FontStyle.Bold);
        exportProgress.TextAlign = ContentAlignment.MiddleLeft;
        exportProgress.Padding = new Padding(Ui.S(12), 0, Ui.S(12), 0);
        exportProgress.AutoEllipsis = true;
        exportProgress.AccessibleRole = AccessibleRole.StatusBar;

        summaryHost.BackColor = Ui.Card;
        summaryHost.Padding = new Padding(Ui.S(16), Ui.S(8), Ui.S(10), Ui.S(8));
        transcriptHost.BackColor = Ui.Card;
        transcriptHost.Padding = new Padding(Ui.S(16), Ui.S(8), Ui.S(10), Ui.S(8));
        StyleBox(summaryBox);
        StyleBox(transcriptBox);
        summaryBox.Font = Ui.F(10.2f);
        transcriptBox.Font = Ui.F(10.2f);
        transcriptBox.MouseMove += delegate(object sender, MouseEventArgs e) {
            transcriptBox.Cursor = SpeakerAt(e.Location) != null || (CanPlayCurrent() && TranscriptTimeAt(e.Location) != null)
                ? Cursors.Hand : Cursors.IBeam;
        };
        transcriptBox.MouseClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return;
            var speaker = SpeakerAt(e.Location);
            if (speaker != null) RenameSpeaker(speaker);
            else if (CanPlayCurrent()) {
                var stamp = TranscriptTimeAt(e.Location);
                if (stamp != null) OpenPlayback(PlaybackForm.ParseStamp(stamp));
            }
        };
        summaryBox.MouseMove += delegate(object sender, MouseEventArgs e) {
            summaryBox.Cursor = SourceAt(e.Location) == null ? Cursors.IBeam : Cursors.Hand;
        };
        summaryBox.MouseClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left) JumpToSource(SourceAt(e.Location));
        };
        summaryHeading.Text = "会议纪要";
        transcriptHeading.Text = "逐字稿";
        foreach (var heading in new[] { summaryHeading, transcriptHeading }) {
            heading.Font = Ui.F(9.5f, FontStyle.Bold);
            heading.BackColor = Ui.Card;
            heading.TextAlign = ContentAlignment.MiddleLeft;
        }
        summaryHost.Controls.Add(summaryBox);
        transcriptHost.Controls.Add(transcriptBox);

        summaryEmpty.Title = "还没有会议纪要";
        summaryEmpty.Icon = IconKind.Spark;
        summaryEmpty.Dock = DockStyle.Fill;
        summaryHost.Controls.Add(summaryEmpty);
        summaryEmpty.BringToFront();

        transcriptEmpty.Title = "逐字稿会出现在这里";
        transcriptEmpty.Icon = IconKind.Sound;
        transcriptEmpty.Dock = DockStyle.Fill;
        transcriptHost.Controls.Add(transcriptEmpty);
        transcriptEmpty.BringToFront();
        SetupPreview();

        saveHint.Font = Ui.F(8.4f);
        saveHint.ForeColor = Ui.Faint;
        saveHint.BackColor = Ui.Card;
        saveHint.TextAlign = ContentAlignment.MiddleLeft;
        playbackButton.Icon = IconKind.Sound;
        playbackButton.Click += delegate { OpenPlayback(null); };
        bottomStats.Text = "0 段 · 0 字";
        bottomStats.Font = Ui.F(8.4f);
        bottomStats.ForeColor = Ui.Faint;
        bottomStats.BackColor = Ui.Card;
        bottomStats.TextAlign = ContentAlignment.MiddleRight;

        contentCard.Controls.AddRange(new Control[] {
            tabs, screenButton, copyButton, exportButton, busy, exportProgress, summaryHost, transcriptHost,
            bottomDivider, saveHint, playbackButton, bottomStats, summaryHeading, transcriptHeading, contentSeparator,
            contentToolbarBackground
        });
        contentSeparator.BringToFront();
        summaryHost.Visible = true;
        transcriptHost.Visible = false;
        ShowTab();
    }

    static void StyleBox(RichTextBox box) {
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Ui.Card;
        box.ForeColor = Ui.Body;
        box.ReadOnly = true;
        box.DetectUrls = true;
        box.HideSelection = false;
        box.ScrollBars = RichTextBoxScrollBars.Vertical;
        box.Dock = DockStyle.Fill;
        box.WordWrap = true;
        box.ShortcutsEnabled = true;
    }

    void ApplySettings() {
        titleField.Text = LocalSpeech.ToSimplifiedChinese(cfg.Title ?? "");
        styleDropdown.SelectedIndex = Math.Max(0, Math.Min(2, cfg.Style));
        int interval = Array.IndexOf(SummaryIntervals, cfg.SummaryIntervalSeconds);
        intervalDropdown.SelectedIndex = Math.Max(0, interval);
        cfg.SummaryIntervalSeconds = SummaryIntervals[intervalDropdown.SelectedIndex];
        micToggle.Checked = cfg.Mic;
        pinToggle.Checked = cfg.TopMost;
        keepAudioToggle.Checked = cfg.KeepAudio;
        TopMost = cfg.TopMost;
        wantMic = cfg.Mic;
        sourceSelector.SelectedValue = MeetingSource.Find(cfg.AudioSource);
        UpdateControls();
    }

    void ResetApi() {
        if (api == null) return;
        api.Dispose();
        api = null;
    }

    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        LayoutUi();
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Ui.ApplyTitleBar(Handle);
        if (!demoMode) {
            screenHotkeyRegistered = RegisterHotKey(Handle, ScreenHotkeyId, ModControl | ModShift | ModNoRepeat, (uint)Keys.F8);
            controlHints.SetToolTip(screenButton, screenHotkeyRegistered
                ? "全局快捷键 Ctrl + Shift + F8"
                : "全局快捷键 Ctrl + Shift + F8 未能注册，可点击这里截屏");
            if (!screenHotkeyRegistered)
                AppLog.Info("截屏快捷键注册失败：" + Marshal.GetLastWin32Error());
        }
    }

    protected override void OnHandleDestroyed(EventArgs e) {
        if (screenHotkeyRegistered) {
            UnregisterHotKey(Handle, ScreenHotkeyId);
            screenHotkeyRegistered = false;
        }
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message message) {
        if (message.Msg == WmHotkey && message.WParam.ToInt32() == ScreenHotkeyId) {
            if (screenHotkeyRegistered && IsWindowEnabled(message.HWnd))
                CaptureFromHotkey();
            return;
        }
        base.WndProc(ref message);
    }

    async void CaptureFromHotkey() {
        await AnalyzeScreen(true);
    }

    static WindowLayout LayoutFor(int width, WindowLayout last) {
        // A buffer on expansion prevents the panes bouncing while the edge is dragged.
        if (last == WindowLayout.SideBySide && width >= Ui.S(936)) return last;
        if (width >= Ui.S(970)) return WindowLayout.SideBySide;
        return WindowLayout.Stacked;
    }

    void LayoutUi() {
        if (!layoutReady || WindowState == FormWindowState.Minimized) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        var layout = LayoutFor(w, currentLayout);
        bool changed = currentLayout != layout;
        POINT summaryScroll = new POINT(), transcriptScroll = new POINT();
        bool restoreSummary = changed && summaryBox.IsHandleCreated && summaryBox.Visible && GetScroll(summaryBox, out summaryScroll);
        bool restoreTranscript = changed && transcriptBox.IsHandleCreated && transcriptBox.Visible && GetScroll(transcriptBox, out transcriptScroll);
        currentLayout = layout;
        int headerH = Ui.S(44);
        header.SetBounds(0, 0, w, headerH);
        body.SetBounds(0, headerH, w, Math.Max(0, h - headerH));

        int pad = Ui.S(10), gap = Ui.S(8), inner = w - pad * 2;
        int bodyH = body.Height;
        if (inner < 1 || bodyH < 1) return;
        bool wrapToolbar = inner < Ui.S(638);
        bool wrapSettings = inner < Ui.S(730);
        bool twoFieldRows = inner < Ui.S(500);
        int statusH = Ui.S(wrapToolbar ? 91 : 54);
        int optionsRowsHeight = twoFieldRows ? 129 : wrapSettings ? 81 : 56;
        int optionsH = meetingOptionsOpen ? Ui.S(optionsRowsHeight + 105) : 0;
        int optionsTop = pad + statusH + gap;
        int contentTop = optionsTop + (meetingOptionsOpen ? optionsH + gap : 0);
        body.SuspendLayout();
        statusCard.SetBounds(pad, pad, inner, statusH);
        settingsCard.SetBounds(pad, optionsTop, inner, optionsH);
        settingsCard.Visible = meetingOptionsOpen;
        contentCard.SetBounds(pad, contentTop, inner, Math.Max(Ui.S(105), bodyH - contentTop - pad));
        LayoutStatusBar(wrapToolbar);
        if (meetingOptionsOpen) LayoutSettingsCard(wrapSettings, twoFieldRows, Ui.S(optionsRowsHeight));
        LayoutContentCard();
        body.ResumeLayout(false);
        if (changed) ShowTab();
        if (restoreSummary) SetScroll(summaryBox, summaryScroll);
        if (restoreTranscript) SetScroll(transcriptBox, transcriptScroll);
    }

    void LayoutStatusBar(bool wrap) {
        int w = statusCard.Width;
        timerLabel.Font = Ui.F(14f, FontStyle.Bold);
        int side = Ui.S(10);
        int buttonY = Ui.S(wrap ? 52 : 10);
        int buttonH = Ui.S(34);
        int settingsWidth = Ui.S(91);
        int testWidth = Ui.S(99);
        int recordWidth = Ui.S(106);
        int buttonGap = Ui.S(6);

        meetingOptions.SetBounds(w - side - settingsWidth, wrap ? Ui.S(9) : buttonY, settingsWidth, buttonH);
        int timerX = wrap ? meetingOptions.Left - Ui.S(111) : Math.Min(Ui.S(220), w - Ui.S(520));
        statusBlock.SetBounds(side, Ui.S(3), timerX - side - Ui.S(5), Ui.S(47));
        int timerHeight = Ui.S(28);
        int timerY = meetingOptions.Top + (meetingOptions.Height - timerHeight) / 2;
        timerLabel.SetBounds(timerX, timerY, Ui.S(104), timerHeight);
        meter.SetBounds(timerX, timerLabel.Bottom + Ui.S(1), timerLabel.Width, Ui.S(7));

        int testX = (wrap ? w - side : meetingOptions.Left - buttonGap) - testWidth;
        int sourceX = wrap ? side : timerLabel.Right + Ui.S(9);
        int maxSourceWidth = testX - 2 * buttonGap - recordWidth - sourceX;
        int sourceWidth = wrap ? maxSourceWidth : Math.Min(Ui.S(178), maxSourceWidth);
        sourceSelector.SetBounds(sourceX, buttonY, sourceWidth, buttonH);
        int recordX = sourceSelector.Right + buttonGap;
        startButton.SetBounds(recordX, buttonY, recordWidth, buttonH);
        pauseButton.Bounds = startButton.Bounds;
        testButton.SetBounds(testX, buttonY, testWidth, buttonH);
        retryButton.Bounds = testButton.Bounds;
        stopButton.Bounds = testing ? startButton.Bounds : testButton.Bounds;
    }

    void LayoutSettingsCard(bool wrap, bool twoRows, int folderRowY) {
        var labelsInSettings = (Control[])settingsCard.Tag;
        var title = labelsInSettings[0];
        var styleLabel = labelsInSettings[1];
        int w = settingsCard.Width;
        int y = Ui.S(5);
        int toggleGroupWidth = Ui.S(ToggleGroupWidth);
        int available = w - Ui.S(24) - (wrap ? 0 : toggleGroupWidth + Ui.S(12));
        int columns = twoRows ? 2 : 3;
        int gap = Ui.S(8);
        int cell = (available - (columns - 1) * gap) / columns;
        micToggle.Compact = pinToggle.Compact = keepAudioToggle.Compact = true;
        var labels = new[] { title, styleLabel, intervalLabel };
        Control[] fields = { titleField, styleDropdown, intervalDropdown };
        for (int i = 0; i < fields.Length; i++) {
            int left = Ui.S(12) + i % columns * (cell + gap);
            int top = y + i / columns * Ui.S(47);
            labels[i].SetBounds(left, top, cell, Ui.S(17));
            fields[i].SetBounds(left, top + Ui.S(18), cell, Ui.S(FieldHeight));
        }

        int toggleX = wrap ? Ui.S(12) : w - Ui.S(12) - toggleGroupWidth;
        int toggleY = Ui.S(wrap ? (twoRows ? 100 : 52) : 23);
        int toggleGap = Ui.S(wrap ? 8 : 14);
        int rowWidth = wrap ? available : toggleGroupWidth;
        int toggleWidth = (rowWidth - 2 * toggleGap - Ui.S(6)) / 3;
        micToggle.SetBounds(toggleX, toggleY, toggleWidth + Ui.S(6), Ui.S(26));
        keepAudioToggle.SetBounds(micToggle.Right + toggleGap, toggleY, toggleWidth, Ui.S(26));
        pinToggle.SetBounds(keepAudioToggle.Right + toggleGap, toggleY, toggleWidth, Ui.S(26));

        LayoutUpdateRow(folderRowY + Ui.S(66));
        LayoutFolderRow(saveFolderLabel, saveFolderPath, changeFolder, openFolder, folderRowY);
        LayoutFolderRow(recordingFolderLabel, recordingFolderPath, changeRecordingFolder, openRecordingFolder, folderRowY + Ui.S(33));
    }

    void LayoutFolderRow(Label label, Label path, FlatButton change, FlatButton open, int y) {
        int inset = Ui.S(12), gap = Ui.S(8), height = Ui.S(28);
        label.SetBounds(inset, y, Ui.S(60), height);
        open.SetBounds(settingsCard.Width - inset - Ui.S(89), y, Ui.S(89), height);
        change.SetBounds(open.Left - gap - Ui.S(52), y, Ui.S(52), height);
        int pathX = label.Right + gap;
        path.SetBounds(pathX, y, Math.Max(0, change.Left - gap - pathX), height);
    }

    void LayoutContentCard() {
        int inset = Ui.S(10), w = contentCard.Width, h = contentCard.Height, iw = w - inset * 2;
        bool sideBySide = currentLayout == WindowLayout.SideBySide;
        int exportWidth = Math.Max(Ui.S(152), exportButton.GetPreferredSize(Size.Empty).Width);
        int otherActionsWidth = Ui.S(69) + Ui.S(64);
        exportWidth = Math.Min(exportWidth, iw - otherActionsWidth);
        int toolbarWidth = exportWidth + otherActionsWidth;
        bool wrap = !sideBySide && iw < Math.Max(Ui.S(448), toolbarWidth + Ui.S(174));
        int btnY = Ui.S(wrap ? 44 : 8);
        exportButton.SetBounds(w - inset - exportWidth, btnY, exportWidth, Ui.S(33));
        copyButton.SetBounds(exportButton.Left - Ui.S(69), btnY, Ui.S(63), Ui.S(33));
        screenButton.SetBounds(copyButton.Left - Ui.S(64), btnY, Ui.S(58), Ui.S(33));
        int tabWidth = wrap ? iw : Math.Min(Ui.S(230), screenButton.Left - inset - Ui.S(8));
        tabs.SetBounds(inset, Ui.S(7), tabWidth, Ui.S(31));
        tabs.Visible = !sideBySide;
        int top = Ui.S(wrap ? 84 : 47);
        contentToolbarBackground.SetBounds(inset, Ui.S(4), iw, top - Ui.S(7));
        exportProgress.SetBounds(inset, top, iw, Ui.S(46));
        if (exportProgress.Text.Length > 0) top += exportProgress.Height + Ui.S(4);
        int contentH = Math.Max(0, h - top - Ui.S(42));
        int footerTop = h - Ui.S(37);
        busy.SetBounds(inset, Ui.S(wrap ? 78 : 43), iw, Ui.S(2));
        summaryHeading.Visible = transcriptHeading.Visible = contentSeparator.Visible = sideBySide;
        if (sideBySide) {
            int divider = inset + iw * 58 / 100;
            summaryHeading.SetBounds(inset + Ui.S(10), Ui.S(8), divider - inset - Ui.S(16), Ui.S(33));
            transcriptHeading.SetBounds(divider + Ui.S(12), Ui.S(8), screenButton.Left - divider - Ui.S(16), Ui.S(33));
            int separatorInset = Math.Min(Ui.S(28), contentH / 5);
            int separatorTop = top + separatorInset;
            int separatorHeight = Math.Max(0, footerTop - separatorInset - separatorTop);
            contentSeparator.SetBounds(divider, separatorTop, Ui.S(1), separatorHeight);
            summaryHost.SetBounds(inset, top, divider - inset - Ui.S(7), contentH);
            transcriptHost.SetBounds(divider + Ui.S(8), top, w - inset - divider - Ui.S(8), contentH);
        } else {
            summaryHost.SetBounds(inset, top, iw, contentH);
            transcriptHost.Bounds = summaryHost.Bounds;
        }
        bottomDivider.SetBounds(inset, footerTop, iw, 1);
        saveHint.AutoEllipsis = true;
        saveHint.SetBounds(inset, h - Ui.S(34), Math.Max(0, iw - Ui.S(197)), Ui.S(26));
        playbackButton.SetBounds(w - inset - Ui.S(196), h - Ui.S(34), Ui.S(96), Ui.S(27));
        bottomStats.SetBounds(w - inset - Ui.S(96), h - Ui.S(34), Ui.S(96), Ui.S(26));
    }

    void ShowTab() {
        bool summary = tabs.SelectedIndex == 0;
        bool both = currentLayout == WindowLayout.SideBySide;
        summaryHost.Visible = both || summary;
        transcriptHost.Visible = both || !summary;
        if (!both) {
            if (summary) summaryHost.BringToFront(); else transcriptHost.BringToFront();
        }
    }

    // ---------- settings ----------

    void OpenAppearance() {
        using (var dialog = new AppearanceForm(cfg.Appearance, ChangeAppearance)) dialog.ShowDialog(this);
    }

    bool ChangeAppearance(string id) {
        if (id == Ui.Palette.Id) return true;
        var updated = cfg.Copy();
        updated.Appearance = id;
        try { if (!demoMode) SettingsStore.Save(updated); }
        catch (Exception ex) {
            AppLog.Warn("无法保存外观", ex);
            MessageBox.Show(Form.ActiveForm ?? this, ex.Message, "无法保存外观", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        cfg.Appearance = updated.Appearance;
        ApplyAppearance();
        return true;
    }

    void ApplyAppearance() {
        var active = ActiveControl;
        Ui.UseAppearance(cfg.Appearance);
        Ui.ApplyTitleBar(Handle);
        BackColor = body.BackColor = Ui.Page;
        ApplyCardColors();
        if (soundTestWindow != null) soundTestWindow.ApplyAppearance();
        previewToggle.BackColor = Ui.Card;
        timerLabel.ForeColor = Ui.Ink;
        saveHint.ForeColor = bottomStats.ForeColor = Ui.Muted;
        var labels = (Control[])settingsCard.Tag;
        daily.ForeColor = Ui.Body;
        daily.BackColor = Ui.Card;
        labels[0].ForeColor = Ui.Ink;
        labels[1].ForeColor = intervalLabel.ForeColor = Ui.Muted;
        saveFolderLabel.ForeColor = recordingFolderLabel.ForeColor = Ui.Ink;
        saveFolderPath.ForeColor = recordingFolderPath.ForeColor = Ui.Body;
        titleField.Box.BackColor = Ui.Content;
        titleField.Box.ForeColor = Ui.Ink;
        ShowTab();

        bool wasDirty = dirty;
        RecolorText(transcriptBox, RefreshTranscriptNames);
        RecolorText(summaryBox, delegate { RenderSummary(DisplayedNotes(), true); });
        dirty = wasDirty;
        if (active != null) ActiveControl = active;
        Invalidate(true);
    }

    void ApplyCardColors() {
        foreach (var card in new[] { statusCard, settingsCard, contentCard }) {
            Color surface = card == statusCard ? Ui.SoftIndigo : card == settingsCard ? Ui.MainChrome : Ui.Card;
            card.CardColor = card.BackColor = surface;
            card.BorderColor = Ui.Line;
            foreach (Control child in card.Controls) child.BackColor = surface;
        }
        foreach (var toolbarControl in new Control[] {
            contentToolbarBackground, tabs, summaryHeading, transcriptHeading, screenButton, copyButton, exportButton
        }) toolbarControl.BackColor = Ui.MainChrome;
        summaryHeading.ForeColor = transcriptHeading.ForeColor = Ui.Ink;
        contentSeparator.BackColor = Ui.Line;
        UpdateExportProgress();
    }

    static void RecolorText(RichTextBox box, Action draw) {
        int start = box.SelectionStart, length = box.SelectionLength;
        POINT scroll;
        bool restore = GetScroll(box, out scroll);
        box.BackColor = Ui.Card;
        box.ForeColor = Ui.Body;
        if (box.TextLength > 0) draw();
        box.Select(start, length);
        if (restore) SetScroll(box, scroll);
    }

    void OpenSettings(bool firstRun) {
        if (draining || transcribing || connecting) return;
        if (recording) {
            statusBlock.Set("正在记录", "本次会议结束后再修改 API 设置", Ui.Amber, true);
            return;
        }
        if (firstRun && cfg.ApiProfiles.Count == 0) {
            using (var editor = new SettingsForm(new ApiProfile(), true)) {
                if (editor.ShowDialog(this) != DialogResult.OK) return;
                var updated = cfg.Copy();
                updated.ApiProfiles.Add(editor.Profile);
                updated.ActiveApiProfileId = editor.Profile.Id;
                try { SettingsStore.Save(updated); }
                catch (Exception ex) { ShowError("无法保存 API 配置", ex.Message); return; }
                cfg = updated;
            }
        } else {
            using (var dialog = new ApiProfilesForm(cfg)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                cfg = dialog.Settings;
            }
        }
        ResetApi();
        summaryBlocked = false;
        retryAfter = DateTime.MinValue;
        if (cfg.ApiConfigured && summaryQueue.Count > 0) {
            EnsureApi();
            DrainSummaries();
        }
        ApplySettings();
        if (!failed) UpdateIdleStatus();
    }

    bool EnsureApi() {
        if (!cfg.ApiConfigured) {
            OpenSettings(true);
            if (!cfg.ApiConfigured) {
                statusBlock.Set("需要配置 API", "在设置中添加配置，再选择本次会议使用的 API", Ui.Amber, false);
                return false;
            }
        }
        var profile = cfg.ActiveApiProfile;
        if (api == null) api = new MinutesApi(profile.BaseUrl, profile.Key, profile.Model);
        return true;
    }

    LocalSpeech Speech {
        get {
            if (speech == null) speech = new LocalSpeech(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "local-speech"));
            return speech;
        }
    }

    // ---------- capture ----------

    async Task StartRecording() {
        if (recording || draining || transcribing || connecting || analyzingScreen) return;
        if (!EnsureApi()) return;
        try { var ignored = Speech; } catch (Exception ex) {
            statusBlock.Set("缺少转写组件", ex.Message, Ui.Red, false);
            return;
        }
        var source = SelectedSource;
        int pid;
        connecting = true;
        statusBlock.Set("正在连接会议", "", Ui.Amber, true);
        UpdateControls();
        try {
            pid = await Task.Run(new Func<int>(source.FindProcess));
        } catch (Exception ex) {
            connecting = false;
            if (!IsDisposed) ShowError("没有找到可采集的会议", ex.Message, showStatusDetails: false);
            return;
        }
        if (IsDisposed) return;
        connecting = false;
        if (dirty || pending.Count > 0 || summaryQueue.Count > 0) {
            var answer = MessageBox.Show(this, "开始新会议会清空当前窗口的内容。继续？", "开始新会议", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) { UpdateIdleStatus(); UpdateControls(); return; }
        }
        autoTitle = terminology = "";
        reviewQueued = false;
        termRecords.Clear();
        pendingTermEdits = null;
        notes = "";
        screenNotes.Clear();
        meetingModel = "";
        summaryBox.Clear();
        transcriptBox.Clear();
        pending.Clear();
        summaryQueue.Clear();
        speakerSession = Guid.NewGuid().ToString("N");
        speakerWarning = false;
        transcriptOffsets.Clear();
        transcriptStamps.Clear();
        transcriptLines.Clear();
        seenSpeakers.Clear();
        speakerNames.Clear();
        recentSpeakerContext = "";
        retryAfter = DateTime.MinValue;
        summaryError = "";
        summaryBlocked = false;
        segCount = 0;
        lastDuration = TimeSpan.Zero;
        lastSavedPath = "";
        recordingPath = "";
        dirty = false;
        failed = false;
        captureError = "";
        halt = false;
        paused = false;
        wantMic = micToggle.Checked;
        recording = true;
        testing = false;
        meetingEndedByUser = false;
        sessionSaveDirectory = cfg.MeetingDirectory;
        sessionRecordingDirectory = cfg.RecordingDirectory;
        startedAt = DateTime.Now;
        MeetingRecording audio = null;
        if (keepAudioToggle.Checked) {
            try {
                string draft = NextDraftPath();
                Directory.CreateDirectory(sessionRecordingDirectory);
                string wav = Path.Combine(sessionRecordingDirectory, Path.GetFileNameWithoutExtension(draft) + ".wav");
                audio = new MeetingRecording(wav);
                lastSavedPath = draft;
                recordingPath = wav;
            } catch (Exception ex) {
                AppLog.Warn("无法保存原声", ex);
                saveHint.Text = "无法保存原声 · 逐字稿仍会记录";
            }
        }
        clock.Reset();
        nextSummaryAt = TimeSpan.FromSeconds(cfg.SummaryIntervalSeconds);
        clock.Start();
        timerLabel.Text = "00:00:00";
        Interlocked.Exchange(ref lastSignal, 0);
        statusBlock.Set("正在记录", "", Ui.Red, true);
        UpdateStats();
        UpdateControls();
        BeginPreview();
        var captureTask = Task.Run(delegate { CaptureAudio(pid, source.Name, false, audio); });
    }

    async Task StartSoundTest() {
        if (recording || draining || transcribing || connecting || closing) return;
        var source = SelectedSource;
        if (soundTestWindow != null) soundTestWindow.Close();
        var window = new SoundTestForm(source.Name, StopSoundTest);
        soundTestWindow = window;
        window.FormClosed += delegate {
            soundTestWindow = null;
            StopSoundTest();
        };

        connecting = true;
        statusBlock.Set("正在连接音源", "", Ui.Amber, true);
        UpdateControls();
        window.Show(this);

        int pid = 0;
        string error = null;
        try {
            pid = await Task.Run(new Func<int>(source.FindProcess));
        } catch (Exception ex) {
            error = ex.Message;
            AppLog.Info("声音测试：" + error);
        } finally {
            connecting = false;
        }
        if (IsDisposed) return;
        if (window.IsDisposed) {
            UpdateIdleStatus();
            UpdateControls();
            return;
        }
        if (error != null) {
            SetSoundTestResult("声音测试失败", error, Ui.Red);
            UpdateControls();
            return;
        }

        halt = false;
        paused = false;
        wantMic = micToggle.Checked;
        recording = true;
        testing = true;
        captureError = "";
        Interlocked.Exchange(ref lastSignal, 0);
        Interlocked.Exchange(ref levelPeak, 0);
        statusBlock.Set("声音测试中", "", Ui.Amber, true);
        window.StartListening(source.Name);
        UpdateControls();
        var captureTask = Task.Run(delegate { CaptureAudio(pid, source.Name, true); });
    }

    void StopSoundTest() {
        if (!testing || halt) return;
        halt = true;
        statusBlock.Set("正在停止测试", "", Ui.Amber, false);
        if (soundTestWindow != null) soundTestWindow.StopListening();
        UpdateControls();
    }

    void SetSoundTestResult(string title, string detail, Color color) {
        statusBlock.Set(title, "", color, false);
        if (soundTestWindow != null) soundTestWindow.ShowResult(title, detail);
    }

    static int Peak(byte[] buffer) {
        int peak = 0;
        for (int i = 0; i + 1 < buffer.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(buffer, i)));
        return peak;
    }

    void CaptureAudio(int pid, string sourceName, bool preview, MeetingRecording audio = null) {
        var captureClock = new Stopwatch();
        var from = TimeSpan.Zero;
        Mic local = null;
        using (var meetingStream = new MemoryStream())
        using (var micStream = new MemoryStream()) {
            try {
                using (var process = Process.GetProcessById(pid))
                using (var loop = new Loop(pid)) {
                    captureClock.Start();
                    while (!halt) {
                        if (process.HasExited) throw new IOException(sourceName + "已退出");
                        var remote = loop.Read();
                        if (paused || !captureClock.IsRunning) {
                            if (paused) captureClock.Stop();
                            else captureClock.Start();
                            if (local != null) local.Read();
                            Thread.Sleep(20);
                            continue;
                        }
                        int peak = Peak(remote);
                        if (peak > 24) {
                            Interlocked.Exchange(ref lastSignal, DateTime.UtcNow.Ticks);
                            Interlocked.Exchange(ref levelPeak, peak);
                        }
                        if (!preview) WriteTrack(meetingStream, remote, captureClock.Elapsed - from, audio != null);
                        if (wantMic && local == null) local = new Mic();
                        if (!wantMic && local != null) { local.Dispose(); local = null; }
                        if (local != null) {
                            var mine = local.Read();
                            if (!preview) WriteTrack(micStream, mine, captureClock.Elapsed - from, audio != null);
                        }
                        if (!preview) FeedPreview(meetingStream, micStream, from.Ticks);
                        if (captureClock.Elapsed - from >= TimeSpan.FromSeconds(SegmentSeconds)) {
                            var end = captureClock.Elapsed;
                            PostSegment(preview, meetingStream, micStream, from, end, ref audio);
                            from = end;
                        }
                        Thread.Sleep(20);
                    }
                    if (!preview && !paused && captureClock.IsRunning) {
                        WriteTrack(meetingStream, loop.Read(), captureClock.Elapsed - from, audio != null);
                        if (local != null)
                            WriteTrack(micStream, local.Read(), captureClock.Elapsed - from, audio != null);
                    }
                }
            } catch (Exception ex) {
                captureError = ex.Message;
                AppLog.Warn("音频采集失败", ex);
            } finally {
                if (local != null) local.Dispose();
                PostSegment(preview, meetingStream, micStream, from, captureClock.Elapsed, ref audio);
                CloseRecording(audio);
            }
        }
        OnUi(delegate { CaptureEnded(); });
    }

    static void WriteTrack(MemoryStream track, byte[] samples, TimeSpan position, bool timed) {
        if (timed) MeetingRecording.WriteTimed(track, samples, position);
        else track.Write(samples, 0, samples.Length);
    }

    void CloseRecording(MeetingRecording audio) {
        if (audio == null) return;
        try { audio.Dispose(); }
        catch (Exception ex) { AppLog.Warn("关闭原声文件失败", ex); }
    }

    void PostSegment(bool preview, MemoryStream meeting, MemoryStream mic, TimeSpan from, TimeSpan to,
            ref MeetingRecording audio) {
        if (preview) {
            meeting.SetLength(0);
            mic.SetLength(0);
            return;
        }
        var meetingBytes = meeting.ToArray();
        var micBytes = mic.ToArray();
        meeting.SetLength(0);
        mic.SetLength(0);
        if (to <= from) return;
        if (audio != null) {
            try { audio.Append(meetingBytes, micBytes, to); }
            catch (Exception ex) {
                AppLog.Warn("无法继续保存原声", ex);
                CloseRecording(audio);
                audio = null;
                OnUi(delegate { saveHint.Text = "录音保存中断 · 逐字稿仍会记录"; });
            }
        }
        var segment = new Segment {
            From = from, To = to,
            Meeting = Peak(meetingBytes) > 24 ? meetingBytes : null,
            Mic = Peak(micBytes) > 24 ? micBytes : null
        };
        if (segment.Meeting == null && segment.Mic == null) {
            if (showPreview) OnUi(delegate { ClearPreview(from.Ticks); });
            return;
        }
        segment.QueuedAt = Stopwatch.GetTimestamp();
        OnUi(delegate {
            pending.Enqueue(segment);
            if (pending.Count >= MaxPendingAudioSeconds / SegmentSeconds && !halt) {
                halt = true;
                captureError = "处理速度落后，已暂停采集以保留待处理片段";
            }
            TranscribePending();
        });
    }

    async void TranscribePending() {
        if (transcribing || failed) return;
        transcribing = true;
        UpdateControls();
        try {
            while (pending.Count > 0) {
                var segment = pending.Peek();
                var processing = Stopwatch.StartNew();
                double queuedSeconds = (Stopwatch.GetTimestamp() - segment.QueuedAt) / (double)Stopwatch.Frequency;
                if (segment.Meeting != null) {
                    var audio = segment.Meeting;
                    var session = speakerSession;
                    segment.Remote = await Task.Run(delegate { return Speech.TranscribeDetailed(audio, session,
                        "meeting", segment.From.TotalSeconds, segment.To.TotalSeconds); });
                    ReportSpeakerWarning(segment.Remote.SpeakerWarning);
                    segment.Meeting = null;
                }
                if (segment.Mic != null) {
                    var audio = segment.Mic;
                    var session = speakerSession;
                    segment.Local = await Task.Run(delegate { return Speech.TranscribeDetailed(audio, session,
                        "mic", segment.From.TotalSeconds, segment.To.TotalSeconds); });
                    ReportSpeakerWarning(segment.Local.SpeakerWarning);
                    segment.Mic = null;
                }
                var lines = new List<SpeechLine>();
                if (segment.Remote != null) {
                    lines.AddRange(segment.Remote.Lines);
                    if (lines.Count == 0 && !string.IsNullOrWhiteSpace(segment.Remote.Text))
                        lines.Add(new SpeechLine { Text = segment.Remote.Text, Speaker = "会议 · 未区分" });
                }
                if (segment.Local != null) {
                    foreach (var line in segment.Local.Lines) {
                        string label = line.Speaker ?? "";
                        if (label.StartsWith("会议 · ", StringComparison.Ordinal)) label = label.Substring("会议 · ".Length);
                        lines.Add(new SpeechLine { Seconds = line.Seconds, EndSeconds = line.EndSeconds, Text = line.Text,
                            Speaker = "麦克风 · " + (label.Length > 0 ? label : "未区分") });
                    }
                    if (segment.Local.Lines.Count == 0 && !string.IsNullOrWhiteSpace(segment.Local.Text))
                        lines.Add(new SpeechLine { Text = segment.Local.Text, Speaker = "麦克风 · 未区分" });
                }
                lines.Sort((left, right) => left.Seconds.CompareTo(right.Seconds));
                double speechSeconds = processing.Elapsed.TotalSeconds;
                pending.Dequeue();
                var added = CommitSegment(segment, lines);
                segCount++;
                if (lines.Count > 0) {
                    if (added.Length > 0) summaryQueue.Enqueue(added);
                    double displaySeconds = processing.Elapsed.TotalSeconds - speechSeconds;
                    UpdateExportProgress();
                    lastDuration = clock.Elapsed;
                    AutoSave();
                    double saveSeconds = processing.Elapsed.TotalSeconds - speechSeconds - displaySeconds;
                    double duration = (segment.To - segment.From).TotalSeconds;
                    if (segCount == 1 || segCount % 6 == 0 || queuedSeconds >= 1 || speechSeconds >= duration) {
                        AppLog.Info(string.Format("逐字稿第 {0} 段 · 音频 {1:0.0} 秒 · 排队 {2:0.0} 秒 · 转写及发言人识别 {3:0.0} 秒 · 显示 {4:0.00} 秒 · 保存及状态更新 {5:0.00} 秒 · 剩余 {6} 段",
                            segCount, duration, queuedSeconds, speechSeconds, displaySeconds, saveSeconds, pending.Count));
                    }
                    DrainSummaries();
                }
                UpdateStats();
            }
        } catch (Exception ex) {
            failed = true;
            halt = true;
            captureError = "本机转写失败：" + Shorten(ex.Message, 90);
            AppLog.Warn("本机转写失败", ex);
        } finally {
            transcribing = false;
            if (!recording && !closing) { QueueReview(); DrainSummaries(); }
            SetMeetingStatus();
            UpdateControls();
            CloseWhenReady();
        }
    }

    async void DrainSummaries(bool force = false) {
        if (api == null || draining || closing || summaryBlocked || summaryQueue.Count == 0
            || DateTime.UtcNow < retryAfter) return;
        if (!force && recording && !testing && summaryError.Length == 0 && clock.Elapsed < nextSummaryAt) return;
        nextSummaryAt = clock.Elapsed + TimeSpan.FromSeconds(cfg.SummaryIntervalSeconds);
        draining = true;
        busy.Active = true;
        UpdateControls();
        try {
            int remaining = summaryQueue.Count;
            while (remaining > 0 && !closing) {
                bool retrying = summaryError.Length > 0;
                bool catchUp = !recording || halt;
                int segmentLimit = Math.Min(remaining, retrying ? 4 : catchUp ? 12 : 8);
                int characterLimit = retrying ? 2600 : catchUp ? 7000 : 4600;
                var batch = new StringBuilder();
                int count = 0;
                bool review = summaryQueue.Peek().StartsWith("\0", StringComparison.Ordinal);
                foreach (var segment in summaryQueue) {
                    if (segment.StartsWith("\0", StringComparison.Ordinal)) {
                        if (count==0) { batch.Append(ReviewText(segment)); count=1; }
                        break;
                    }
                    if (count == segmentLimit || (count > 0 && batch.Length + segment.Length > characterLimit)) break;
                    batch.Append(segment);
                    count++;
                }
                string fresh = batch.ToString();
                if (string.IsNullOrWhiteSpace(fresh)) {
                    summaryQueue.Dequeue();
                    remaining--;
                    continue;
                }
                var eligible = new HashSet<string>(seenSpeakers);
                summaryBatchInFlight = count;
                summaryRequestClock.Restart();
                UpdateExportProgress();
                string hints = "", updated = "";
                if (pendingTermEdits == null) {
                    hints = TermLibrary.Hints(cfg, terminology, MeetingTitle + " " + recentSpeakerContext + " " + fresh);
                    updated = await api.SummarizeAsync(notes, fresh, cfg.Style, cfg.Title,
                        speakerNames.Confirmed(), review ? "" : recentSpeakerContext, hints, autoTitle, review, clock.Elapsed);
                    if (IsDisposed) return;
                    if (review && !closing && cfg.EnabledTerms != 0 && updated.Trim() == "[NO_CONTENT]")
                        pendingTermEdits = await RecoverTermsAsync(summaryQueue.Peek());
                    if (IsDisposed) return;
                }
                if (pendingTermEdits != null) {
                    UpdateExportProgress();
                    fresh = ReviewText(summaryQueue.Peek(), pendingTermEdits.Edits);
                    updated = await api.SummarizeAsync(notes, fresh, cfg.Style, cfg.Title,
                        speakerNames.Confirmed(), "", "", autoTitle, true, clock.Elapsed, syncTerms: true);
                    if (IsDisposed) return;
                    // A sync response cannot start a second round of transcript changes.
                    updated = updated.Split(new[] { "[TERMS]" }, StringSplitOptions.None)[0].Trim();
                }
                string evidence = recentSpeakerContext + fresh;
                string previousNotes = notes;
                notes = ReadMinutes(ApplySpeakerSuggestions(LocalSpeech.ToSimplifiedChinese(updated), evidence, eligible), fresh, hints);
                if (pendingTermEdits != null) {
                    if (notes == previousNotes) termRecords.AddRange(pendingTermEdits.Records);
                    ApplyEdits(pendingTermEdits.Edits);
                    pendingTermEdits = null;
                }
                AppLog.Info("纪要已更新 · " + count + " 段 · API 用时 " + summaryRequestClock.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
                summaryBatchInFlight = 0;
                recentSpeakerContext = RecentContext(evidence);
                meetingModel = api.Model;
                for (int i = 0; i < count; i++) summaryQueue.Dequeue();
                remaining -= count;
                summaryError = "";
                retryAfter = DateTime.MinValue;
                RenderSummary(DisplayedNotes());
                AutoSave();
                if (summaryQueue.Count > 0) UpdateExportProgress();
            }
        } catch (Exception ex) {
            if (IsDisposed) return;
            var apiError = ex as ApiException;
            summaryBlocked = apiError != null && apiError.Status >= 400 && apiError.Status < 500 && apiError.Status != 429;
            retryAfter = DateTime.UtcNow.AddSeconds(20);
            summaryError = Shorten(ex.Message, 100);
            AppLog.Warn("纪要生成暂缓，逐字稿继续保存", ex);
        } finally {
            summaryBatchInFlight = 0;
            summaryRequestClock.Stop();
            draining = false;
            if (!IsDisposed) {
                busy.Active = false;
                SetMeetingStatus();
                UpdateControls();
                CloseWhenReady();
            }
        }
    }

    void CaptureEnded() {
        bool wasTesting = testing;
        if (!wasTesting) EndPreview();
        paused = false;
        recording = false;
        testing = false;
        if (wasTesting) {
            if (captureError.Length > 0) {
                SetSoundTestResult("声音测试失败", captureError, Ui.Red);
            } else if (Interlocked.Read(ref lastSignal) > 0) {
                SetSoundTestResult("声音测试结束", "已采到会议声音，可以开始记录", Ui.Green);
            } else {
                SetSoundTestResult("未检测到会议声音", "请确认音源选择正确，且会议中有人说话", Ui.Amber);
            }
        } else {
            clock.Stop();
            QueueReview();
            lastDuration = clock.Elapsed;
            if (dirty || summaryQueue.Count > 0 || recordingPath.Length > 0) AutoSave();
            SetMeetingStatus();
            DrainSummaries();
        }
        UpdateControls();
        CloseWhenReady();
    }

    void ReportSpeakerWarning(bool warning) {
        if (!warning || speakerWarning) return;
        speakerWarning = true;
        AppLog.Info("发言人分离暂不可用");
    }

    void SetMeetingStatus() {
        if (testing) return;
        string finishingDetail = meetingEndedByUser ? "纪要还在生成…" : "";
        if (recording && halt) {
            statusBlock.Set("正在结束", finishingDetail, Ui.Amber, false);
        } else if (recording && paused) {
            statusBlock.Set("已暂停", "", Ui.Amber, false);
        } else if (recording) {
            statusBlock.Set("正在记录", "", Ui.Red, true);
        } else if (transcribing) {
            statusBlock.Set("正在转写剩余片段", finishingDetail, Ui.Amber, false);
        } else if (captureError.Length > 0) {
            statusBlock.Set("采集中断", captureError, Ui.Red, false);
        } else if (summaryQueue.Count > 0) {
            statusBlock.Set("逐字稿已保存", finishingDetail, Ui.Amber, false);
        } else if (transcriptBox.TextLength > 0) {
            statusBlock.Set("本次纪要已完成", "共 " + segCount + " 段 · 用时 " + FormatDuration(lastDuration), Ui.Green, false);
        } else {
            statusBlock.Set("已结束", "本次没有检测到可转写的发言", Ui.Muted, false);
        }
    }

    void CloseWhenReady() {
        if (!closing || recording || transcribing) return;
        Close();
    }

    void Retry() {
        if (draining || closing) return;
        if (failed && !recording) {
            failed = false;
            captureError = "";
            TranscribePending();
        }
        if (!EnsureApi()) return;
        summaryBlocked = false;
        retryAfter = DateTime.MinValue;
        DrainSummaries(true);
    }

    void ShowError(string title, string message, bool showStatusDetails = true) {
        AppLog.Info(title + "：" + message);
        statusBlock.Set(title, showStatusDetails ? Shorten(message, 120) : "", Ui.Red, false);
        UpdateControls();
        MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ---------- transcript & summary ----------

    const string SuggestionsStart = "[SPEAKER_SUGGESTIONS]";
    const string SuggestionsEnd = "[/SPEAKER_SUGGESTIONS]";

    string ApplySpeakerSuggestions(string result, string evidence, HashSet<string> eligible) {
        int start = result.LastIndexOf(SuggestionsStart, StringComparison.Ordinal);
        if (start < 0) return result;
        int content = start + SuggestionsStart.Length;
        int end = result.IndexOf(SuggestionsEnd, content, StringComparison.Ordinal);
        if (end < 0) return result.Substring(0, start).TrimEnd();
        bool changed = false;
        foreach (var line in result.Substring(content, end - content).Split('\n')) {
            var fields = line.Split('|');
            if (fields.Length != 3) continue;
            changed |= speakerNames.Suggest(fields[0].Trim(), fields[1].Trim(), fields[2].Trim(), eligible, evidence);
        }
        if (changed) RefreshTranscriptNames();
        var output = result.Substring(0, start).TrimEnd();
        if (output.EndsWith("```", StringComparison.Ordinal)) output = output.Substring(0, output.Length - 3).TrimEnd();
        return output.Length > 0 ? output : notes;
    }

    static string RecentContext(string text) {
        if (text.Length <= 2500) return text;
        int lineStart = text.IndexOf('\n', text.Length - 2500);
        return lineStart >= 0 ? text.Substring(lineStart + 1) : "";
    }

    string AppendTranscript(Segment segment, List<SpeechLine> lines) {
        bool nearBottom = IsNearBottom(transcriptBox);
        int firstVisibleLine = nearBottom ? 0 : FirstVisibleLine(transcriptBox);
        var fresh = new StringBuilder();
        foreach (var line in lines) {
            var offset = Math.Min(Math.Max(0, line.Seconds), Math.Max(0, (segment.To - segment.From).TotalSeconds - 0.001));
            var start = segment.From + TimeSpan.FromSeconds(offset);
            string text = "";
            foreach (var part in LocalSpeech.CleanTranscript(line.Text).Split('\n'))
                text += TranscriptLine.Continuation(text, part.Trim());
            if (text.Length == 0) continue;
            var entry = new TranscriptLine {
                Stamp = start.ToString(@"hh\:mm\:ss"), Source = line.Speaker ?? "会议 · 未区分", Text = text,
                End = line.EndSeconds > offset
                    ? segment.From + TimeSpan.FromSeconds(Math.Min(line.EndSeconds, (segment.To - segment.From).TotalSeconds))
                    : (TimeSpan?)null
            };
            var previous = transcriptLines.Count > 0 ? transcriptLines[transcriptLines.Count - 1] : null;
            if (previous != null && previous.Text != MinutesQuality.Failed && text != MinutesQuality.Failed
                    && previous.CanContinue(entry.Source, start)) {
                string continuation = TranscriptLine.Continuation(previous.Text, text);
                previous.Text += continuation;
                previous.End = entry.End;
                entry.Stamp = previous.Stamp;
                AppendRun(transcriptBox, continuation, Ui.F(10.2f), Ui.Body);
            } else {
                transcriptLines.Add(entry);
                if (entry.SpeakerId != null) seenSpeakers.Add(entry.SpeakerId);
                RenderTranscriptLine(entry);
            }
            if (MinutesQuality.Usable(text))
                fresh.Append("[").Append(entry.Stamp).Append(" ").Append(entry.Source).Append("] ").AppendLine(text);
        }
        if (nearBottom) {
            transcriptBox.SelectionStart = transcriptBox.TextLength;
            transcriptBox.ScrollToCaret();
        } else {
            ScrollToLine(transcriptBox, firstVisibleLine);
        }
        transcriptEmpty.Visible = false;
        transcriptEmpty.SendToBack();
        dirty = true;
        return fresh.ToString();
    }

    void RenderTranscriptLine(TranscriptLine line) {
        if (transcriptBox.TextLength > 0)
            AppendRun(transcriptBox, "\n", Ui.F(10.2f), Ui.Body);
        if (!transcriptOffsets.ContainsKey(line.Stamp)) {
            transcriptOffsets.Add(line.Stamp, transcriptBox.TextLength);
            transcriptStamps.Add(line.Stamp);
        }
        var id = line.SpeakerId;
        string display = id == null ? line.Source : line.Source.Replace(id, speakerNames.Display(id));
        bool withAudio = recordingPath.Length > 0;
        const float size = 10.2f;
        AppendRun(transcriptBox, "[" + line.Stamp + "]", Ui.F(size, withAudio ? FontStyle.Underline : FontStyle.Regular),
            withAudio ? Ui.Indigo : Ui.Faint);
        AppendRun(transcriptBox, "  ", Ui.F(size), Ui.Faint);
        line.LabelStart = transcriptBox.TextLength;
        line.LabelLength = display.Length;
        var style = id == null ? FontStyle.Regular : FontStyle.Underline;
        AppendRun(transcriptBox, display + "  ", Ui.F(size, style),
            line.Source.StartsWith("麦克风", StringComparison.Ordinal) ? Ui.Violet : Ui.Indigo);
        AppendRun(transcriptBox, line.Text, Ui.F(size), Ui.Body);
    }

    void RefreshTranscriptNames() {
        bool keep = transcriptBox.Visible && transcriptBox.IsHandleCreated;
        bool followEnd = keep && IsNearBottom(transcriptBox);
        int firstVisibleLine = keep ? FirstVisibleLine(transcriptBox) : 0;
        int firstChar = keep ? transcriptBox.GetFirstCharIndexFromLine(firstVisibleLine) : 0;
        var anchor = keep && !followEnd
            ? transcriptLines.FindLast(line => line.LabelStart - 12 <= firstChar)
            : null;
        int lineOffset = anchor == null ? 0 : firstVisibleLine - transcriptBox.GetLineFromCharIndex(anchor.LabelStart);
        if (keep) SetRedraw(transcriptBox, false);
        transcriptBox.SuspendLayout();
        try {
            transcriptBox.Clear();
            transcriptOffsets.Clear();
            transcriptStamps.Clear();
            foreach (var line in transcriptLines) RenderTranscriptLine(line);
            RenderDrafts();
            if (followEnd) {
                transcriptBox.Select(transcriptBox.TextLength, 0);
                transcriptBox.ScrollToCaret();
            } else if (keep) {
                int matchingLine = anchor == null ? firstVisibleLine
                    : Math.Max(0, transcriptBox.GetLineFromCharIndex(anchor.LabelStart) + lineOffset);
                int matchingChar = transcriptBox.GetFirstCharIndexFromLine(matchingLine);
                if (matchingChar >= 0) transcriptBox.Select(matchingChar, 0);
                ScrollToLine(transcriptBox, matchingLine);
            }
        } finally {
            transcriptBox.ResumeLayout();
            if (keep) SetRedraw(transcriptBox, true);
        }
    }

    string SpeakerAt(Point point) {
        int pos = transcriptBox.GetCharIndexFromPosition(point);
        int low = 0, high = transcriptLines.Count - 1;
        while (low <= high) {
            int middle = low + (high - low) / 2;
            var line = transcriptLines[middle];
            if (pos < line.LabelStart) high = middle - 1;
            else if (pos >= line.LabelStart + line.LabelLength) low = middle + 1;
            else return line.SpeakerId;
        }
        return null;
    }

    void RenameSpeaker(string id) {
        if (id == null) return;
        using (var dialog = new SpeakerNameDialog(id, speakerNames.EditName(id))) {
            if (dialog.ShowDialog(this) != DialogResult.OK || !seenSpeakers.Contains(id)) return;
            SetSpeakerName(id, dialog.SpeakerName);
        }
    }

    void SetSpeakerName(string id, string name) {
        speakerNames.Rename(id, LocalSpeech.ToSimplifiedChinese(name));
        RefreshTranscriptNames();
        RenderSummary(DisplayedNotes());
        if (!demoMode) AutoSave();
    }

    static void AppendRun(RichTextBox box, string text, Font font, Color color) {
        if (string.IsNullOrEmpty(text)) return;
        box.SelectionStart = box.TextLength;
        box.SelectionLength = 0;
        box.SelectionFont = font;
        box.SelectionColor = color;
        box.AppendText(text);
    }

    static bool IsNearBottom(RichTextBox box) {
        if (box.TextLength == 0) return true;
        try {
            int lastVisible = box.GetCharIndexFromPosition(new Point(1, Math.Max(0, box.ClientSize.Height - 1)));
            return box.GetLineFromCharIndex(lastVisible) >= box.GetLineFromCharIndex(box.TextLength) - 1;
        } catch {
            return true;
        }
    }

    void RenderSummary(string markdown, bool redraw = false) {
        if (!redraw && summaryBox.Text == markdown) return;
        bool wasEmpty = summaryBox.TextLength == 0;
        POINT scroll = new POINT();
        bool keep = !wasEmpty && GetScroll(summaryBox, out scroll);
        summaryBox.SuspendLayout();
        summaryBox.Clear();
        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        bool firstBlock = true;
        for (int i = 0; i < lines.Length; i++) {
            var raw = lines[i];
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) {
                AppendRun(summaryBox, "\n", Ui.F(6f), Ui.Body);
                continue;
            }
            if (line.StartsWith("### ")) {
                AppendHeading(line.Substring(4), 10.6f, Ui.Ink, ref firstBlock, 10);
            } else if (line.StartsWith("## ")) {
                AppendHeading(line.Substring(3), 12.2f, Ui.IndigoDark, ref firstBlock, 14);
            } else if (line.StartsWith("# ")) {
                AppendHeading(line.Substring(2), 14f, Ui.Ink, ref firstBlock, 16);
            } else if (line.StartsWith("- [ ] ") || line.StartsWith("- [x] ") || line.StartsWith("- [X] ")) {
                AppendBullet("\u25A1  " + line.Substring(6), 10.2f, Ui.Indigo);
            } else if (line.StartsWith("- ") || line.StartsWith("* ")) {
                AppendBullet("\u2022  " + line.Substring(2), 10.2f, Ui.Indigo);
            } else if (IsOrdered(line)) {
                AppendRich(line, 10.2f, Ui.Body, Ui.S(16));
            } else {
                AppendRich(line, 10.2f, Ui.Body, 0);
            }
        }
        foreach (Match source in SourceTime.Matches(summaryBox.Text)) {
            if (!transcriptOffsets.ContainsKey(source.Groups["stamp"].Value)) continue;
            summaryBox.Select(source.Index, source.Length);
            var font = summaryBox.SelectionFont;
            if (font != null) summaryBox.SelectionFont = Ui.F(font.SizeInPoints, font.Style | FontStyle.Underline);
            summaryBox.SelectionColor = Ui.Indigo;
        }
        summaryBox.Select(0, 0);
        summaryBox.ResumeLayout();
        if (keep) SetScroll(summaryBox, scroll);
        bool hasText = summaryBox.TextLength > 0;
        summaryEmpty.Visible = !hasText;
        if (!hasText) summaryEmpty.BringToFront();
        dirty = true;
    }

    string SourceAt(Point point) {
        int index = summaryBox.GetCharIndexFromPosition(point);
        foreach (Match reference in SourceTime.Matches(summaryBox.Text)) {
            if (index < reference.Index || index >= reference.Index + reference.Length) continue;
            var stamp = reference.Groups["stamp"].Value;
            if (transcriptOffsets.ContainsKey(stamp)) return stamp;
        }
        return null;
    }

    void JumpToSource(string stamp) {
        int index;
        if (stamp == null || !transcriptOffsets.TryGetValue(stamp, out index)) return;
        if (currentLayout != WindowLayout.SideBySide) tabs.SelectedIndex = 1;
        transcriptBox.Focus();
        transcriptBox.Select(index, 10);
        transcriptBox.ScrollToCaret();
        if (CanPlayCurrent()) OpenPlayback(PlaybackForm.ParseStamp(stamp));
    }

    string TranscriptTimeAt(Point point) {
        int pos = transcriptBox.GetCharIndexFromPosition(point);
        foreach (var line in transcriptLines) {
            if (pos >= line.LabelStart - 12 && pos < line.LabelStart - 2) return line.Stamp;
        }
        return null;
    }

    bool CanPlayCurrent() {
        if (recording || connecting || recordingPath.Length == 0) return false;
        try { return new FileInfo(recordingPath).Length > 44; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    void OpenPlayback(int? start) {
        if (recording || connecting || testing) return;
        var lines = new List<PlaybackLine>();
        foreach (var line in transcriptLines) {
            var id = line.SpeakerId;
            string speaker = id == null ? line.Source : line.Source.Replace(id, speakerNames.Display(id));
            lines.Add(new PlaybackLine { Milliseconds = PlaybackForm.ParseStamp(line.Stamp),
                Text = "[" + line.Stamp + "]  " + speaker + "  " + line.Text });
        }
        bool hasRecording = CanPlayCurrent();
        using (var playback = new PlaybackForm(hasRecording ? recordingPath : null, lines,
            hasRecording ? (start ?? 0) : start, cfg.RecordingDirectories(), cfg.MinutesDirectories()))
            playback.ShowDialog(this);
    }

    static bool IsOrdered(string line) {
        int i = 0;
        while (i < line.Length && char.IsDigit(line[i])) i++;
        return i > 0 && i + 1 < line.Length && line[i] == '.' && line[i + 1] == ' ';
    }

    void AppendHeading(string text, float size, Color color, ref bool first, int topSpace) {
        if (!first) AppendRun(summaryBox, "\n", Ui.F(6f), Ui.Body);
        first = false;
        summaryBox.SelectionIndent = 0;
        AppendRun(summaryBox, text + "\n", Ui.F(size, FontStyle.Bold), color);
    }

    void AppendBullet(string text, float size, Color markerColor) {
        summaryBox.SelectionIndent = Ui.S(6);
        summaryBox.SelectionHangingIndent = Ui.S(10);
        AppendRun(summaryBox, text + "\n", Ui.F(size), Ui.Body);
        summaryBox.SelectionIndent = 0;
        summaryBox.SelectionHangingIndent = 0;
    }

    void AppendRich(string text, float size, Color color, int indent) {
        summaryBox.SelectionIndent = indent;
        int i = 0;
        while (i < text.Length) {
            int open = text.IndexOf("**", i, StringComparison.Ordinal);
            if (open < 0) { AppendRun(summaryBox, text.Substring(i), Ui.F(size), color); break; }
            if (open > i) AppendRun(summaryBox, text.Substring(i, open - i), Ui.F(size), color);
            int close = text.IndexOf("**", open + 2, StringComparison.Ordinal);
            if (close < 0) { AppendRun(summaryBox, text.Substring(open), Ui.F(size), color); break; }
            AppendRun(summaryBox, text.Substring(open + 2, close - open - 2), Ui.F(size, FontStyle.Bold), Ui.Ink);
            i = close + 2;
        }
        AppendRun(summaryBox, "\n", Ui.F(size), color);
        summaryBox.SelectionIndent = 0;
    }

    // ---------- stats / timer ----------

    void OnTick() {
        PollUpdate();
        if (!draining && !summaryBlocked && summaryQueue.Count > 0 && DateTime.UtcNow >= retryAfter)
            DrainSummaries();
        if (summaryBatchInFlight > 0 && (!recording || halt)) UpdateExportProgress();
        if (recording) {
            string elapsed = FormatDuration(clock.Elapsed);
            timerLabel.Text = elapsed;
            if (!testing) {
                SetMeetingStatus();
            } else {
                statusBlock.Invalidate();
            }
        }
        int peak = Interlocked.Exchange(ref levelPeak, 0);
        float level = recording && !paused ? Math.Min(1f, (float)Math.Sqrt(peak / 32768.0)) : 0f;
        meter.Push(level);
        if (soundTestWindow != null) soundTestWindow.PushLevel(testing ? level : 0f);
    }

    void UpdateStats() {
        string text = segCount + " 段 · " + (draftStart < 0 ? transcriptBox.TextLength : draftStart).ToString("N0") + " 字";
        bottomStats.Text = text;
    }

    static string FormatDuration(TimeSpan time) {
        return ((int)time.TotalHours).ToString("00") + ":" + time.Minutes.ToString("00") + ":" + time.Seconds.ToString("00");
    }

    static string Shorten(string text, int max) {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length <= max ? text : text.Substring(0, max) + "…";
    }

    static string SafeName(string name) {
        foreach (var invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '-');
        name = name.Trim().Trim('.');
        return name.Length == 0 ? "EchoTrail" : name;
    }

    // ---------- controls state ----------

    void UpdateControls() {
        bool busyNow = recording || draining || transcribing || connecting;
        startButton.Enabled = !busyNow && !testing && !analyzingScreen;
        screenButton.Enabled = !analyzingScreen && !connecting;
        startButton.Visible = !recording;
        pauseButton.Visible = recording && !testing;
        pauseButton.Text = paused ? "继续" : "暂停";
        pauseButton.Icon = paused ? IconKind.Play : IconKind.None;
        pauseButton.Enabled = recording && !halt;
        stopButton.Visible = recording;
        stopButton.Text = testing ? "停止测试" : "结束会议";
        stopButton.Bounds = testing ? startButton.Bounds : testButton.Bounds;
        stopButton.Enabled = recording && !halt;
        testButton.Enabled = !busyNow && !testing;
        bool canRetry = failed || (summaryQueue.Count > 0 && summaryError.Length > 0);
        retryButton.Visible = canRetry && !recording;
        testButton.Visible = !canRetry && (!recording || testing);
        retryButton.Enabled = !draining;
        startButton.Text = segCount > 0 && !recording ? "开始新会议" : "开始记录";
        sourceSelector.Enabled = !busyNow;
        titleField.Enabled = !recording;
        previewToggle.Enabled = !recording && !connecting && !transcribing && !draining;
        keepAudioToggle.Enabled = !recording && !connecting;
        playbackButton.Enabled = !recording && !connecting && !testing;
        styleDropdown.Enabled = !recording;
        intervalDropdown.Enabled = !busyNow;
        copyButton.Enabled = summaryBox.TextLength > 0 || transcriptLines.Count > 0;
        exportButton.Enabled = copyButton.Enabled;
        UpdateExportProgress();
    }

    bool HasUnfinishedMinutes() {
        return (recording && !testing) || transcribing || pending.Count > 0 || draining || summaryQueue.Count > 0;
    }

    void UpdateExportProgress() {
        bool wasShown = exportProgress.Text.Length > 0;
        bool unfinished = HasUnfinishedMinutes();
        string text = "";
        if (!testing && (!recording || halt)) {
            if (failed && pending.Count > 0)
                text = "转写未完成 · 还有 " + pending.Count + " 段音频\n请点击「重试待处理」";
            else if (recording || transcribing || pending.Count > 0)
                text = "正在转写剩余音频\n转写和纪要补齐后即可导出完整版本";
            else if (summaryQueue.Count > 0) {
                string count = " · 还有 " + summaryQueue.Count + " 段";
                if (summaryBlocked)
                    text = "纪要补齐暂停" + count + "\n请检查 API 配置后重试";
                else if (summaryError.Length > 0 && !draining)
                    text = "纪要补齐暂缓" + count + "\n等待自动重试，也可点击「重试待处理」";
                else
                    text = (checkingTerms ? "正在校对疑似术语" : pendingTermEdits != null ? "正在同步纠错后的纪要" :
                        summaryQueue.Peek().StartsWith("\0", StringComparison.Ordinal) ? "正在复核全文并精简纪要" : "正在补齐纪要") + count + (summaryBatchInFlight > 0
                        ? "\n等待 API 返回 · 已等 " + FormatDuration(summaryRequestClock.Elapsed)
                        : "\n完成后即可导出完整版本");
            } else if (!unfinished && (notes.Length > 0 || termRecords.Count > 0))
                text = "纪要已补齐，可以导出";
        }
        bool show = text.Length > 0;
        exportProgress.Text = text;
        exportProgress.Visible = show;
        exportProgress.ForeColor = unfinished ? Ui.AmberText : Ui.GreenText;
        exportProgress.BackColor = Ui.Palette.Dark
            ? Ui.FromHex(unfinished ? "#342918" : "#20372D")
            : Ui.FromHex(unfinished ? "#FFF4DC" : "#EAF7EE");
        exportButton.Text = unfinished ? "导出草稿" : "导出 Markdown";
        if (layoutReady && wasShown != show) LayoutContentCard();
    }

    void UpdateIdleStatus() {
        if (segCount > 0) statusBlock.Set("本次纪要已完成", "共 " + segCount + " 段 · 用时 " + FormatDuration(lastDuration), Ui.Green, false);
        else statusBlock.Set("准备就绪", "", Ui.Green, false);
    }

    // ---------- output ----------

    string DisplayedNotes() {
        return (MeetingTitle.Length>0 && notes.Length>0 ? "# "+MeetingTitle+"\n" : "") + NotesBody();
    }
    string NotesBody() {
        string records = termRecords.Count == 0 ? "" : "\n\n## 术语校对\n\n" + string.Join("\n",termRecords);
        return speakerNames.FormatSummary(notes) + records + (screenNotes.Count==0 ? "" : "\n\n## 截屏分析\n\n" + string.Join("\n\n",screenNotes));
    }

    async Task AnalyzeScreen(bool instant) {
        if (analyzingScreen || closing || connecting || IsDisposed) return;
        if (!cfg.ApiProfiles.Exists(profile => profile.IsConfigured)) {
            OpenSettings(true);
            return;
        }
        analyzingScreen = true;
        UpdateControls();
        Bitmap image = null;
        DateTime capturedAt = DateTime.Now;
        try {
            if (instant) {
                // Freeze the foreground immediately, before bringing up any of our windows.
                image = SelectFrozenScreen();
            } else {
                Hide();
                try {
                    await Task.Delay(160);
                    if (IsDisposed) return;
                    capturedAt = DateTime.Now;
                    image = SelectFrozenScreen();
                } finally {
                    if (!IsDisposed) Show();
                }
            }
            if (image == null || IsDisposed) return;
            ApiProfile profile;
            using (var preview = new ScreenAnalysisPreview(image, cfg)) {
                if (instant) {
                    preview.StartPosition = FormStartPosition.CenterScreen;
                    preview.TopMost = true;
                }
                if ((instant ? preview.ShowDialog() : preview.ShowDialog(this)) != DialogResult.OK) return;
                profile = preview.Profile;
            }
            if (profile == null) return;
            if (cfg.ScreenApiProfileId != profile.Id) {
                var updated = cfg.Copy();
                updated.ScreenApiProfileId = profile.Id;
                try { if (!demoMode) SettingsStore.Save(updated); }
                catch (Exception ex) {
                    MessageBox.Show(this, ex.Message, "无法保存截屏 API 配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                cfg.ScreenApiProfileId = profile.Id;
            }
            byte[] encoded;
            using (var buffer = new MemoryStream()) {
                image.Save(buffer, System.Drawing.Imaging.ImageFormat.Jpeg);
                encoded = buffer.ToArray();
            }
            screenButton.Text = "分析中";
            using (var client = new MinutesApi(profile.BaseUrl, profile.Key, profile.Model)) {
                var answer = await client.AnalyzeScreenAsync(encoded);
                if (IsDisposed) return;
                screenNotes.Add("### " + capturedAt.ToString("HH:mm:ss") + " · " + profile.Model + "\n\n" + LocalSpeech.ToSimplifiedChinese(answer));
                RenderSummary(DisplayedNotes());
                if (currentLayout != WindowLayout.SideBySide) tabs.SelectedIndex = 0;
                AutoSave();
            }
        } catch (Exception ex) {
            if (!IsDisposed) MessageBox.Show(this,
                "请确认所选模型支持图片输入。\n\n" + ex.Message, "截屏分析失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        } finally {
            if (image != null) image.Dispose();
            analyzingScreen = false;
            if (!IsDisposed) {
                screenButton.Text = "截屏";
                UpdateControls();
            }
        }
    }

    static Bitmap SelectFrozenScreen() {
        using (var selector = new ScreenSelection()) {
            return selector.ShowDialog() == DialogResult.OK ? selector.CreateImage() : null;
        }
    }

    string TextToCopy() {
        string summary = summaryBox.Text;
        string transcript = FinalText;
        if (currentLayout != WindowLayout.SideBySide) return tabs.SelectedIndex == 0 ? summary : transcript;
        if (string.IsNullOrWhiteSpace(summary)) return transcript;
        if (string.IsNullOrWhiteSpace(transcript)) return summary;
        return "会议纪要" + Environment.NewLine + summary.TrimEnd()
            + Environment.NewLine + Environment.NewLine + "逐字稿" + Environment.NewLine + transcript.TrimStart();
    }

    void CopyCurrent() {
        string text = TextToCopy();
        if (string.IsNullOrEmpty(text)) return;
        try {
            Clipboard.SetText(text);
            copyButton.Text = "已复制";
            copyButton.Icon = IconKind.Check;
            var timer = new System.Windows.Forms.Timer { Interval = 1400 };
            timer.Tick += delegate {
                timer.Stop();
                timer.Dispose();
                copyButton.Text = "复制";
                copyButton.Icon = IconKind.Copy;
            };
            timer.Start();
        } catch (Exception ex) {
            AppLog.Warn("复制失败", ex);
        }
    }

    string BuildMarkdown() { return BuildMarkdownFor(lastSavedPath); }

    string BuildMarkdownFor(string path, bool partialExport = false) {
        var builder = new StringBuilder();
        string title = MeetingTitle.Length==0 ? "会议纪要" : LocalSpeech.ToSimplifiedChinese(MeetingTitle);
        builder.AppendLine("# " + title);
        builder.AppendLine();
        builder.AppendLine("> 记录时间：" + startedAt.ToString("yyyy-MM-dd HH:mm") + "｜时长 " + FormatDuration(lastDuration));
        if (recordingPath.Length > 0 && File.Exists(recordingPath)) {
            var name = Path.GetFileName(recordingPath);
            var sameFolder = !string.IsNullOrEmpty(path)
                && string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(recordingPath), StringComparison.OrdinalIgnoreCase);
            builder.AppendLine(sameFolder ? "> 本地原声：[" + name + "](" + Uri.EscapeDataString(name) + ")"
                : "> 本地原声保存在该场会议的录音目录：" + name);
        }
        if (meetingModel.Length > 0) builder.AppendLine("> 语音本机转写，最近一次纪要更新由 " + meetingModel + " 生成");
        builder.AppendLine();
        builder.AppendLine("## 纪要");
        builder.AppendLine();
        if (partialExport) builder.AppendLine("> 导出时记录或整理仍未完成，此文件为草稿。");
        if (summaryQueue.Count > 0) builder.AppendLine("> 还有 " + summaryQueue.Count + " 段整理或复核任务未完成。");
        builder.AppendLine(SourceTime.Replace(NotesBody(), delegate(Match match) {
            var stamp = match.Groups["stamp"].Value;
            return transcriptOffsets.ContainsKey(stamp) ? "[" + stamp + "](#t-" + stamp.Replace(':', '-') + ")" : match.Value;
        }));
        builder.AppendLine();
        builder.AppendLine("## 逐字稿");
        builder.AppendLine();
        var text = FinalText;
        if (transcriptStamps.Count == 0) builder.AppendLine(text.TrimEnd());
        for (int i = 0; i < transcriptStamps.Count; i++) {
            var stamp = transcriptStamps[i];
            int start = transcriptOffsets[stamp];
            int end = i + 1 < transcriptStamps.Count ? transcriptOffsets[transcriptStamps[i + 1]] : text.Length;
            builder.AppendLine("<a id=\"t-" + stamp.Replace(':', '-') + "\"></a>");
            builder.AppendLine();
            builder.AppendLine(text.Substring(start, end - start).TrimEnd());
            builder.AppendLine();
        }
        return builder.ToString();
    }

    string NextDraftPath() {
        string directory = string.IsNullOrEmpty(sessionSaveDirectory) ? cfg.MeetingDirectory : sessionSaveDirectory;
        Directory.CreateDirectory(directory);
        string stem = "EchoTrail-" + startedAt.ToString("yyyyMMdd-HHmm");
        var minutes = cfg.MinutesDirectories();
        var recordings = cfg.RecordingDirectories();
        if (!string.IsNullOrEmpty(sessionRecordingDirectory)) recordings.Add(sessionRecordingDirectory);
        string path = Path.Combine(directory, stem + ".md");
        int suffix = 2;
        while (PlaybackForm.FindCompanion(path, ".md", minutes) != null
            || PlaybackForm.FindCompanion(path, ".wav", recordings) != null)
            path = Path.Combine(directory, stem + "-" + suffix++ + ".md");
        return path;
    }

    void AutoSave() {
        if (transcriptLines.Count == 0 && screenNotes.Count == 0 && recordingPath.Length == 0) return;
        try {
            string path = lastSavedPath.Length > 0 ? lastSavedPath : NextDraftPath();
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temp, BuildMarkdown(), new UTF8Encoding(true));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
            lastSavedPath = path;
            saveHint.Text = "已自动保存 · " + Path.GetFileName(path);
            dirty = false;
        } catch (Exception ex) {
            AppLog.Warn("自动保存失败", ex);
            saveHint.Text = "自动保存失败，请手动导出";
        }
    }

    void Export() {
        if (HasUnfinishedMinutes()) {
            string detail = summaryQueue.Count > 0
                ? "还有 " + summaryQueue.Count + " 段整理或复核任务未完成。\n"
                : "";
            if (MessageBox.Show(this, "纪要还未完成。\n\n" + detail + "现在导出的是草稿。要继续导出吗？",
                    "确认导出未完成的纪要", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        }
        using (var dialog = new SaveFileDialog {
            Filter = "Markdown (*.md)|*.md|文本文件 (*.txt)|*.txt",
            FileName = SafeName(MeetingTitle.Length==0 ? "EchoTrail" : MeetingTitle) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".md",
            RestoreDirectory = true,
            InitialDirectory = Directory.Exists(cfg.MeetingDirectory) ? cfg.MeetingDirectory : SettingsStore.DraftFolder,
            Title = "另存为会议纪要"
        }) {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try {
                bool partial = HasUnfinishedMinutes();
                File.WriteAllText(dialog.FileName, BuildMarkdownFor(dialog.FileName, partial), new UTF8Encoding(true));
                saveHint.Text = (partial ? "已导出草稿 · " : "已导出 · ") + Path.GetFileName(dialog.FileName);
                dirty = false;
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }


    // ---------- demo ----------

    void LoadDemo() {
        cfg.Title = "产品周会 · 11 月复盘";
        titleField.Text = cfg.Title;
        styleDropdown.SelectedIndex = 0;
        notes =
            "## 会议结论\n" +
            "- 确定采用「滚动纪要」方案，本周内完成内测（00:02:14）\n" +
            "- 下周二提交实验报告，由小李负责（00:05:41）\n" +
            "- 11 月新增需求冻结，只保留线上问题的修复（00:12:08）\n" +
            "\n" +
            "## 待办事项\n" +
            "- [ ] 小李：整理实验结果并提交报告（截止：下周二）\n" +
            "- [ ] 王敏：补齐新用户引导文案，周五前给到设计（00:08:33）\n" +
            "- [ ] 张涛：跟进服务器扩容报价，下周例会同步（00:15:20）\n" +
            "\n" +
            "## 讨论要点\n" +
            "- 目前纪要依赖人工整理，平均每次会议后要花 20 分钟（00:01:05）\n" +
            "- 本机转写可以把音频留在本地，只有文字发给模型（00:03:47）\n" +
            "- 有同事担心移动端录音质量，建议先用桌面端验证（00:10:12）\n" +
            "\n" +
            "## 待确认\n" +
            "- 内测范围是否包含外部客户会议（00:17:36）\n";
        RenderSummary(notes);

        var samples = new[] {
            new { At = "00:00:20", Speaker = "会议", Text = "今天主要过一下 11 月的复盘，还有滚动纪要这个工具的进展。" },
            new { At = "00:00:41", Speaker = "会议", Text = "目前纪要还是靠人工整理，每次会完大概要花二十分钟，效率比较低。" },
            new { At = "00:01:05", Speaker = "我", Text = "我们做了一个原型，可以边开会边生成，会议结束基本就有初稿了。" },
            new { At = "00:02:14", Speaker = "会议", Text = "那就先确定用滚动纪要这个方案，本周内完成内测。" },
            new { At = "00:05:41", Speaker = "会议", Text = "实验报告下周二提交，小李你来负责。" },
            new { At = "00:08:33", Speaker = "我", Text = "新用户引导的文案我这边周五前给到设计。" },
            new { At = "00:12:08", Speaker = "会议", Text = "11 月的新增需求先冻结，只保留线上问题的修复。" }
        };
        foreach (var sample in samples) {
            var line = new TranscriptLine {
                Stamp = sample.At,
                Source = sample.Speaker == "我" ? "麦克风 · 发言人 2" : "发言人 1",
                Text = sample.Text
            };
            transcriptLines.Add(line);
            seenSpeakers.Add(line.SpeakerId);
            RenderTranscriptLine(line);
        }
        transcriptEmpty.Visible = false;
        transcriptEmpty.SendToBack();
        segCount = 8;
        lastDuration = new TimeSpan(0, 23, 16);
        timerLabel.Text = FormatDuration(lastDuration);
        UpdateStats();
        statusBlock.Set("本次纪要已完成", "共 8 段 · 用时 23:16", Ui.Green, false);
        saveHint.Text = "已自动保存 · EchoTrail-20261202-2310.md";
        dirty = false;
        UpdateControls();
    }

    // ---------- closing ----------

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (!closing) {
            bool active = recording || draining || transcribing;
            if (active) {
                var answer = MessageBox.Show(this, "还在记录或整理，停止并退出？", "退出 EchoTrail",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) { e.Cancel = true; return; }
                halt = true;
                closing = true;
                e.Cancel = true;
                statusBlock.Set("正在收尾", "保存逐字稿后自动关闭", Ui.Amber, false);
                BeginInvoke((Action)CloseWhenReady);
                return;
            }
            if (pending.Count > 0) {
                var answer = MessageBox.Show(this, "还有 " + pending.Count + " 个片段没有整理，退出会丢失。继续退出？", "退出 EchoTrail", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) { e.Cancel = true; return; }
            } else if (summaryQueue.Count > 0) {
                var answer = MessageBox.Show(this, "还有 " + summaryQueue.Count + " 段整理或复核任务未完成。退出会停止补齐。现在退出吗？",
                    "退出 EchoTrail", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) { e.Cancel = true; return; }
            }
        }
        if (!demoMode) {
            if (dirty) AutoSave();
            PersistState();
        }
        base.OnFormClosing(e);
    }

    void PersistState() {
        try {
            cfg.Title = LocalSpeech.ToSimplifiedChinese(titleField.Text.Trim());
            cfg.Style = styleDropdown.SelectedIndex;
            cfg.AudioSource = SelectedSource.Id;
            cfg.Mic = micToggle.Checked;
            cfg.KeepAudio = keepAudioToggle.Checked;
            cfg.TopMost = TopMost;
            cfg.Maximized = WindowState == FormWindowState.Maximized;
            if (WindowState == FormWindowState.Normal) {
                cfg.WindowX = Left;
                cfg.WindowY = Top;
                cfg.WindowWidth = ClientSize.Width;
                cfg.WindowHeight = ClientSize.Height;
            }
            SettingsStore.Save(cfg);
        } catch (Exception ex) {
            AppLog.Warn("退出时保存设置失败", ex);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        tick.Stop();
        tick.Dispose();
        controlHints.Dispose();
        if (api != null) api.Dispose();
        if (speech != null) speech.Dispose();
        base.OnFormClosed(e);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindowEnabled(IntPtr hWnd);

    // ---------- scroll helpers ----------

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref POINT lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr SendMessageValue(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    const int WM_SETREDRAW = 0x000B;
    const int EM_LINESCROLL = 0x00B6;
    const int EM_GETFIRSTVISIBLELINE = 0x00CE;
    const int EM_GETSCROLLPOS = 0x4DD;
    const int EM_SETSCROLLPOS = 0x4DE;

    static int FirstVisibleLine(RichTextBox box) {
        return SendMessageValue(box.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32();
    }

    static void ScrollToLine(RichTextBox box, int line) {
        int delta = line - FirstVisibleLine(box);
        if (delta != 0) SendMessageValue(box.Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(delta));
    }

    static void SetRedraw(RichTextBox box, bool enabled) {
        POINT unused = new POINT();
        SendMessage(box.Handle, WM_SETREDRAW, enabled ? new IntPtr(1) : IntPtr.Zero, ref unused);
        if (enabled) box.Invalidate();
    }

    static bool GetScroll(RichTextBox box, out POINT point) {
        point = new POINT();
        try { return SendMessage(box.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref point) != IntPtr.Zero; } catch { return false; }
    }

    static void SetScroll(RichTextBox box, POINT point) {
        try { SendMessage(box.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref point); } catch { }
    }

    void OnUi(Action action) {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(action); } catch (InvalidOperationException) { }
    }
}
