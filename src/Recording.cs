using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public sealed class MeetingRecording : IDisposable {
    public const int SampleRate = 44100;
    readonly FileStream stream;
    readonly BinaryWriter writer;
    long framesWritten;

    public MeetingRecording(string path) {
        stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        writer = new BinaryWriter(stream);
        try {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(0);
            writer.Flush();
        } catch {
            writer.Dispose();
            throw;
        }
    }

    public static void WriteTimed(MemoryStream track, byte[] samples, TimeSpan position) {
        if (samples.Length == 0) return;
        long end = Math.Max(0L, (long)(position.TotalSeconds * SampleRate)) * 2;
        var start = Math.Max(track.Length, end - samples.Length);
        if (start > track.Length) track.SetLength(start);
        track.Position = start;
        track.Write(samples, 0, samples.Length);
    }

    public void Append(byte[] call, byte[] microphone, TimeSpan end) {
        long target = (long)Math.Round(end.TotalSeconds * SampleRate);
        int frames = checked((int)Math.Max(0, target - framesWritten));
        if (target * 2 > uint.MaxValue - 36L) throw new IOException("录音已达到 WAV 大小上限");
        byte[] mixed = new byte[frames * 2];
        for (int i = 0; i < mixed.Length; i += 2) {
            int sample = (i + 1 < call.Length ? BitConverter.ToInt16(call, i) : 0)
                + (i + 1 < microphone.Length ? BitConverter.ToInt16(microphone, i) : 0);
            sample = Math.Max(short.MinValue, Math.Min(short.MaxValue, sample));
            mixed[i] = (byte)sample;
            mixed[i + 1] = (byte)(sample >> 8);
        }
        stream.Position = 44 + framesWritten * 2;
        writer.Write(mixed);
        framesWritten += frames;
        uint size = (uint)(framesWritten * 2);
        stream.Position = 4;
        writer.Write(size + 36);
        stream.Position = 40;
        writer.Write(size);
        writer.Flush();
    }

    public void Dispose() { writer.Dispose(); }
}

public sealed class WavePlayback : IDisposable {
    readonly string alias = "meeting" + Guid.NewGuid().ToString("N");
    bool opened;
    public int Duration { get; private set; }

    public WavePlayback(string path) {
        try {
            OpenWave(path);
        } catch (IOException) {
            // Legacy MCI can reject a valid long path. Use its short Windows name when available.
            var shortPath = new StringBuilder(path.Length + 1);
            uint length = GetShortPathName(path, shortPath, (uint)shortPath.Capacity);
            if (length == 0 || length >= path.Length) throw;
            OpenWave(shortPath.ToString());
        }
        opened = true;
        try {
            Command("set " + alias + " time format milliseconds");
            Duration = Convert.ToInt32(Command("status " + alias + " length"));
        } catch {
            Dispose();
            throw;
        }
    }

    void OpenWave(string path) {
        Command("open \"" + path + "\" type waveaudio alias " + alias);
    }

    public int Position { get { return Convert.ToInt32(Command("status " + alias + " position")); } }
    public bool Playing { get { return string.Equals(Command("status " + alias + " mode"), "playing", StringComparison.OrdinalIgnoreCase); } }
    public void PlayFrom(int milliseconds) {
        int position = Math.Max(0, Math.Min(Math.Max(0, Duration - 1), milliseconds));
        if (Playing) Command("stop " + alias);
        Command("play " + alias + " from " + position);
    }
    public void Pause() { Command("pause " + alias); }
    public void SeekTo(int milliseconds) {
        var position = Math.Max(0, Math.Min(Math.Max(0, Duration - 1), milliseconds));
        Command("seek " + alias + " to " + position);
    }

    public void Dispose() {
        if (!opened) return;
        opened = false;
        mciSendString("close " + alias, null, 0, IntPtr.Zero);
    }

    static string Command(string text) {
        var value = new StringBuilder(256);
        uint code = mciSendString(text, value, (uint)value.Capacity, IntPtr.Zero);
        if (code == 0) return value.ToString();
        var error = new StringBuilder(256);
        mciGetErrorString(code, error, 256);
        throw new IOException(error.Length > 0 ? error.ToString() : "原声播放器错误 " + code);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetShortPathName(string path, StringBuilder shortPath, uint size);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern uint mciSendString(string command, StringBuilder output, uint length, IntPtr callback);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern bool mciGetErrorString(uint error, StringBuilder text, uint length);
}
