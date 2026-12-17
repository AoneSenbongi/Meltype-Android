// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
internal static class KeyboardInteractionTests
{
    public static void Run()
    {
        foreach (var (inset, windowBottom, inputBottom, expected) in new[]
        {
            (48, 800, 800, 48), // IME buttons overlap the input view.
            (48, 800, 752, 0),  // OS already reserves its navigation bar.
            (48, 800, 776, 24), // Only part of the bar overlaps.
            (24, 800, 752, 0),
            (0, 800, 800, 0),
            (126, 2400, 2400, 126), // Density-scaled caption bar, not a fixed dp height.
            (63, 2400, 2337, 0)
        })
        {
            for (var repeat = 0; repeat < 3; repeat++)
                if (KeyboardInsetLayout.BottomPadding(inset, windowBottom, inputBottom) != expected)
                    throw new Exception("Navigation inset overlaps or adds an extra gap");
        }
        Console.WriteLine("PASS: navigation overlay, separately reserved bar, partial overlap, density and repeated layout");
        var modeTaps = 0; var modeMenus = 0;
        var modeGesture = new SymbolPress(() => modeTaps++, () => modeMenus++, longPressEnabled: false);
        modeGesture.Down(); modeGesture.Hold();
        if (modeMenus != 0) throw new Exception("Mode menu opened on long press");
        modeGesture.Up();
        if (modeTaps != 1) throw new Exception("Mode tap was lost");
        modeGesture.Down(); modeGesture.Move(0, -24, 24); modeGesture.Up(); modeGesture.Hold();
        if (modeMenus != 1 || modeTaps != 1) throw new Exception("Mode flick must open once without changing mode");
        modeGesture.Down(); modeGesture.Cancel(); modeGesture.Move(0, -40, 24); modeGesture.Up();
        if (modeMenus != 1 || modeTaps != 1) throw new Exception("Cancelled mode flick fired");
        var letters = "qwertyuiopasdfghjkl-zxcvbnm";
        string[] symbols = ["1","2","3","4","5","6","7","8","9","0",
            "@","#","¥","%","&","-","+","()","/","「」","_","'",":",";","\"","!","?"];
        for (var i = 0; i < letters.Length; i++)
            if (KeyboardSymbols.For(letters[i]) != symbols[i])
                throw new Exception($"Long press and symbol layout differ at {letters[i]}: expected {symbols[i]}, got {KeyboardSymbols.For(letters[i])}");
        if (string.Concat(KeyboardSymbols.Extra) != "*=()[]{}\\<>^|~" || KeyboardSymbols.Extra.Distinct().Count() != KeyboardSymbols.Extra.Length || KeyboardSymbols.Extra.Any(s => s.Length != 1))
            throw new Exception("Extra symbols changed, repeat a symbol or stop being single characters");
        if (KeyboardSymbols.Extra.Skip(1).Any(symbols.Contains))
            throw new Exception("Extra symbols repeat a symbol that already has its own key in the symbol layout");
        foreach (var (label, expected) in new[] { ("+", "="), ("/", "\\"), ("&", "|"), ("#", "^"), ("-", "~"), (":", "<"), (";", ">") })
            if (KeyboardSymbols.Flick(label) != expected || !KeyboardSymbols.Extra.Contains(expected))
                throw new Exception($"Symbol layout flick differs at {label}: expected {expected}, got {KeyboardSymbols.Flick(label)}");
        foreach (var label in new[] { "1", "0", "()", "「」", "*", "_", "'", "\"", "!", "?" })
            if (KeyboardSymbols.Flick(label) != null)
                throw new Exception($"Symbol layout flick should be empty at {label}");
        // かな12の数字・記号面から、記号配列と追加記号ページのすべての記号を入力できること。
        var kanaSymbols = new List<string>();
        foreach (var row in Kana12Keyboard.SymbolRows)
            foreach (var key in row)
            {
                if (key == null) continue;
                foreach (var action in new[] { key.Tap, key.Left, key.Up, key.Right, key.Down })
                    if (action != null) kanaSymbols.Add(action.Input);
            }
        var requiredSymbols = symbols.Skip(10)
            .SelectMany(s => s is "()" ? new[] { "(", ")" } : s is "「」" ? new[] { "「", "」" } : new[] { s })
            .Concat(KeyboardSymbols.Extra).Concat(new[] { "$" }).Distinct();
        foreach (var required in requiredSymbols)
            if (!kanaSymbols.Contains(required))
                throw new Exception($"Kana12 symbol face cannot input {required}");
        // ガラケー打ちの連打順: 小さいかなは一周の後、わ行はを→ん→ゎ→ー。
        string CycleInputs(GodanKey key) => string.Concat(Kana12Keyboard.CycleOrder(key).Select(a => a.Input));
        if (CycleInputs(Kana12Keyboard.Rows[0][0]!) != "あいうえおぁぃぅぇぉ") throw new Exception("A-row garakei cycle is wrong");
        if (CycleInputs(Kana12Keyboard.Rows[1][0]!) != "たちつてとっ") throw new Exception("TA-row garakei cycle is wrong");
        if (CycleInputs(Kana12Keyboard.Rows[2][1]!) != "やゆよゃゅょ") throw new Exception("YA-row garakei cycle is wrong");
        var wa = Kana12Keyboard.Rows[3][1]!;
        if (wa.Right?.Input != "ー" || wa.Down?.Input != "～") throw new Exception("WA-row flick is wrong");
        if (CycleInputs(wa) != "わをんゎー") throw new Exception("WA-row garakei cycle is wrong");
        // 大⇔小キーと句読点キーの配置 (Gboard準拠)。
        var modifier = Kana12Keyboard.Rows[3][0]!;
        if (modifier.Tap.Kind != GodanActionKind.CycleKana || modifier.Left?.Kind != GodanActionKind.Dakuten ||
            modifier.Up?.Kind != GodanActionKind.SmallLarge || modifier.Right?.Kind != GodanActionKind.Handakuten)
            throw new Exception("Dakuten/small key placement differs from Gboard");
        var punctuation = Kana12Keyboard.Rows[3][2]!;
        if (punctuation.Tap.Input != "、" || punctuation.Left?.Input != "。" || punctuation.Up?.Input != "?" ||
            punctuation.Right?.Input != "!" || punctuation.Down?.Input != "…")
            throw new Exception("Punctuation key placement differs from Gboard");
        var taps = 0; var holds = 0;
        var order = "";
        var sequence = new KeyPressOrder();
        var first = new SymbolPress(() => order += "a", () => order += "1", sequence);
        var second = new SymbolPress(() => order += "b", () => order += "2", sequence);
        first.Down(); second.Down(); second.Up(); first.Up();
        if (order != "ab") throw new Exception("Overlapping keys changed press order: " + order);
        first.Hold(); second.Hold();
        if (order != "ab") throw new Exception("Old timer produced extra symbol");
        order = ""; first.Down(); sequence.BeforePress(); order += "delete"; first.Up();
        if (order != "adelete") throw new Exception("Control overtook preceding letter");
        order = ""; first.Down(); first.Hold(); second.Down(); second.Up(); first.Up();
        if (order != "1b") throw new Exception("Held symbol produced extra letter");
        order = ""; first.Down(); first.Cancel(); second.Down(); second.Up();
        if (order != "b") throw new Exception("Cancelled press survived next key");
        order = ""; first.Down(); second.Down(); first.Cancel(); sequence.BeforePress(); second.Up();
        if (order != "ab") throw new Exception("Older cancel cleared newer pending key");
        if (!KeyTouchBounds.Contains(-1, 55, 36, 54, 8) ||
            KeyTouchBounds.Contains(-9, 20, 36, 54, 8) ||
            KeyTouchBounds.Contains(20, 62, 36, 54, 8))
            throw new Exception("Touch slop lost small movement or accepted large movement");
        var repeatOutput = "";
        var repeated = new SymbolPress(() => repeatOutput += "a", () => repeatOutput += "@", sequence, repeatTap: true);
        repeated.Down(); repeated.Hold(); repeated.Hold(); repeated.Up(); repeated.Hold();
        if (repeatOutput != "aa") throw new Exception("Repeat must stop on release without an extra tap");
        repeated.Down(); repeated.Move(0, -30, 24); repeated.Hold(); repeated.Up();
        if (repeatOutput != "aa@") throw new Exception("Up flick must suppress repeat");
        repeated.Down(); repeated.Hold(); repeated.Move(0, -30, 24); sequence.BeforePress(); repeated.Hold();
        repeated.Down(); repeated.Cancel(); repeated.Hold();
        if (repeatOutput != "aa@a") throw new Exception("Repeat must stop on another key or cancellation");
        var gesture = new SymbolPress(() => taps++, () => holds++);
        gesture.Down(); gesture.Up(); gesture.Hold();
        if(taps != 1 || holds != 0) throw new Exception("Tap/late timer produced symbol");
        gesture.Down(); gesture.Hold(); gesture.Hold(); gesture.Up();
        if(taps != 1 || holds != 1) throw new Exception("Long press also produced letter or duplicate");
        gesture.Down(); gesture.Cancel(); gesture.Up(); gesture.Hold();
        if(taps != 1 || holds != 1) throw new Exception("Cancelled gesture produced text");
        gesture.Down(); gesture.Move(2, -23, 24); gesture.Up();
        if (taps != 2 || holds != 1) throw new Exception("Small upward movement became a flick");
        gesture.Down(); gesture.Move(2, -24, 24); gesture.Move(0, -60, 24); gesture.Hold(); gesture.Up();
        if (taps != 2 || holds != 2) throw new Exception("Upward flick duplicated symbol or typed a letter");
        foreach (var (dx, dy) in new[] { (24f, 0f), (0f, 24f), (24f, -24f), (30f, -24f) })
        {
            gesture.Down();
            if (gesture.Move(dx, dy, 24)) throw new Exception("Side/down movement accepted as upward");
            gesture.Cancel(); gesture.Up();
        }
        gesture.Down(); gesture.Move(0, -30, 0); gesture.Up();
        if (taps != 3 || holds != 2) throw new Exception("A key without a visible hint flicked");
        gesture.Down(); gesture.Cancel(); gesture.Move(0, -40, 24); gesture.Hold(); gesture.Up();
        if (taps != 3 || holds != 2) throw new Exception("Cancelled flick produced text");
        order = ""; first.Down(); second.Down(); first.Move(0, -40, 24); first.Up(); second.Up();
        if (order != "ab") throw new Exception("Old flick overtook overlapping keys: " + order);
        order = ""; first.Down(); first.Move(0, -24, 24); second.Down(); second.Up(); first.Up();
        if (order != "1b") throw new Exception("Flick before overlapping key changed input order: " + order);
        foreach (var letter in letters)
        {
            var output = "";
            var symbol = new SymbolPress(() => output += letter, () => output += KeyboardSymbols.For(letter));
            symbol.Down(); symbol.Move(0, -24, 24); symbol.Hold(); symbol.Up();
            if (output != KeyboardSymbols.For(letter)) throw new Exception("Flick mapping differs: " + letter);
        }
        Console.WriteLine("PASS: upward flick threshold/direction, all 27 symbols, cancellation, late timers and overlapping input");
        if(CursorMovement.Target("a😀b",3,3,true)!=1 || CursorMovement.Target("a😀b",1,1,false)!=3
            || CursorMovement.Target("a😀b",1,3,true)!=1 || CursorMovement.Target("a😀b",1,3,false)!=3
            || CursorMovement.Target("",0,0,true)!=0) throw new Exception("Cursor split Unicode or selection");
        var now = DateTimeOffset.UtcNow;
        var clips = new ClipboardHistory(()=>now);
        clips.Add("first"); clips.Add("second"); clips.Add("first"); clips.Add("secret",true);
        if(clips.Items.Count!=2 || clips.Items[0]!="first") throw new Exception("Clipboard dedup or sensitive filtering failed");
        for(var i=0;i<12;i++) clips.Add("item"+i);
        if(clips.Items.Count!=10) throw new Exception("Clipboard bound failed");
        now=now.AddHours(1);
        if(clips.Items.Count!=0) throw new Exception("Clipboard expired items retained");
        clips.Add("x"); clips.Clear(); if(clips.Items.Count!=0) throw new Exception("Clipboard clear failed");
        var offer = new ClipboardSuggestion();
        offer.Open(101, "copied");
        if (offer.Text != "copied") throw new Exception("First opening must offer clipboard");
        offer.Open(101, "copied");
        if (offer.Text != "copied") throw new Exception("Repeated input-view start must keep the new clipboard offer");
        offer.Dismiss();
        offer.Open(101, "copied");
        if (offer.Text != null) throw new Exception("Reopen must not offer consumed copy");
        offer.Open(102, "copied");
        if (offer.Text != "copied") throw new Exception("Recopying same text must offer again");
        offer.Dismiss(); // Starting input, confirming, pasting or hiding consumes the visible offer.
        if (offer.Text != null) throw new Exception("Input must dismiss offer");
        var restarted = new ClipboardSuggestion(offer.LastTimestamp);
        restarted.Open(102, "copied");
        if (restarted.Text != null) throw new Exception("Restart must not reoffer consumed copy");
        restarted.Open(103, null);
        restarted.Open(103, "private");
        if (restarted.Text != "private") throw new Exception("An ineligible editor must not consume a copy before an eligible editor can offer it");
        restarted.Open(104, null, hasImage: true);
        if (!restarted.HasImage || restarted.Text != null) throw new Exception("A copied image must be offered without text");
        restarted.Open(104, null, hasImage: true);
        if (!restarted.HasImage) throw new Exception("Restarting the input view must keep the image offer");
        restarted.Dismiss();
        restarted.Open(104, null, hasImage: true);
        if (restarted.HasImage) throw new Exception("A dismissed image must not appear again without a fresh copy");
        restarted.Open(105, null);
        restarted.Open(105, null, hasImage: true);
        if (!restarted.HasImage) throw new Exception("An unsupported editor must not consume the image offer");
        restarted.Open(106, "text");
        if (restarted.HasImage || restarted.Text != "text") throw new Exception("New text must replace the image offer");
        clips.Add("copied");
        if (!clips.Items.Contains("copied")) throw new Exception("Dismiss must retain clipboard history");
        // 連打で一周後に小さいかなへ進み、大⇔小タップで濁点が付く (セッション経由)。
        {
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            var aKey = Kana12Keyboard.Rows[0][0]!;
            var trace = new List<string>();
            for (var i = 0; i < 6; i++) { session.Kana12Input(aKey, GodanDirection.Tap); trace.Add(fixture.Text); }
            if (fixture.Text != "ぁ") throw new Exception("Garakei cycle trace: " + string.Join(";", trace.Select(s => string.Join(".", s.Select(c => ((int)c).ToString("X4"))))));
            session.Reset(); fixture.Clear();
            session.Kana12Input(Kana12Keyboard.Rows[1][2]!, GodanDirection.Tap);
            session.Kana12Input(Kana12Keyboard.Rows[3][0]!, GodanDirection.Left);
            if (fixture.Text != "ば") throw new Exception("Dakuten flick did not apply: codes=" + string.Join(",", (fixture.Text).Select(c => ((int)c).ToString("X4"))));
            session.Kana12Input(Kana12Keyboard.Rows[3][0]!, GodanDirection.Tap);
            if (fixture.Text != "ぱ") throw new Exception("Cycle tap did not reach handakuten: codes=" + string.Join(",", (fixture.Text).Select(c => ((int)c).ToString("X4"))));
        }
        Console.WriteLine("PASS: long press without extra letter, cancellation, Unicode cursor, clipboard bounds/privacy/expiry");
    }
}
