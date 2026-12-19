// SPDX-License-Identifier: GPL-3.0-or-later
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.InputMethodServices;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Keycode = Android.Views.Keycode;
using Path = System.IO.Path;
using Resource = Meltype.Android.Resource;
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Ime;

namespace Meltype.Mobile;

[Service(Label = "Meltype Android", Permission = "android.permission.BIND_INPUT_METHOD", Exported = true)]
[IntentFilter(new[] { "android.view.InputMethod" })]
[MetaData("android.view.im", Resource = "@xml/input_method")]
public sealed partial class KeyboardService : InputMethodService
{
    private View? _inputRoot;
    private KeyboardInsets? _keyboardInsets;
    private HandlerThread? _thread;
    private Handler? _worker, _main;
    private AndroidInputSession? _session;
    private LinearLayout? _candidates;
    private HorizontalScrollView? _candidateScroll;
    private NextKeyPrediction? _nextKeyPrediction;
    private ISharedPreferencesOnSharedPreferenceChangeListener? _layoutListener;
    private bool _godanEnabled;
    private string _predictionPrefix = "";
    private LetterTouch? _pendingLetterTouch;
    private bool _adaptiveAllowed;
    private bool _readOnlyFeaturesAllowed;
    private string? _contextBefore, _contextAfter;
    private string? _candidateSignature;
    private readonly List<KeyTouch> _touches = [];
    private readonly List<FlickTouch> _flickTouches = [];
    private GodanPopup? _godanPopup;
    private ShiftStateDrawable? _shiftIcon;
    private readonly KeyPressOrder _pressOrder = new();
    private Button? _mode;
    private Button? _shift;
    private Button? _punctuation;
    private Button? _zenzReject;
    private TextView? _punctuationHint;
    private char _punctuationAlternate = '.';
    private CompositionView? _shownView;
    private string? _shownRawInput;
    private long _inputRevision, _jobInputRevision;
#if TYPING_TIMING_DIAGNOSTICS
    private TypingTimingLog? _typingTiming;
#endif
    private readonly KeyboardShift _shiftState = new();
    private Button? _hide, _clipboardButton;
    private bool _clipboardOpen;
    private bool _settingsOpen;
    private Button? _settingsButton;
    private bool _clipboardAllowed;
    private ClipboardSuggestion _clipboardSuggestion = new();
    private ClipboardImage? _clipboardImage;
    private ISharedPreferences? _clipboardOfferPreferences;
    private readonly ClipboardHistory _clipboardHistory = new();
    private LinearLayout? _keyRows;
    private LinearLayout? _keyboardBody, _keyboardArea;
    private View? _root;
    private LinearLayout? _leftHandSpace, _rightHandSpace;
    private Button? _oneHandButton;
    private ISharedPreferences? _layoutPreferences;
    private int _oneHandMode; // 0: full width, 1: left, 2: right
    private int _layoutMode; // 0: QWERTY, 1: Godan
    private bool _kana12EnglishQwerty; // カナ12配列の英字入力をフリックでなくQWERTYにする
    private bool _kana12EnglishTenkey = true; // 英字QWERTY面から数字を押したときテンキー(記号面)へ行くか
    private bool _symbols;
    private bool _extraSymbols; // QWERTYの記号配列で、残りの記号を置いた2ページ目を表示中。
    private string[]? _numberRows;
    private bool _phone;
    private bool _shownKatakana, _choosingBrackets;
    private readonly List<(Button Key, char Letter)> _letters = [];
    private bool _english, _restricted, _ready;
    private int _inputViewGeneration;
    private bool _dark;
    private global::Android.Content.Res.UiMode _systemNight;
    private bool _changingTheme;
    private string _punctuationStyle = "";
    private bool _preeditActive;
    private int _generation;
    private int _jobGeneration;
    private List<Action>? _editorUpdates; // Accessed only by the serialized worker.
    private InputPreferenceStore? _preferences;
    private InputPreferences _activePreferences = new();
    private char _punctuationInput = ',';
    private const int QwertyLayout = 0, GodanLayout = 1, Kana12Layout = 2;
    private int KeyboardHeightDp => 258;

    public override void OnCreate()
    {
        _godanPopup = new GodanPopup(this);
        SetTheme(Resource.Style.MeltypeImeTheme);
        base.OnCreate();
        if (OperatingSystem.IsAndroidVersionAtLeast(29) && Window?.Window is { } imeWindow)
            imeWindow.NavigationBarContrastEnforced = false;
        _layoutPreferences = GetSharedPreferences("keyboard-layout", FileCreationMode.Private);
        _oneHandMode = _layoutPreferences!.GetInt("one-hand-mode", 0);
        if (_oneHandMode is < 0 or > 2) _oneHandMode = 0;
        _layoutMode = ReadLayout();
        _kana12EnglishQwerty = _layoutPreferences!.GetBoolean("kana12-english-qwerty", false);
        _kana12EnglishTenkey = _layoutPreferences!.GetBoolean("kana12-english-tenkey", true);
        _godanEnabled = _layoutMode is GodanLayout or Kana12Layout;
        _clipboardOfferPreferences = GetSharedPreferences("clipboard-offer", FileCreationMode.Private);
        _clipboardSuggestion = new ClipboardSuggestion(_clipboardOfferPreferences!.GetLong("last-copy", 0));
        _preferences = new InputPreferenceStore(System.IO.Path.Combine(FilesDir!.AbsolutePath, "input-preferences.json"));
#if TYPING_TIMING_DIAGNOSTICS
        if (GetExternalFilesDir(null) is { } diagnosticsDirectory)
            _typingTiming = new TypingTimingLog(Path.Combine(diagnosticsDirectory.AbsolutePath, "typing-pause-measurement"));
#endif
        _main = new Handler(Looper.MainLooper!);
        _layoutListener = new LayoutPreferenceListener(this);
        _layoutPreferences.RegisterOnSharedPreferenceChangeListener(_layoutListener);
        _thread = new HandlerThread("MeltypeInput"); _thread.Start();
        _worker = new Handler(_thread.Looper!);
        _worker.Post(() =>
        {
            try
            {
                var mozcTransport = MozcJniBridge.CreateTransport(this);
                var prediction = NextKeyPrediction.BuiltIn();
                _activePreferences = _preferences!.Current;
                _session = new AndroidInputSession(FilesDir!.AbsolutePath, mozcTransport, OutputCore, CoreField,
                    action => { _worker?.Post(action); }, ReadClipboardCandidate,
                    zenz: LocalZenz.Available(this) ? LocalZenz.Create(this) : null,
                    zenzAllowed: () => _readOnlyFeaturesAllowed && !_restricted,
                    zenzDiagnostic: status => global::Android.Util.Log.Info("MeltypeZenz", status),
                    nazuna: LocalZenz.NazunaAvailable(this) ? LocalZenz.CreateNazuna(this) : null);
                _session.SetPreferences(_activePreferences);
                _session.SetQwerty(!_godanEnabled);
                _main.Post(() => { _nextKeyPrediction = prediction; _ready = true; Status(); });
            }
            catch (Exception error)
            {
                global::Android.Util.Log.Error("MeltypeInput", "Engine initialization failed: " + error);
                _main.Post(() => Toast.MakeText(this, "変換エンジンを起動できません。入力方法を切り替えてください。", ToastLength.Long)!.Show());
            }
        });
    }
    public override void OnWindowShown()
    {
        base.OnWindowShown();
        if (_inputRoot is { } root)
            root.Post(() => { root.RequestApplyInsets(); _keyboardInsets?.Apply(root); });
    }
    private bool ApplyTheme()
    {
        MobileStyle.Apply(this);
        _systemNight = Resources!.Configuration!.UiMode & global::Android.Content.Res.UiMode.NightMask;
        var changed = _dark != MobileStyle.Dark;
        _dark = MobileStyle.Dark;
        _inputRoot?.SetBackgroundColor(MobileStyle.KeyboardBackground);
        _candidateScroll?.SetBackgroundColor(MobileStyle.CandidateBackground);
        if (_clipboardButton != null) MobileStyle.KeyboardKey(_clipboardButton, function: true);
        if (_zenzReject != null) MobileStyle.KeyboardKey(_zenzReject, function: true);
        if (_oneHandButton != null) MobileStyle.KeyboardKey(_oneHandButton, function: true);
        if (_settingsButton != null) MobileStyle.KeyboardKey(_settingsButton, function: true);
        if (_hide != null) MobileStyle.KeyboardKey(_hide, function: true);
        if (Window?.Window is { } window)
        {
#pragma warning disable CS0618, CA1422
            window.SetNavigationBarColor(MobileStyle.KeyboardBackground);
            var flags = window.DecorView!.SystemUiVisibility;
            window.DecorView.SystemUiVisibility = _dark
                ? flags & ~(StatusBarVisibility)SystemUiFlags.LightNavigationBar
                : flags | (StatusBarVisibility)SystemUiFlags.LightNavigationBar;
#pragma warning restore CS0618, CA1422
        }
        if (changed) _candidateSignature = null;
        return changed;
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration? newConfig)
    {
        _changingTheme = newConfig != null &&
            (newConfig.UiMode & global::Android.Content.Res.UiMode.NightMask) != _systemNight;
        try { base.OnConfigurationChanged(newConfig); }
        finally { _changingTheme = false; }
        if (ApplyTheme()) { BuildKeyRows(); Status(); }
    }

