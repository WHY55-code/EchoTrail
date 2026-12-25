using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

/// <summary>
/// Local whisper transcription. A single long-lived Python worker keeps the model
/// resident, so only the first segment pays the model-loading cost.
/// </summary>
public sealed class SpeechLine {
    public double Seconds { get; set; }
    public double EndSeconds { get; set; }
    public string Speaker { get; set; }
    public string Text { get; set; }
}

public sealed class SpeechResult {
    public string Text = "";
    public List<SpeechLine> Lines = new List<SpeechLine>();
    public bool SpeakerWarning;
}

public sealed partial class LocalSpeech : IDisposable {
    static readonly Regex InvalidSpeechCharacters = new Regex(@"[\u0000-\u0008\u000B-\u001F\u007F-\u009F\uE000-\uF8FF\uFFFD]");
    static readonly Regex MixedScriptEnding = new Regex(
        @"(?<=[\u3400-\u9FFF])(?<punctuation>[\p{P} ]*)[\u1100-\u11FF\u3130-\u318F\uAC00-\uD7AF]{1,2}(?=[\p{P} ]*$)",
        RegexOptions.Multiline);
    static readonly Regex ChineseTranscriptArtifact = new Regex(
        @"^(?=[^\n]*[\u3400-\u9FFF])(?<text>[^\n]*?)(?<![\u1100-\u11FF\u3130-\u318F\uAC00-\uD7FF])\uB01F(?=[\p{P} ]*$)",
        RegexOptions.Multiline);
    readonly string dir;
    readonly object gate = new object();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    Process worker;
    StreamWriter input;
    StreamReader output;
    readonly StringBuilder errors = new StringBuilder();
    bool disposed;
    string currentSpeakerSession;
    int speakerOffset, highestSpeaker;

    public LocalSpeech(string directory) {
        dir = directory;
        if (!File.Exists(Path.Combine(dir, "python.exe")))
            throw new IOException("缺少本地转写组件：找不到 python.exe（应位于程序旁边的 local-speech 文件夹）");
        if (!(File.Exists(Path.Combine(dir, "sensevoice", "model.int8.onnx")) && File.Exists(Path.Combine(dir, "sensevoice", "tokens.txt")))
            && !File.Exists(Path.Combine(dir, "ggml-small-q5_1.bin"))
            && !File.Exists(Path.Combine(dir, "ggml-large-v3-turbo-q5_0.bin")))
            throw new IOException("缺少 SenseVoice 或 Whisper 语音模型（应位于 local-speech 文件夹）");
        if (!File.Exists(Path.Combine(dir, "transcribe_worker.py")))
            throw new IOException("缺少转写脚本 transcribe_worker.py（应位于 local-speech 文件夹）");
    }

    public string Transcribe(byte[] pcm) {
        return TranscribeDetailed(pcm, null).Text;
    }

    public SpeechResult TranscribeDetailed(byte[] pcm, string speakerSession) {
        return TranscribeDetailed(pcm, speakerSession, null, -1, -1);
    }

