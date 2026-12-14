using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed partial class Release {
    internal const string Downloads = "https://github.com/" + Repo + "/releases/";
    internal const string Manifest = Downloads + "latest/download/latest.json";
    internal const string Checksums = Downloads + "latest/download/SHA256SUMS.txt";
    internal const string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";
    internal const string Unavailable = "暂时无法获取更新信息，请检查网络连接或稍后重试。当前版本可以继续使用。";
    internal string Source;

    internal static async Task<string> ReadMetadata(string url) {
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(url==Checksums ? 20 : 12)))
        using (var response = await client.GetAsync(url,timeout.Token)) {
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
    }

    static Release ValidateMetadata(string json) {
        var r = new JavaScriptSerializer().Deserialize<Release>(json.TrimStart('\uFEFF'));
        Version version;
        if (r == null || r.draft || r.prerelease || !Version.TryParse((r.tag_name ?? "").TrimStart('v'),out version)
            || version.Build < 0 || version.Revision >= 0 || r.tag_name != "v"+version || r.assets == null)
            throw new InvalidDataException("无效的正式版信息。");
        foreach (var suffix in new[]{"",".sig"}) {
            string name = "EchoTrail-"+version+"-update.zip"+suffix;
            var asset = r.assets.Single(a => a.name == name);
            if (asset.size < 1 || asset.size > (suffix=="" ? 33554432 : 1024)
                || asset.browser_download_url != Downloads+"download/"+r.tag_name+"/"+name)
                throw new InvalidDataException("更新附件无效。");
        }
        return r;
    }

    static async Task<Release> FromChecksums(Func<string,Task<string>> read, Version installed) {
        string text = (await read(Checksums)).TrimStart('\uFEFF');
        var matches = Regex.Matches(text,@"(?m)^([a-fA-F0-9]{64}) +EchoTrail-(\d+\.\d+\.\d+)-update\.zip\r?$");
        if (matches.Count != 1) throw new InvalidDataException("无法识别校验文件。");
        string version = matches[0].Groups[2].Value;
        string name = "EchoTrail-"+version+"-update.zip";
        var sig = Regex.Match(text,@"(?m)^([a-fA-F0-9]{64}) +"+Regex.Escape(name)+@"\.sig\r?$");
        if (!sig.Success || Version.Parse(version).ToString()!=version) throw new InvalidDataException("缺少签名校验值。");
        string tag = "v"+version;
        string url = Downloads+"download/"+tag+"/"+name;
        var r = new Release {tag_name=tag, assets=new[]{
            new Asset{name=name,browser_download_url=url,sha256=matches[0].Groups[1].Value},
            new Asset{name=name+".sig",browser_download_url=url+".sig",sha256=sig.Groups[1].Value}
        }};
        if (r.Target > installed) {
            try { r.body = await read("https://raw.githubusercontent.com/"+Repo+"/"+tag+"/RELEASE_NOTES.md"); }
            catch (Exception) { r.body = "暂时无法读取更新说明，可稍后再试。"; }
        }
        return r;
    }

    internal static async Task<Release> Lookup(Func<string,Task<string>> read,Version installed) {
        Exception last = null;
        bool retry=false;
        var channels=new[]{Manifest,Checksums,Api,Checksums};
        for (int i=0;i<channels.Length;i++) {
            if (i==3 && !retry) break;
            string url=channels[i];
            try {
                var r = url==Checksums ? await FromChecksums(read,installed) : ValidateMetadata(await read(url));
                r.Source = url;
                return r;
            } catch (Exception ex) {
                if (url==Checksums) retry=ex is HttpRequestException || ex is OperationCanceledException || ex is IOException;
                last=ex;
            }
        }
        throw new IOException(Unavailable,last);
    }

    internal static string CachePath { get {return Path.Combine(SettingsStore.Folder,"update-check.json");} }
    static string Day { get {return DateTime.Today.ToString("yyyy-MM-dd");} }
    internal sealed class CheckRecord {
        public string day,installed,latest,source;
    }
    internal static bool Due(string path,bool manual) {
        if (manual) return true;
        try {
            if (!File.Exists(path)) return true;
            var entry = new JavaScriptSerializer().Deserialize<CheckRecord>(File.ReadAllText(path));
            return entry==null || entry.day!=Day || entry.installed!=Current.ToString();
        } catch (Exception) { return true; }
    }
    internal static void Remember(string path,Release result) {
        var record=new CheckRecord {day=Day,installed=Current.ToString(),
            latest=result==null ? null : result.tag_name,source=result==null ? null : result.Source};
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(record));
    }
    public static async Task<Release> Latest() {
        Release result=null;
        try {
            result=await Lookup(ReadMetadata,Current);
            return result;
        } finally {
            try { Remember(CachePath,result); }
            catch (Exception ex) { AppLog.Warn("记录更新检查失败",ex); }
        }
    }
}