    public override View OnCreateInputView()
    {
        ApplyTheme();
        _letters.Clear();
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _root = root;
        root.SetBackgroundColor(MobileStyle.KeyboardBackground);
        _inputRoot = root;
        var keyboardInsets = _keyboardInsets = new KeyboardInsets();
        root.SetOnApplyWindowInsetsListener(keyboardInsets);
        root.LayoutChange += (_, _) => root.Post(() => keyboardInsets.Apply(root));
        root.Post(() => { root.RequestApplyInsets(); keyboardInsets.Apply(root); });
        var keyboardArea = new LinearLayout(this) { Orientation = Orientation.Horizontal, BaselineAligned = false };
        _keyboardArea = keyboardArea;
        _keyboardBody = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _leftHandSpace = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _rightHandSpace = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var height = KeyboardHeightDp;
        keyboardArea.AddView(_leftHandSpace, new LinearLayout.LayoutParams(0, Dp(height), 1));
        keyboardArea.AddView(_keyboardBody, new LinearLayout.LayoutParams(0, Dp(height), 4));
        keyboardArea.AddView(_rightHandSpace, new LinearLayout.LayoutParams(0, Dp(height), 1));
        root.AddView(keyboardArea, new LinearLayout.LayoutParams(-1, Dp(height)));
        ApplyHandLayout();
        _candidateSignature = null;
        var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        _candidateScroll = scroll;
        _candidates = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _candidates.SetGravity(GravityFlags.CenterVertical); scroll.AddView(_candidates);
        scroll.SetBackgroundColor(MobileStyle.CandidateBackground);
        var candidateRow = new LinearLayout(this) { Orientation = Orientation.Horizontal, BaselineAligned = false };
        _clipboardButton = new Button(this) { Text = "▤", TextSize = 23, ContentDescription = "クリップボードを開く" };
        MobileStyle.KeyboardKey(_clipboardButton, function: true); _clipboardButton.Click += (_, _) =>
        {
            if (_clipboardOpen) { BuildKeyRows(); Status(); }
            else ShowClipboard();
        };
        candidateRow.AddView(_clipboardButton, new LinearLayout.LayoutParams(Dp(44), Dp(42)));
        _oneHandButton = new Button(this) { Text = "片手", TextSize = 12, ContentDescription = "片手モードを右寄せ・左寄せ・全幅の順に切り替える" };
        MobileStyle.KeyboardKey(_oneHandButton, function: true);
        _oneHandButton.Click += (_, _) => SetHandLayout(_oneHandMode switch { 0 => 2, 2 => 1, _ => 0 });
        candidateRow.AddView(_oneHandButton, new LinearLayout.LayoutParams(Dp(44), Dp(42)));
        var settings = new Button(this) { Text = "⚙", TextSize = 21, ContentDescription = "キーボードの簡易設定" };
        _settingsButton = settings;
        MobileStyle.KeyboardKey(settings, function: true);
        settings.Click += (_, _) => { _settingsOpen = !_settingsOpen; BuildKeyRows(); Status(); };
        candidateRow.AddView(settings, new LinearLayout.LayoutParams(Dp(44), Dp(42)));
        // zenzが適用した直前の変換の評価ボタン。適用済みの変換が表示されている間だけ出る。
        var zenzReject = new Button(this) { Text = "×", TextSize = 20, ContentDescription = "端末内AIの補正を元に戻す" };
        _zenzReject = zenzReject;
        MobileStyle.KeyboardKey(zenzReject, function: true);
        zenzReject.Click += (_, _) => Queue(() => _session?.RejectAiCorrection());
        zenzReject.Visibility = ViewStates.Gone;
        candidateRow.AddView(zenzReject, new LinearLayout.LayoutParams(Dp(44), Dp(42)));
        candidateRow.AddView(scroll, new LinearLayout.LayoutParams(0, Dp(42), 1));
        _hide = new Button(this) { Text = "⌄", TextSize = 24, ContentDescription = "キーボードを閉じる" };
        MobileStyle.KeyboardKey(_hide, function: true); _hide.Click += (_, _) => HideKeyboard();
        candidateRow.AddView(_hide, new LinearLayout.LayoutParams(Dp(44), Dp(42)));
        _keyboardBody.AddView(candidateRow, new LinearLayout.LayoutParams(-1, Dp(42)));
        _keyRows = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _keyboardBody.AddView(_keyRows, new LinearLayout.LayoutParams(-1, Dp(height - 42)));
        BuildKeyRows(); Status();
        return root;
    }
    private void SetHandLayout(int mode)
    {
        CancelTouches();
        _oneHandMode = mode;
        _layoutPreferences!.Edit()!.PutInt("one-hand-mode", mode)!.Apply();
        ApplyHandLayout();
        BuildKeyRows(); Status();
    }
    private void ApplyHandLayout()
    {
        if (_leftHandSpace == null || _rightHandSpace == null) return;
        _leftHandSpace.Visibility = _oneHandMode == 2 ? ViewStates.Visible : ViewStates.Gone;
        _rightHandSpace.Visibility = _oneHandMode == 1 ? ViewStates.Visible : ViewStates.Gone;
        var marginWeight = _layoutMode is GodanLayout or Kana12Layout && _numberRows == null ? 2 : 1;
        ((LinearLayout.LayoutParams)_leftHandSpace.LayoutParameters!).Weight = marginWeight;
        ((LinearLayout.LayoutParams)_rightHandSpace.LayoutParameters!).Weight = marginWeight;
    }

    private void BuildKeyRows()
    {
        var punctuation = _preferences!.Current;
        _punctuationStyle = punctuation.Comma + punctuation.Period;
        if (_keyRows == null) return;
        CancelTouches();
        _clipboardOpen = false;
        _touches.Clear(); _flickTouches.Clear();
        _pendingLetterTouch = null; _predictionPrefix = "";
        _keyRows.RemoveAllViews(); _letters.Clear(); _shift = null; _shiftIcon = null; _mode = null; _punctuation = null;
        _leftHandSpace?.RemoveAllViews(); _rightHandSpace?.RemoveAllViews();
        ApplyHandLayout();
        ApplyKeyboardMetrics();
        if (_settingsOpen) { ShowKeyboardSettings(); return; }
        if (_numberRows != null)
        {
            for (var i = 0; i < _numberRows.Length; i++)
            {
                var line = new LinearLayout(this) { BaselineAligned = false };
                foreach (var c in _numberRows[i])
                {
                    if (c == ' ') line.AddView(new View(this), new LinearLayout.LayoutParams(0, Dp(54), 1));
                    else AddKey(line, c.ToString(), () => Input(c),
                        longAction: _phone && c == '0' ? () => Input('+') : null);
                }
                if (i == 0) AddKey(line, "⌫", () => Special(0x08), description: "削除、長押しで連続削除", repeat: true);
                else if (i == 1) AddKey(line, "←", () => Special(0x25), description: "左へ移動");
                else if (i == 2) AddKey(line, "→", () => Special(0x27), description: "右へ移動");
                else AddKey(line, "↵", () => Special(0x0D), description: "確定・次へ");
                _keyRows.AddView(line);
            }
            return;
        }
        if (_layoutMode == GodanLayout)
        {
            BuildGodanRows();
            return;
        }
        // カナ12の英字入力をQWERTYにする設定のときは、英字面だけQWERTY配列で表示する。
        // ただし数字面は設定によりテンキー(カナ12の数字・記号面)にも行ける。
        if (_layoutMode == Kana12Layout && !(_english && _kana12EnglishQwerty && (!_symbols || !_kana12EnglishTenkey)))
        {
            _extraSymbols = false;
            BuildKana12Rows();
            return;
        }
        if (!_symbols) _extraSymbols = false;
        var extra = _symbols && _extraSymbols;
        var rest = string.Concat(KeyboardSymbols.Extra);
        // 追加記号ページではアスタリスクを2段目から3段目へ移し、2段目の両端を空白にする。
        var rows = extra ? new[] { "1234567890", rest[1..8], rest[..1] + rest[8..] }
            : _symbols ? new[] { "1234567890", "@#¥%&-+(/「", "_':;\"!?" } : new[] { "qwertyuiop", "asdfghjkl-", "zxcvbnm" };
        for (var r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            var line = new LinearLayout(this) { BaselineAligned = false };
            var shortRow = row.Length < 10;
            var side = (10 - row.Length) / 3f;
            // 記号配列の短い行の左端は「記号」キー（もう一方の記号ページへ切り替え）、右端は削除キー。
            if (shortRow && side > 0)
            {
                if (!_symbols) _shift = AddKey(line, "⇧", () => { _shiftState.Toggle(); Status(); }, 1.5f, description: "大文字・小文字を切り替える");
                else if (extra && r == 1) AddKey(line, "", () => { }, side, description: "");
                else AddKey(line, "記号", () => { _extraSymbols = !extra; BuildKeyRows(); Status(); }, side, description: extra ? "もとの記号配列へ戻る" : "残りの記号のページを開く");
            }
            foreach (var c in row)
            {
                var pair = extra ? null : c switch { '(' => "()", '「' => "「」", _ => null };
                var flick = _symbols && !extra ? KeyboardSymbols.Flick(pair ?? c.ToString()) : null;
                var key = pair != null && flick == null ? AddKey(line, pair, () => BeginBrackets(pair), description: "括弧 " + pair + "の種類を選ぶ")
                    : AddKey(line, pair ?? c.ToString(), () => Input(_shiftState.Apply(c)), side == 0 ? 10f / 9 : 1, hint: _symbols ? flick : KeyboardSymbols.For(c),
                        repeatTap: RepeatCharacters, longAction: (_symbols ? flick : KeyboardSymbols.For(c)) is { } symbol ? () => InputSymbol(symbol) : null);
                if (char.IsLetter(c)) _letters.Add((key, c));
            }
            if (shortRow)
            {
                if (extra && r == 1) AddKey(line, "", () => { }, side, description: "");
                else AddKey(line, "⌫", () => Special(0x08), _symbols ? side : 1.5f, description: "削除、長押しで連続削除", repeat: true);
            }
            _keyRows.AddView(line);
        }
        BuildControlRow(54);
    }

    // Gboard の GODAN と同じ 5 段 3 列。中央の文字キーの左右に操作列を置く。
    private void BuildGodanRows()
    {
        if (_keyRows == null) return;
        var main = new LinearLayout(this) { Orientation = Orientation.Horizontal, BaselineAligned = false };
        var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var center = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
        if (_oneHandMode != 0)
        {
            var margin = _oneHandMode == 2 ? _leftHandSpace! : _rightHandSpace!;
            margin.AddView(new View(this), new LinearLayout.LayoutParams(-1, Dp(42)));
            var controls = new LinearLayout(this) { Orientation = Orientation.Horizontal, BaselineAligned = false };
            controls.AddView(left, new LinearLayout.LayoutParams(0, -1, 1));
            controls.AddView(right, new LinearLayout.LayoutParams(0, -1, 1));
            margin.AddView(controls, new LinearLayout.LayoutParams(-1, 0, 1));
            main.AddView(center, new LinearLayout.LayoutParams(-1, -1));
        }
        else
        {
            main.AddView(left, new LinearLayout.LayoutParams(0, -1, 1));
            main.AddView(center, new LinearLayout.LayoutParams(0, -1, 3));
            main.AddView(right, new LinearLayout.LayoutParams(0, -1, 1));
        }
        _keyRows.AddView(main, new LinearLayout.LayoutParams(-1, -1));

        // 左の操作列: 数字・左移動・配列切替・文字種
        AddSideKey(left, "戻す", Undo, description: "元に戻す（未確定は取消、確定後は Ctrl+Z）");
        AddSideKey(left, "←", () => Special(0x25), description: "左へ移動");
        AddSideKey(left, _symbols ? "五段" : "記号", () => { _symbols = !_symbols; BuildKeyRows(); Status(); }, description: _symbols ? "GODAN配列に戻る" : "数字・記号テンキーへ切り替える", longAction: ShowExtraSymbols, hint: _symbols ? null : "▴", flickThreshold: Dp(GodanKeyboard.FlickThresholdDp));
        _shift = AddSideKey(left, "⇧", () => { _shiftState.Toggle(); Status(); }, description: "Shift、2回押すと大文字固定");
        _mode = AddSideKey(left, _english ? "日本語" : "英語", ToggleGodanMode, description: _english ? "日本語入力に切り替える" : "英語入力に切り替える", longAction: ShowCharacterModes, hint: "▴", longPressEnabled: false);

        foreach (var row in _symbols ? GodanKeyboard.SymbolRows : GodanKeyboard.Rows)
        {
            var line = new LinearLayout(this) { BaselineAligned = false };
            foreach (var model in row)
            {
                if (model == null) AddGodanModifierKey(line);
                else AddGodanKey(line, model);
            }
            center.AddView(line, new LinearLayout.LayoutParams(-1, 0, 1));
        }

        // 右の操作列: 削除・右移動・確定
        AddSideKey(right, "⌫", () => Special(0x08), description: "削除、長押しで連続削除", repeat: true);
        AddSideKey(right, "→", () => Special(0x27), description: "右へ移動");
        AddSideKey(right, "空白", InputSpace, description: "空白・変換");
        AddSideKey(right, "↵", () => Special(0x0D), description: "確定・改行", height: 100);
    }

