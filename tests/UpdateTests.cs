using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

class UpdateTests {
    static void Check(bool ok, string name) {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void TestChannels(string folder) {
        string json=File.ReadAllText(Path.Combine(folder,"latest.json"));
        string sums=File.ReadAllText(Path.Combine(folder,"SHA256SUMS.txt"));
        int calls=0;
        Func<string,Task<string>> read=url=>{
            calls++;
            if(url==Release.Manifest) return Task.FromResult(json);
            if(url==Release.Checksums) return Task.FromResult(sums);
            if(url==Release.Api) throw new IOException("403");
            return Task.FromResult("release notes");
        };
        var current=Release.Current;
        var primary=Release.Lookup(read,current).GetAwaiter().GetResult();
        Check(primary.Target==current && primary.Source==Release.Manifest && calls==1,"manifest only");
        var original=json;
        foreach(string invalid in new[]{"{",original.Replace("github.com","example.com"),original.Replace("\"prerelease\":false","\"prerelease\":true"),original.Replace("\"draft\":false","\"draft\":true")}) {
            json=invalid;
            calls=0;
            var fallback=Release.Lookup(read,current).GetAwaiter().GetResult();
            Check(fallback.Source==Release.Checksums && calls==2 && fallback.Target==current,"invalid manifest fallback");
        }
        var next=Release.Lookup(read,new Version(2,4,0)).GetAwaiter().GetResult();
        Check(next.body=="release notes" && next.assets.All(a=>a.sha256.Length==64),"upgrade from 2.4.0 with checksum metadata");
        int attempts=0;
        var retried=Release.Lookup(url=>{
            if(url==Release.Checksums && ++attempts==2) return Task.FromResult(sums);
            throw new TaskCanceledException();
        },current).GetAwaiter().GetResult();
        Check(retried.Source==Release.Checksums && attempts==2,"transient timeout retry");
        sums="";
        var api=Release.Lookup(url=>Task.FromResult(url==Release.Api ? original : ""),current).GetAwaiter().GetResult();
        Check(api.Source==Release.Api,"API fallback");
        foreach(string failure in new[]{"403","offline"}) {
            try { Release.Lookup(url=>{throw new IOException(failure);},current).GetAwaiter().GetResult(); throw new Exception("unexpected success"); }
            catch(IOException e){Check(e.Message==Release.Unavailable && !e.Message.Contains(failure),"friendly "+failure);}
        }
        var file=Path.GetFullPath("tests/check-cache.json");
        Release.Remember(file,primary);
        Check(!Release.Due(file,false) && Release.Due(file,true),"daily cache and manual refresh");
        File.WriteAllText(file,File.ReadAllText(file).Replace(DateTime.Today.ToString("yyyy-MM-dd"),"2000-01-01"));
        Check(Release.Due(file,false),"next day");
        File.WriteAllText(file,"{");
        Check(Release.Due(file,false),"corrupt cache");
    }
    [STAThread] static void Main(string[] args) { try { if(args[0]=="--review") MainForm.TestReview(); else Run(args); } catch(Exception e) { Console.Error.WriteLine(e.GetType().Name+" "+e.Message+" "+e.StackTrace); Environment.Exit(1); } }
    static void Run(string[] args) {
        if (args[0]=="--updated") {
            if (!File.Exists("fail")) EventWaitHandle.OpenExisting(args[1]).Set();
            return;
        }
        if (args[0]=="--live") {
            System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
            var r=Release.Lookup(Release.ReadMetadata,new Version(2,3,26)).GetAwaiter().GetResult();
            Console.WriteLine(r.Source+" "+r.tag_name);
            Check(r.Target<Release.Current && r.body.Contains("升级方式"),"live notes and downgrade prevention");
            string stage=Path.GetDirectoryName(r.Prepare(null).GetAwaiter().GetResult());
            Check(File.ReadAllBytes(Path.Combine(stage,"package.zip")).SequenceEqual(File.ReadAllBytes("发布/v2.4.0/EchoTrail-2.4.0-update.zip")),"live signed update identical");
            return;
        }
        string zip=args[0];
        var bytes=File.ReadAllBytes(zip);
        Check(Release.Verify(bytes,File.ReadAllBytes(zip+".sig")).SequenceEqual(File.ReadAllBytes("dist/EchoTrail.exe")),"signed payload");
        bytes[0]^=1;
        try { Release.Verify(bytes,File.ReadAllBytes(zip+".sig")); throw new Exception("tampering"); }
        catch (InvalidDataException) { Console.WriteLine("PASS tampering rejected"); }
        TestChannels(Path.GetDirectoryName(zip));
        var settings=SettingsStore.Deserialize("{}");
        Check(!settings.DisableUpdateChecks,"legacy default");
        Check(settings.InlinePreview,"preview defaults on");
        settings.InlinePreview=false;
        settings.DisableUpdateChecks=true;
        settings.ApiProfiles.Add(new ApiProfile{Key="test-only"});
        settings.SaveDirectory="minutes";
        settings.RecordingSaveDirectory="audio";
        var copy=SettingsStore.Deserialize(SettingsStore.Serialize(settings));
        Check(!copy.InlinePreview,"preview setting roundtrip");
        Check(copy.DisableUpdateChecks && copy.ApiProfiles[0].Key=="test-only" && copy.SaveDirectory=="minutes" && copy.RecordingSaveDirectory=="audio","settings roundtrip");
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetFullPath("tests"),Guid.NewGuid().ToString("N"))).FullName;
        string live=Path.Combine(dir,"test.exe"), backup=live+".bak", next=live+".new";
        File.WriteAllText(live,"original");
        File.WriteAllText(Path.Combine(dir,"fail"),"");
        File.Copy(typeof(UpdateTests).Assembly.Location,next);
        try { Release.ReplaceAndTest(next,live,backup,delegate { Release.TestLaunch(live); }); }
        catch(IOException e) { Console.WriteLine(e.Message+e.StackTrace); }
        Check(File.ReadAllText(live)=="original","failed startup rollback");
        File.Delete(Path.Combine(dir,"fail"));
        File.Copy(typeof(UpdateTests).Assembly.Location,next);
        Release.ReplaceAndTest(next,live,backup,delegate { Release.TestLaunch(live); });
        Check(File.ReadAllText(backup)=="original","restart handshake");
    }
}

