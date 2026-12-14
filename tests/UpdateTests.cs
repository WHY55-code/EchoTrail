using System;
using System.IO;
using System.Linq;
using System.Threading;

class UpdateTests {
    static void Check(bool ok, string name) {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Main(string[] args) { try { Run(args); } catch(Exception e) { Console.Error.WriteLine(e.GetType().Name+" "+e.Message+" "+e.StackTrace); Environment.Exit(1); } }
    static void Run(string[] args) {
        if (args[0]=="--updated") {
            if (!File.Exists("fail")) EventWaitHandle.OpenExisting(args[1]).Set();
            return;
        }
        string zip=args[0];
        var bytes=File.ReadAllBytes(zip);
        Check(Release.Verify(bytes,File.ReadAllBytes(zip+".sig")).SequenceEqual(File.ReadAllBytes("dist/EchoTrail.exe")),"signed payload");
        bytes[0]^=1;
        try { Release.Verify(bytes,File.ReadAllBytes(zip+".sig")); throw new Exception("tampering"); }
        catch (InvalidDataException) { Console.WriteLine("PASS tampering rejected"); }
        Check(Release.Parse("{\"tag_name\":\"v2.3.26\"}")==null &&
              Release.Parse("{\"tag_name\":\"v"+Release.Current+"\"}")==null &&
              Release.Parse("{\"tag_name\":\"v9.0.0\",\"prerelease\":true}")==null &&
              Release.Parse("{\"tag_name\":\"v9.0.0\",\"body\":\"notes\"}").body=="notes","stable version filter");
        var settings=SettingsStore.Deserialize("{}");
        Check(!settings.DisableUpdateChecks,"legacy default");
        settings.DisableUpdateChecks=true;
        settings.ApiProfiles.Add(new ApiProfile{Key="test-only"});
        settings.SaveDirectory="minutes";
        settings.RecordingSaveDirectory="audio";
        var copy=SettingsStore.Deserialize(SettingsStore.Serialize(settings));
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
