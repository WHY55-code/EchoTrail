using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal static class MinutesQuality {
    internal const string Failed = "〔识别失败〕";
    static readonly Regex Loop = new Regex(@"(.)\1{7,}|(.{2,4})\2{5,}|(.{5,80})\3{2,}", RegexOptions.IgnoreCase);
    static readonly Regex Noise = new Regex(
        @"(?:具体)?(?:所指|含义|表述|语义|原意|意思)(?:尚|仍|多|暂时)?(?:不明|不清|无法确认)|" +
        @"(?:听不清|识别不清|无法辨认|无法听清|转写有误|转写不清|暂时不明|请用户补充)(?![^。！？；\n]*(?:决定|同意|安排|改用|更换|负责|提交))|" +
        @"具体指什么|具体指谁");

    internal static bool HasNoise(string content) {
        return Noise.IsMatch(content.Split(new[] { "[TERMS]", "[SPEAKER_SUGGESTIONS]" }, StringSplitOptions.None)[0]);
    }

    internal static bool Usable(string text) {
        if (text.Contains(Failed)) return false;
        string compact = Regex.Replace(text, @"[^\p{L}\p{Nd}]", "");
        return compact.Length > 0 && !Loop.IsMatch(compact)
            && !Regex.IsMatch(compact, @"^(?:谢谢观看|感谢收看|谢谢大家的观看|请点赞订阅|按下右边的小铃铛)+$");
    }

    internal static string Filter(string body) {
        var rows = new List<string>();
        var headings = new Stack<int>();
        foreach (var raw in body.Split('\n')) {
            string line = raw.TrimEnd();
            if (line.Trim() == "[NO_CONTENT]") continue;
            if (line.StartsWith("#")) {
                while (headings.Count > 0 && rows[headings.Peek()].IndexOf(' ') >= line.IndexOf(' '))
                    rows.RemoveAt(headings.Pop());
                headings.Push(rows.Count);
                rows.Add(line);
            } else if (line.Length == 0) {
                if (rows.Count > 0 && rows[rows.Count - 1].Length > 0) rows.Add("");
            } else {
                var prefix = Regex.Match(line, @"^\s*(?:(?:[-*+]|\d+[.)])\s+(?:\[[ xX]\]\s+)?)?");
                var kept = new List<string>();
                foreach (var sentence in Regex.Split(line.Substring(prefix.Length), @"(?<=[。！？；])")) {
                    if (Usable(sentence) && !Noise.IsMatch(sentence)) kept.Add(sentence);
                }
                if (kept.Count > 0) {
                    headings.Clear();
                    rows.Add(prefix.Value + string.Concat(kept).Trim());
                }
            }
        }
        while (headings.Count > 0) rows.RemoveAt(headings.Pop());
        return string.Join("\n", rows).Trim();
    }
}
