// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;
using Meltype.Input;
using Meltype.Config;

namespace Meltype.AndroidCore;

// Calls are serialized by the Android service's worker. Operations target the current editor only.
public sealed class AndroidInputSession : ICompositionHost
{
    private readonly CaptureGate _gate = new(() => { });
    private readonly CompositionController _controller;
    private readonly Action<int, string, CompositionView?> _output;
    private static readonly Lazy<CandidateDictionary> BuiltInCandidates = new(() => CandidateDictionary.Load(null));
    private readonly Func<InputPreferences> _preferences;
    private readonly Func<string?>? _clipboard;
    private bool _clipboardReadAllowed, _clipboardRead;
    private string? _clipboardValue;
    private readonly Func<(string? Before, string? After)>? _surrounding;
    private char? _character;
    private readonly TouchInputHistory _touchInput = new();
    private long _time;
    private readonly TypingPause _typingPause = new();
    private readonly bool _pauseReview, _freezeOnCommit;
    private readonly Func<long> _clock;
    private readonly Action<TypingTimingEvent>? _timing;
    private long? _lastTimingInput;
    private long? _inputEventTime;
    private string? _displayedText, _displayedRaw;
    private bool _english;
    public bool English => _english;
    private GodanKey? _kana12CycleKey;
    private int _kana12CycleIndex;
    private long _kana12CycleAt;
    private readonly PersonalTypoLearning? _typoLearning;
    private readonly SemanticConversionLearning? _conversionLearning;
    public GodanCompositionState? GodanState { get; }
    private int _godanEditDepth;
    private readonly GodanCandidateRanking? _godanRanking;
    private bool _godanCandidatesOnly;
    private readonly Func<bool> _canLearnTypos;
    private readonly Func<string, bool> _registeredReading;
    private CancellationTokenSource _typoLearningCancel = new();
    private string? _editedWrong, _commitRaw;
    public Task PendingTypoLearning { get; private set; } = Task.CompletedTask;

    private static readonly string[] SentenceEndings =
        ["です", "ます", "でした", "ました", "ません", "ない", "なかった", "だった", "である", "だ", "と思う", "と思います"];
    public CompositionView? View { get; private set; }
    public bool Katakana { get; private set; }
    public bool ApplyDakuten(bool handakuten) => EditGodan("Dakuten", () => _controller.ApplyDakuten(handakuten));
    public bool ToggleSmallLast() => EditGodan("SmallLarge", _controller.ToggleSmallLast);
    public bool CycleKanaVariant() => EditGodan("CycleKana", _controller.CycleKanaVariant);

    public void ToggleKana()
        => EditGodan("ToggleKana", ToggleKanaCore);
    private void ToggleKanaCore()
    {
        if (_english || ChoosingBrackets || string.IsNullOrEmpty(View?.Text)) return;
        Katakana = !Katakana;
        if (Katakana) Key(0x76);
        else _controller.RestoreAutomaticMode();
    }
    private string[]? _brackets;
    private int _bracketIndex;
    public bool ChoosingBrackets => _brackets != null;
    public void BeginBracketConversion(bool quotes)
    {
        Commit();
        _brackets = quotes ? ["「」", "｢｣", "『』", "【】"] : ["()", "（）", "{}", "｛｝", "[]", "［］"];
        _bracketIndex = quotes ? 0 : _preferences().FullWidthParentheses ? 1 : 0;
        ShowBrackets();
    }
    public void BeginBracketConversion(string pair)
    {
        BeginBracketConversion(pair is "「」" or "｢｣" or "『』" or "【】");
        if (pair == "()") return; // Preserve the existing full-width preference.
        var index = Array.IndexOf(_brackets!, pair);
        if (index < 0) { _brackets = [pair]; index = 0; }
        _bracketIndex = index;
        ShowBrackets();
    }
    private void ShowBrackets()
    {
        View = new CompositionView(_brackets![_bracketIndex], _brackets, _bracketIndex, true, "Space 切替　Enter 確定");
        _output(0, View.Text, View);
    }
    private void CommitBracket()
    {
        var pair = _brackets![_bracketIndex];
        _brackets = null; View = null;
        _output(_preferences().CursorIntoBrackets ? 7 : 1, pair, null);
    }

