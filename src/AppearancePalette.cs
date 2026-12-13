using System.Drawing;

public sealed class AppearancePalette {
    public readonly string Id, Name;
    public readonly bool Dark;
    public readonly Color Page, Card, Content, Ink, Body, Muted, Line, Accent, Soft, HeaderStart, HeaderEnd, PrimaryEnd;

    AppearancePalette(string id, string name, bool dark, string page, string card, string content,
        string ink, string body, string muted, string line, string accent, string soft,
        string headerStart, string headerEnd, string primaryEnd) {
        Id = id;
        Name = name;
        Dark = dark;
        Page = Parse(page);
        Card = Parse(card);
        Content = Parse(content);
        Ink = Parse(ink);
        Body = Parse(body);
        Muted = Parse(muted);
        Line = Parse(line);
        Accent = Parse(accent);
        Soft = Parse(soft);
        HeaderStart = Parse(headerStart);
        HeaderEnd = Parse(headerEnd);
        PrimaryEnd = Parse(primaryEnd);
    }

    static Color Parse(string rgb) { return ColorTranslator.FromHtml("#" + rgb); }

    static readonly AppearancePalette[] Palettes = {
        new AppearancePalette("light-blue", "蓝色", false, "EFF7FE", "FFFFFF", "F7FBFF", "102A43", "34526D", "53738D", "DCEBF9", "12679F", "E7F4FE", "1579BC", "62CDFA", "1679AA"),
        new AppearancePalette("light-purple", "紫色", false, "F2F4F9", "FFFFFF", "FBFCFE", "111827", "374151", "636D7E", "E7EBF3", "4F46E5", "EEF1FF", "4F46E5", "7C3AED", "7C3AED"),
        new AppearancePalette("light-orange", "橙色", false, "FAF0E8", "FFFFFF", "FFF9F3", "332218", "563B2B", "705647", "EBD8CA", "9B4013", "FFF0DD", "963E14", "B95B1D", "AB4617"),
        new AppearancePalette("black", "黑色", true, "101012", "1B1B1E", "222225", "F4F4F5", "E7E7E8", "BCBCC3", "3D3D44", "E7E7E8", "323238", "151517", "303035", "E9E9EC"),
        new AppearancePalette("white", "白色", false, "F6F6F6", "FFFFFF", "FAFAFA", "1E1E22", "313137", "55555C", "DCDCE0", "313137", "EEEEF0", "FFFFFF", "F1F1F3", "35353B")
    };

    public static System.Collections.Generic.IEnumerable<AppearancePalette> Options { get { return Palettes; } }

    public static AppearancePalette Find(string id) {
        switch (id) {
            case "dark-blue": id = "light-blue"; break;
            case "dark-purple": id = "light-purple"; break;
            case "dark-orange": id = "light-orange"; break;
        }
        foreach (var palette in Palettes) if (palette.Id == id) return palette;
        return Palettes[1];
    }

    public Color HeaderInk { get { return Id == "white" ? Color.Black : Color.White; } }
    public Color PrimaryInk { get { return Dark ? Color.Black : Color.White; } }
}
