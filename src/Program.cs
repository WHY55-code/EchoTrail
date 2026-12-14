using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Program {
    [STAThread]
    static void Main(string[] args) {
        if (args.Length == 3 && args[0] == "--apply-update") {
            int pid;
            Version target;
            if (int.TryParse(args[1], out pid) && Version.TryParse(args[2], out target)) Release.Apply(pid,target);
            return;
        }
        ConfigureTls();
        string selftest = null, shot = null, render = null, layout = null, wav = null, wavOut = null, speechDir = null, settingsShot = null;
        string apiBase = null, apiKey = null, apiModel = null, apiOut = null;
        bool demo = false;
        for (int i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--selftest": if (i + 1 < args.Length) selftest = args[++i]; break;
                case "--screenshot": if (i + 1 < args.Length) shot = args[++i]; break;
                case "--render": if (i + 1 < args.Length) render = args[++i]; break;
                case "--settings-preview": if (i + 1 < args.Length) settingsShot = args[++i]; break;
                case "--layout": if (i + 1 < args.Length) layout = args[++i]; break;
                case "--demo": demo = true; break;
                case "--api-test":
                    if (i + 1 < args.Length) apiBase = args[++i];
                    if (i + 1 < args.Length) apiKey = args[++i];
                    if (i + 1 < args.Length) apiModel = args[++i];
                    if (i + 1 < args.Length) apiOut = args[++i];
                    break;
                case "--transcribe":
                    if (i + 1 < args.Length) wav = args[++i];
                    if (i + 1 < args.Length) wavOut = args[++i];
                    break;
                case "--speech-dir": if (i + 1 < args.Length) speechDir = args[++i]; break;
            }
        }

        EnableDpi();
        Ui.Scale = DetectScale();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (apiBase != null) {
            Environment.Exit(RunApiTest(apiBase, apiKey, apiModel, apiOut));
            return;
        }
        if (selftest != null) {
            Environment.Exit(RunSelfTest(selftest, speechDir));
            return;
        }
        if (wav != null) {
            Environment.Exit(RunTranscribe(wav, wavOut, speechDir));
            return;
        }

        var settings = SettingsStore.Load();
        Ui.UseAppearance(settings.Appearance);

        if (settingsShot != null) {
            var settingsForm = new SettingsForm(new ApiProfile(), true);
            settingsForm.TopMost = true;
            settingsForm.Shown += delegate {
                var timer = new System.Windows.Forms.Timer { Interval = 900 };
                timer.Tick += delegate {
                    timer.Stop();
                    timer.Dispose();
                    try {
                        Capture(settingsForm, settingsShot);
                        if (layout != null) DumpLayout(settingsForm, layout);
                    } catch (Exception ex) {
                        File.WriteAllText(settingsShot + ".error.txt", ex.ToString());
                    }
                    settingsForm.Close();
                };
                timer.Start();
            };
            Application.Run(settingsForm);
            return;
        }

        var form = new MainForm(settings, demo);
        if (shot != null) {
            form.TopMost = true;
            form.Shown += delegate {
                var timer = new System.Windows.Forms.Timer { Interval = 1100 };
                timer.Tick += delegate {
                    timer.Stop();
                    timer.Dispose();
                    try {
                        Capture(form, shot);
                    } catch (Exception ex) {
                        File.WriteAllText(shot + ".error.txt", ex.ToString());
                    }
                    form.Close();
                };
                timer.Start();
            };
        }
        if (render != null) {
            form.Shown += delegate {
                var timer = new System.Windows.Forms.Timer { Interval = 900 };
                timer.Tick += delegate {
                    timer.Stop();
                    timer.Dispose();
                    try {
                        using (var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height)) {
                            form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                            bitmap.Save(render, ImageFormat.Png);
                        }
                        if (layout != null) DumpLayout(form, layout);
                    } catch (Exception ex) {
                        File.WriteAllText(render + ".error.txt", ex.ToString());
                    }
                    form.Close();
                };
                timer.Start();
            };
        }
        if (args.Length == 2 && args[0] == "--updated" && args[1].StartsWith("EchoTrail-"))
            form.Shown += delegate {
                EventWaitHandle ready;
                if (EventWaitHandle.TryOpenExisting(args[1],out ready)) using (ready) ready.Set();
            };
        if (args.Length == 0) form.Shown += delegate { form.ScheduleUpdateCheck(); };
        Application.Run(form);
    }

    static void DumpLayout(Control root, string path) {
        var builder = new StringBuilder();
        Walk(root, 0, builder);
        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
    }

    static void Walk(Control control, int depth, StringBuilder builder) {
        builder.Append(new string(' ', depth * 2));
        builder.Append(control.GetType().Name);
        builder.Append(" ");
        builder.Append(control.Bounds.X).Append(",").Append(control.Bounds.Y).Append(" ")
            .Append(control.Bounds.Width).Append("x").Append(control.Bounds.Height);
        if (!control.Visible) builder.Append(" hidden");
        var text = control.Text;
        if (!string.IsNullOrEmpty(text)) {
            text = text.Replace("\r", " ").Replace("\n", " ");
            if (text.Length > 40) text = text.Substring(0, 40) + "…";
            builder.Append(" \"").Append(text).Append("\"");
        }
        builder.AppendLine();
        foreach (Control child in control.Controls) Walk(child, depth + 1, builder);
    }

    // ---------- TLS ----------

    /// <summary>
    /// .NET Framework's default TLS negotiation is rejected by some API gateways
    /// (for example api.llm.ustc.edu.cn), so pin TLS 1.2 and optionally TLS 1.3.
    /// </summary>
    static void ConfigureTls() {
        try {
            var protocols = SecurityProtocolType.Tls12;
            if (Environment.OSVersion.Version.Build >= 22000) protocols |= (SecurityProtocolType)12288; // TLS 1.3
            ServicePointManager.SecurityProtocol = protocols;
        } catch {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
        }
    }

    // ---------- API connectivity check ----------

    static int RunApiTest(string baseUrl, string key, string model, string outPath) {
        try {
            using (var api = new MinutesApi(baseUrl, key, model)) {
                var text = api.TestAsync().GetAwaiter().GetResult();
                File.WriteAllText(outPath, "OK " + text, new UTF8Encoding(false));
                return 0;
            }
        } catch (Exception ex) {
            File.WriteAllText(outPath, "FAIL " + ex.Message, new UTF8Encoding(false));
            return 1;
        }
    }

    // ---------- DPI ----------
    [DllImport("shcore.dll")]
    static extern int SetProcessDpiAwareness(int value);

    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();

    static void EnableDpi() {
        try { SetProcessDpiAwareness(1); } catch { }
    }

    static float DetectScale() {
        try {
            uint dpi = GetDpiForSystem();
            if (dpi > 0) return dpi / 96f;
        } catch {
        }
        try {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        } catch {
            return 1f;
        }
    }

    // ---------- screenshot ----------

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    static void Capture(Form form, string path) {
        form.Activate();
        Application.DoEvents();
        Thread.Sleep(260);
        RECT rect;
        if (!GetWindowRect(form.Handle, out rect)) throw new IOException("无法获取窗口位置");
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        using (var bitmap = new Bitmap(width, height))
        using (var graphics = Graphics.FromImage(bitmap)) {
            graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(width, height));
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    // ---------- transcribe (integration check) ----------

    static int RunTranscribe(string wav, string outPath, string speechDir) {
        string result = "";
        try {
            if (string.IsNullOrEmpty(speechDir)) speechDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "local-speech");
            using (var speech = new LocalSpeech(speechDir)) {
                result = speech.Transcribe(ReadPcm(wav));
            }
            File.WriteAllText(outPath, result, new UTF8Encoding(false));
            return 0;
        } catch (Exception ex) {
            File.WriteAllText((outPath ?? "transcribe") + ".error.txt", ex.ToString(), new UTF8Encoding(false));
            return 1;
        }
    }

    /// <summary>Reads a test WAV and normalises it to the 44.1 kHz mono 16-bit stream the app captures.</summary>
    static byte[] ReadPcm(string path) {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF") return bytes;
        int channels = 1, rate = 44100, bits = 16, dataStart = -1, dataLength = 0;
        int position = 12;
        while (position + 8 <= bytes.Length) {
            var id = Encoding.ASCII.GetString(bytes, position, 4);
            int size = BitConverter.ToInt32(bytes, position + 4);
            if (size < 0) break;
            if (id == "fmt ") {
                channels = BitConverter.ToInt16(bytes, position + 10);
                rate = BitConverter.ToInt32(bytes, position + 12);
                bits = BitConverter.ToInt16(bytes, position + 22);
            } else if (id == "data") {
                dataStart = position + 8;
                dataLength = Math.Min(size, bytes.Length - dataStart);
                break;
            }
            position += 8 + size + (size % 2);
        }
        if (dataStart < 0 || bits != 16) throw new IOException("测试音频需为 16 位 PCM WAV");
        int frames = dataLength / (2 * channels);
        var mono = new float[frames];
        for (int i = 0; i < frames; i++) {
            int sum = 0;
            for (int c = 0; c < channels; c++) sum += BitConverter.ToInt16(bytes, dataStart + (i * channels + c) * 2);
            mono[i] = (float)sum / channels / 32768f;
        }
        if (rate == 44100 && channels == 1) {
            var direct = new byte[frames * 2];
            for (int i = 0; i < frames; i++) {
                short sample = (short)(mono[i] * 32767f);
                direct[i * 2] = (byte)sample;
                direct[i * 2 + 1] = (byte)(sample >> 8);
            }
            return direct;
        }
        int outFrames = (int)((long)frames * 44100 / rate);
        var output = new byte[outFrames * 2];
        for (int i = 0; i < outFrames; i++) {
            double source = (double)i * rate / 44100.0;
            int index = (int)source;
            float fraction = (float)(source - index);
            float a = mono[Math.Min(index, frames - 1)];
            float b = mono[Math.Min(index + 1, frames - 1)];
            short sample = (short)((a + (b - a) * fraction) * 32767f);
            output[i * 2] = (byte)sample;
            output[i * 2 + 1] = (byte)(sample >> 8);
        }
        return output;
    }

    // ---------- self test ----------

    static int RunSelfTest(string outPath, string speechDir) {
        var results = new List<string>();
        int failures = 0;
        Action<string, bool, string> check = delegate(string name, bool ok, string detail) {
            if (!ok) failures++;
            results.Add((ok ? "PASS  " : "FAIL  ") + name + (string.IsNullOrEmpty(detail) ? "" : "  [" + detail + "]"));
        };

        try {
            var cipher = SettingsStore.ProtectText("sk-test-123456");
            check("DPAPI 加密往返", cipher.Length > 0 && cipher != "sk-test-123456" && SettingsStore.UnprotectText(cipher) == "sk-test-123456", null);
        } catch (Exception ex) {
            check("DPAPI 加密往返", false, ex.Message);
        }

        check("API 地址补全", MinutesApi.NormalizeBase("example.com") == "https://example.com/v1", MinutesApi.NormalizeBase("example.com"));
        check("API 地址保留 v1", MinutesApi.NormalizeBase("https://example.com/v1/") == "https://example.com/v1", MinutesApi.NormalizeBase("https://example.com/v1/"));
        check("API 地址保留路径", MinutesApi.NormalizeBase("http://127.0.0.1:8080/openai") == "http://127.0.0.1:8080/openai", MinutesApi.NormalizeBase("http://127.0.0.1:8080/openai"));

        try {
            using (var stub = new StubServer()) {
                var url = "http://127.0.0.1:" + stub.Port + "/v1";
                var good = new MinutesApi(url, "good-key", "mock-chat");
                var ping = good.TestAsync().GetAwaiter().GetResult();
                check("连接测试", ping.Contains("连接成功"), ping);
                var summary = good.SummarizeAsync("", "00:01 会议：确定方案", 0, "周会").GetAwaiter().GetResult();
                check("纪要接口", summary == "模拟纪要", summary);
                var models = good.ListModelsAsync().GetAwaiter().GetResult();
                check("模型列表", models.Count == 2, string.Join(",", models.ToArray()));
                good.Dispose();

                var bad = new MinutesApi(url, "bad-key", "mock-chat");
                string error = "";
                try { bad.TestAsync().GetAwaiter().GetResult(); } catch (Exception ex) { error = ex.Message; }
                check("401 错误提示", error.Contains("401"), error);
                bad.Dispose();
            }
        } catch (Exception ex) {
            check("本地接口桩", false, ex.Message);
        }

        if (!string.IsNullOrEmpty(speechDir) && Directory.Exists(speechDir)) {
            var sample = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.wav");
            if (!File.Exists(sample)) sample = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-zh.wav");
            if (File.Exists(sample)) {
                try {
                    using (var speech = new LocalSpeech(speechDir)) {
                        var text = speech.Transcribe(ReadPcm(sample));
                        check("本机转写", text.Contains("小李") || text.Contains("實驗") || text.Contains("实验"), text);
                    }
                } catch (Exception ex) {
                    check("本机转写", false, ex.Message);
                }
            } else {
                results.Add("SKIP  本机转写（缺少测试音频）");
            }
        } else {
            results.Add("SKIP  本机转写（未指定 local-speech）");
        }

        results.Add(failures == 0 ? "RESULT 全部通过" : "RESULT 失败 " + failures + " 项");
        File.WriteAllLines(outPath, results.ToArray(), new UTF8Encoding(false));
        return failures == 0 ? 0 : 2;
    }
}

