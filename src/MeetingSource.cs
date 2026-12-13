using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;

sealed class MeetingSource {
    public static readonly MeetingSource[] Sources = {
        new MeetingSource("tencent", "腾讯会议", "WeMeetApp.exe", "voovmeeting.exe"),
        new MeetingSource("feishu", "飞书", "Feishu.exe", "Lark.exe", "LarkShell.exe", "FeishuShell.exe"),
        new MeetingSource("dingtalk", "钉钉", "DingTalk.exe"),
        new MeetingSource("zoom", "Zoom", "Zoom.exe")
    };

    public readonly string Id, Name;
    readonly HashSet<string> executableNames;

    MeetingSource(string id, string name, params string[] executableNames) {
        Id = id;
        Name = name;
        this.executableNames = new HashSet<string>(executableNames, StringComparer.OrdinalIgnoreCase);
    }

    public static MeetingSource Find(string id) {
        foreach (var source in Sources) if (source.Id == id) return source;
        return Sources[0];
    }

    public override string ToString() { return "音源 · " + Name; }

    public int FindProcess() {
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        string query = "SELECT ProcessId, ParentProcessId, Name FROM Win32_Process WHERE SessionId=" +
            session.ToString(CultureInfo.InvariantCulture);
        var parents = new Dictionary<int, int>();
        var candidates = new HashSet<int>();
        using (var searcher = new ManagementObjectSearcher(query))
        using (var rows = searcher.Get()) {
            foreach (ManagementObject process in rows) {
                using (process) {
                    int pid = Convert.ToInt32(process["ProcessId"]);
                    parents.Add(pid, Convert.ToInt32(process["ParentProcessId"]));
                    if (executableNames.Contains((string)process["Name"])) candidates.Add(pid);
                }
            }
        }
        var roots = FindRoots(parents, candidates);
        if (roots.Count == 0)
            throw new IOException("没有检测到" + Name + "。请在 Windows 桌面客户端进入会议后再试。");
        if (roots.Count > 1)
            throw new IOException("检测到多个" + Name + "客户端，请只保留正在使用的那个。");
        return roots[0];
    }

    internal static List<int> FindRoots(Dictionary<int, int> parents, HashSet<int> candidates) {
        var roots = new List<int>();
        foreach (int pid in candidates) {
            var visited = new HashSet<int> { pid };
            int child = pid, parent;
            bool nested = false;
            while (parents.TryGetValue(child, out parent) && visited.Add(parent)) {
                if (candidates.Contains(parent)) { nested = true; break; }
                child = parent;
            }
            if (!nested) roots.Add(pid);
        }
        return roots;
    }
}