public sealed partial class MainForm {
    internal static void TestReview() {
        var prompt = typeof(MinutesApi).GetMethod("SystemPrompt", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        string[] markers = {"跨章节去重","第一人称主动承诺","每条只讲一件事"};
        foreach (bool sync in new[]{true,false}) for(int i=0;i<3;i++) {
            string value=(string)prompt.Invoke(null,new object[]{i,TimeSpan.FromMinutes(36),sync});
            for(int j=0;j<3;j++) if(value.Contains(markers[j])!=(i==j)) throw new Exception("mixed style rules");
            if(i==1 && (!value.Contains("建议与待确认") || !value.Contains("截止栏"))) throw new Exception("assignment rules");
        }
        Console.WriteLine("PASS separate style instructions");
        var packs = new AppSettings { EnabledTerms = 7 };
        var candidates = TermLibrary.Hints(packs, "", "深度雪习，净息差，Aent，GitHbu，代码助手");
        foreach (var word in new[] {"深度学习", "净息差", "Agent", "GitHub", "Claude Code"})
            if (!candidates.Split('、').Contains(word)) throw new Exception("missing " + word);
        if (!TermLibrary.Hints(packs, "", "训练集和数据泄露").Contains("数据泄漏") ||
            !TermLibrary.Hints(packs, "", "神经网落").Contains("神经网络") ||
            !TermLibrary.Hints(packs, "", "深度学席").Contains("深度学习") ||
            !TermLibrary.Hints(packs, "", "神今网络").Contains("神经网络") ||
            !TermLibrary.Hints(packs, "", "市盈律").Contains("市盈率"))
            throw new Exception("phonetic matching");
        packs.EnabledTerms = 4;
        if (TermLibrary.Hints(packs, "", "Aent 代码").Contains("Agent") ||
            !ValidTerm("Cloude code", "Claude Code", candidates) ||
            ValidTerm("不使用", "Claude Code", candidates) ||
            ValidTerm("错误", "Other Name", candidates))
            throw new Exception("candidate scope");
        Console.WriteLine("PASS phonetic, fuzzy, topic and compound terms");

        int[] edges = {10,30,60,120};
        string[] ranges = {"100至200","200至400","400至700","700至1200","1200至1800"};
        for (int i=0;i<edges.Length;i++) {
            var t=TimeSpan.FromMinutes(edges[i]);
            if (!MinutesApi.LengthGuidance(0,t).Contains(ranges[i]) ||
                !MinutesApi.LengthGuidance(0,t+TimeSpan.FromSeconds(1)).Contains(ranges[i+1]))
                throw new Exception("duration boundary "+edges[i]);
        }
        Console.WriteLine("PASS duration boundaries");

        using (var f=new MainForm(new AppSettings(),false)) {
            f.previewToggle.Checked=true;
            f.BeginPreview();
            f.ShowDraft(0,"刀客");
            f.ShowDraft(0,"刀客环境");
            f.ShowDraft(120,"仅预览不可导出");
            if(f.transcriptBox.Text.IndexOf("刀客")!=f.transcriptBox.Text.LastIndexOf("刀客") || !f.transcriptBox.ReadOnly)
                throw new Exception("duplicate preview or editable text");
            if(!f.transcriptBox.Text.Contains("刀客环境") || f.FinalText.Length!=0) throw new Exception("draft display "+f.transcriptBox.Text+" / "+f.FinalText+" start "+f.draftStart);
            f.CommitSegment(new Segment {To=TimeSpan.FromSeconds(12)},new System.Collections.Generic.List<SpeechLine>{
                new SpeechLine{Text="Docker环境",Speaker="会议"}});
            f.ShowDraft(0,"过期结果");
            if(f.transcriptBox.Text.Contains("刀客") || f.transcriptBox.Text.Contains("过期结果")
                || !f.transcriptBox.Text.Contains("仅预览不可导出") || !f.FinalText.Contains("Docker环境")
                || f.TextToCopy().Contains("仅预览不可导出")) throw new Exception("inline correction");
            f.RefreshTranscriptNames();
            if(!f.transcriptBox.Text.Contains("仅预览不可导出")) throw new Exception("redraw");
            f.ClearPreview(120);
            if(f.transcriptBox.Text.Contains("仅预览不可导出")) throw new Exception("stale draft");
            f.ShowDraft(240,"仅预览不可导出");
            Console.WriteLine("PASS inline replacement and copy");
            var line=new TranscriptLine{Stamp="00:00:10",Source="会议",Text="可能郭宁和，误差4.8%"};
            f.transcriptLines.Add(line);
            f.RefreshTranscriptNames();
            f.notes=f.ReadMinutes("# 模型评审\n摘要：过拟合风险（00:00:10）\n[TERMS]\n词表|机器学习、过拟合\n00:00:10|郭宁和|过拟合\n00:00:10|4.8|9.8\n[/TERMS]","[00:00:10 会议] "+line.Text);
            string md=f.BuildMarkdownFor(null);
            if(md.Contains("仅预览不可导出")) throw new Exception("preview exported");
            if(!md.StartsWith("# 模型评审") || md.Contains("郭宁和") || !md.Contains("可能过拟合，误差4.8%") || !md.Contains("#t-00-00-10") || md.Contains("TERMS") || !f.terminology.Contains("过拟合")) throw new Exception(md);
            f.cfg.Title="手动标题";
            if(!f.BuildMarkdownFor(null).StartsWith("# 手动标题") || ValidTerm("没有风险","存在风险")) throw new Exception("title or negation");
            f.QueueReview();f.QueueReview();
            if(f.summaryQueue.Count!=1 || !f.ReviewText(f.summaryQueue.Peek()).Contains("过拟合")) throw new Exception("review queue");
            Console.WriteLine("PASS review and export");
        }
    }
}
