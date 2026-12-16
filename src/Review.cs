using System;
using System.Collections.Generic;
using System.Text;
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

    string ReviewText(string token) {
        var range=token.Substring(1).Split('-');
        int end=int.Parse(range[1]);
        var text=new StringBuilder();
        for(int i=int.Parse(range[0]);i<end;i++) {
            var line=transcriptLines[i];
            if (!MinutesQuality.Usable(line.Text)) continue;
            text.Append("[").Append(line.Stamp).Append(" ").Append(line.Source).Append("] ").AppendLine(line.Text);
        }
        return text.ToString();
    }

    internal static bool ValidTerm(string from,string to) {
        if (from==to || from.Length<2 || to.Length<2 || Math.Abs(from.Length-to.Length)>4) return false;
        foreach(var word in new[]{from,to})
            if (!Regex.IsMatch(word,@"^[一-龥a-zA-Z]{2,20}$") ||
                Regex.IsMatch(word,"[零一二三四五六七八九十百千万亿两不没无否未禁止]|取消|同意|拒绝|建议|决定|必须|可能|应该|负责")) return false;
        return true;
    }

    string ReadMinutes(string answer,string evidence) {
        var split=Regex.Split(answer.Trim(),@"(?m)^\s*\[TERMS\]\s*$");
        string body=split[0].Trim();
        var heading=Regex.Match(body,@"^# ([^\r\n]{2,80})\r?\n");
        if(heading.Success) body=body.Substring(heading.Length).Trim();
        if(body.Length==0) throw new FormatException("模型未返回纪要正文");
        body = MinutesQuality.Filter(body);
        if (body.Length == 0) return MinutesQuality.Filter(notes ?? "");
        if(heading.Success && string.IsNullOrWhiteSpace(cfg.Title))
            autoTitle=heading.Groups[1].Value.Trim();
        bool changed=false;
        if(split.Length==2 && split[1].Contains("[/TERMS]")) {
            string block=split[1].Substring(0,split[1].IndexOf("[/TERMS]",StringComparison.Ordinal));
            foreach(var row in block.Split('\n')) {
                var part=row.Trim().Split('|');
                if(part.Length==2 && part[0]=="词表" && part[1].Length<=400) {
                    terminology=part[1];
                    continue;
                }
                if(part.Length!=3) continue;
                string stamp=part[0].Trim(), from=part[1].Trim(), to=part[2].Trim();
                if(speakerNames.Confirmed().ContainsValue(from) || !ValidTerm(from,to) || !Regex.IsMatch(stamp,@"^\d\d:\d\d:\d\d$")) continue;
                if(!Regex.IsMatch(evidence,@"(?m)^\["+stamp+@" [^\r\n]*?\] [^\r\n]*"+Regex.Escape(from))) continue;
                var matches=transcriptLines.FindAll(l=>l.Stamp==stamp && l.Text.Contains(from));
                if(matches.Count!=1) continue;
                var target=matches[0];
                int at=target.Text.IndexOf(from,StringComparison.Ordinal);
                if(at!=target.Text.LastIndexOf(from,StringComparison.Ordinal)) continue;
                target.Text=target.Text.Remove(at,from.Length).Insert(at,to);
                changed=true;
            }
        }
        if(changed) RefreshTranscriptNames();
        return body;
    }
}
