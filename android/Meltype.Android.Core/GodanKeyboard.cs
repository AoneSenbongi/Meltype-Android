// SPDX-License-Identifier: GPL-3.0-or-later
namespace Meltype.AndroidCore;

/// <summary>GODAN キーボードのフリック方向。</summary>
public enum GodanDirection { Tap, Left, Up, Right, Down }

/// <summary>大⇔小キーの操作。Input 以外はローマ字ではなくエンジンへ直接働きかける。</summary>
public enum GodanActionKind { Input, SmallLarge, Dakuten, Handakuten, CycleKana, Punctuation, Brackets }

/// <summary>
/// GODAN の 1 つのキー操作。Input は Meltype のローマ字入力へ渡す文字列、
/// Label はキー上やフリック中に表示する文字。
/// 記号も通常版と同じ文字入力を使い、括弧は専用の種類選択へ渡す。
/// </summary>
public sealed record GodanAction(string Input, string Label, bool Hint = true, GodanActionKind Kind = GodanActionKind.Input);

/// <summary>GODAN の 1 キー。Label は通常表示、Tap はタップしたときの操作。</summary>
public sealed record GodanKey(
    string Label,
    GodanAction Tap,
    GodanAction? Left = null,
    GodanAction? Up = null,
    GodanAction? Right = null,
    GodanAction? Down = null)
{
    public GodanAction? Action(GodanDirection direction) => direction switch
    {
        GodanDirection.Left => Left,
        GodanDirection.Up => Up,
        GodanDirection.Right => Right,
        GodanDirection.Down => Down,
        _ => Tap,
    };
}

/// <summary>
/// Gboard の GODAN 配列 (5 段 3 列)。左列が母音、中央と右の 2 列が子音。
/// タップした文字をローマ字として入力し、フリックで濁音・半濁音・数字・記号を入力する。
/// 母音の上・左フリックは記号、右フリックは単独で小書き母音、子音の後では拗音等を入力する。
/// 中央列の K/S/T は両手で持ったときに左の母音キーと指がぶつかるため、左フリックを持たない。
/// </summary>
public static class GodanKeyboard
{
    public static GodanKey WithPunctuation(GodanKey key, Meltype.Config.InputPreferences preferences) => key.Label != "R" ? key :
        key with { Left = key.Left! with { Label = preferences.Period }, Down = key.Down! with { Label = preferences.Comma } };
    public const int ColumnCount = 3;
    public const int RowCount = 5;
    public const int FlickThresholdDp = 32;
    private static GodanKey Symbols(string tap, string left, string up, string right, string down)
    {
        static GodanAction Action(string text) => text is "()" or "（）" or "「」" or "｢｣" or "[]" or "{}" or "【】" or "『』" or "〈〉" or "《》"
            ? new(text, text, Kind: GodanActionKind.Brackets)
            : new(text, text);
        return new(tap, Action(tap), Action(left), Action(up), Action(right), Action(down));
    }

    public static readonly GodanKey[][] SymbolRows =
    [
        [Symbols("1", "@", "#", "$", "%"), Symbols("2", "&", "*", "+", "-"), Symbols("3", "=", "<", ">", "^")],
        [Symbols("4", "_", "\\", "|", "~"), Symbols("5", "()", "「」", "[]", "{}"), Symbols("6", ":", ";", "\"", "'")],
        [Symbols("7", "!", "?", "・", "…"), Symbols("8", "¥", "€", "£", "℃"), Symbols("9", "【】", "『』", "`", "°")],
        [Symbols(".", "。", "．", "、", "，"), Symbols("0", "〒", "→", "←", "↓"), Symbols(",", "（）", "｢｣", "〈〉", "《》")],
    ];
    private static readonly Meltype.Detection.RomajiDetector Roman = new();

