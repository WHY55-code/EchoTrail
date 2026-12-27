using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Retrieval only. The minutes model must still justify and locate each edit.
internal sealed class TermSearch {
    static readonly Dictionary<char, string> Sounds = ReadSounds();
    static readonly Regex Tokens = new Regex(@"[A-Z0-9]+|[\u4e00-\u9fff]+");
    static readonly string[][] Topics = {
        new[] {"编程", "代码", "开发工具", "HARNESS", "CODE", "CODEX", "CLAUDE", "CLAUDE CODE", "DEEPSEEK HARNESS", "GITHUB COPILOT", "CURSOR", "GEMINI CLI", "VS CODE"},
        new[] {"大模型", "模型推理", "智能体", "红队", "提示词", "AGENT", "MCP", "OPENCLAW", "DEEPSEEK", "CHATGPT", "QWEN", "LLM", "RAG"},
        new[] {"训练", "测试集", "数据集", "预测", "特征", "数据泄漏", "训练集", "验证集", "过拟合", "随机森林", "TRANSFORMER", "梯度下降"},
        new[] {"转写", "逐字稿", "语音识别", "音频", "会议助手", "WHISPER", "SENSEVOICE", "ASR", "FUNASR", "PARAFORMER", "MARKDOWN", "ZOOM"},
        new[] {"环境", "部署", "容器", "配置文件", "DOCKER", "KUBERNETES", "YAML", "JSON", "LINUX"},
        new[] {"债券", "利率", "收益率", "久期", "凸性", "基点", "国债", "信用利差", "到期收益率"},
        new[] {"投资", "基金", "股票", "波动率", "最大回撤", "夏普比率", "净值", "ETF", "市盈率"}
    };
    readonly HashSet<string> english = new HashSet<string>();
    readonly HashSet<string> related = new HashSet<string>();
    readonly List<string> hits = new List<string>();
    readonly List<string> custom = new List<string>();
    readonly List<string> nearby = new List<string>();
    readonly string context;
    readonly string sounds;

    static Dictionary<char, string> ReadSounds() {
        var map = new Dictionary<char, string>();
        using (var reader = new StreamReader(typeof(TermSearch).Assembly.GetManifestResourceStream("pinyin.txt"))) {
            string line;
            while (!string.IsNullOrEmpty(line = reader.ReadLine())) {
                // Collapse common retroflex and final nasal confusions.
                map[line[0]] = Regex.Replace(line.Substring(1), "^([zcs])h", "$1")
                    .Replace("ang", "an").Replace("eng", "en").Replace("ing", "in");
            }
        }
        return map;
    }

    static string Pronounce(string text) {
        var result = new StringBuilder("|");
        foreach (char c in text) {
            string sound;
            result.Append(Sounds.TryGetValue(c, out sound) ? sound : c.ToString()).Append('|');
        }
        return result.ToString();
    }

    internal TermSearch(string evidence, string current) {
        context = TermLibrary.Key(evidence + " " + current);
        var phonetic = new StringBuilder();
        foreach (Match token in Tokens.Matches(context)) {
            if (token.Value[0] >= 0x4e00) phonetic.Append(Pronounce(token.Value));
            else english.Add(token.Value);
        }
        sounds = phonetic.ToString();
        foreach (var topic in Topics)
            if (topic.Any(Contains)) related.UnionWith(topic);
    }

    bool Contains(string key) {
        if (key.Length == 0) return false;
        if (key[0] < 128 && key.IndexOf(' ') < 0 && key.All(char.IsLetterOrDigit))
            return english.Contains(key);
        return context.IndexOf(key, StringComparison.Ordinal) >= 0;
    }

    static bool OneEdit(string a, string b) {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        if (a.Length > b.Length) return OneEdit(b, a);
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        if (i == a.Length) return true;
        if (a.Length == b.Length && i + 1 < a.Length && a[i] == b[i+1] && a[i+1] == b[i])
            return a.Substring(i+2) == b.Substring(i+2);
        return a.Substring(a.Length == b.Length ? i+1 : i) == b.Substring(i+1);
    }

    bool Similar(string key) {
        if (key.Length < 2 || key.Length > 64) return false;
        if (key[0] >= 0x4e00)
            return sounds.IndexOf(Pronounce(key), StringComparison.Ordinal) >= 0;
        var compact = key.Replace(" ", "").Replace("-", "");
        return compact.Length >= 4 && english.Any(token => token.Length >= 3 && OneEdit(compact, token));
    }

    internal bool HasCandidate(IEnumerable<string> terms) {
        return terms.Any(word => {
            string key = TermLibrary.Key(word);
            return !Contains(key) && (related.Contains(key) || Similar(key));
        });
    }

    internal void AddPack(string[] words, string[] defaults) {
        var originals = new HashSet<string>(defaults);
        foreach (string word in words) {
            var key = TermLibrary.Key(word);
            if (Contains(key) || Similar(key)) hits.Add(word);
            else if (related.Contains(key)) nearby.Add(word);
            else if (!originals.Contains(word)) custom.Add(word);
        }
    }

    internal IEnumerable<string> Candidates() {
        return hits.Concat(nearby).Concat(custom.Take(30));
    }
}