    // 12キーかな: 3列4行のかなキー。かなの判定は Core に渡すので、ここでは配列とタッチだけを持つ。
    private void BuildKana12Rows()
    {
        if (_keyRows == null) return;
        var main = new LinearLayout(this) { Orientation = Orientation.Horizontal, BaselineAligned = false };
        var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var center = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
        main.AddView(left, new LinearLayout.LayoutParams(0, -1, 1));
        main.AddView(center, new LinearLayout.LayoutParams(0, -1, 4));
        main.AddView(right, new LinearLayout.LayoutParams(0, -1, 1));
        _keyRows.AddView(main, new LinearLayout.LayoutParams(-1, -1));

        AddSideKey(left, "戻す", Undo, description: "元に戻す");
        AddSideKey(left, "←", () => Special(0x25), description: "左へ移動");
        AddSideKey(left, _english ? "日本語" : "英語", ToggleGodanMode, description: _english ? "日本語入力に切り替える" : "英語入力に切り替える", longAction: ShowCharacterModes, hint: "▴", longPressEnabled: false);
        AddSideKey(left, _symbols ? (_english ? "英語" : "日本語") : "123", () =>
            {
                _symbols = !_symbols; BuildKeyRows(); Status();
            },
            description: _symbols ? (_english ? "英語入力に戻る" : "日本語入力に戻る") : "数字・記号配列へ切り替える");

        foreach (var row in _symbols ? Kana12Keyboard.SymbolRows : _english ? Kana12Keyboard.LatinRows : Kana12Keyboard.Rows)
        {
            var line = new LinearLayout(this) { BaselineAligned = false };
            foreach (var model in row)
            {
                if (model is null) line.AddView(new View(this), new LinearLayout.LayoutParams(0, -1, 1));
                else AddKana12Key(line, model);
            }
            center.AddView(line, new LinearLayout.LayoutParams(-1, 0, 1));
        }

        AddSideKey(right, "⌫", () => Special(0x08), description: "削除、長押しで連続削除", repeat: true);
        AddSideKey(right, "→", () => Special(0x27), description: "右へ移動");
        if (_english) AddSideKey(right, "⇧", () => { _shiftState.Toggle(); Status(); }, description: "大文字・小文字を切り替える");
        AddSideKey(right, "空白", InputSpace, description: "空白・変換");
        // 英字面では右列のキーをすべて同高にする（かな面では確定キーを2段分にする）。
        AddSideKey(right, "↵", () => Special(0x0D), description: "確定・改行", height: _english ? 50 : 100);
    }

    private void AddKana12Key(LinearLayout row, GodanKey model)
    {
        var key = new Button(this) { Text = model.Label, TextSize = 20, ContentDescription = Kana12Keyboard.Describe(model) };
        key.SetSingleLine(true);
        MobileStyle.KeyboardKey(key);
        var frame = new FrameLayout(this);
        frame.AddView(key, new FrameLayout.LayoutParams(-1, -1));
        static string? Hint(GodanAction? action) => action is { Hint: true } ? action.Label : null;
        AddGodanHint(frame, Hint(model.Up), GravityFlags.Top | GravityFlags.CenterHorizontal, 0, 2, 0, 0);
        AddGodanHint(frame, Hint(model.Down), GravityFlags.Bottom | GravityFlags.CenterHorizontal, 0, 0, 0, 2);
        AddGodanHint(frame, Hint(model.Left), GravityFlags.Left | GravityFlags.CenterVertical, 6, 0, 0, 0);
        AddGodanHint(frame, Hint(model.Right), GravityFlags.Right | GravityFlags.CenterVertical, 0, 0, 6, 0);
        var indicate = AddFlickIndicator(key);
        var touch = new FlickTouch(model, direction => InputKana12(model, direction), _pressOrder, Dp(GodanKeyboard.FlickThresholdDp),
            () => { indicate(null); _godanPopup?.Hide(); },
            directionChanged: direction => { indicate(model.Action(direction ?? GodanDirection.Tap) == null ? null : direction); _godanPopup?.Show(model, key, direction); },
            pressStarted: () => _godanPopup?.Show(model, key));
        _flickTouches.Add(touch); key.SetOnTouchListener(touch);
        key.Click += (_, _) => { _pressOrder.BeforePress(); touch.Cancel(); InputKana12(model, GodanDirection.Tap); };
        row.AddView(frame, new LinearLayout.LayoutParams(0, -1, 1));
    }

    private Button AddSideKey(LinearLayout column, string label, Action action, int height = 50,
        string? description = null, bool repeat = false, Action? longAction = null, string? hint = null, bool longPressEnabled = true, int flickThreshold = 0)
    {
        var row = new LinearLayout(this) { BaselineAligned = false };
        var key = AddKey(row, label, action, height: height, description: description, repeat: repeat, longAction: longAction, hint: hint, longPressEnabled: longPressEnabled, flickThreshold: flickThreshold);
        row.GetChildAt(0)!.LayoutParameters!.Height = -1;
        column.AddView(row, new LinearLayout.LayoutParams(-1, 0, height));
        return key;
    }

    private void BuildControlRow(int height)
    {
        if (_keyRows == null) return;
        var controls = new LinearLayout(this) { BaselineAligned = false };
        var godanSymbols = _symbols && _layoutMode == GodanLayout;
        AddKey(controls, _symbols ? (godanSymbols ? "五段" : "ABC") : "123", () => { _extraSymbols = false; _symbols = !_symbols; BuildKeyRows(); Status(); }, height: height, description: godanSymbols ? "GODAN配列に戻る" : "数字・記号と英字配列を切り替える", longAction: ShowExtraSymbols, hint: _symbols ? null : "▴", flickThreshold: Dp(GodanKeyboard.FlickThresholdDp));
        _mode = AddKey(controls, "日英", ToggleMode, height: height, description: "英語専用モードに切り替える", hint: "▴", longAction: ShowCharacterModes, longPressEnabled: false);
        _punctuation = AddKey(controls, ",", () => Input(_punctuationInput, punctuation: false), height: height, hint: ".", repeatTap: RepeatCharacters, longAction: () => Input(_punctuationAlternate, punctuation: true));
        _punctuationHint = (TextView)((FrameLayout)_punctuation.Parent!).GetChildAt(1)!;
        _punctuation.ContentDescription = RepeatCharacters ? "句読点、上フリックで右上の文字、長押しで連続入力" : "句読点、右上の文字は上フリック・長押しで入力";
        AddKey(controls, "空白", InputSpace, 3, height, description: "空白・変換");
        AddKey(controls, "←", () => Special(0x25), height: height, description: "左へ移動");
        AddKey(controls, "→", () => Special(0x27), height: height, description: "右へ移動");
        AddKey(controls, "↵", () => Special(0x0D), 2, height, description: "確定・改行");
        _keyRows.AddView(controls);
    }

    private void AddGodanKey(LinearLayout row, GodanKey model)
    {
        model = GodanKeyboard.WithPunctuation(model, _preferences!.Current);
        var key = new Button(this) { Text = model.Label, TextSize = 20, ContentDescription = GodanKeyboard.Describe(model) };
        key.SetSingleLine(true);
        MobileStyle.KeyboardKey(key);
        var frame = new FrameLayout(this);
        frame.AddView(key, new FrameLayout.LayoutParams(-1, -1));
        static string? Hint(GodanAction? action) => action is { Hint: true } ? action.Label : null;
        AddGodanHint(frame, Hint(model.Up), GravityFlags.Top | GravityFlags.CenterHorizontal, 0, 2, 0, 0);
        AddGodanHint(frame, Hint(model.Down), GravityFlags.Bottom | GravityFlags.CenterHorizontal, 0, 0, 0, 2);
        AddGodanHint(frame, Hint(model.Left), GravityFlags.Left | GravityFlags.CenterVertical, 6, 0, 0, 0);
        AddGodanHint(frame, Hint(model.Right), GravityFlags.Right | GravityFlags.CenterVertical, 0, 0, 6, 0);
        var indicate = AddFlickIndicator(key);
        var touch = new FlickTouch(model, direction => InputGodan(model, direction), _pressOrder, Dp(GodanKeyboard.FlickThresholdDp),
            () => { indicate(null); _godanPopup?.Hide(); },
            directionChanged: direction => { indicate(model.Action(direction ?? GodanDirection.Tap) == null ? null : direction); _godanPopup?.Show(model, key, direction); },
            pressStarted: () => _godanPopup?.Show(model, key));
        _flickTouches.Add(touch); key.SetOnTouchListener(touch);
        key.Click += (_, _) => { _pressOrder.BeforePress(); touch.Cancel(); InputGodan(model, GodanDirection.Tap); };
        row.AddView(frame, new LinearLayout.LayoutParams(0, -1, 1));
    }

    private void AddGodanModifierKey(LinearLayout row)
    {
        var key = new Button(this) { Text = "大⇔小", TextSize = 13,
            ContentDescription = "大⇔小。タップで小書き/通常を切り替え、対象外は濁点/半濁点を切り替え。上フリックで小書き/通常、左フリックで半濁点、右フリックで濁点" };
        MobileStyle.KeyboardKey(key);
        var frame = new FrameLayout(this);
        frame.AddView(key, new FrameLayout.LayoutParams(-1, -1));
        AddGodanHint(frame, "゛ ゜", GravityFlags.Top | GravityFlags.CenterHorizontal, 0, 2, 0, 0);
        var model = new GodanKey("大⇔小",
            Tap: new("", "大⇔小", Kind: GodanActionKind.CycleKana),
            Up: new("", "小", Kind: GodanActionKind.SmallLarge, Hint: false),
            Left: new("", "゜", Kind: GodanActionKind.Handakuten, Hint: false),
            Right: new("", "゛", Kind: GodanActionKind.Dakuten, Hint: false));
        var indicate = AddFlickIndicator(key);
        var touch = new FlickTouch(model, direction => InputGodan(model, direction), _pressOrder, Dp(GodanKeyboard.FlickThresholdDp),
            () => { indicate(null); _godanPopup?.Hide(); }, fallbackToTap: false,
            directionChanged: direction => { indicate(model.Action(direction ?? GodanDirection.Tap) == null ? null : direction); _godanPopup?.Show(model, key, direction); },
            pressStarted: () => _godanPopup?.Show(model, key));
        _flickTouches.Add(touch); key.SetOnTouchListener(touch);
        key.Click += (_, _) => { _pressOrder.BeforePress(); touch.Cancel(); InputGodan(model, GodanDirection.Tap); };
        row.AddView(frame, new LinearLayout.LayoutParams(0, -1, 1));
    }

    private Action<GodanDirection?> AddFlickIndicator(Button key)
    {
        var highlight = new GodanDirectionDrawable();
        key.Background = new LayerDrawable(new Drawable[] { key.Background!, highlight });
        return highlight.Show;
    }

    private void AddGodanHint(FrameLayout frame, string? label, GravityFlags gravity, int left, int top, int right, int bottom)
    {
        if (label == null) return;
        var mark = new TextView(this)
        {
            Text = label,
            TextSize = 9,
            Gravity = gravity,
            ImportantForAccessibility = ImportantForAccessibility.No,
            Clickable = false,
            Focusable = false,
        };
        mark.SetIncludeFontPadding(false);
        mark.SetTextColor(MobileStyle.Muted);
        frame.AddView(mark, new FrameLayout.LayoutParams(Dp(36), Dp(14), gravity)
        {
            LeftMargin = Dp(left), TopMargin = Dp(top), RightMargin = Dp(right), BottomMargin = Dp(bottom),
        });
    }

    private void ApplyKeyboardMetrics()
    {
        if (_keyboardArea == null || _keyboardBody == null || _keyRows == null) return;
        var height = Dp(KeyboardHeightDp);
        _keyboardArea.LayoutParameters!.Height = height;
        _keyboardBody.LayoutParameters!.Height = height;
        if (_leftHandSpace?.LayoutParameters is { } left) left.Height = height;
        if (_rightHandSpace?.LayoutParameters is { } right) right.Height = height;
        _keyRows.LayoutParameters!.Height = height - Dp(42);
        _keyboardArea.RequestLayout();
    }

