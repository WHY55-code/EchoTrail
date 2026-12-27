using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

public sealed partial class MainForm {
    string autoTitle = "", terminology = "";
    bool reviewQueued;
    string MeetingTitle {
        get { return string.IsNullOrWhiteSpace(cfg.Title) ? autoTitle : cfg.Title.Trim(); }
    }

    // Queue a separate review after the last audio fragment, including silent tails.
    void QueueReview() {
        if (reviewQueued || recording || transcribing || pending.Count != 0 || transcriptLines.Count == 0) return;
        reviewQueued = true;
        int start = 0, size = 0;
        for (int i=0; i<transcriptLines.Count; i++) {
            int length = transcriptLines[i].Text.Length + 36;
            if (size + length > 11000 && i > start) {
                summaryQueue.Enqueue("\0"+start+"-"+i);
                start=i;
                size=0;
            }
            size+=length;
        }
        summaryQueue.Enqueue("\0"+start+"-"+transcriptLines.Count);
    }

    string ReviewText(string token, Dictionary<TranscriptLine,string> edits = null) {
        var range=token.Substring(1).Split('-');
        int end=int.Parse(range[1]);
        var text=new StringBuilder();
        for(int i=int.Parse(range[0]);i<end;i++) {
            var line=transcriptLines[i];
            if (!MinutesQuality.Usable(line.Text)) continue;
            string value;
            if (edits == null || !edits.TryGetValue(line, out value)) value = line.Text;
            text.Append("[").Append(line.Stamp).Append(" ").Append(line.Source).Append("] ").AppendLine(value);
        }
        return text.ToString();
    }

    // The review stays at the queue head until both outputs can be committed.
    sealed class TermRecovery {
        internal readonly Dictionary<TranscriptLine,string> Edits = new Dictionary<TranscriptLine,string>();
        internal readonly List<string> Records = new List<string>();
    }

    TermRecovery pendingTermEdits;
    readonly List<string> termRecords = new List<string>();
    bool checkingTerms;

    async Task<TermRecovery> RecoverTermsAsync(string token) {
        var range = token.Substring(1).Split('-');
        int start = int.Parse(range[0]), end = int.Parse(range[1]);
        var settings = cfg.Copy();
        var selected = new HashSet<string>();
        for (int i = 0; i < TermLibrary.Names.Length; i++)
            if ((settings.EnabledTerms & (1 << i)) != 0)
                selected.UnionWith(TermLibrary.Words(settings, i));
        var lines = transcriptLines.GetRange(start, end-start).Select(line => line.Text).ToArray();
        var targets = await Task.Run(() => {
            var result = new HashSet<int>();
            for (int i = 0; i < lines.Length; i++)
                if (MinutesQuality.Usable(lines[i]) && new TermSearch(lines[i], "").HasCandidate(selected))
                    result.Add(start+i);
            return result;
        });
        if (targets.Count == 0 || IsDisposed || closing) return null;
        var fresh = new StringBuilder();
        var context = new StringBuilder();
        for (int i = start; i < end; i++) {
            if (targets.Contains(i)) fresh.Append(ReviewText("\0"+i+"-"+(i+1)));
            else if (targets.Contains(i-1) || targets.Contains(i+1))
                context.Append(ReviewText("\0"+i+"-"+(i+1)));
        }
        string evidence = fresh.ToString();
        string hints = TermLibrary.Hints(settings, "", evidence);
        if (hints.Length == 0) return null;
        checkingTerms = true;
        UpdateExportProgress();
        string answer;
        try {
            answer = await api.CorrectTermsAsync(evidence, context.ToString(), hints);
        } finally {
            checkingTerms = false;
        }
        if (IsDisposed || closing) return null;
        var parts = Regex.Split(answer, @"(?m)^\s*\[TERMS\]\s*$");
        if (parts.Length != 2 || !parts[1].Contains("[/TERMS]"))
            throw new FormatException("术语复核返回格式不完整");
        var recovery = new TermRecovery();
        CollectEdits(parts[1], evidence, hints, recovery);
        return recovery.Edits.Count > 0 ? recovery : null;
    }