    public AndroidInputSession(IKanjiConverter converter, Func<string, IReadOnlyList<string>> candidates,
        Action<int, string, CompositionView?> output, Func<InputPreferences>? preferences = null, bool learningAllowed = true,
        AndroidUserDictionary? userDictionary = null, PersonalRomajiTypos? personalTypos = null,
        Func<string?>? clipboard = null, Func<(string? Before, string? After)>? surrounding = null, string? stateDirectory = null,
        IContextEvaluator? contextEvaluator = null, bool coherentRomanReview = false,
        bool reviewAtTypingPause = false, Func<long>? clock = null, Action<TypingTimingEvent>? timing = null,
        bool enableTypoCorrection = true, bool godanInput = false, bool allowReadOnlyFeatures = false, IContextEvaluator? godanEvaluator = null,
        bool kana12Input = false)
    {
        if (godanInput || kana12Input) { learningAllowed = false; contextEvaluator = null; enableTypoCorrection = false; coherentRomanReview = false; }
        GodanState = godanInput || kana12Input ? new() : null;
        _godanRanking = godanInput && godanEvaluator is not null ? new(godanEvaluator) : null;
        _clock = clock ?? (() => Environment.TickCount64);
        _timing = learningAllowed ? timing : null;
        _freezeOnCommit = !godanInput && reviewAtTypingPause;
        _pauseReview = !godanInput && reviewAtTypingPause && contextEvaluator is not null;
        _output = output;
        preferences ??= () => new InputPreferences();
        _preferences = preferences; _clipboard = learningAllowed || allowReadOnlyFeatures ? clipboard : null; _surrounding = surrounding;
        string? StateFile(string file) => learningAllowed && stateDirectory != null ? System.IO.Path.Combine(stateDirectory, file) : null;
        _registeredReading = raw => (userDictionary?.Lookup(new Meltype.Detection.RomajiDetector().ConvertLenient(raw, true)).Count ?? 0) > 0;
        _canLearnTypos = () => contextEvaluator is not null && learningAllowed && preferences().LearningEnabled && preferences().LocalZenz;
        if (learningAllowed && stateDirectory != null && contextEvaluator != null)
            _typoLearning = new PersonalTypoLearning(StateFile("zenz-personal-typos.json")!, contextEvaluator, _canLearnTypos);
        if (learningAllowed && stateDirectory != null && contextEvaluator is IContextScorer scorer)
        {
            _conversionLearning = new SemanticConversionLearning(StateFile("zenz-conversion-preferences.json")!, contextEvaluator, scorer,
                _canLearnTypos, reading => (userDictionary?.Lookup(reading) ?? []).Concat(candidates(reading)).Distinct().ToArray());
            if (converter is AndroidMozcConverter mozc)
            {
                var previousLearningPolicy = mozc.LearningEnabled;
                mozc.LearningEnabled = () => previousLearningPolicy() && !_conversionLearning.Active;
            }
        }
        var languages = new LanguageMemory(StateFile("language-memory.json"));
        var detector = CompositionDetector.CreateDefault();
        if (learningAllowed && preferences().LearningEnabled) detector.Memory = languages;
        var predictor = new Predictor(new PhraseHistory(StateFile("phrase-history.tsv")), userDictionary?.CompositionDictionary, null);
        ClauseBoundaryHistory? clauseBoundaries = StateFile("clause-boundaries.json") is { } boundaryFile ? new(boundaryFile) : null;
        IContextEvaluator? controllerEvaluator = (IContextEvaluator?)_conversionLearning ?? contextEvaluator;
        if (controllerEvaluator is not null && _timing is not null) controllerEvaluator = new TimedContextEvaluator(controllerEvaluator, _timing, _clock);
        _controller = new CompositionController(_gate, detector, converter, this,
            new CompositionOptions { DeleteKanaCharacter = godanInput || kana12Input, KanaInput = () => kana12Input, ContextEvaluator = controllerEvaluator, ConversionLearning = sample => _conversionLearning?.Observe(sample) == true, ContextDebounceMs = 0, ContextOnClauseChange = true, ContextDisplayOnly = true, ContextKanaConversion = true, LearnedRomajiFix = raw => _typoLearning?.Find(raw), ShiftArrowsConvertAutoEnglish = true, FullWidthCommaPeriod = true, Comma = () => preferences().Comma[0],
                TouchRomajiAlternatives = raw => learningAllowed && preferences().LearningEnabled ? _touchInput.Alternatives(raw) : [],
                RuleBasedRomanReview = enableTypoCorrection && contextEvaluator is null, CoherentRomanReview = coherentRomanReview, ReviewAtTypingPause = _pauseReview,
                Period = () => preferences().Period[0], LearningEnabled = () => learningAllowed && preferences().LearningEnabled, LiveConversion = () => true, LiveConversionMinLength = 2,
                Candidates = BuiltInCandidates.Value, ClauseBoundaries = clauseBoundaries,
                Predictor = predictor, Languages = languages,
                Predictions = () => (learningAllowed && preferences().LearningEnabled || allowReadOnlyFeatures) && preferences().Predictions,
                Learning = () => learningAllowed && preferences().LearningEnabled,
                CursorIntoBrackets = () => preferences().CursorIntoBrackets,
                CalculatorCandidates = () => preferences().CalculatorCandidates,
                ConsonantAbbreviations = () => preferences().ConsonantAbbreviations,
                ClipboardCandidates = () => preferences().ClipboardCandidates,
                EnglishNamePredictions = () => preferences().EnglishNamePredictions,
                FullWidthParentheses = () => preferences().FullWidthParentheses,
                SquareBrackets = () => preferences().SquareBrackets,
                FullWidthSlash = () => preferences().FullWidthSlash,
                LaughterAfterKana = () => preferences().LaughterAfterKana,
                EnterCommitsAsShown = () => preferences().EnterCommitsAsShown,
                FunctionKeysAffectSelectedClause = () => preferences().FunctionKeysAffectSelectedClause,
                AlphanumericKeyStartsAsTyped = () => preferences().AlphanumericKeyStartsAsTyped,
                EnglishFirstInput = () => preferences().EnglishFirstInput,
                ContextualLearning = () => preferences().ContextualLearning,
                ShowTypedKeys = () => preferences().ShowTypedKeys,
                UserDictionary = userDictionary?.CompositionDictionary,
                UserDictionaryOverrides = false, LowercaseFinalNCandidates = true,
                PersonalRomajiFix = personalTypos == null ? null : (letters, final) =>
                    learningAllowed && preferences().LearningEnabled &&
                    (userDictionary?.Lookup(new Meltype.Detection.RomajiDetector().ConvertLenient(letters, true)).Count ?? 0) == 0
                        ? personalTypos.Fix(letters, final) : null,
                CorrectTypos = () => enableTypoCorrection && learningAllowed && preferences().LearningEnabled,
                CorrectionCandidates = godanInput ? reading => !_english
                    ? GodanReadingCorrections.DetailedCandidates(reading, candidates, BuiltInCandidates.Value, userDictionary) : [] : null,
                AlphanumericVariantsAtEnd = godanInput,
                MoreCandidates = reading => (userDictionary?.Lookup(reading) ?? []).Concat(candidates(reading)).Distinct().ToArray(), AutoCorrect = () => false });
    }

