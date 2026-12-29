using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

public sealed class ApiProfile {
    public string Id = Guid.NewGuid().ToString("N");
    public string Name { get; set; }
    public string BaseUrl = "";
    public string Model = "";
    public string KeyCipher = "";

    [ScriptIgnore]
    public string Key = "";

    [ScriptIgnore]
    public bool IsConfigured {
        get {
            return !string.IsNullOrWhiteSpace(BaseUrl)
                && !string.IsNullOrWhiteSpace(Key)
                && !string.IsNullOrWhiteSpace(Model);
        }
    }

    public ApiProfile Copy() { return (ApiProfile)MemberwiseClone(); }
}

public class AppSettings {
    public List<ApiProfile> ApiProfiles = new List<ApiProfile>();
    public string ActiveApiProfileId = "";
    public string ScreenApiProfileId = "";
    public int Style = 0;
    public int EnabledTerms;
    public bool GroupedTerms;
    public string[] TermOverrides = new string[TermLibrary.Names.Length];
    public int SummaryIntervalSeconds = 30;
    public string Appearance = "";
    public string AudioSource = "tencent";
    public string Title = "";
    public bool DisableUpdateChecks;
    public bool Mic = false;
    public bool InlinePreview = true;
    public bool KeepAudio = true;
    public string SaveDirectory = "";
    public List<string> PreviousSaveDirectories = new List<string>();
    public string RecordingSaveDirectory = "";
    public List<string> PreviousRecordingDirectories = new List<string>();
    public bool TopMost = false;
    public int WindowWidth = 1080;
    public int WindowHeight = 748;
    public int WindowX = -1;
    public int WindowY = -1;
    public bool Maximized = false;

    [ScriptIgnore]
    public ApiProfile ActiveApiProfile {
        get { return ApiProfiles.Find(profile => profile.Id == ActiveApiProfileId); }
    }

    [ScriptIgnore]
    public bool ApiConfigured {
        get { return ActiveApiProfile != null && ActiveApiProfile.IsConfigured; }
    }

    [ScriptIgnore]
    public string MeetingDirectory {
        get { return string.IsNullOrWhiteSpace(SaveDirectory) ? SettingsStore.DraftFolder : SaveDirectory; }
    }

    [ScriptIgnore]
    public string RecordingDirectory {
        get { return string.IsNullOrWhiteSpace(RecordingSaveDirectory) ? SettingsStore.DefaultRecordingFolder : RecordingSaveDirectory; }
    }

    public List<string> MinutesDirectories() {
        var directories = new List<string> { MeetingDirectory };
        AddDirectories(directories, PreviousSaveDirectories);
        AddDirectories(directories, new[] { SettingsStore.DraftFolder });
        return directories;
    }

    public List<string> RecordingDirectories() {
        var directories = new List<string> { RecordingDirectory };
        AddDirectories(directories, PreviousRecordingDirectories);
        AddDirectories(directories, MinutesDirectories());
        return directories;
    }

    static void AddDirectories(List<string> directories, IEnumerable<string> extra) {
        if (extra == null) return;
        var seen = new HashSet<string>(directories, StringComparer.OrdinalIgnoreCase);
        foreach (var path in extra)
            if (!string.IsNullOrWhiteSpace(path) && seen.Add(path)) directories.Add(path);
    }

    public void SetMeetingDirectory(string directory) {
        PreviousSaveDirectories = RememberPreviousDirectory(directory, MeetingDirectory, PreviousSaveDirectories);
        SaveDirectory = directory;
    }

    public void SetRecordingDirectory(string directory) {
        PreviousRecordingDirectories = RememberPreviousDirectory(directory, RecordingDirectory, PreviousRecordingDirectories);
        RecordingSaveDirectory = directory;
    }

    static List<string> RememberPreviousDirectory(string current, string previous, List<string> history) {
        var directories = new List<string> { current };
        AddDirectories(directories, new[] { previous });
        AddDirectories(directories, history);
        directories.RemoveAt(0);
        return directories;
    }

    public AppSettings Copy() {
        var clone = (AppSettings)MemberwiseClone();
        clone.TermOverrides = TermOverrides == null ? new string[TermLibrary.Names.Length] : (string[])TermOverrides.Clone();
        clone.ApiProfiles = ApiProfiles.ConvertAll(profile => profile.Copy());
        clone.PreviousSaveDirectories = PreviousSaveDirectories == null
            ? new List<string>() : new List<string>(PreviousSaveDirectories);
        clone.PreviousRecordingDirectories = PreviousRecordingDirectories == null
            ? new List<string>() : new List<string>(PreviousRecordingDirectories);
        return clone;
    }
}