    internal static bool ValidTerm(string from,string to,string hints = "") {
        if (from==to || from.Length<2 || to.Length<2) return false;
        bool compound = IsCompoundHint(from,to,hints);
        if (!compound && Math.Abs(from.Length-to.Length)>4) return false;
        foreach(var word in new[]{from,to})
            if (!Regex.IsMatch(word,compound ? @"^[一-龥a-zA-Z -]{2,20}$" : @"^[一-龥a-zA-Z]{2,20}$") ||
                Regex.IsMatch(word,"[零一二三四五六七八九十百千万亿两不没无否未禁止]|取消|同意|拒绝|建议|决定|必须|可能|应该|负责")) return false;
        return true;
    }

    static bool IsCompoundHint(string from, string to, string hints) {
        if (from.IndexOfAny(new[]{' ', '-'}) < 0 && to.IndexOfAny(new[]{' ', '-'}) < 0) return false;
        if (!Regex.IsMatch(to, @"^[A-Za-z]+(?:[ -][A-Za-z]+)*$") ||
            !Regex.IsMatch(from, @"^[一-龥A-Za-z]+(?:[ -][一-龥A-Za-z]+)*$")) return false;
        return Array.Exists(hints.Split('、'), term => string.Equals(term, to, StringComparison.OrdinalIgnoreCase));
    }

    string ReadMinutes(string answer,string evidence,string hints = "") {
        var split=Regex.Split(answer.Trim(),@"(?m)^\s*\[TERMS\]\s*$");
        string body=split[0].Trim();
        var heading=Regex.Match(body,@"^# ([^\r\n]{2,80})\r?\n");
        if(heading.Success) body=body.Substring(heading.Length).Trim();
        if(body.Length==0) throw new FormatException("模型未返回纪要正文");
        body = MinutesQuality.Filter(body);
        if (body.Length == 0) return MinutesQuality.Filter(notes ?? "");
        if(heading.Success && string.IsNullOrWhiteSpace(cfg.Title))
            autoTitle=heading.Groups[1].Value.Trim();
        if (split.Length == 2) ApplyEdits(CollectEdits(split[1], evidence, hints));
        return body;
    }

    void ApplyEdits(Dictionary<TranscriptLine,string> edits) {
        if (edits.Count == 0) return;
        foreach (var item in edits) item.Key.Text = item.Value;
        RefreshTranscriptNames();
    }

    Dictionary<TranscriptLine,string> CollectEdits(string blockText, string evidence, string hints, TermRecovery recovery = null) {
        bool strict = recovery != null;
        var edits = strict ? recovery.Edits : new Dictionary<TranscriptLine,string>();
        if (blockText.Contains("[/TERMS]")) {
            string block=blockText.Substring(0,blockText.IndexOf("[/TERMS]",StringComparison.Ordinal));
            foreach(var row in block.Split('\n')) {
                var part=row.Trim().Split('|');
                if(!strict && part.Length==2 && part[0]=="词表" && part[1].Length<=400) {
                    terminology=part[1];
                    continue;
                }
                if(part.Length!=3) continue;
                string stamp=part[0].Trim(), from=part[1].Trim(), to=part[2].Trim();
                if(speakerNames.Confirmed().ContainsValue(from) || !ValidTerm(from,to,hints) || !Regex.IsMatch(stamp,@"^\d\d:\d\d:\d\d$")) continue;
                if(!Regex.IsMatch(evidence,@"(?m)^\["+stamp+@" [^\r\n]*?\] [^\r\n]*"+Regex.Escape(from))) continue;
                if (strict && (!Array.Exists(hints.Split('、'), term => term == to)
                    || to.Replace(" ", "").Length < from.Replace(" ", "").Length
                    || to.Length > from.Length && to.IndexOf(from, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                var matches=transcriptLines.FindAll(l=>l.Stamp==stamp && l.Text.Contains(from));
                if(matches.Count!=1) continue;
                var target=matches[0];
                string text;
                if (!edits.TryGetValue(target, out text)) text = target.Text;
                int at = text.IndexOf(from,StringComparison.Ordinal);
                if (at < 0 || at != text.LastIndexOf(from,StringComparison.Ordinal)) continue;
                edits[target] = text.Remove(at,from.Length).Insert(at,to);
                if (strict) recovery.Records.Add("- " + to + "（" + stamp + "）");
            }
        }
        return edits;
    }
}