    public void SetEnglish(bool english)
    {
        if (_english == english) return;
        _touchInput.Clear();
        _editedWrong = null;
        Commit();
        _english = english;
        if (!english && GodanState is not null) _controller.RestoreAutomaticMode();
    }

    public void Character(char character, LetterTouch? touch = null)
        => EditGodan("Character", () => CharacterCore(character, touch));

    private void CharacterCore(char character, LetterTouch? touch)
    {
        _touchInput.Append(_controller.RawInput, character, touch);
        if (ChoosingBrackets)
        {
            if (character == ' ') { Key(0x20); return; }
            CommitBracket();
        }
        if (_english) { CommitText(character.ToString()); return; }
        Key(character switch
    {
        ' ' => 0x20, ',' => 0xBC, '.' => 0xBE, '?' or '/' => 0xBF,
        '-' or '_' => 0xBD, '=' or '+' => 0xBB, '[' or '{' => 0xDB, ']' or '}' => 0xDD,
        '\\' or '|' => 0xDC, ';' or ':' => 0xBA, '\'' or '"' => 0xDE, '`' or '~' => 0xC0,
        '(' => 0x39, ')' => 0x30, '*' => 0x38, '!' => 0x31, '@' => 0x32, '#' => 0x33,
        '$' => 0x34, '%' => 0x35, '^' => 0x36, '&' => 0x37, '<' => 0xBC, '>' => 0xBE,
        '\n' => 0x0D, _ => char.ToUpperInvariant(character)
        }, character);
        if (!_pauseReview && character is ',' or '.' or '!' or '?') _controller.ReviewInputBoundary();
    }