sealed class StubServer : IDisposable {
    readonly TcpListener listener;
    readonly Thread thread;
    volatile bool stopped;
    public readonly int Port;

    public StubServer() {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        thread = new Thread(Loop) { IsBackground = true };
        thread.Start();
    }

    void Loop() {
        while (!stopped) {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); } catch { return; }
            try { Handle(client); } catch { } finally { try { client.Close(); } catch { } }
        }
    }

    void Handle(TcpClient client) {
        var stream = client.GetStream();
        var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
        var requestLine = reader.ReadLine();
        int length = 0;
        string auth = "";
        string line;
        while ((line = reader.ReadLine()) != null && line.Length > 0) {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line.Substring(0, colon).Trim().ToLowerInvariant();
            var value = line.Substring(colon + 1).Trim();
            if (name == "content-length") int.TryParse(value, out length);
            if (name == "authorization") auth = value;
        }
        var buffer = new char[length];
        int read = 0;
        while (read < length) {
            int count = reader.Read(buffer, read, length - read);
            if (count <= 0) break;
            read += count;
        }
        if (requestLine != null && requestLine.Contains("/models")) {
            Write(client, "200 OK", "{\"object\":\"list\",\"data\":[{\"id\":\"mock-chat\"},{\"id\":\"mock-reasoner\"}]}");
            return;
        }
        if (auth.IndexOf("bad", StringComparison.OrdinalIgnoreCase) >= 0) {
            Write(client, "401 Unauthorized", "{\"error\":{\"message\":\"Invalid API key\"}}");
            return;
        }
        Write(client, "200 OK", "{\"id\":\"stub\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"模拟纪要\"},\"finish_reason\":\"stop\"}]}");
    }

    static void Write(TcpClient client, string status, string body) {
        var payload = Encoding.UTF8.GetBytes(body);
        var head = "HTTP/1.1 " + status + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n";
        var stream = client.GetStream();
        var headBytes = Encoding.ASCII.GetBytes(head);
        stream.Write(headBytes, 0, headBytes.Length);
        stream.Write(payload, 0, payload.Length);
        stream.Flush();
    }

    public void Dispose() {
        stopped = true;
        try { listener.Stop(); } catch { }
        try { thread.Join(500); } catch { }
    }
}

static class AppIcon {
    public static Icon Get() {
        try {
            var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (icon != null) return icon;
        } catch {
        }
        return SystemIcons.Application;
    }
}
