// SPDX-License-Identifier: GPL-3.0-or-later
namespace Meltype.AndroidCore;
public sealed class KeyPressOrder
{
    private SymbolPress? _pending;
    public void BeforePress() { var pending = _pending; _pending = null; pending?.Up(); }
    internal void Track(SymbolPress press) => _pending = press;
    internal void Release(SymbolPress press) { if (ReferenceEquals(_pending, press)) _pending = null; }
}
public static class KeyTouchBounds
{
    public static bool Contains(float x, float y, int width, int height, int slop) =>
        x >= -slop && x < width + slop && y >= -slop && y < height + slop;
}
public sealed class SymbolPress(Action tap, Action hold, KeyPressOrder? order = null, bool longPressEnabled = true, bool repeatTap = false)
{
    private bool _down, _fired, _repeating;
    public void Down() { order?.BeforePress(); _down = true; _fired = false; order?.Track(this); }
    private void Activate() { if (_down && !_fired) { _fired = true; hold(); } }
    public bool Hold()
    {
        if (!longPressEnabled || !_down || (_fired && !_repeating)) return false;
        if (!repeatTap) { Activate(); return false; }
        _fired = _repeating = true;
        tap();
        return _repeating;
    }
    public bool Move(float dx, float dy, float threshold)
    {
        if (!_down || threshold <= 0 || dy >= 0 || -dy <= Math.Abs(dx)) return false;
        if (-dy >= threshold) Activate();
        return true;
    }
    public void Up() { var fire = _down && !_fired; Cancel(); if (fire) tap(); }
    public void Cancel() { _down = _fired = _repeating = false; order?.Release(this); }
}
public static class CursorMovement
{
    public static int Target(string text, int start, int end, bool left)
    {
        start = Math.Clamp(start, 0, text.Length); end = Math.Clamp(end, 0, text.Length);
        if (start != end) return left ? Math.Min(start,end) : Math.Max(start,end);
        if (left) return start == 0 ? 0 : start - (start > 1 && char.IsLowSurrogate(text[start-1]) && char.IsHighSurrogate(text[start-2]) ? 2 : 1);
        return end == text.Length ? end : end + (end+1 < text.Length && char.IsHighSurrogate(text[end]) && char.IsLowSurrogate(text[end+1]) ? 2 : 1);
    }
}
public static class KeyboardSymbols
{
    // 記号配列に置かない残りの記号。123キーの長押し・上フリックと追加の記号ページで共有する。
    public static readonly string[] Extra = ["*", "=", "(", ")", "[", "]", "{", "}", "\\", "<", ">", "^", "|", "~"];
    // 記号配列のキーから上フリック・長押しで入力する記号。括弧は組で入力するため含めない。
    public static string? Flick(string label) => label switch
    {
        "+" => "=", "/" => "\\", "&" => "|", "#" => "^", "-" => "~", ":" => "<", ";" => ">", _ => null
    };
    // 数字キーのフリックで入力する記号。かな12の数字・記号面で使う。
    public static GodanKey? NumberKey(char c)
    {
        static GodanAction A(string s) => new(s, s);
        GodanKey Key(char d, string? left = null, string? up = null, string? right = null, string? down = null) =>
            new(d.ToString(), A(d.ToString()), left is null ? null : A(left), up is null ? null : A(up), right is null ? null : A(right), down is null ? null : A(down));
        return c switch
        {
            '1' => Key(c, down: "*"),
            '2' => Key(c, "\\", "$", "^", "_"),
            '3' => Key(c, "%", ";", "#", ":"),
            '4' => Key(c, null, "¥", "'", "\""),
            '5' => Key(c, "&", null, "!", "?"),
            '6' => Key(c, "<", "=", ">", "+"),
            '7' => Key(c, "「", "|", "」", "~"),
            '9' => Key(c, down: "}"),
            '0' => Key(c, "+", "/", "@", "-"),
            _ => null
        };
    }
    public static string? For(char c) => c switch
    {
        >= 'a' and <= 'z' when "qwertyuiop".Contains(c) => "1234567890"["qwertyuiop".IndexOf(c)].ToString(),
        >= 'a' and <= 'z' when "asdfghjkl".Contains(c) => new[]{"@","#","¥","%","&","-","+","()","/"}["asdfghjkl".IndexOf(c)],
        >= 'a' and <= 'z' when "zxcvbnm".Contains(c) => new[]{"_","'",":",";","\"","!","?"}["zxcvbnm".IndexOf(c)],
        '-' => "「」", _ => null
    };
}
public sealed class ClipboardHistory(Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly List<(string Text, DateTimeOffset Time)> _items = [];
    public IReadOnlyList<string> Items { get { _items.RemoveAll(x => _clock()-x.Time >= TimeSpan.FromHours(1)); return _items.Select(x=>x.Text).ToArray(); } }
    public void Add(string? text, bool sensitive = false)
    {
        if(sensitive || string.IsNullOrWhiteSpace(text) || text.Length > 10000) return;
        _ = Items; _items.RemoveAll(x=>x.Text==text); _items.Insert(0,(text,_clock()));
        if(_items.Count>10) _items.RemoveRange(10,_items.Count-10);
    }
    public void Clear() => _items.Clear();
}

public sealed class ClipboardSuggestion(long lastTimestamp = 0)
{
    public long LastTimestamp { get; private set; } = lastTimestamp;
    public string? Text { get; private set; }
    public bool HasImage { get; private set; }
    public void Open(long timestamp, string? text, bool hasImage = false)
    {
        if (timestamp <= 0 || string.IsNullOrWhiteSpace(text) && !hasImage) { Dismiss(); return; }
        if (timestamp == LastTimestamp) return;
        Text = text;
        HasImage = hasImage;
        LastTimestamp = timestamp;
    }
    public void Dismiss()
    {
        Text = null;
        HasImage = false;
    }
}

public static class ClipboardInputPolicy
{
    public static bool Allows(int inputType) => (inputType & 15) switch
    {
        1 => (inputType & 0xff0) is not (0x80 or 0x90 or 0xe0),
        2 => (inputType & 0xff0) != 0x10,
        3 or 4 => true,
        _ => false
    };
}