    public void GodanShortcut(string input)
    {
        var (roman, replaceTail) = _english ? (input, 0) : GodanKeyboard.ShortcutInput(input, _controller.PendingInput);
        for (var i = 0; i < replaceTail; i++) Key(0x08);
        foreach (var character in roman) Character(character);
    }

    public void Space(bool fullWidth)
    {
        if (!fullWidth) { Character(' '); return; }
        Commit();
        CommitText("　");
    }

    // Conservative local heuristic, not a grammatical or semantic analysis.
    // Explicit comma/period keys and long-press period remain available.
    public void SentencePunctuation(string? beforeCursor = null) => Character(PunctuationCharacter(beforeCursor));
    public char PunctuationCharacter(string? beforeCursor = null) => PredictPunctuation(View?.Text ?? beforeCursor, _english);
    public static char PredictPunctuation(string? text, bool english)
    {
        var endingText = (text ?? "").TrimEnd('」', '』', '）', ')', ' ', '\t');
        return !english && SentenceEndings.Any(ending => endingText.EndsWith(ending, StringComparison.Ordinal)) ? '.' : ',';
    }

    public void Key(int code, char? character = null, bool shift = false)
        => EditGodan(code == 0x08 ? "Backspace" : $"Key:{code}", () => KeyCore(code, character, shift));

