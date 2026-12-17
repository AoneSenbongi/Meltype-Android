// SPDX-License-Identifier: GPL-3.0-or-later
namespace Meltype.AndroidCore;

/// <summary>
/// 12キーかなフリックの配列。3列4行のかなキーと、濁点・小書きの操作キーを持つ。
/// 各かなキーはタップと4方向のフリックで 1 行分のかなを選ぶ。
/// 入力値はかな文字そのもので、Android 側では判定せず Core のかな入力経路へ渡す。
/// </summary>
public static class Kana12Keyboard
{
    public const int ColumnCount = 3;
    public const int RowCount = 4;

    public static string? RestrictedText(GodanAction action) =>
        action.Kind == GodanActionKind.Punctuation ||
        (action.Kind == GodanActionKind.Input && action.Input is [>= '0' and <= '9'])
            ? action.Input : null;

    private static GodanAction Kana(string text) => new(text, text);

    private static GodanKey Key(string label, string tap, string left, string? up, string? right, string? down) =>
        new(label, Kana(tap), left is null ? null : Kana(left), up is null ? null : Kana(up),
            right is null ? null : Kana(right), down is null ? null : Kana(down));

    private static GodanAction Mark(string text, GodanActionKind kind) => new(text, text, Kind: kind);

    public static readonly GodanKey?[][] Rows =
    [
        [Key("あ", "あ", "い", "う", "え", "お"),
         Key("か", "か", "き", "く", "け", "こ"),
         Key("さ", "さ", "し", "す", "せ", "そ")],

        [Key("た", "た", "ち", "つ", "て", "と"),
         Key("な", "な", "に", "ぬ", "ね", "の"),
         Key("は", "は", "ひ", "ふ", "へ", "ほ")],

        [Key("ま", "ま", "み", "む", "め", "も"),
         Key("や", "や", "ゆ", "よ", "ゃ", "ゅ"),
         Key("ら", "ら", "り", "る", "れ", "ろ")],

        [new GodanKey("大⇔小", new("", "大⇔小", Kind: GodanActionKind.CycleKana),
             Left: new("", "゛", Kind: GodanActionKind.Dakuten),
             Up: new("", "小", Kind: GodanActionKind.SmallLarge),
             Right: new("", "゜", Kind: GodanActionKind.Handakuten),
             Down: Mark("・", GodanActionKind.Punctuation)),
         Key("わ", "わ", "を", "ん", "ー", "～"),
         new GodanKey("、", Mark("、", GodanActionKind.Punctuation),
             Left: Mark("。", GodanActionKind.Punctuation),
             Up: Mark("?", GodanActionKind.Punctuation),
             Right: Mark("!", GodanActionKind.Punctuation),
             Down: Mark("…", GodanActionKind.Punctuation))],
    ];

    /// <summary>数字・記号面。タップで数字、フリックで記号を入力する。</summary>
    private static GodanKey Number(string text) => new(text, Kana(text));
    private static GodanKey Digit(char c) => KeyboardSymbols.NumberKey(c) ?? Number(c.ToString());
    // 下段の括弧キーと句読点キー（Gboardの数字パネルに合わせる）。
    private static GodanKey Paren() => new("(", Kana("("), Kana(")"), Kana("["), Kana("]"), Kana("{"));
    private static GodanKey Dot() => new(".", Kana("."), Kana("-"), Kana(","), Kana("/"));

    public static readonly GodanKey?[][] SymbolRows =
    [
        [Digit('1'), Digit('2'), Digit('3')],
        [Digit('4'), Digit('5'), Digit('6')],
        [Digit('7'), Digit('8'), Digit('9')],
        [Paren(), Digit('0'), Dot()],
    ];

    /// <summary>
    /// 12キー英字。Gboard の日本語12キー英字面と同じ並び・ラベル・フリック方向。
    /// キー上には電話キーの文字グループを表示し、数字はラベルに出さない。
    /// フリックは左=1文字目、上=2文字目、右=3文字目、下=4文字目 (pqrs / wxyz のみ)。
    /// タップは 1 文字目で、連打するとガラケー打ちで後続へ進む。
    /// </summary>
    private static GodanKey Latin(string label, string first, string? second = null, string? third = null, string? fourth = null) =>
        new(label, Kana(first),
            Left: Kana(first),
            Up: second is null ? null : Kana(second),
            Right: third is null ? null : Kana(third),
            Down: fourth is null ? null : Kana(fourth));

    public static readonly GodanKey[][] LatinRows =
    [
        [Latin("'", "'", "1"), Latin("abc", "a", "b", "c"), Latin("def", "d", "e", "f")],
        [Latin("ghi", "g", "h", "i"), Latin("jkl", "j", "k", "l"), Latin("mno", "m", "n", "o")],
        [Latin("pqrs", "p", "q", "s", "r"), Latin("tuv", "t", "u", "v"), Latin("wxyz", "w", "x", "z", "y")],
        [Latin("*", "*"), Latin("0", "0"), Latin("#", "#")],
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

    /// <summary>ガラケー打ちの連打順。かなはあいうえお、英字は Gboard の左・上・右・下順。小さいかなは一周の後に続く。</summary>
    public static GodanAction[] CycleOrder(GodanKey key)
    {
        // 数字キーの連打ではフリック記号へ進めず、タップの数字を繰り返す。
        if (key.Label.Length == 1 && char.IsDigit(key.Label[0])) return [key.Tap];
        if (key.Label == "わ")
        {
            // フリック割り当てにかかわらず、連打は従来の順で進む。
            return [key.Tap, key.Left!, key.Up!, new("ゎ", "ゎ"), new("ー", "ー")];
        }
        var order = key.Label is "abc" or "def" or "ghi" or "jkl" or "mno" or "pqrs" or "tuv" or "wxyz"
            ? new GodanAction?[] { key.Tap, key.Up, key.Right, key.Down, key.Left }
            : new GodanAction?[] { key.Tap, key.Left, key.Up, key.Right, key.Down };
        var list = new List<GodanAction>();
        foreach (var action in order)
            if (action is { Kind: GodanActionKind.Input } && list.All(x => x.Input != action.Input))
                list.Add(action);
        foreach (var small in key.Label switch { "あ" => new[] { "ぁ", "ぃ", "ぅ", "ぇ", "ぉ" }, "た" => new[] { "っ" }, "や" => new[] { "ょ" }, _ => Array.Empty<string>() })
            if (list.All(x => x.Input != small)) list.Add(new(small, small));
        return [.. list];
    }
}