    private void InputGodan(GodanKey key, GodanDirection direction)
    {
        if (key.Action(direction) is not { } action) return;
        DismissClipboardSuggestion();
        var shift = _shiftState.Active;
        var input = shift ? action.Input.ToUpperInvariant() : action.Input;
        _shiftState.Consume();
        if (action.Kind is not (GodanActionKind.Input or GodanActionKind.Punctuation))
        {
            if (_restricted)
            {
                if (action.Kind == GodanActionKind.Brackets) { BeginBrackets(action.Input); Status(); }
                return;
            }
            Queue(() => _session?.GodanInput(key, direction, shift));
            _predictionPrefix = "";
            Status();
            return;
        }
        if (_restricted)
        {
            CurrentInputConnection?.CommitText(input, 1);
            _predictionPrefix = "";
            Status();
            return;
        }
        var letters = new string(action.Input.Where(c => c is >= 'a' and <= 'z').Select(char.ToLowerInvariant).ToArray());
        _predictionPrefix = letters.Length == 0
            ? ""
            : (_predictionPrefix + letters)[^Math.Min(_predictionPrefix.Length + letters.Length, 32)..];
        Queue(() => _session?.GodanInput(key, direction, shift));
        Status();
    }

    private void InputKana12(GodanKey key, GodanDirection direction)
    {
        if (key.Action(direction) is not { } action) return;
        DismissClipboardSuggestion();
        var shift = _shiftState.Active;
        _shiftState.Consume();
        if (_restricted)
        {
            if (Kana12Keyboard.RestrictedText(action) is { } text) CurrentInputConnection?.CommitText(text, 1);
            return;
        }
        _predictionPrefix = "";
        Queue(() => _session?.Kana12Input(key, direction, shift));
        Status();
    }

    private void ToggleGodanMode()
    {
        if (_restricted || !_ready) return;
        _predictionPrefix = "";
        _english = !_english;
        _symbols = false;
        var english = _english;
        Queue(() => _session?.SetEnglish(english));
        if (_layoutMode == Kana12Layout) BuildKeyRows();
        Status();
    }

    private void ToggleMode()
    {
        _predictionPrefix = "";
        if (_restricted || !_ready) return;
        if (!_english && !_choosingBrackets && !string.IsNullOrEmpty(_shownView?.Text))
        { Queue(() => _session?.ToggleKana()); return; }
        _english = !_english;
        var english = _english;
        Queue(() => _session?.SetEnglish(english));
        if (_layoutMode == Kana12Layout) { if (!_english) _symbols = false; BuildKeyRows(); }
        Status();
    }

    private int Dp(int pixels) => MobileStyle.Dp(this, pixels);
    private bool RepeatCharacters => _layoutPreferences?.GetBoolean("repeat-characters", false) == true;

    private Button AddKey(LinearLayout row, string label, Action action, float weight = 1, int height = 54, string? description = null, bool repeat = false, string? hint = null, Action? longAction = null, bool longPressEnabled = true, int flickThreshold = 0, bool repeatTap = false)
    {
        var key = new Button(this) { Text = label, TextSize = label.Length > 1 ? 13 : 20, ContentDescription = description ?? label };
        key.SetSingleLine(true);
        MobileStyle.KeyboardKey(key, function: label is "⇧" or "⌫" or "↵" or "←" or "→" or "ABC" or "123" or "日英" or "空白" or "全消去" or "五段" or "QWERTY" or "戻す" or "記号" or "かな/英" or "かな" or "日本語" or "英語"); Action invoke = () => { action(); if (label != "⇧") { _shiftState.Consume(); Status(); } };
        key.Click += (_, _) => { _pressOrder.BeforePress(); invoke(); };
        {
            var touch = new KeyTouch(_main!, invoke, repeat, _pressOrder, ViewConfiguration.Get(this)!.ScaledTouchSlop,
                longAction == null ? null : () => { _predictionPrefix = ""; _pendingLetterTouch = null; longAction(); _shiftState.Consume(); Status(); },
                label.Length == 1 && label[0] is >= 'a' and <= 'z' ? CaptureLetterTouch : null, hint == null ? flickThreshold : Dp(24), longPressEnabled, repeatTap);
            _touches.Add(touch); key.SetOnTouchListener(touch);
        }
        View cell = key;
        if (hint != null)
        {
            var frame = new FrameLayout(this); frame.AddView(key, new FrameLayout.LayoutParams(-1,-1));
            var mark = new TextView(this) { Text = hint, TextSize = 11,
                Gravity = GravityFlags.Top | GravityFlags.Right, ImportantForAccessibility = ImportantForAccessibility.No,
                Clickable = false, Focusable = false };
            mark.SetIncludeFontPadding(false); mark.SetTextColor(MobileStyle.Muted);
            frame.AddView(mark, new FrameLayout.LayoutParams(Dp(24), Dp(18), GravityFlags.Top | GravityFlags.Right)
                { TopMargin = Dp(4), RightMargin = Dp(4) }); cell = frame;
        }
        row.AddView(cell, new LinearLayout.LayoutParams(0, Dp(height), weight)); return key;
    }
    public override bool OnEvaluateFullscreenMode() => false;