    private void KeyCore(int code, char? character, bool shift)
    {
        if (_freezeOnCommit && !_english && !ChoosingBrackets && code == 0x0D && View is not null)
        {
            _commitRaw = _controller.RawInput;
            if (View.Converting) { RecordTimingAction(TypingTimingKind.Commit); CancelTypingPause(preserveResult: true); _controller.CommitSelectedPrefix(); }
            else CommitShown();
            return;
        }
        if (_pauseReview)
        {
            if (!_english && _preferences().LocalZenz && character is { } letter &&
                (char.IsAsciiLetterOrDigit(letter) || letter is ',' or '.' or '!' or '?'))
            {
                var at = _inputEventTime ?? _clock();
                var interval = _lastTimingInput is { } previous ? Math.Max(0, at - previous) : (long?)null;
                if (_controller.ContextEvaluationPending) _timing?.Invoke(new(TypingTimingKind.Cancel, at, Status: 1));
                _controller.CancelContextReview();
                _typingPause.Record(at);
                _lastTimingInput = _preferences().LearningEnabled ? at : null;
                if (_lastTimingInput is not null) _timing?.Invoke(new(TypingTimingKind.Input, at, IntervalMs: interval, DelayMs: _typingPause.DelayMilliseconds));
            }
            else CancelTypingPause(preserveResult: true);
        }
        if (code is not (0x0D or 0x20) && character is not (>= 'a' and <= 'z') && character is not (',' or '.' or '!' or '?')) _touchInput.Clear();
        _commitRaw = _controller.RawInput;
        if (code == 0x08 && !_english && View is { Converting: false } && _canLearnTypos())
        {
            if (_commitRaw.Length is >= 4 and <= 32 && _commitRaw.All(char.IsAsciiLetterLower)) _editedWrong ??= _commitRaw;
        }
        else if (code is not (0x0D or 0x20) && character is not (>= 'a' and <= 'z'))
            _editedWrong = null;

        if (!_english && !ChoosingBrackets && (code == 0x20 || code == 0x0D && !_preferences().EnterCommitsAsShown) &&
            _controller.TryCommitRomanTypo(code == 0x20 ? " " : "")) return;
        if (!_english && code == 0x20 && !_controller.HasDirectReadingCandidates && _controller.CommitVisibleEnglish(" ")) return;
        if (!_english && code == 0x0D && _preferences().EnterCommitsAsShown && _controller.CommitVisibleEnglish()) return;
        if (ChoosingBrackets)
        {
            if (code is 0x08 or 0x1B) { _brackets = null; Hide(); return; }
            if (code == 0x0D) { CommitBracket(); return; }
            if (code is 0x20 or 0x25 or 0x27)
            { _bracketIndex = (_bracketIndex + (code == 0x25 ? _brackets!.Length - 1 : 1)) % _brackets!.Length; ShowBrackets(); return; }
            CommitBracket();
        }
        if (code is 0x25 or 0x27 && string.IsNullOrEmpty(View?.Text))
        {
            _output(code == 0x25 ? 5 : 6, "", null); return;
        }
        if (!_english && code == 0x0D && View is { Converting: true })
        {
            _controller.CommitSelectedPrefix(); return;
        }
        // The live candidate strip already selects a clause. Preserve that position
        // when entering explicit conversion instead of restarting at an edge.
        if (!_english && code is 0x25 or 0x27 &&
            View is { Converting: false, Clauses: { Count: > 0 } clauses, SelectedClause: >= 0 } live)
        {
            var target = shift ? live.SelectedClause :
                Math.Clamp(live.SelectedClause + (code == 0x25 ? -1 : 1), 0, clauses.Count - 1);
            if (_controller.SelectClauseAt(clauses.Take(target).Sum(c => c.Length)) && !shift) return;
        }
        _character = character;
        if (_english) { Replay(new KeyEvent(code, 0, false, false, false, NextTime())); _character = null; return; }
        // Scope the modifier to this arrow so it cannot affect later characters.
        var holdShift = shift && (code is 0x25 or 0x27 || Meltype.Detection.KanaDetector.IsKanaKey(code));
        if (holdShift) PumpKey(0x10, false);
        _clipboardReadAllowed = code is 0x20 or 0x1C;
        _clipboardRead = false; _clipboardValue = null;
        try
        {
            PumpKey(code, false);
            PumpKey(code, true);
        }
        finally { if (holdShift) PumpKey(0x10, true); _clipboardReadAllowed = false; _clipboardValue = null; }
        _character = null;
    }

    private long NextTime() => _time = Math.Max(_time + 1, Environment.TickCount64);

    private GodanInputSnapshot GodanSnapshot() => new(_controller.RawInput, _controller.InputReading,
        _controller.PendingInput, View?.Converting == true);

    private T EditGodan<T>(string operation, Func<T> edit, GodanStroke? stroke = null)
    {
        if (_godanEditDepth == 0) _godanRanking?.Reset();
        if (GodanState is null || _english || _godanEditDepth > 0) return edit();
        var before = GodanSnapshot();
        _godanEditDepth++;
        T result;
        try { result = edit(); }
        finally { _godanEditDepth--; }
        var after = GodanSnapshot();
        if (after.Raw.Length == 0 && operation != "Backspace") GodanState.Clear();
        else GodanState.Record(operation, stroke, before, after);
        return result;
    }
    private void EditGodan(string operation, Action edit, GodanStroke? stroke = null) =>
        EditGodan<object?>(operation, () => { edit(); return null; }, stroke);