    public static (string Input, int ReplaceTail) ShortcutInput(string input, string raw)
    {
        if (input is not ("xa" or "xi" or "xu" or "xe" or "xo")) return (input, 0);
        var fragment = Roman.AnalyzeFragment(raw.ToLowerInvariant());
        if (!fragment.IsValid || fragment.Partial.Length == 0) return (input, 0);
        var small = "x" + fragment.Partial + input[^1];
        if ((fragment.Partial is "y" or "w") && Roman.AnalyzeFragment(small).IsValid)
            return (small, fragment.Partial.Length);
        if (fragment.Partial.StartsWith('x') && Roman.AnalyzeFragment(raw.ToLowerInvariant() + input[^1]).IsValid)
            return (input[^1].ToString(), 0);
        var continuation = fragment.Partial.EndsWith('y') ? input[^1].ToString() : "y" + input[^1];
        if (Roman.AnalyzeFragment(raw.ToLowerInvariant() + continuation).IsValid) return (continuation, 0);
        // kyi is not a spelling in the existing table: ki + xi keeps both sounds.
        if (input == "xi" && !fragment.Partial.EndsWith('y') &&
            Roman.AnalyzeFragment(raw.ToLowerInvariant() + "ixi").IsValid) return ("ixi", 0);
        return (input, 0);
    }

    public static GodanDirection? FlickDirection(float dx, float dy, float threshold)
    {
        if (Math.Abs(dx) <= threshold && Math.Abs(dy) <= threshold) return null;
        return Math.Abs(dy) > Math.Abs(dx)
            ? (dy < 0 ? GodanDirection.Up : GodanDirection.Down)
            : (dx < 0 ? GodanDirection.Left : GodanDirection.Right);
    }

    // 下段の中央は「大⇔小」キーを置く。
    public static readonly GodanKey?[][] Rows =
    [
        [new("A", new("a", "A"), Up: new("<", "<"), Left: new("$", "$"), Right: new("xa", "ぁ", Hint: false), Down: new("1", "1")),
         new("K", new("k", "K"), Up: new("q", "Q"), Right: new("g", "G"), Down: new("2", "2")),
         new("H", new("h", "H"), Left: new("p", "P"), Up: new("f", "F"), Right: new("b", "B"), Down: new("3", "3"))],

        [new("I", new("i", "I"), Up: new(">", ">"), Left: new("%", "%"), Right: new("xi", "ぃ", Hint: false), Down: new("4", "4")),
         new("S", new("s", "S"), Up: new("j", "J"), Right: new("z", "Z"), Down: new("5", "5")),
         new("M", new("m", "M"), Left: new("/", "/"), Up: new("l", "L"), Right: new("-", "-"), Down: new("6", "6"))],

        [new("U", new("u", "U"), Up: new("{", "{"), Left: new("&", "&"), Right: new("xu", "ぅ", Hint: false), Down: new("7", "7")),
         new("T", new("t", "T"), Up: new("c", "C"), Right: new("d", "D"), Down: new("8", "8")),
         new("Y", new("y", "Y"), Left: new("()", "()", Kind: GodanActionKind.Brackets), Up: new("x", "X"), Right: new(";", ";"), Down: new("9", "9"))],

        [new("E", new("e", "E"), Up: new("}", "}"), Left: new("=", "="), Right: new("xe", "ぇ", Hint: false)),
         new("N", new("n", "N"), Left: new(":", ":"), Up: new("nn", "ん", Hint: false), Right: new("・", "・"), Down: new("0", "0")),
         new("R", new("r", "R"), Left: new("。", "。", Kind: GodanActionKind.Punctuation), Up: new("?", "?"), Right: new("!", "!"), Down: new("、", "、", Kind: GodanActionKind.Punctuation))],

        [new("O", new("o", "O"), Up: new("~", "~"), Left: new("@", "@"), Right: new("xo", "ぉ", Hint: false)),
         null,
         new("W", new("w", "W"), Left: new("「」", "「」", Kind: GodanActionKind.Brackets), Up: new("v", "V"), Right: new("\\", "\\"))],
    ];

    /// <summary>キーの読み上げ用の説明。タップと、ある方向のフリックをすべて含める。</summary>
    public static string Describe(GodanKey key)
    {
        var parts = new List<string> { key.Label, "タップで" + key.Tap.Label };
        if (key.Left is { } left) parts.Add("左フリック " + left.Label);
        if (key.Up is { } up) parts.Add("上フリック " + up.Label);
        if (key.Right is { } right) parts.Add("右フリック " + right.Label);
        if (key.Down is { } down) parts.Add("下フリック " + down.Label);
        return string.Join("、", parts);
    }
}