    public override bool OnEvaluateInputViewShown() =>
        PasswordKeyboardPolicy.RequiresSoftwareKeyboard((int)(CurrentInputEditorInfo?.InputType ?? InputTypes.Null))
        || base.OnEvaluateInputViewShown();
    public override void OnStartInput(EditorInfo? attribute, bool restarting)
    {
        base.OnStartInput(attribute, restarting);
        if (_settingsOpen) { _settingsOpen = false; BuildKeyRows(); }
        ConfigureInput(attribute, restarting);
    }
    private void ConfigureInput(EditorInfo? attribute, bool restarting)
    {
        if (_changingTheme && restarting) return;
        _consumedKeys.Clear();
        _english = false;
        if (!restarting) DismissClipboardSuggestion();
        _predictionPrefix = "";
        if (_clipboardOpen) BuildKeyRows();
        CancelTouches();
        Interlocked.Increment(ref _generation);
        _preeditActive = false; _shownView = null; _choosingBrackets = false; _shiftState.Reset();
        var type = attribute?.InputType ?? InputTypes.Null;
        var inputClass = type & InputTypes.MaskClass;
        _keyTextEditor = inputClass == InputTypes.ClassText;
        var variation = type & InputTypes.MaskVariation;
        var wasNumeric = _numberRows != null;
        _clipboardAllowed = ClipboardInputPolicy.Allows((int)type);
        _numberRows = NumericKeyboard.Rows((int)type);
        _phone = inputClass == InputTypes.ClassPhone;
        if (wasNumeric || _numberRows != null) { _symbols = false; BuildKeyRows(); }
        _restricted = inputClass is InputTypes.ClassNumber or InputTypes.ClassPhone or InputTypes.ClassDatetime ||
            variation is InputTypes.TextVariationPassword or InputTypes.TextVariationVisiblePassword or InputTypes.TextVariationWebPassword;
        var godan = _godanEnabled;
        var readOnlyFeaturesAllowed = _readOnlyFeaturesAllowed = InputPersonalizationPolicy.Allows((int)type, (int)(attribute?.ImeOptions ?? 0));
        var personalCandidatesAllowed = _adaptiveAllowed = !godan && readOnlyFeaturesAllowed;
        _candidates?.RemoveAllViews();
        _candidateSignature = null;
        if (_hide != null) _hide.Visibility = ViewStates.Visible;
        var english = _english;
        _worker?.Post(() =>
        {
            _activePreferences = _preferences!.Current;
            _session?.RecreateHost();
            _session?.SetSurrounding(_contextBefore, _contextAfter);
            _session?.SetPreferences(_activePreferences);
            _session?.SetQwerty(!godan);
            _session?.SetEnglish(english);
        }); Status();
    }
    public override void OnStartInputView(EditorInfo? info, bool restarting)
    {
        base.OnStartInputView(info, restarting);
        UpdateInputViewShown();
        var punctuation = _preferences!.Current;
        if (ApplyTheme() || _punctuationStyle != punctuation.Comma + punctuation.Period) BuildKeyRows();
        var generation = ++_inputViewGeneration;
        if (PasswordKeyboardPolicy.RequiresSoftwareKeyboard((int)(info?.InputType ?? InputTypes.Null)))
            Window?.Window?.DecorView?.Post(() =>
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(28) && generation == _inputViewGeneration &&
                    PasswordKeyboardPolicy.RequiresSoftwareKeyboard((int)(CurrentInputEditorInfo?.InputType ?? InputTypes.Null)))
                    RequestShowSelf(ShowFlags.Implicit);
            });
        ApplyLayoutPreference();
        RefreshClipboardSuggestion(offer: true);
        Status();
    }

    internal void OnLayoutPreferenceChanged() => _main?.Post(ApplyLayoutPreference);

    internal void OnKeyboardOptionChanged() => _main?.Post(() =>
    {
        _kana12EnglishQwerty = _layoutPreferences?.GetBoolean("kana12-english-qwerty", false) ?? false;
        _kana12EnglishTenkey = _layoutPreferences?.GetBoolean("kana12-english-tenkey", true) ?? true;
        BuildKeyRows(); Status();
    });

    private int ReadLayout()
    {
        var mode = _layoutPreferences?.GetInt("layout-mode", QwertyLayout) ?? QwertyLayout;
        return mode is >= QwertyLayout and <= Kana12Layout ? mode : QwertyLayout;
    }
    private void ShowKeyboardSettings()
    {
        var scroll = new ScrollView(this);
        scroll.SetBackgroundColor(MobileStyle.KeyBackground);
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll.AddView(list);
        _keyRows!.AddView(scroll, new LinearLayout.LayoutParams(-1, -1));
        void Row(string title, string[] labels, int selected, Action<int> choose)
        {
            var row = new LinearLayout(this) { BaselineAligned = false };
            var label = new TextView(this) { Text = title, TextSize = 13, Gravity = GravityFlags.Center };
            label.SetTextColor(MobileStyle.Ink);
            label.SetBackgroundColor(MobileStyle.FunctionKeyBackground);
            row.AddView(label, new LinearLayout.LayoutParams(Dp(60), Dp(48)));
            for (var i = 0; i < labels.Length; i++)
            {
                var index = i;
                var button = new Button(this) { Text = (i == selected ? "✓ " : "") + labels[i], TextSize = 13, ContentDescription = title + " " + labels[i] };
                MobileStyle.KeyboardKey(button);
                button.Click += (_, _) => { if (index != selected) choose(index); };
                row.AddView(button, new LinearLayout.LayoutParams(0, Dp(48), 1));
            }
            list.AddView(row);
        }
        Row("配列", ["QWERTY", "GODAN", "かなフリック"], _layoutMode, mode =>
        {
            _layoutPreferences!.Edit()!.PutInt("layout-mode", mode)!.Apply();
            ApplyLayoutPreference();
        });
        if (_layoutMode == Kana12Layout)
        {
            Row("英字", ["フリック", "QWERTY"], _kana12EnglishQwerty ? 1 : 0, mode =>
            {
                _kana12EnglishQwerty = mode == 1;
                _layoutPreferences!.Edit()!.PutBoolean("kana12-english-qwerty", _kana12EnglishQwerty)!.Apply();
                BuildKeyRows(); Status();
            });
            Row("数字入力", ["テンキー", "QWERTY"], _kana12EnglishTenkey ? 0 : 1, mode =>
            {
                _kana12EnglishTenkey = mode == 0;
                _layoutPreferences!.Edit()!.PutBoolean("kana12-english-tenkey", _kana12EnglishTenkey)!.Apply();
                BuildKeyRows(); Status();
            });
        }
        Row("QWERTY長押し", ["記号", "連続入力"], RepeatCharacters ? 1 : 0, mode =>
            _layoutPreferences!.Edit()!.PutBoolean("repeat-characters", mode == 1)!.Apply());
        Row("テーマ", ["端末", "ライト", "ダーク"], (int)MobileStyle.Theme(this), mode =>
        {
            if (!MobileStyle.SaveTheme(this, (KeyboardTheme)mode)) { SettingsSaveError(); return; }
            ApplyTheme(); BuildKeyRows(); Status();
        });
        Row("片手", ["全幅", "左", "右"], _oneHandMode, SetHandLayout);
        Row("端末内AI", ["OFF", "ON"], _preferences!.Current.LocalZenz ? 1 : 0, mode =>
        {
            try { _preferences.Save(_preferences.Current with { LocalZenz = mode == 1 }); }
            catch (System.IO.IOException) { SettingsSaveError(); return; }
            FinishInputComposition();
            ConfigureInput(CurrentInputEditorInfo, restarting: true);
            BuildKeyRows(); Status();
        });
    }
    private void SettingsSaveError() => Toast.MakeText(this, "設定を保存できません。", ToastLength.Short)!.Show();
    private void ApplyLayoutPreference()
    {
        var mode = ReadLayout();
        if (_layoutMode == mode) return;
        FinishInputComposition();
        _layoutMode = mode;
        _godanEnabled = mode is GodanLayout or Kana12Layout;
        _symbols = false;
        ConfigureInput(CurrentInputEditorInfo, restarting: true);
        ApplyHandLayout();
        if (_keyRows != null) { BuildKeyRows(); Status(); }
    }

    private sealed class LayoutPreferenceListener : Java.Lang.Object, ISharedPreferencesOnSharedPreferenceChangeListener
    {
        private readonly KeyboardService _owner;
        public LayoutPreferenceListener(KeyboardService owner) => _owner = owner;
        public void OnSharedPreferenceChanged(ISharedPreferences? sharedPreferences, string? key)
        {
            if (key == "layout-mode") _owner.OnLayoutPreferenceChanged();
            else if (key is "kana12-english-qwerty" or "kana12-english-tenkey" or "repeat-characters") _owner.OnKeyboardOptionChanged();
        }
    }

    public override void OnFinishInput()
    {
        ++_inputViewGeneration;
        _consumedKeys.Clear();_keyTextEditor=false;
        FinishInputComposition();
        _candidates?.RemoveAllViews(); base.OnFinishInput();
        _candidateSignature = null;
    }
    public override void OnFinishInputView(bool finishingInput)
    {
        ++_inputViewGeneration;
        if (_changingTheme && !finishingInput)
        {
            base.OnFinishInputView(finishingInput);
            return;
        }
        if (finishingInput) DismissClipboardSuggestion();
        FinishInputComposition();
        if (_symbols || _clipboardOpen || _settingsOpen) { _symbols = false; _settingsOpen = false; BuildKeyRows(); }
        Status(); base.OnFinishInputView(finishingInput);
    }
    private void FinishInputComposition()
    {
        CancelTouches();
        // Preserve the exact text and selected conversions already visible in the editor.
        // Finish composing before invalidating old asynchronous UI updates or resetting the session.
        CurrentInputConnection?.FinishComposingText();
        _preeditActive = false; _shownView = null; _shownKatakana = false; _choosingBrackets = false;
        _english = false; _shiftState.Reset(); _predictionPrefix = "";
        Interlocked.Increment(ref _generation);
        _worker?.Post(() => { _session?.Reset(); _session?.SetEnglish(false); });
        _candidateSignature = null;
    }
    public override void OnUpdateSelection(int oldSelStart, int oldSelEnd, int newSelStart, int newSelEnd, int candidatesStart, int candidatesEnd)
    {
        base.OnUpdateSelection(oldSelStart, oldSelEnd, newSelStart, newSelEnd, candidatesStart, candidatesEnd);
        if (EditorComposition.ShouldReset(_preeditActive, newSelStart, newSelEnd, candidatesStart, candidatesEnd))
        {
            CurrentInputConnection?.FinishComposingText();
            _preeditActive = false; _shownView = null; _shownKatakana = false; _choosingBrackets = false;
            Interlocked.Increment(ref _generation);
            _worker?.Post(() => _session?.Reset()); _candidates?.RemoveAllViews();
            CancelTouches(); _candidateSignature = null;
            Status();
        }
        else if (_preeditActive && candidatesStart >= 0 &&
            newSelStart >= candidatesStart && newSelEnd <= candidatesEnd &&
            (newSelStart != candidatesEnd - (_shownView?.CaretBack ?? 0) ||
                newSelEnd != candidatesEnd - (_shownView?.CaretBack ?? 0)))
        {
            var offset = Math.Min(newSelStart, newSelEnd) - candidatesStart;
            Queue(() => _session?.SelectPosition(offset));
        }
        RefreshPunctuation();
    }
    private void Input(char c, bool? punctuation = null)
    {
        var touch = _pendingLetterTouch?.Original.Letter == c ? _pendingLetterTouch : null;
        _pendingLetterTouch = null;
        DismissClipboardSuggestion();
        _predictionPrefix = char.ToLowerInvariant(c) is >= 'a' and <= 'z'
            ? (_predictionPrefix + char.ToLowerInvariant(c))[^Math.Min(_predictionPrefix.Length + 1, 32)..] : "";
        if (_restricted) { CurrentInputConnection?.CommitText(c.ToString(), 1); return; }
        Queue(() =>
        {
            if (punctuation is bool alternate && _session != null)
                c = _session.QueuedPunctuation(c, alternate);
            if (_session?.Character(c, touch) == false)
                ReplayEditorAction(() => CurrentInputConnection?.CommitText(c.ToString(), 1));
        });
    }
    private void InputSpace()
        =>InputSpace(_shiftState.Active);
    private void InputSpace(bool shifted)
    {
        DismissClipboardSuggestion();
        _predictionPrefix = "";
        var p = _preferences!.Current;
        var wide = p.FullWidthSpaceByDefault ? !shifted : shifted && !p.ShiftSpaceHalfWidth;
        if (_restricted) CurrentInputConnection?.CommitText(wide ? "　" : " ", 1);
        else Queue(() =>
        {
            if (_session?.SpaceKey(shifted) == false)
                ReplayEditorAction(() => CurrentInputConnection?.CommitText(wide ? "　" : " ", 1));
        });
    }

    private void Undo()
    {
        DismissClipboardSuggestion();
        if (_restricted) return;
        if (_shownView != null) { Special(0x1B); return; }
        var editor = CurrentInputConnection;
        if (editor == null) return;
        var now = SystemClock.UptimeMillis();
        var meta = (MetaKeyStates)0x3000; // META_CTRL_ON | META_CTRL_LEFT_ON
        editor.SendKeyEvent(new KeyEvent(now, now, KeyEventActions.Down, Keycode.Z, 0, meta));
        editor.SendKeyEvent(new KeyEvent(now, now, KeyEventActions.Up, Keycode.Z, 0, meta));
        Status();
    }

    private void Special(int key)
    {
        var shift = _shiftState.Active;
        Special(key,shift);
    }
    private void Special(int key,bool shift)
    {
        DismissClipboardSuggestion();
        _predictionPrefix = key == 0x08 && _predictionPrefix.Length > 0 ? _predictionPrefix[..^1] : "";
        if (_restricted)
        {
            if (key == 0x08) DeleteBackward(CurrentInputConnection, 1);
            else if (key == 0x0D) Enter();
            else if (key is 0x25 or 0x27) MoveCursor(key == 0x25 ? Keycode.DpadLeft : Keycode.DpadRight);
            return;
        }
        if (key == 0x0D && _choosingBrackets && _symbols) { _symbols = false; BuildKeyRows(); Status(); }
        Queue(() =>
        {
            if (_session?.Key(key, shift: shift) != false) return;
            switch (key)
            {
                case 0x08: ReplayEditorAction(() => DeleteBackward(CurrentInputConnection, 1)); break;
                case 0x0D: ReplayEditorAction(Enter); break;
                case 0x25: ReplayEditorAction(() => MoveCursor(Keycode.DpadLeft)); break;
                case 0x27: ReplayEditorAction(() => MoveCursor(Keycode.DpadRight)); break;
            }
        });
    }

    private static void DeleteBackward(IInputConnection? editor, int count)
    {
        if (editor == null) return;
        var selected = editor.GetSelectedText(GetTextFlags.None);
        if (selected != null && selected.ToString()?.Length > 0)
        {
            editor.CommitText("", 1);
            return;
        }
        editor.DeleteSurroundingTextInCodePoints(count, 0);
    }
    private void Queue(Action action)
    {
        if (!_ready) return;
        var inputTime = System.Environment.TickCount64;
        var inputRevision = Interlocked.Increment(ref _inputRevision);
        var displayedText = _shownView?.Text;
        var displayedRaw = _shownRawInput;
        var contextBefore = _readOnlyFeaturesAllowed && !_restricted ? CurrentInputConnection?.GetTextBeforeCursor(128, (GetTextFlags)0) : null;
        // Androidのキャレット前には未確定文字も含まれる。Coreには確定済みの文脈を渡す。
        var contextAfter = _readOnlyFeaturesAllowed && !_restricted ? CurrentInputConnection?.GetTextAfterCursor(64, (GetTextFlags)0) : null;
        if (_preeditActive && displayedText is not null)
        {
            var back = Math.Clamp(_shownView?.CaretBack ?? 0, 0, displayedText.Length);
            contextBefore = AndroidInputSession.ContextBeforeComposition(contextBefore, displayedText[..^back]);
            if (back > 0 && contextAfter?.StartsWith(displayedText[^back..], StringComparison.Ordinal) == true)
                contextAfter = contextAfter[back..];
        }
        var generation = Volatile.Read(ref _generation);
        var preferences = _preferences!.Current;
        _worker!.Post(() =>
        {
            if (generation != Volatile.Read(ref _generation)) return;
            _jobGeneration = generation;
            _jobInputRevision = inputRevision;
            _activePreferences = preferences;
            _session?.SetPreferences(preferences);
            _contextBefore = contextBefore; _contextAfter = contextAfter;
            _session?.SetInputEvent(inputTime, displayedText, displayedRaw);
            _editorUpdates = [];
            try { action(); }
            finally
            {
                _session?.SetInputEvent(null);
                ScheduleZenzPoll();
                var updates = _editorUpdates.ToArray();
                _editorUpdates = null;
                if (updates.Length > 0) _main!.Post(() =>
                {
                    if (generation != Volatile.Read(ref _generation)) return;
                    var editor = CurrentInputConnection;
                    if (editor == null) return;
                    editor.BeginBatchEdit();
                    try
                    {
                        foreach (var update in updates) update();
                        // A new composition can emit Hide followed by Show in the same edit.
                        if (string.IsNullOrEmpty(_shownView?.Text)) _predictionPrefix = "";
                    }
                    finally { editor.EndBatchEdit(); }
                });
            }
        });
    }
    private void PostEditorUpdate(Action update)
    {
        if (_editorUpdates is { } updates) updates.Add(update);
        else _main!.Post(update);
    }
    private void ReplayEditorAction(Action action)
    {
        var generation = _jobGeneration;
        PostEditorUpdate(() =>
        {
            if (generation == Volatile.Read(ref _generation)) action();
        });
    }
    private ImeField CoreField()
    {
        var inputType = (int)(CurrentInputEditorInfo?.InputType ?? InputTypes.Null);
        var inputClass = inputType & (int)InputTypes.MaskClass;
        var variation = inputType & (int)InputTypes.MaskVariation;
        var traits = new List<ImeTrait>();
        if (variation is (int)InputTypes.TextVariationPassword or (int)InputTypes.TextVariationVisiblePassword or (int)InputTypes.TextVariationWebPassword)
            traits.Add(ImeTrait.Password);
        else if (variation == (int)InputTypes.TextVariationEmailAddress) traits.Add(ImeTrait.Email);
        else if (inputClass is (int)InputTypes.ClassNumber or (int)InputTypes.ClassPhone or (int)InputTypes.ClassDatetime) traits.Add(ImeTrait.Numeric);
        if (_godanEnabled || !_activePreferences.LearningEnabled || !_readOnlyFeaturesAllowed) traits.Add(ImeTrait.Private);
        return new ImeField
        {
            Before = _contextBefore,
            After = _contextAfter,
            Composing = _preeditActive,
            ShowTypingCandidates = _activePreferences.ShowCandidatesWhileTyping,
            App = CurrentInputEditorInfo?.PackageName,
            Traits = traits,
            CanRemove = true,
        };
    }
    private void OutputCore(IReadOnlyList<TextEdit> commits, CompositionView? view)
    {
        var generation = _jobGeneration;
        var inputRevision = _jobInputRevision;
        var raw = _session?.RawInput;
        var katakana = _session?.Katakana == true;
        var choosingBrackets = _session?.ChoosingBrackets == true;
        PostEditorUpdate(() =>
        {
            if (generation != Volatile.Read(ref _generation)) return;
            // 次の打鍵がすでに待っていても、確定した文字は捨てない。
            // 句読点キーが切り替わる打鍵では、次の操作待ちでも本文とキー表示を同時に更新する。
            if (commits.Count == 0 && inputRevision != Volatile.Read(ref _inputRevision) &&
                (view == null || AndroidInputSession.PredictPunctuation(view.Text, _english) == _punctuationInput)) return;
            var editor = CurrentInputConnection;
            if (editor == null) return;
            editor.BeginBatchEdit();
            try
            {
                foreach (var edit in commits)
                {
                    var text = edit.Text;
                    if (edit.DeleteBefore > 0 &&
                        (editor.GetTextBeforeCursor(edit.DeleteBefore, (GetTextFlags)0) != edit.Expect ||
                            !editor.DeleteSurroundingText(edit.DeleteBefore, 0)))
                        text = edit.Current ?? edit.Text;
                    editor.CommitText(text, 1);
                    RepositionEditorCaret(editor, edit.CaretBack);
                }
                if (view is { } composing)
                {
                    editor.SetComposingText(composing.Text, 1);
                    _preeditActive = true;
                    _shownRawInput = raw;
                    RepositionEditorCaret(editor, composing.CaretBack);
                }
                else if (_preeditActive)
                {
                    editor.SetComposingText("", 1);
                    editor.FinishComposingText();
                    _preeditActive = false;
                    _shownRawInput = null;
                }
                _shownView = view;
                _shownKatakana = katakana;
                _choosingBrackets = choosingBrackets;
            }
            finally { editor.EndBatchEdit(); }
            Status();
        });
    }
    private void Output(int operation, string text, CompositionView? view)
    {
        var generation = _jobGeneration;
        var inputRevision = _jobInputRevision;
        var raw = _session?.RawInput;
#if TYPING_TIMING_DIAGNOSTICS
        var reviewUpdate = _jobIsZenzPoll;
#endif
        var katakana = _session?.Katakana == true;
        var choosingBrackets = _session?.ChoosingBrackets == true;
        PostEditorUpdate(() =>
        {
            if (generation != Volatile.Read(ref _generation)) return;
            if (operation is 0 or 8 && inputRevision != Volatile.Read(ref _inputRevision)) return;
            var editor = CurrentInputConnection; if (editor == null) return;
            if (operation == 8)
            {
                if (!_preeditActive || _shownView is not { Converting: true } shown || view is null ||
                    shown.Text != text || shown.SelectedClause != view.SelectedClause) return;
                _shownView = view; Status(); return;
            }
            if (operation == 0) { editor.SetComposingText(text, 1); _preeditActive = true; _shownRawInput = raw; }
            else if (operation == 1) {
                editor.CommitText(text, 1); _preeditActive = false; }
            else if (operation == 2)
            {
                if (_preeditActive) editor.SetComposingText("", 1);
                editor.FinishComposingText(); _preeditActive = false;
            }
            else if (operation == 3) DeleteBackward(editor, int.Parse(text));
            else if (operation == 4) Enter();
            else if (operation == 7) { editor.CommitText(text, 1); _preeditActive = false; MoveCursor(Keycode.DpadLeft); }
            else if (operation is 5 or 6) MoveCursor(operation == 5 ? Keycode.DpadLeft : Keycode.DpadRight);
            var previousView = _shownView;
#if TYPING_TIMING_DIAGNOSTICS
            if (operation == 0 && reviewUpdate && _adaptiveAllowed && _preferences?.Current.LearningEnabled == true)
            {
                var displayed = new TypingTimingEvent(TypingTimingKind.ReviewDisplayed, System.Environment.TickCount64,
                    Status: previousView?.Text == text ? 0 : 1);
                _worker?.Post(() => _typingTiming?.Record(displayed));
            }
#endif
            if (operation is 1 or 2 or 7) _shownRawInput = null;
            if (operation is 1 or 7) _predictionPrefix = "";
            if (operation is 1 or 2 or 7 || previousView?.SelectedClause != view?.SelectedClause ||
                previousView?.Text != view?.Text || previousView?.Candidates.Count is not > 0)
                _candidateScroll?.ScrollTo(0, 0);
            _shownView = view; _shownKatakana = katakana; _choosingBrackets = choosingBrackets;
            if (_clipboardOpen && view is { Candidates.Count: > 0 }) BuildKeyRows();
            Status();
        });
    }
    private void RenderCandidates()
    {
        var view = _shownView;
        var showClipboard = _clipboardAllowed && !_clipboardOpen && string.IsNullOrEmpty(view?.Text);
        var suggestion = showClipboard && _clipboardHistory.Items.Contains(_clipboardSuggestion.Text ?? "")
            ? _clipboardSuggestion.Text : null;
        var image = showClipboard && _clipboardSuggestion.HasImage ? _clipboardImage : null;
        var signature = view is { Candidates.Count: > 0 }
                ? "c:" + string.Join('\0', view.Candidates) + "\u0001" + view.SelectedIndex
                : "p:" + suggestion;
        signature += "\u0002" + view?.Typed + "\u0003" + view?.TypingConversionStart + "\0" + string.Join('\0', view?.Predictions ?? []);
        // zenzの適用でTextだけが変わると、候補ボタンが古いviewを保持したままでタップが無視される。
        signature += "\u0004" + view?.Text + "\u0005" + view?.SelectedClause + "\u0006" + view?.Converting
            + "\u0007" + (_session?.LastAiCorrection is not null)
            + "\u0008" + (image is null ? "" : _clipboardSuggestion.LastTimestamp.ToString());
        if (_candidateSignature == signature) return;
        _candidateSignature = signature;
        _candidates?.RemoveAllViews();
        if (!string.IsNullOrEmpty(view?.Typed) && _candidates != null)
        {
            var typed = new TextView(this) { Text = view.Typed, TextSize = 13, ContentDescription = view.Typed };
            typed.SetTextColor(MobileStyle.Muted); typed.Gravity = GravityFlags.Center;
            typed.SetPadding(Dp(8), 0, Dp(8), 0); _candidates.AddView(typed, new LinearLayout.LayoutParams(-2, Dp(42)));
        }
        if (view is { Candidates.Count: > 0 } && _candidates != null)
            for (var i = 0; i < view.Candidates.Count; i++)
            {
                var index = i;
                var candidateText = view.Candidates[index];
                var button = CreateCandidateButton(candidateText, "候補 " + index);
                button.SetTypeface(null, index == view.SelectedIndex ? TypefaceStyle.Bold : TypefaceStyle.Normal);
                button.Click += (_, _) =>
                {
                    _shiftState.Consume(); Status(); Queue(() => _session?.SelectCandidateText(candidateText, view.Text, view.SelectedClause));
                };
                _candidates.AddView(button, new LinearLayout.LayoutParams(-2, Dp(42)));
            }
        if (view is { Predictions.Count: > 0 } && _candidates != null)
            for (var i = 0; i < view.Predictions.Count; i++)
            {
                // Coreの候補番号は維持し、文節の変換候補を先に表示する。
                var start = view.TypingConversionStart;
                var index = start < 0 ? i : (start + i) % view.Predictions.Count;
                var converting = start >= 0 && index >= start;
                var candidateText = view.Predictions[index];
                var predicted = CreateCandidateButton(candidateText, (converting ? "候補 " : "予測候補 ") + i);
                if (converting)
                    predicted.SetTypeface(null, index == start ? TypefaceStyle.Bold : TypefaceStyle.Normal);
                predicted.Click += (_,_) =>
                {
                    if (converting) { _shiftState.Consume(); Status(); }
                    Queue(() => _session?.SelectPrediction(index, candidateText, view.Text));
                };
                if (!converting)
                    predicted.LongClick += (_,e) => { Queue(() => _session?.ForgetPrediction(index, candidateText, view.Text)); e.Handled = true; };
                _candidates.AddView(predicted, new LinearLayout.LayoutParams(-2, Dp(42)));
            }
        if (image != null && _candidates != null)
            _candidates.AddView(CreateClipboardImageButton(image), new LinearLayout.LayoutParams(Dp(72), Dp(42)));
        if (suggestion != null && _candidates != null)
        {
            var generation = Volatile.Read(ref _generation);
            var button = new Button(this) { Text = suggestion, TextSize = 17,
                ContentDescription = "コピーしたテキストを貼り付け" };
            MobileStyle.KeyboardKey(button);
            button.SetSingleLine(true);
            button.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            button.SetMaxWidth(Dp(240));
            button.SetPadding(Dp(12), 0, Dp(12), 0);
            button.Click += (_, _) =>
            {
                if (generation == Volatile.Read(ref _generation)) PasteClipboard(suggestion);
            };
            _candidates.AddView(button, new LinearLayout.LayoutParams(-2, Dp(42)));
        }
    }
    private Button CreateCandidateButton(string text, string description)
    {
        var button = new Button(this) { Text = text, TextSize = 17, ContentDescription = description };
        MobileStyle.KeyboardKey(button);
        button.SetSingleLine(true);
        var length = new System.Globalization.StringInfo(text).LengthInTextElements;
        var padding = Dp(Math.Clamp(18 - 2 * length, 6, 16));
        button.SetMinimumWidth(Dp(48));
        button.SetPadding(padding, 0, padding, 0);
        return button;
    }
    private void ShowCharacterModes()
    {
        if (_mode == null || _restricted) return;
        var popup = new PopupMenu(this, _mode);
        var commands = new (string Title, int Key)[] { ("ひらがな", 0x75), ("カタカナ", 0x76), ("半角カタカナ", 0x77), ("全角英数字", 0x78), ("半角英数字", 0x79) };
        for (var i = 0; i < commands.Length; i++) popup.Menu!.Add(0, i, i, commands[i].Title);
        popup.MenuItemClick += (_,e) =>
        {
            var key = commands[e.Item!.ItemId].Key;
            Queue(() => _session?.Key(key));
        };
        popup.Show();
    }
    private void ShowExtraSymbols()
    {
        if (_mode == null || _restricted) return;
        var popup = new PopupMenu(this, _mode);
        var symbols = KeyboardSymbols.Extra;
        for (var i = 0; i < symbols.Length; i++) popup.Menu!.Add(0, i, i, symbols[i]);
        popup.MenuItemClick += (_,e) => Input(symbols[e.Item!.ItemId][0]);
        popup.Show();
    }
    private string? ReadClipboardCandidate()
    {
        if (_restricted || !_readOnlyFeaturesAllowed) return null;
        var clip = ((global::Android.Content.ClipboardManager?)GetSystemService(ClipboardService))?.PrimaryClip;
        if (clip?.Description?.Extras?.GetBoolean("android.content.extra.IS_SENSITIVE", false) == true) return null;
        if (clip == null) return null;
        for (var i = 0; i < clip.ItemCount; i++)
        {
            var item = clip.GetItemAt(i);
            if (item?.Uri == null && item?.Intent == null && item?.Text is { Length: > 0 and <= 10000 } text) return text;
        }
        return null;
    }

    private void InputSymbol(string symbol)
    {
        if(symbol is "()" or "「」") BeginBrackets(symbol);
        else Input(symbol[0]);
    }
    private void DismissClipboardSuggestion()
    {
        _clipboardSuggestion.Dismiss();
        _clipboardImage = null;
    }

    private void RefreshClipboardSuggestion(bool offer = false)
    {
        if (!offer) DismissClipboardSuggestion();
        var manager = (global::Android.Content.ClipboardManager?)GetSystemService(ClipboardService);
        var clip = manager?.PrimaryClip;
        if (clip?.Description is not { } description) { DismissClipboardSuggestion(); return; }
        var timestamp = description.Timestamp;
        var eligible = _clipboardAllowed &&
            description.Extras?.GetBoolean("android.content.extra.IS_SENSITIVE", false) != true;
        string? suggestion = null;
        if (eligible)
        for (var i = 0; i < clip.ItemCount; i++)
        {
            var item = clip.GetItemAt(i);
            if (item?.Uri != null || item?.Intent != null) continue;
            var text = item?.Text;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 10000) continue;
            _clipboardHistory.Add(text);
            suggestion ??= text;
        }
        if (offer)
        {
            var image = eligible ? ClipboardImage.From(clip) : null;
            _clipboardImage = image?.IsAcceptedBy(CurrentInputEditorInfo) == true ? image : null;
            _clipboardSuggestion.Open(timestamp, suggestion, hasImage: _clipboardImage != null);
            if (!_clipboardSuggestion.HasImage) _clipboardImage = null;
            _clipboardOfferPreferences?.Edit()?.PutLong("last-copy", _clipboardSuggestion.LastTimestamp)?.Apply();
        }
    }
    private void ShowClipboard()
    {
        if (!_clipboardAllowed || _keyRows == null) return;
        CancelTouches();
        RefreshClipboardSuggestion();
        _settingsOpen = false;
        _clipboardOpen = true; _keyRows.RemoveAllViews(); _letters.Clear(); _shift = null;
        var toolbar = new LinearLayout(this) { BaselineAligned = false };
        AddKey(toolbar, "全消去", () => { _clipboardHistory.Clear(); RenderClipboardItems(); }, height: 42, description: "クリップボード履歴を全消去");
        _keyRows.AddView(toolbar);
        RenderClipboardItems();
        Status();
    }
    private void RenderClipboardItems()
    {
        if(_keyRows == null) return;
        while(_keyRows.ChildCount>1) _keyRows.RemoveViewAt(1);
        var scroll = new ScrollView(this); var list = new LinearLayout(this) { Orientation = Orientation.Vertical }; scroll.AddView(list);
        var manager = (global::Android.Content.ClipboardManager?)GetSystemService(ClipboardService);
        if (ClipboardImage.From(manager?.PrimaryClip) is { } image)
        {
            if (image.IsAcceptedBy(CurrentInputEditorInfo))
                list.AddView(CreateClipboardImageButton(image), new LinearLayout.LayoutParams(Dp(128), Dp(88)));
            else
                list.AddView(new TextView(this) { Text = "この入力欄は写真の貼り付けに対応していません", TextSize = 15 });
        }
        foreach(var text in _clipboardHistory.Items)
        {
            var button = new Button(this) { Text = text, TextSize = 15, ContentDescription = "クリップボード項目" };
            MobileStyle.KeyboardKey(button); button.SetMaxLines(3); button.SetPadding(Dp(12),Dp(4),Dp(12),Dp(4));
            button.Click += (_,_) => PasteClipboard(text); list.AddView(button,new LinearLayout.LayoutParams(-1,-2));
        }
        if(list.ChildCount==0) list.AddView(new TextView(this) { Text = "コピーしたテキストはありません。", TextSize = 15 });
        _keyRows.AddView(scroll,new LinearLayout.LayoutParams(-1,Dp(174)));
    }
    private ImageButton CreateClipboardImageButton(ClipboardImage image)
    {
        var background = new GradientDrawable();
        background.SetColor(MobileStyle.KeyBackground);
        background.SetStroke(1, MobileStyle.KeyStroke);
        var button = new ImageButton(this)
        {
            Background = background,
            ContentDescription = "コピーした写真を貼り付け",
        };
        button.SetPadding(Dp(4), Dp(4), Dp(4), Dp(4));
        button.SetScaleType(ImageView.ScaleType.FitCenter);
        button.SetImageResource(global::Android.Resource.Drawable.IcMenuGallery);
        var generation = Volatile.Read(ref _generation);
        button.Click += (_, _) =>
        {
            if (generation != Volatile.Read(ref _generation)) return;
            _ = PasteClipboardImage(image);
        };
        _ = LoadClipboardImagePreview(button, image, generation);
        return button;
    }

    private async Task LoadClipboardImagePreview(ImageButton button, ClipboardImage image, int generation)
    {
        Bitmap? thumbnail;
        var size = Dp(128);
        try { thumbnail = await Task.Run(() => image.Preview(this, size)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException or Java.IO.IOException)
        {
            return;
        }
        if (thumbnail is null) return;
        if (_main?.Post(() =>
        {
            if (generation == Volatile.Read(ref _generation) && button.Parent != null)
                button.SetImageBitmap(thumbnail);
            else
                thumbnail.Dispose();
        }) != true) thumbnail.Dispose();
    }

    private async Task PasteClipboardImage(ClipboardImage image)
    {
        var generation = Volatile.Read(ref _generation);
        if (!_clipboardAllowed || CurrentInputEditorInfo is not { } editor || !image.IsAcceptedBy(editor)) return;
        DismissClipboardSuggestion();
        Status();
        InputContentInfo? content;
        try { content = await Task.Run(() => image.Prepare(this, editor)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException or Java.IO.IOException)
        {
            content = null;
        }
        _main?.Post(() =>
        {
            if (generation != Volatile.Read(ref _generation) || !_clipboardAllowed) return;
            if (content is null)
            {
                Toast.MakeText(this, "写真を貼り付けられませんでした。", ToastLength.Short)?.Show();
                return;
            }
            BuildKeyRows();
            Status();
            void CommitImage()
            {
                if (generation != Volatile.Read(ref _generation) || !_clipboardAllowed) return;
                if (CurrentInputConnection?.CommitContent(content, InputContentFlags.GrantReadUriPermission, null) != true)
                    Toast.MakeText(this, "この入力欄に写真を貼り付けられませんでした。", ToastLength.Short)?.Show();
            }

            // Coreの起動中は未確定入力がなく、写真は入力欄へ直接渡せる。
            if (!_ready)
            {
                CommitImage();
                return;
            }
            Queue(() =>
            {
                _session?.Commit();
                PostEditorUpdate(CommitImage);
            });
        });
    }

    private void PasteClipboard(string text)
    {
        DismissClipboardSuggestion();
        if (!_clipboardHistory.Items.Contains(text)) { RenderClipboardItems(); return; }
        var generation = Volatile.Read(ref _generation);
        BuildKeyRows(); Status();
        if(!_clipboardAllowed) return;
        Queue(()=>
        {
            _session?.Commit();
            _main!.Post(()=> { if(generation == Volatile.Read(ref _generation)) CurrentInputConnection?.CommitText(text,1); });
        });
    }
    private void BeginBrackets(string pair)
    {
        if (_restricted) { CurrentInputConnection?.CommitText(pair, 1); MoveCursor(Keycode.DpadLeft); return; }
        Queue(() => _session?.BeginBracketConversion(pair));
    }
    private void MoveCursor(Keycode code)
    {
        var editor = CurrentInputConnection;
        if (editor == null) return;
        var extracted = editor.GetExtractedText(new ExtractedTextRequest(), (GetTextFlags)0);
        if (extracted?.Text != null && extracted.SelectionStart >= 0 && extracted.SelectionEnd >= 0)
        {
            var target = CursorMovement.Target(extracted.Text.ToString(), extracted.SelectionStart, extracted.SelectionEnd, code == Keycode.DpadLeft) + extracted.StartOffset;
            if (editor.SetSelection(target, target)) return;
        }
        using var down = new global::Android.Views.KeyEvent(KeyEventActions.Down, code);
        using var up = new global::Android.Views.KeyEvent(KeyEventActions.Up, code);
        editor.SendKeyEvent(down); editor.SendKeyEvent(up);
    }
    private static void RepositionEditorCaret(IInputConnection editor, int back)
    {
        if (back <= 0) return;
        var extracted = editor.GetExtractedText(new ExtractedTextRequest(), (GetTextFlags)0);
        if (extracted is not null && extracted.SelectionEnd >= back)
        {
            var target = extracted.StartOffset + extracted.SelectionEnd - back;
            editor.SetSelection(target, target);
        }
    }
    private void Enter() { if (!SendDefaultEditorAction(true)) CurrentInputConnection?.CommitText("\n", 1); }
    private void HideKeyboard()
    {
        FinishInputComposition(); Status();
        RequestHideSelf((HideSoftInputFlags)0);
    }
    private void RefreshPunctuation()
    {
        if (_punctuation == null) return;
        if (_restricted || _english)
        {
            _punctuationInput = ','; _punctuationAlternate = '.'; _punctuation.Text = ",";
            _punctuation.ContentDescription = "句読点、カンマ、上フリックでピリオド";
            if (_punctuationHint != null) _punctuationHint.Text = ".";
            return;
        }
        var text = _shownView?.Text;
        if (string.IsNullOrEmpty(text)) text = CurrentInputConnection?.GetTextBeforeCursor(128, (GetTextFlags)0);
        _punctuationInput = AndroidInputSession.PredictPunctuation(text, false);
        var preferences = _preferences!.Current;
        _punctuation.Text = _punctuationInput == '.' ? preferences.Period : preferences.Comma;
        _punctuation.ContentDescription = $"句読点、{_punctuation.Text}、上フリックで{(_punctuationInput == '.' ? preferences.Comma : preferences.Period)}";
        _punctuationAlternate = _punctuationInput == '.' ? ',' : '.';
        if (_punctuationHint != null) _punctuationHint.Text = _punctuationInput == '.' ? preferences.Comma : preferences.Period;
    }
    private void Status()
    {
        RenderCandidates();
        var hasCandidates = _shownView is { Candidates.Count: > 0 } or { HasTypingConversionCandidates: true };
        var toolbarVisibility = hasCandidates ? ViewStates.Gone : ViewStates.Visible;
        if (_hide != null) _hide.Visibility = toolbarVisibility;
        if (_settingsButton != null)
        {
            _settingsButton.Text = _settingsOpen ? "↩" : "⚙";
            _settingsButton.ContentDescription = _settingsOpen ? "設定からキーボードに戻る" : "キーボードの簡易設定";
        }
        if (_oneHandButton != null) _oneHandButton.Visibility = toolbarVisibility;
        RefreshPunctuation();
        if (_clipboardButton != null)
        {
            _clipboardButton.Text = _clipboardOpen ? "×" : "▤";
            _clipboardButton.ContentDescription = _clipboardOpen ? "クリップボードを閉じる" : "クリップボードを開く";
            _clipboardButton.Enabled = _clipboardAllowed;
            _clipboardButton.Visibility = _clipboardAllowed ? toolbarVisibility : ViewStates.Gone;
        }
        if (_zenzReject != null)
            _zenzReject.Visibility = !_restricted && _session?.LastAiCorrection is not null
                ? ViewStates.Visible : ViewStates.Gone;
        if (_mode != null)
        {
            var pending = !_restricted && !_english && !_choosingBrackets && !string.IsNullOrEmpty(_shownView?.Text);
            if (_layoutMode == GodanLayout && _numberRows == null)
            {
                _mode.Text = _english ? "日本語" : "英語";
                _mode.ContentDescription = _english ? "日本語入力に切り替える" : "英語入力に切り替える";
                _mode.ContentDescription += "、上フリックで文字種を選ぶ";
                _mode.SetTypeface(null, _english ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            }
            else
            {
                _mode.Text = pending ? (_shownKatakana ? "自動" : "カナ") : _restricted || _english ? "英語" : "自動";
                _mode.ContentDescription = pending ? (_shownKatakana ? "日英自動判別に戻る" : "未確定文字をカタカナにする") : _english ? "日英自動判別に戻る" : "英語専用モードに切り替える";
                _mode.ContentDescription += "、上フリックで文字種を選ぶ";
            }
            _mode.Enabled = _ready && !_restricted;
        }
        foreach (var (key, letter) in _letters) key.Text = (_shiftState.Active ? char.ToUpperInvariant(letter) : letter).ToString();
        if (_shift != null)
        {
            _shift.Text = "";
            _shift.ContentDescription = _shiftState.Locked ? "大文字固定を解除" : _shiftState.Active ? "Shiftオン、次の1文字を大文字" : "Shift、2回押すと大文字固定";
            if (_shiftIcon == null)
            {
                _shiftIcon = new ShiftStateDrawable(Dp(24), MobileStyle.Dark ? MobileStyle.Ink : Color.Black);
                _shift.Background = new LayerDrawable([_shift.Background!, _shiftIcon]);
            }
            _shiftIcon.Show(_shiftState.Active, _shiftState.Locked);
        }
    }
    public override void OnDestroy()
    {
        _worker?.Post(() => _session?.Reset());
        if (_layoutListener != null) _layoutPreferences?.UnregisterOnSharedPreferenceChangeListener(_layoutListener);
        _layoutListener = null;
        CancelTouches();
#if TYPING_TIMING_DIAGNOSTICS
        _typingTiming?.Dispose();
#endif
        Interlocked.Increment(ref _generation); _worker?.Post(() => _session?.Dispose()); _thread?.QuitSafely(); base.OnDestroy();
    }

    private void ScheduleZenzPoll() { }
    private void CancelTouches() { foreach (var touch in _touches) touch.Cancel(); foreach (var touch in _flickTouches) touch.Cancel(); _predictionPrefix = ""; _pendingLetterTouch = null; }
    private void CaptureLetterTouch(View source, MotionEvent e)
    {
        _pendingLetterTouch = null;
        if (e.ActionMasked != MotionEventActions.Down) return;
        if (!_adaptiveAllowed || _restricted || _symbols || _numberRows != null || _choosingBrackets ||
            _english || _shiftState.Active || _nextKeyPrediction == null || _preferences?.Current.LearningEnabled != true) return;
        var location = new int[2]; source.GetLocationOnScreen(location);
        var x = location[0] + e.GetX(); var y = location[1] + e.GetY();
        var keys = _letters.Select(item =>
        {
            var at = new int[2]; item.Key.GetLocationOnScreen(at);
            return new TouchKey(item.Letter, at[0], at[1], item.Key.Width, item.Key.Height);
        }).ToArray();
        _pendingLetterTouch = AdaptiveKeyTarget.Capture(keys, x, y, c => _nextKeyPrediction.Probability(_predictionPrefix, c));
    }

    // GODAN のフリック。押した方向をキーの表示に反映し、離した方向の文字を入力する。
    private sealed class FlickTouch : Java.Lang.Object, View.IOnTouchListener
    {
        private readonly GodanKey _key;
        private readonly Action<GodanDirection> _input;
        private readonly KeyPressOrder _order;
        private readonly int _slop;
        private readonly Action _reset;
        private readonly bool _fallbackToTap;
        private readonly SymbolPress _press;
        private readonly Action<GodanDirection?>? _directionChanged;
        private readonly Action? _pressStarted;
        private View? _view;
        private GodanDirection? _direction;
        private float _downX, _downY;
        private bool _tracking;

        public FlickTouch(GodanKey key, Action<GodanDirection> input, KeyPressOrder order, int slop, Action reset, bool fallbackToTap = false, Action<GodanDirection?>? directionChanged = null, Action? pressStarted = null)
        {
            _key = key; _input = input; _order = order; _slop = slop; _reset = reset; _fallbackToTap = fallbackToTap;
            _press = new SymbolPress(Complete, () => { }, order, longPressEnabled: false);
            _directionChanged = directionChanged;
            _pressStarted = pressStarted;
        }

        private void Complete()
        {
            var direction = _direction ?? GodanDirection.Tap;
            var action = _key.Action(direction);
            _tracking = false; _direction = null;
            if (_view != null) _view.Pressed = false;
            _view = null; _reset();
            if (action != null || _fallbackToTap) _input(action != null ? direction : GodanDirection.Tap);
        }

        public bool OnTouch(View? view, MotionEvent? e)
        {
            if (view == null || e == null) return false;
            if (e.ActionMasked == MotionEventActions.Down)
            {
                _order.BeforePress();
                Cancel();
                _view = view; _tracking = true; _downX = e.GetX(); _downY = e.GetY(); _direction = null;
                _press.Down();
                view.Pressed = true;
                _pressStarted?.Invoke();
                return true;
            }
            if (!_tracking || view != _view) return true;
            if (e.ActionMasked == MotionEventActions.Move)
            {
                UpdateDirection(view, e.GetX() - _downX, e.GetY() - _downY);
                return true;
            }
            if (e.ActionMasked == MotionEventActions.Up)
            {
                UpdateDirection(view, e.GetX() - _downX, e.GetY() - _downY);
                _press.Up();
                return true;
            }
            if (e.ActionMasked == MotionEventActions.Cancel) { Cancel(); return true; }
            return true;
        }

        private void UpdateDirection(View view, float dx, float dy)
        {
            var direction = GodanKeyboard.FlickDirection(dx, dy, _slop);
            if (direction == _direction) return;
            _direction = direction;
            _directionChanged?.Invoke(direction);
        }

        public void Cancel()
        {
            _press.Cancel();
            _tracking = false; _direction = null;
            if (_view == null) return;
            _view.Pressed = false; _view = null; _reset();
        }
    }


    private sealed class KeyTouch : Java.Lang.Object, View.IOnTouchListener
    {
        private readonly Handler _handler;
        private readonly Action _action;
        private readonly bool _repeats;
        private readonly Java.Lang.Runnable _repeat;
        private readonly SymbolPress? _symbolPress;
        private readonly Java.Lang.Runnable? _longPress;
        private readonly KeyPressOrder _order;
        private readonly int _slop;
        private View? _view;
        private bool _held;
        private readonly int _flickThreshold;
        private float _startX, _startY;
        private readonly Action<View, MotionEvent>? _capture;
        public KeyTouch(Handler handler, Action action, bool repeats, KeyPressOrder order, int slop, Action? longAction = null,
            Action<View, MotionEvent>? capture = null, int flickThreshold = 0, bool longPressEnabled = true, bool repeatTap = false)
        {
            _capture = capture;
            _flickThreshold = flickThreshold;
            _handler = handler; _action = action; _repeats = repeats; _order = order; _slop = slop;
            if (longAction != null)
            {
                _symbolPress = new SymbolPress(action, longAction, order, longPressEnabled, repeatTap);
                _longPress = new Java.Lang.Runnable(() =>
                {
                    if (_symbolPress.Hold()) _handler.PostDelayed(_longPress!, 60);
                });
            }
            else if (repeatTap) _repeats = true;
            _repeat = new Java.Lang.Runnable(() => { if (!_held) return; _action(); _handler.PostDelayed(_repeat!, 60); });
        }
        public bool OnTouch(View? view, MotionEvent? e)
        {
            if (view == null || e == null) return false;
            if (e.ActionMasked == MotionEventActions.Down)
            {
                _order.BeforePress(); Cancel(); _capture?.Invoke(view, e);
            }
            var handled = HandleTouch(view, e);
            if (e.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel) _capture?.Invoke(view, e);
            return handled;
        }
        private bool HandleTouch(View view, MotionEvent e)
        {
            if (e.ActionMasked == MotionEventActions.Down)
            {
                Cancel(); _view = view; _held = true; view.Pressed = true;
                _startX = e.GetX(); _startY = e.GetY();
                if (_symbolPress != null) { _symbolPress.Down(); _handler.PostDelayed(_longPress!,450); }
                else { _order.BeforePress(); _action(); }
                if (_repeats) _handler.PostDelayed(_repeat, 400);
            }
            else if (e.ActionMasked is MotionEventActions.Move or MotionEventActions.Up)
            {
                var upward = _held && _symbolPress?.Move(e.GetX() - _startX, e.GetY() - _startY, _flickThreshold) == true;
                if (e.ActionMasked == MotionEventActions.Up) { _symbolPress?.Up(); Cancel(); }
                else if (!upward && !KeyTouchBounds.Contains(e.GetX(), e.GetY(), view.Width, view.Height, _slop)) Cancel();
            }
            else if (e.ActionMasked == MotionEventActions.Cancel) Cancel();
            return true;
        }
        public void Cancel() { _symbolPress?.Cancel(); if(_longPress != null) _handler.RemoveCallbacks(_longPress); _held = false; _handler.RemoveCallbacks(_repeat); if (_view != null) _view.Pressed = false; _view = null; }
    }

    private sealed class KeyboardInsets : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private WindowInsets? _latest;
        private string? _lastMetrics;
        public WindowInsets OnApplyWindowInsets(View? view, WindowInsets? insets)
        {
            if (view == null || insets == null) throw new ArgumentNullException();
            _latest = insets;
            view.Post(() => Apply(view));
            return insets;
        }
        public void Apply(View view)
        {
            var decor = view.RootView;
            var insets = decor?.RootWindowInsets ?? _latest;
            if (decor == null || insets == null || view.Height == 0 || decor.Height == 0) return;
            var bottom = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? insets.GetInsets(WindowInsets.Type.NavigationBars() | WindowInsets.Type.CaptionBar())!.Bottom
                : insets.SystemWindowInsetBottom;
            var windowAt = new int[2]; var inputAt = new int[2];
            decor.GetLocationOnScreen(windowAt); view.GetLocationOnScreen(inputAt);
            var padding = KeyboardInsetLayout.BottomPadding(bottom, windowAt[1] + decor.Height, inputAt[1] + view.Height);
            var metrics = $"inset={bottom} windowBottom={windowAt[1] + decor.Height} inputBottom={inputAt[1] + view.Height} padding={padding}";
            if (_lastMetrics != metrics) { _lastMetrics = metrics; global::Android.Util.Log.Info("MeltypeInsets", metrics); }
            if (view.PaddingBottom != padding)
                view.SetPadding(view.PaddingLeft, view.PaddingTop, view.PaddingRight, padding);
        }
    }
}