    public void GodanInput(GodanKey key, GodanDirection direction, bool shift = false)
    {
        if (key.Action(direction) is not { } action) return;
        var stroke = new GodanStroke(key.Label, direction, action, shift);
        EditGodan("Stroke", () =>
        {
            switch (action.Kind)
            {
                case GodanActionKind.Punctuation: Character(action.Input == "、" ? ',' : '.'); break;
                case GodanActionKind.Brackets: BeginBracketConversion(action.Input); break;
                case GodanActionKind.SmallLarge: ToggleSmallLast(); break;
                case GodanActionKind.CycleKana: CycleKanaVariant(); break;
                case GodanActionKind.Dakuten: ApplyDakuten(false); break;
                case GodanActionKind.Handakuten: ApplyDakuten(true); break;
                default:
                    GodanShortcut(shift ? action.Input.ToUpperInvariant() : action.Input);
                    break;
            }
        }, stroke);
    }

    /// <summary>12キーかなの 1 打を、かな文字として Core のかな入力経路へ渡す。同じキーの連打はガラケー打ちとしてかなを送る。</summary>
    public void Kana12Input(GodanKey key, GodanDirection direction, bool shift = false)
    {
        if (key.Action(direction) is not { } tapped) return;
        var action = tapped;
        var order = direction == GodanDirection.Tap ? Kana12Keyboard.CycleOrder(key) : null;
        var now = Environment.TickCount64;
        var repeat = order is { Length: > 1 } && ReferenceEquals(_kana12CycleKey, key)
            && now - _kana12CycleAt < 1200 && _kana12CycleIndex + 1 < order.Length;
        if (repeat) action = order![++_kana12CycleIndex];
        else
        {
            _kana12CycleKey = key;
            _kana12CycleIndex = 0;
            _kana12CycleAt = now;
        }
        var stroke = new GodanStroke(key.Label, direction, action, shift);
        EditGodan("Stroke", () =>
        {
            if (repeat) Key(0x08);
            switch (action.Kind)
            {
                case GodanActionKind.Punctuation:
                    if (action.Input.Length == 1) Character(action.Input[0]);
                    break;
                case GodanActionKind.Brackets: BeginBracketConversion(action.Input); break;
                case GodanActionKind.SmallLarge: ToggleSmallLast(); break;
                case GodanActionKind.CycleKana: CycleKanaVariant(); break;
                case GodanActionKind.Dakuten: ApplyDakuten(false); break;
                case GodanActionKind.Handakuten: ApplyDakuten(true); break;
                default:
                    foreach (var kana in action.Input)
                    {
                        if (kana is 'ぁ' or 'ぃ' or 'ぅ' or 'ぇ' or 'ぉ' or 'っ' or 'ゃ' or 'ゅ' or 'ょ' or 'ゎ')
                        {
                            // 小さいかなはShift付きVKコード経由だと通常かなに化けるため、確定して直接入れる。
                            Commit();
                            CommitText(kana.ToString());
                        }
                        else if (Meltype.Detection.KanaDetector.KeyForKana(kana) is { } entry)
                            Key(entry.Vk, null, entry.Shift);
                        else if (char.IsAsciiLetter(kana))
                            Character(shift ? char.ToUpperInvariant(kana) : kana);
                        else
                        {
                            // 数字・記号はVKコード経由だとかな配列の文字に化ける (2→ふ 等) ため、確定して直接入れる。
                            Commit();
                            CommitText(kana.ToString());
                        }
                    }
                    break;
            }
        }, stroke);
    }