public static class SettingsStore {
    // Keep the original DPAPI entropy so existing API keys remain readable.
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MeetingNotes.v2");
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    public static string Folder {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EchoTrail"); }
    }
    public static string FilePath {
        get { return Path.Combine(Folder, "settings.json"); }
    }
    public static string DraftFolder {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "会议纪要"); }
    }

    public static string DefaultRecordingFolder {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "会议录音"); }
    }

    public static AppSettings Load() {
        try {
            var path = FilePath;
            if (!File.Exists(path)) {
                // Read the former profile until the first successful EchoTrail save.
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MeetingNotes", "settings.json");
                if (!File.Exists(path)) return new AppSettings();
            }
            var text = File.ReadAllText(path, Encoding.UTF8);
            var settings = Deserialize(text);
            if (settings.WindowWidth < 900) settings.WindowWidth = 1080;
            if (settings.WindowHeight < 640) settings.WindowHeight = 748;
            return settings;
        } catch (Exception ex) {
            AppLog.Warn("读取设置失败，使用默认值", ex);
            return new AppSettings();
        }
    }

    public static AppSettings Deserialize(string text) {
        var settings = Json.Deserialize<AppSettings>(text) ?? new AppSettings();
        if (!string.IsNullOrEmpty(settings.Appearance)) settings.Appearance = AppearancePalette.Find(settings.Appearance).Id;
        if (settings.ApiProfiles == null) settings.ApiProfiles = new List<ApiProfile>();
        settings.ApiProfiles.RemoveAll(profile => profile == null);
        if (settings.ApiProfiles.Count == 0) {
            // Migrate the previously saved single profile, including its DPAPI ciphertext.
            var legacy = Json.Deserialize<ApiProfile>(text);
            if (legacy != null && !string.IsNullOrWhiteSpace(legacy.KeyCipher)) {
                legacy.Name = "原有配置";
                settings.ApiProfiles.Add(legacy);
            }
        }
        foreach (var profile in settings.ApiProfiles) profile.Key = Unprotect(profile.KeyCipher);
        if (!settings.ApiProfiles.Exists(profile => profile.Id == settings.ScreenApiProfileId && profile.IsConfigured))
            settings.ScreenApiProfileId = "";
        if (settings.ActiveApiProfile == null && settings.ApiProfiles.Count > 0)
            settings.ActiveApiProfileId = settings.ApiProfiles[0].Id;
        return settings;
    }

    public static string Serialize(AppSettings settings) {
        var copy = settings.Copy();
        foreach (var profile in copy.ApiProfiles) {
            if (!string.IsNullOrWhiteSpace(profile.Key)) {
                profile.KeyCipher = Protect(profile.Key);
                if (profile.KeyCipher.Length == 0) throw new IOException("无法加密 API Key");
            }
        }
        return Json.Serialize(copy);
    }

    public static void Save(AppSettings settings) {
        try {
            Directory.CreateDirectory(Folder);
            var temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
            try {
                File.WriteAllText(temp, Serialize(settings), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
                else File.Move(temp, FilePath);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
        } catch (Exception ex) {
            AppLog.Warn("保存设置失败", ex);
            throw new IOException("无法保存设置：" + ex.Message);
        }
    }

    /// <summary>Exposed for diagnostics; encrypted with the current Windows user.</summary>
    public static string ProtectText(string plain) { return Protect(plain); }

    /// <summary>Exposed for diagnostics; returns "" when the ciphertext is foreign.</summary>
    public static string UnprotectText(string cipher) { return Unprotect(cipher); }

    static string Protect(string plain) {
        if (string.IsNullOrEmpty(plain)) return "";
        try {
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        } catch (Exception ex) {
            AppLog.Warn("加密密钥失败", ex);
            return "";
        }
    }

    static string Unprotect(string cipher) {
        if (string.IsNullOrEmpty(cipher)) return "";
        try {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(cipher), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        } catch (Exception ex) {
            AppLog.Warn("解密密钥失败（可能来自其他电脑或账户）", ex);
            return "";
        }
    }


}

public static class AppLog {
    static readonly object Gate = new object();
    public static string PathName {
        get { return Path.Combine(SettingsStore.Folder, "app.log"); }
    }
    public static void Info(string message) { Write("INFO", message, null); }
    public static void Warn(string message, Exception error) { Write("WARN", message, error); }
    static void Write(string level, string message, Exception error) {
        try {
            lock (Gate) {
                Directory.CreateDirectory(SettingsStore.Folder);
                var file = new FileInfo(PathName);
                if (file.Exists && file.Length > 512 * 1024) {
                    var backup = PathName + ".1";
                    if (File.Exists(backup)) File.Delete(backup);
                    File.Move(PathName, backup);
                }
                var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + message;
                if (error != null) line += " | " + error.GetType().Name + ": " + error.Message;
                File.AppendAllText(PathName, line + Environment.NewLine, new UTF8Encoding(false));
            }
        } catch {
            // Logging must never break the app.
        }
    }
}
