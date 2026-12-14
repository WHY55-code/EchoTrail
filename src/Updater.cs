using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Release {
    public string tag_name {get;set;}
    public string body {get;set;}
    public bool draft {get;set;}
    public bool prerelease {get;set;}
    public Asset[] assets {get;set;}
    public class Asset {
        public string name {get;set;}
        public string browser_download_url {get;set;}
        public string sha256 {get;set;}
        public long size {get;set;}
    }
    public static readonly Version Current = Version.Parse(typeof(Release).Assembly.GetName().Version.ToString(3));
    const string Repo = "WHY55-code/EchoTrail";
    static readonly HttpClient client = CreateClient();
    static HttpClient CreateClient() {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 2097152 };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("EchoTrail/" + Current);
        return c;
    }

    public Version Target { get { return Version.Parse(tag_name.TrimStart('v')); } }
    async Task<byte[]> Fetch(string suffix, int limit, IProgress<int> progress) {
        string name = "EchoTrail-" + Target + "-update.zip" + suffix;
        string url = "https://github.com/" + Repo + "/releases/download/" + tag_name + "/" + name;
        var a = (assets ?? new Asset[0]).FirstOrDefault(x => x.name == name && x.browser_download_url == url);
        if (a == null || (a.size <= 0 && String.IsNullOrEmpty(a.sha256)) || a.size > limit)
            throw new InvalidDataException("缺少有效的 " + name + "，请稍后重试或查看 GitHub 发布页。");
        using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
        using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)) {
            response.EnsureSuccessStatusCode();
            long expected = a.size > 0 ? a.size : response.Content.Headers.ContentLength.GetValueOrDefault();
            if (expected > limit) throw new InvalidDataException("下载文件过大。");
            using (var input = await response.Content.ReadAsStreamAsync())
            using (var output = new MemoryStream()) {
                var buf = new byte[65536];
                int n;
                while ((n = await input.ReadAsync(buf,0,buf.Length,timeout.Token)) > 0) {
                    output.Write(buf,0,n);
                    if (output.Length > limit || (expected > 0 && output.Length > expected)) throw new InvalidDataException("下载大小异常。");
                    if (progress != null && expected > 0) progress.Report((int)(100 * output.Length / expected));
                }
                if (output.Length == 0 || (expected > 0 && output.Length != expected)) throw new InvalidDataException("下载不完整。");
                var data = output.ToArray();
                if (!String.IsNullOrEmpty(a.sha256)) {
                    using (var hash = SHA256.Create())
                        if (!String.Equals(BitConverter.ToString(hash.ComputeHash(data)).Replace("-",""),a.sha256,StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("下载文件校验失败。");
                }
                if (progress != null) progress.Report(100);
                return data;
            }
        }
    }

    internal static byte[] Verify(byte[] zip, byte[] sig) {
        using (var rsa = new RSACryptoServiceProvider(new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey })) {
            rsa.FromXmlString(ReleaseKey.Xml);
            if (!rsa.VerifyData(zip, "SHA256", sig)) throw new InvalidDataException("签名验证失败，已拒绝安装。");
        }
        using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read)) {
            var entry = archive.Entries.Single();
            if (entry.FullName != "EchoTrail.exe" || entry.Length > 67108864) throw new InvalidDataException("更新包内容异常。");
            using (var output = new MemoryStream())
            using (var input = entry.Open()) {
                input.CopyTo(output);
                if (output.Length != entry.Length) throw new InvalidDataException("程序文件不完整。");
                return output.ToArray();
            }
        }
    }

    public async Task<string> Prepare(IProgress<int> progress) {
        var sig = await Fetch(".sig",1024,null);
        var zip = await Fetch("",33554432,progress);
        Verify(zip,sig);
        if (!Path.GetFileName(Application.ExecutablePath).Equals("EchoTrail.exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请将主程序命名为 EchoTrail.exe 后再更新。");
        string dir = Path.Combine(Application.StartupPath,".update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir,"package.zip"),zip);
        File.WriteAllBytes(Path.Combine(dir,"package.sig"),sig);
        string helper = Path.Combine(dir,"install.exe");
        File.Copy(Application.ExecutablePath,helper);
        return helper;
    }

    static Process Start(string exe, string args) {
        return Process.Start(new ProcessStartInfo(exe,args) { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(exe) });
    }
    public void Install(string helper) {
        Start(helper, "--apply-update " + Process.GetCurrentProcess().Id + " " + Target);
    }
    internal static void ReplaceAndTest(string next, string live, string backup, Action test) {
        File.Replace(next,live,backup);
        try { test(); }
        catch {
            File.Replace(backup,live,null);
            throw;
        }
    }
    internal static void TestLaunch(string live) {
        string token = "EchoTrail-" + Guid.NewGuid().ToString("N");
        using (var ready = new EventWaitHandle(false,EventResetMode.ManualReset,token))
        using (var child = Start(live,"--updated " + token)) {
            for (int i=0;i<300;i++) {
                if (ready.WaitOne(100)) return;
                if (child.HasExited) throw new IOException("新版启动失败。");
            }
            if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
            throw new IOException("新版启动超时。");
        }
    }
    public static void Apply(int pid, Version target) {
        string dir = Application.StartupPath;
        if (!Path.GetFileName(dir).StartsWith(".update-") || target <= Current) return;
        string live = Path.Combine(Directory.GetParent(dir).FullName,"EchoTrail.exe");
        string next = Path.Combine(dir,"next.exe"), backup = Path.Combine(dir,"original.exe");
        try {
            try {
                using (var parent = Process.GetProcessById(pid))
                    if (!parent.WaitForExit(30000)) throw new TimeoutException("原程序未退出，已取消安装。");
            } catch (ArgumentException) { }
            var data = Verify(File.ReadAllBytes(Path.Combine(dir,"package.zip")),File.ReadAllBytes(Path.Combine(dir,"package.sig")));
            File.WriteAllBytes(next,data);
            if (AssemblyName.GetAssemblyName(next).Version != new Version(target.Major,target.Minor,target.Build,0)
                || AssemblyName.GetAssemblyName(live).Version != typeof(Release).Assembly.GetName().Version)
                throw new InvalidDataException("程序版本与更新信息不符。");
            ReplaceAndTest(next,live,backup,delegate { TestLaunch(live); });
        } catch (Exception ex) {
            AppLog.Warn("更新失败",ex);
            bool restored = !File.Exists(backup) && File.Exists(live);
            if (restored && !(ex is TimeoutException)) {
                try { Start(live,"--rollback"); } catch (Exception err) { AppLog.Warn("重启失败",err); }
            }
            MessageBox.Show(ex.Message + (restored ? "\n已保留原版本。" : "\n请检查备份：" + backup),"EchoTrail 更新失败");
            return;
        }
        try {
            foreach (string name in new[]{"package.zip","package.sig","original.exe"}) File.Delete(Path.Combine(dir,name));
        } catch (Exception ex) { AppLog.Warn("清理更新缓存失败",ex); }
    }
}