    public void SetInputEvent(long? timestamp, string? displayedText = null, string? displayedRaw = null)
    { _inputEventTime = timestamp; _displayedText = displayedText; _displayedRaw = displayedRaw; }
    public string RawInput => _controller.RawInput;
    public bool PollContextEvaluation(long now)
    {
        if (GodanState is not null && !_preferences().LocalZenz) _godanRanking?.Reset();
        if (_typingPause.Take(now) && _preferences().LocalZenz)
        {
            _timing?.Invoke(new(TypingTimingKind.PauseDue, now, DelayMs: _typingPause.DelayMilliseconds,
                IdleMs: _lastTimingInput is { } last ? Math.Max(0, now - last) : null));
            _controller.ReviewTypingPause(now);
        }
        _controller.PollContextEvaluation(now);
        if (_godanRanking?.Poll(now) is not { } preferred) return false;
        _godanCandidatesOnly = true;
        try { return _controller.PrioritizeCandidate(preferred); }
        finally { _godanCandidatesOnly = false; }
    }
    public bool ContextEvaluationPending => _typingPause.Due is not null || _controller.ContextEvaluationPending || _godanRanking?.Pending == true;
    public int? ContextPollDelay(long now) => _controller.ContextEvaluationPending || _godanRanking?.Pending == true ? 8 :
        _typingPause.Due is { } due ? (int)Math.Clamp(due - now, 1, 1000) : null;
    private void CancelTypingPause(bool preserveResult = false)
    {
        if (_typingPause.Due is not null || _controller.ContextEvaluationPending || _godanRanking?.Pending == true)
            _timing?.Invoke(new(TypingTimingKind.Cancel, _inputEventTime ?? _clock()));
        _typingPause.Cancel(); if (_pauseReview) _controller.CancelContextReview(preserveResult);
    }
    private void RecordTimingAction(TypingTimingKind kind)
    {
        if (_lastTimingInput is not { } last) return;
        var at = _inputEventTime ?? _clock();
        _timing?.Invoke(new(kind, at, IdleMs: Math.Max(0, at - last)));
        _lastTimingInput = null;
    }
    private void CommitShown()
    {
        RecordTimingAction(TypingTimingKind.Commit);
        var text = _displayedRaw == _controller.RawInput && _displayedText is not null ? _displayedText : View?.Text;
        // 適用済みのzenz変換の肯定をCommitText内で判定するため、記録を消さずに確定へ進む。
        CancelTypingPause(preserveResult: true);
        if (text is not null) _controller.CommitDisplayed(text);
    }

    private void PumpKey(int code, bool up)
    {
        _gate.OnKey(new KeyEvent(code, 0, false, up, false, NextTime()), e => e.IsDown);
        _controller.Pump();
    }

    public void SpaceKey(bool shift)
    {
        var p = _preferences();
        if (p.FullWidthSpaceByDefault ? !shift : shift && !p.ShiftSpaceHalfWidth) Space(true);
        else if (shift) { Commit(); CommitText(" "); }
        else Character(' ');
    }
    public void SelectPrediction(int index) => EditGodan("SelectPrediction", () => { _touchInput.Clear(); _controller.CommitPredictionAt(index); });
    public void ForgetPrediction(int index) { _touchInput.Clear(); _controller.ForgetPredictionAt(index); }

    /// <summary>zenzが今の表示へ適用した直近の変換変更。候補欄の×ボタンの表示と評価に使う。</summary>
    public ZenzAppliedConversion? LastZenzConversion => _controller.AppliedZenzConversion;

    // ×ボタン: 直前のzenz変換を否定として学習し、表示を適用前の基準へ戻す。
    public void RejectZenzConversion()
    {
        if (_controller.AppliedZenzConversion is not { } applied) return;
        _conversionLearning?.Disprefer(applied.Reading, applied.Text);
        _controller.RejectAppliedZenzConversion();
    }
    public string? ClipboardText
    {
        get
        {
            if (!_clipboardReadAllowed) return null;
            if (!_clipboardRead) { _clipboardValue = _clipboard?.Invoke(); _clipboardRead = true; }
            return _clipboardValue;
        }
    }

    public void SelectPosition(int offset)
        => EditGodan("SelectPosition", () => SelectPositionCore(offset));
    private void SelectPositionCore(int offset)
    {
        RecordTimingAction(TypingTimingKind.Selection);
        CancelTypingPause(preserveResult: true);
        _touchInput.Clear();
        if (!_english && !ChoosingBrackets) _controller.SelectClauseAt(offset);
    }