    public SpeechResult TranscribeDetailed(byte[] pcm, string speakerSession, string track, double start, double end) {
        if (pcm == null || pcm.Length < 8820) return new SpeechResult();
        lock (gate) {
            if (disposed) throw new ObjectDisposedException("LocalSpeech");
            if (speakerSession != null && speakerSession != currentSpeakerSession) {
                currentSpeakerSession = speakerSession;
                speakerOffset = highestSpeaker = 0;
            }
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "meeting-notes-" + Guid.NewGuid().ToString("N")));
            var wave = Path.Combine(folder.FullName, "segment.wav");
            try {
                WriteWave(wave, pcm);
                Exception first = null;
                for (int attempt = 0; attempt < 2; attempt++) {
                    try {
                        return AskWorker(wave, speakerSession, track, start, end);
                    } catch (Exception ex) {
                        first = ex;
                        StopWorker();
                        AppLog.Warn("转写进程异常，准备重启", ex);
                    }
                }
                try {
                    return new SpeechResult { Text = TranscribeOnce(wave), SpeakerWarning = speakerSession != null };
                } catch (Exception ex) {
                    AppLog.Warn("转写失败", ex);
                    throw new IOException("本地语音转写失败：" + (first != null ? first.Message : ex.Message));
                }
            } finally {
                TryDelete(folder.FullName);
            }
        }
    }

    SpeechResult AskWorker(string wave, string speakerSession, string track, double start, double end) {
        EnsureWorker();
        input.WriteLine(speakerSession == null ? wave : json.Serialize(new { path = wave, session = speakerSession, track, start, end }));
        input.Flush();
        var line = ReadLine(output, 180000);
        if (string.IsNullOrEmpty(line)) {
            throw new IOException("转写进程无响应（可能内存不足或模型损坏）" + ErrorTail());
        }
        Dictionary<string, object> data;
        try {
            data = json.Deserialize<Dictionary<string, object>>(line);
        } catch {
            throw new IOException("转写结果格式异常" + ErrorTail());
        }
        object ok, text, error;
        data.TryGetValue("ok", out ok);
        if (ok != null && Convert.ToBoolean(ok)) {
            data.TryGetValue("text", out text);
            var result = new SpeechResult { Text = CleanTranscript(Convert.ToString(text)) };
            object lines, warning;
            result.SpeakerWarning = data.TryGetValue("speaker_warning", out warning) && Convert.ToBoolean(warning);
            if (data.TryGetValue("lines", out lines) && lines != null)
                result.Lines = json.ConvertToType<List<SpeechLine>>(lines);
            const string prefix = "发言人 ";
            foreach (var voiceLine in result.Lines) {
                voiceLine.Text = CleanTranscript(voiceLine.Text);
                int number;
                if (voiceLine.Speaker != null && voiceLine.Speaker.StartsWith(prefix, StringComparison.Ordinal)
                    && int.TryParse(voiceLine.Speaker.Substring(prefix.Length), out number)) {
                    number += speakerOffset;
                    highestSpeaker = Math.Max(highestSpeaker, number);
                    voiceLine.Speaker = prefix + number;
                }
            }
            return result;
        }
        data.TryGetValue("error", out error);
        var message = error == null ? "" : Convert.ToString(error);
        if (message.Length > 200) message = message.Substring(0, 200) + "…";
        throw new IOException("转写出错：" + message);
    }

    void EnsureWorker() {
        if (worker != null && !worker.HasExited) return;
        StopWorker();
        speakerOffset = highestSpeaker;
        errors.Length = 0;
        var start = new ProcessStartInfo {
            FileName = Path.Combine(dir, "python.exe"),
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            Arguments = "-u -X utf8 -I " + Quote(Path.Combine(dir, "transcribe_worker.py"))
        };
        start.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
        start.EnvironmentVariables["PYTHONUTF8"] = "1";
        start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
        worker = Process.Start(start);
        if (worker == null) throw new IOException("无法启动本地转写进程");
        input = worker.StandardInput;
        input.AutoFlush = true;
        output = worker.StandardOutput;
        var stderr = worker.StandardError;
        Task.Run(delegate {
            try {
                var line = stderr.ReadLine();
                while (line != null) {
                    lock (errors) {
                        if (errors.Length < 4000) errors.AppendLine(line);
                    }
                    line = stderr.ReadLine();
                }
            } catch {
            }
        });
        var ready = ReadLine(output, 240000);
        if (ready == null || ready.Trim() != "READY") {
            var tail = ErrorTail();
            StopWorker();
            throw new IOException("本地转写引擎启动失败" + (tail.Length > 0 ? "：" + tail : ""));
        }
        AppLog.Info("本地转写引擎已就绪");
    }

    string ErrorTail() {
        lock (errors) {
            var text = errors.ToString().Trim();
            if (text.Length > 300) text = text.Substring(text.Length - 300);
            return text.Length == 0 ? "" : "（" + text.Replace("\r", " ").Replace("\n", " ") + "）";
        }
    }

    string TranscribeOnce(string wave) {
        var script = Path.Combine(dir, "transcribe_worker.py");
        var target = Path.Combine(Path.GetDirectoryName(wave), "transcript.txt");
        var start = new ProcessStartInfo {
            FileName = Path.Combine(dir, "python.exe"),
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = "-u -X utf8 -I " + Quote(script) + " --once " + Quote(wave) + " " + Quote(target)
        };
        start.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
        start.EnvironmentVariables["PYTHONUTF8"] = "1";
        using (var process = Process.Start(start)) {
            if (!process.WaitForExit(180000)) {
                try { process.Kill(); } catch { }
                throw new IOException("转写超时");
            }
            if (process.ExitCode != 0 || !File.Exists(target)) throw new IOException("转写进程退出码 " + process.ExitCode);
        }
        return CleanTranscript(File.ReadAllText(target, Encoding.UTF8));
    }

    internal static string CleanTranscript(string text) {
        var simplified = ToSimplifiedChinese(text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var withoutControls = InvalidSpeechCharacters.Replace(simplified, "");
        var withoutArtifact = ChineseTranscriptArtifact.Replace(withoutControls, "${text}");
        return MixedScriptEnding.Replace(withoutArtifact, "${punctuation}").Trim();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] destination,
        int destinationLength, IntPtr version, IntPtr reserved, IntPtr sortHandle);

    internal static string ToSimplifiedChinese(string text) {
        if (string.IsNullOrEmpty(text)) return text;
        const uint simplifiedChinese = 0x02000000;
        const string locale = "zh-CN";
        int size = LCMapStringEx(locale, simplifiedChinese, text, text.Length, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (size <= 0) return text;
        // A counted source need not produce a null-terminated destination.
        var result = new char[size];
        int written = LCMapStringEx(locale, simplifiedChinese, text, text.Length, result, size, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return written > 0 ? new string(result, 0, written) : text;
    }

    static string ReadLine(StreamReader reader, int timeoutMs) {
        var task = Task.Run(delegate { return reader.ReadLine(); });
        try {
            if (!task.Wait(timeoutMs)) return null;
        } catch (AggregateException) {
            return null;
        }
        return task.Result;
    }

    void StopWorker() {
        try { if (input != null) input.Close(); } catch { }
        try {
            if (worker != null) {
                if (!worker.WaitForExit(1500)) {
                    try { worker.Kill(); } catch { }
                }
                worker.Dispose();
            }
        } catch {
        }
        worker = null;
        input = null;
        output = null;
        input = null;
    }

    public void Dispose() {
        lock (gate) {
            disposed = true;
            StopWorker();
        }
        ClosePreview();
    }

    static void TryDelete(string folder) {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static string Quote(string path) { return "\"" + path + "\""; }

    internal static void WriteWave(string file, byte[] pcm) {
        int count = pcm.Length / 2 * 160 / 441;
        using (var writer = new BinaryWriter(File.Create(file))) {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + count * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(16000);
            writer.Write(32000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(count * 2);
            int previous = 0;
            for (int i = 1; i <= count; i++) {
                int end = i * 441 / 160;
                int sum = 0;
                for (int j = previous; j < end; j++) sum += BitConverter.ToInt16(pcm, j * 2);
                writer.Write((short)(sum / (end - previous)));
                previous = end;
            }
        }
    }
}