    public void Select(int index, string? selectedText = null)
        => EditGodan("Select", () => SelectCore(index, selectedText));
    public void SelectCandidateText(string candidate, string expectedText, int expectedClause)
    {
        if (View is not { } view || view.Text != expectedText || view.SelectedClause != expectedClause) return;
        var index = view.Candidates.ToList().IndexOf(candidate);
        if (index >= 0) Select(index);
    }
    private void SelectCore(int index, string? selectedText)
    {
        RecordTimingAction(TypingTimingKind.Selection);
        CancelTypingPause(preserveResult: true);
        _touchInput.Clear();
        _commitRaw = _controller.RawInput;
        if (ChoosingBrackets)
        { if (index >= 0 && index < _brackets!.Length) { _bracketIndex = index; CommitBracket(); } return; }
        if (View is not { } view) return;
        if (selectedText is not null) index = view.Candidates.ToList().IndexOf(selectedText);
        if (index < 0 || index >= view.Candidates.Count) return;
        if (view.Converting) _controller.SelectCandidate(index);
        else
        {
            // ×を押す前に別の候補を選んでも、適用済みのzenz変換の否定として学習する。
            var applied = _controller.AppliedZenzConversion;
            if (!_controller.SelectLiveCandidate(view.SelectedClause, view.Candidates[index], view.Candidates)) return;
            if (applied is { } conversion && conversion.Text != view.Candidates[index])
                _conversionLearning?.Disprefer(conversion.Reading, conversion.Text);
        }
        _controller.CommitSelectedPrefix();
    }
    public void Commit() => EditGodan("Commit", () => { _commitRaw = _controller.RawInput; if (ChoosingBrackets) CommitBracket(); else if (_freezeOnCommit && View is not null) CommitShown(); else if (!_controller.CommitVisibleEnglish()) _controller.CommitPending(); });
    public void Reset() { _godanRanking?.Reset(); GodanState?.Clear(); RecordTimingAction(TypingTimingKind.Reset); _typingPause.Reset(); SetInputEvent(null); _touchInput.Clear(); _typoLearningCancel.Cancel(); _typoLearningCancel.Dispose(); _typoLearningCancel = new(); _editedWrong = _commitRaw = null; _controller.Reset(); _controller.ResetContext(); _gate.Abort(); _brackets = null; Katakana = false; View = null; }
    public void CommitText(string text)
    {
        _godanRanking?.Reset();
        _typingPause.Cancel();
        _touchInput.Clear();
        if (_editedWrong is { } wrong && _commitRaw is { } raw && _canLearnTypos() && _typoLearning != null &&
            !_english && !_registeredReading(wrong) && !_registeredReading(raw) && text.Any(c => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ' or >= '\u3400' and <= '\u9FFF'))
        {
            var context = _surrounding?.Invoke();
            var next = _typoLearning.ObserveAsync(wrong, raw, context?.Before ?? "", context?.After ?? "", _typoLearningCancel.Token);
            PendingTypoLearning = PendingTypoLearning.IsCompleted ? next : Task.WhenAll(PendingTypoLearning, next);
        }
        _editedWrong = null; _commitRaw = null;
        _output(1, text, null);
    }
    public void Show(CompositionView view)
    {
        View = view.Converting || !_preferences().ShowCandidatesWhileTyping ? view : _controller.LiveCandidateView(view);
        _godanRanking?.Update(!_english && _preferences().LocalZenz && view.Converting ? _controller.CandidateRankingRequest : null);
        _output(_godanCandidatesOnly ? 8 : 0, View.Text, View);
    }
    public void Hide() { _godanRanking?.Reset(); Katakana = false; View = null; _output(2, "", null); }
    public void DeleteBackward(int count) => _output(3, count.ToString(), null);
    public void Replay(KeyEvent e)
    {
        if (e.IsUp) return;
        if (e.Vk == 0x08) DeleteBackward(1);
        else if (e.Vk == 0x0D) _output(4, "", null);
        else if (e.Vk is 0x25 or 0x27) _output(e.Vk == 0x25 ? 5 : 6, "", null);
        else if (_character is { } c) CommitText(c.ToString());
    }
    public void Replay(MouseButtonEvent e) { }
    public char? CharFromKey(KeyEvent e, bool shift) => _character;
    public void RequestSurroundingText(Action<string?, string?> callback)
    {
        var text = _surrounding?.Invoke(); callback(text?.Before, text?.After);
    }
}
