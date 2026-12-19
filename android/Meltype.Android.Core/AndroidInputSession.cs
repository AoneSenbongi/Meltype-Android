// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;
using Meltype.Config;
using Meltype.Ime;
using Meltype.Input;

namespace Meltype.AndroidCore;

/// <summary>Android の入力操作を Meltype.Core 1.8.0 の ImeHost イベントへ変換する。</summary>
public sealed class AndroidInputSession : IDisposable
{
    private readonly AndroidCoreHost _host;
    private readonly Func<ImeField> _field;
    private readonly Action<IReadOnlyList<TextEdit>, CompositionView?> _output;
    private readonly AndroidZenzReview? _zenz;
    internal AndroidNazunaReview? Nazuna { get; init; }
    private readonly AndroidMozcConverter _languageConverter;
    private readonly AndroidZenzReview? _nazunaTypo;
    private readonly Func<bool> _zenzAllowed;
    private readonly TouchInputHistory _touchInput = new();
    private long _cycleAt;
    private GodanKey? _cycleKey;
    private int _cycleIndex;
    private bool _katakana;
    private CompositionView? _brackets;
    private InputPreferences _preferences = new();
    private bool _qwerty = true;
    private string? _displayedText, _displayedRaw;

    public AndroidInputSession(string dataDirectory, Func<byte[], byte[]> mozcTransport,
        Action<IReadOnlyList<TextEdit>, CompositionView?> output, Func<ImeField>? field = null,
        Action<Action>? dispatch = null, Func<string?>? clipboard = null,
        IContextEvaluator? zenz = null, Func<bool>? zenzAllowed = null, Action<string>? zenzDiagnostic = null, NativeZenzEvaluator? nazuna = null)
    {
        _languageConverter = new AndroidMozcConverter(mozcTransport, learning: false);
        _field = field ?? (() => new ImeField());
        _output = output;
        _zenzAllowed = zenzAllowed ?? (() => !_field().Traits.Contains(ImeTrait.Private));
        if (zenz is not null && dispatch is not null)
            _zenz = new AndroidZenzReview(zenz, new AndroidMozcConverter(mozcTransport, learning: false),
                dispatch, PublishCorrection, zenzDiagnostic);
        if (nazuna is not null && dispatch is not null)
        {
            Nazuna = new AndroidNazunaReview(nazuna.ScoreProseAsync, dispatch, nazuna);
            _nazunaTypo = new AndroidZenzReview(new NazunaTypoEvaluator(nazuna.ScoreProseAsync),
                new AndroidMozcConverter(mozcTransport, learning: false),
                dispatch, PublishCorrection, null, NazunaChangeLog.RecordCorrection);
        }
        _host = AndroidCoreHost.Open(dataDirectory, mozcTransport, CoreOutput, dispatch, clipboard);
    }

    private CompositionView? CoreView => _host.Last?.Result.View;
    private AndroidZenzReview? ActiveCorrection => _preferences.LocalNazuna ? _nazunaTypo : _zenz;
    public CompositionView? View => _brackets ?? (ActiveCorrection?.Present(CoreView) ?? CoreView);
    private void PublishCorrection()
    {
        if (_brackets is null && (_preferences.LocalNazuna || _preferences.ZenzEnabled) && _zenzAllowed())
            _output([], View);
    }

    private void UseAcceptedNazunaReading()
    {
        if (_preferences.LocalNazuna && _nazunaTypo?.AcceptedReading is { } accepted)
            _host.ApplyNazunaTypoReading(accepted.Raw, accepted.Reading);
    }

    private void CoreOutput(IReadOnlyList<TextEdit> edits, CompositionView? view)
    {
        if (view is null) _katakana = false;
        if (ActiveCorrection is { } correction)
        {
            var field = _field();
            var allowed = (_preferences.LocalNazuna || _preferences.ZenzEnabled) && _zenzAllowed() &&
                !English && !_katakana && _brackets is null &&
                !field.Traits.Any(t => t is ImeTrait.Password or ImeTrait.Email or ImeTrait.Numeric);
            (string Reading, bool Typo)? proposal = null;
            var learned = false;
            if (allowed && view is { Converting: false, SelectedPrediction: < 0 })
            {
                if (_preferences.LearningEnabled && !field.Traits.Contains(ImeTrait.Private) && _host.LearnedReading() is { } fix)
                {
                    proposal = (fix, true);
                    learned = true;
                }
                else if (!_preferences.LocalNazuna) proposal = _host.ZenzReading();
                else if (_host.NazunaTypoReading() is { } reading) proposal = (reading, true);
            }
            correction.Observe(RawInput, view, proposal, field.Before, field.After, learned);
        }
        if (Nazuna != null && _preferences.LocalNazuna && _zenzAllowed() && !English && !_katakana &&
            _brackets == null && view is { Converting: false, SelectedPrediction: < 0 })
        {
            var context = _field();
            var raw = RawInput;
            if (!context.Traits.Any(t => t is ImeTrait.Private or ImeTrait.Password or ImeTrait.Email or ImeTrait.Numeric) &&
                (!string.IsNullOrWhiteSpace(context.Before) || !string.IsNullOrWhiteSpace(context.After)) &&
                _host.AmbiguousReading(raw) is { } kana)
                _ = Nazuna.CompareLanguage(raw, kana, context.Before ?? "", context.After ?? "", _languageConverter,
                    english => _preferences.LocalNazuna && _zenzAllowed() && !English && RawInput == raw &&
                        _field().Before == context.Before && _field().After == context.After && _host.ApplyLanguage(raw, english));
        }
        if (_brackets is null) _output(edits, ActiveCorrection?.Present(view) ?? view);
    }
    public string RawInput => _host.RawInput;
    public static string? ContextBeforeComposition(string? before, string? composition) =>
        before is not null && !string.IsNullOrEmpty(composition) && before.EndsWith(composition, StringComparison.Ordinal)
            ? before[..^composition.Length] : before;
    public bool English => _host.Last?.State.LanguageMode == ImeLanguageMode.Alphanumeric;
    public bool Katakana => _katakana;
    public bool ChoosingBrackets => _brackets is not null;
    public string? LastAiCorrection => ActiveCorrection?.Replacement;
    public int? ContextPollDelay(long now) => null;
    public bool PollContextEvaluation(long now) => false;

    private ImeOutput Send(ImeEvent e)
    {
        Nazuna?.Cancel();
        return _host.Send(e with { Field = _field() }, spelling: ActiveCorrection?.Spelling);
    }

    private void RankNazuna(CompositionView? view)
    {
        if (Nazuna is null || !_preferences.LocalNazuna || !_zenzAllowed() || English ||
            view is not { Converting: true, SelectedIndex: 0 } ||
            _host.NazunaContext() is not { } context) return;
        var field = _field();
        if (field.Traits.Any(t => t is ImeTrait.Password or ImeTrait.Email or ImeTrait.Numeric)) return;
        Nazuna.Start(view, (field.Before ?? "") + context.Before, context.After + field.After,
            () => _preferences.LocalNazuna && _zenzAllowed() && CoreView is { Converting: true } current &&
                current.Text == view.Text && current.SelectedClause == view.SelectedClause &&
                current.SelectedIndex == view.SelectedIndex && current.Candidates.SequenceEqual(view.Candidates),
            _host.ApplyNazunaOrder);
    }

    public void SetSurrounding(string? before, string? after) => _host.SetSurrounding(before, after);
    public void RecreateHost()
    {
        _brackets = null;
        _zenz?.Reset();
        _nazunaTypo?.Reset();
        Nazuna?.Cancel();
        _touchInput.Clear();
        _cycleKey = null;
        _katakana = false;
        _host.RecreateHost();
    }
    public void SetUseZenzai(bool enabled) => _host.SetUseZenzai(enabled);
    public void SetPreferences(InputPreferences preferences)
    {
        if (_preferences.ZenzEnabled != preferences.ZenzEnabled) _zenz?.Reset();
        if (_preferences.LocalNazuna != preferences.LocalNazuna)
        {
            Nazuna?.Cancel();
            _nazunaTypo?.Reset();
        }
        _preferences = preferences;
        _host.SetPreferences(preferences);
    }
    public void SetQwerty(bool qwerty) => _qwerty = qwerty;
    public void SetInputEvent(long? timestamp, string? displayedText = null, string? displayedRaw = null)
    {
        _displayedText = displayedText;
        _displayedRaw = displayedRaw;
    }
    public void SetEnglish(bool english)
    {
        _touchInput.Clear();
        Send(english ? new ImeEvent.AlphanumericModeSelected() : new ImeEvent.JapaneseModeSelected());
    }
    public bool Character(char character, LetterTouch? touch = null)
    {
        if (character is ',' or '.' or '!' or '?' or ' ')
        {
            CorrectTouchInput();
            UseAcceptedNazunaReading();
        }
        else if (_qwerty && !English && !ChoosingBrackets)
            _touchInput.Append(RawInput, character, touch);
        return Key(0, character);
    }

    private void CorrectTouchInput()
    {
        var alternatives = _touchInput.Alternatives(RawInput);
        _touchInput.Clear();
        if (alternatives.Count > 0 && _qwerty && !English && _preferences.ZenzEnabled &&
            _preferences.LearningEnabled && !_field().Traits.Contains(ImeTrait.Private))
            _host.CorrectTouchInput(alternatives);
    }
    public void GodanShortcut(string input) => GodanShortcut(input, shift: false);

    private void GodanShortcut(string input, bool shift)
    {
        if (!English && !shift)
        {
            var (spelling, replaceTail) = GodanKeyboard.ShortcutInput(input, RawInput);
            for (var i = 0; i < replaceTail; i++) Key(VirtualKeys.Back);
            input = spelling;
        }
        foreach (var c in input) InputKanaOrKey(c, shift);
    }
    public void Space(bool fullWidth)
    {
        if (!fullWidth) { Character(' '); return; }
        Commit();
        _output([new TextEdit(0, "　")], null);
    }
    public bool SpaceKey(bool shift)
    {
        var wide = _preferences.FullWidthSpaceByDefault ? !shift : shift && !_preferences.ShiftSpaceHalfWidth;
        if (!wide && !shift)
        {
            CorrectTouchInput();
            return Key(VirtualKeys.Space, ' ');
        }
        Commit();
        _output([new TextEdit(0, wide ? "　" : " ")], null);
        return true;
    }
    public bool Key(int code, char? character = null, bool shift = false)
    {
        Nazuna?.Cancel();
        if (code != 0) _touchInput.Clear();
        if (_brackets is { } view)
        {
            if (code is VirtualKeys.Back or VirtualKeys.Escape)
            {
                _brackets = null;
                _output([], null);
                return true;
            }
            if (code is VirtualKeys.Left or VirtualKeys.Right or VirtualKeys.Space || character == ' ')
            {
                var step = code == VirtualKeys.Left || shift ? -1 : 1;
                var index = (view.SelectedIndex + step + view.Candidates.Count) % view.Candidates.Count;
                ShowBrackets(view.Candidates, index);
                return true;
            }
            CommitBracket(view.Text);
            if (code == VirtualKeys.Return) return true;
        }
        if (code == VirtualKeys.Return && View is { Converting: true })
        {
            Commit();
            return true;
        }
        if (code == VirtualKeys.Return && (_qwerty || _preferences.EnterCommitsAsShown || LastAiCorrection is not null) &&
            View is { SelectedPrediction: < 0 } shown)
        {
            var text = _displayedRaw == RawInput ? _displayedText ?? shown.Text : shown.Text;
            // 同じ原文でも、画面への反映待ちの句読点は現在の表記で確定する。
            if (shown.Text.Length > 0 && shown.Text[^1] is '。' or '、' or '，' or '．' or ',' or '.' or '…')
                text = shown.Text;
            _host.Send(new ImeEvent.CommittedByApp(new ImeCaret()) { Field = _field() }, text);
            return true;
        }
        var openingConversion = !shift && (code == VirtualKeys.Space || character == ' ') && CoreView is { Converting: false };
        if (openingConversion) UseAcceptedNazunaReading();
        var result = Send(new ImeEvent.KeyPressed(new ImeKey { Vk = code, Ch = character ?? 0, Shift = shift })).Result;
        if (openingConversion) RankNazuna(result.View);
        return result.Consumed;
    }
    public void Commit()
    {
        _touchInput.Clear();
        if (_brackets is { } view) CommitBracket(view.Text);
        else Send(new ImeEvent.CommitRequested());
    }
    public void Reset() => Key(VirtualKeys.Escape);
    public void ToggleKana()
    {
        if (English || ChoosingBrackets || string.IsNullOrEmpty(View?.Text)) return;
        _katakana = !_katakana;
        if (_katakana) Key(VirtualKeys.F7);
        else _host.RestoreAutomaticMode();
    }
    public char PunctuationCharacter(string? beforeCursor = null) => PredictPunctuation(View?.Text ?? beforeCursor, English);
    public char QueuedPunctuation(char displayed, bool alternate)
    {
        // 未確定文字がなければキー表示に使った確定済みの文脈を維持する。
        if (English || string.IsNullOrEmpty(View?.Text)) return displayed;
        var primary = PunctuationCharacter();
        return alternate ? primary == '.' ? ',' : '.' : primary;
    }
    public static char PredictPunctuation(string? text, bool english)
    {
        var ending = (text ?? "").TrimEnd('」', '』', '）', ')', ' ', '\t');
        return !english && new[] { "です", "ます", "でした", "ました", "ません", "ない", "なかった", "だった", "である", "だ", "と思う", "と思います" }
            .Any(x => ending.EndsWith(x, StringComparison.Ordinal)) ? '.' : ',';
    }

    public void GodanInput(GodanKey key, GodanDirection direction, bool shift = false)
    {
        if (key.Action(direction) is not { } action) return;
        if (action.Kind == GodanActionKind.Brackets) { BeginBracketConversion(action.Input); return; }
        if (action.Kind == GodanActionKind.Punctuation)
        {
            InputKanaOrKey(action.Input == "、" ? ',' : action.Input == "。" ? '.' : action.Input[0], shift);
            return;
        }
        if (EditKana(action.Kind)) return;
        GodanShortcut(action.Input, shift);
    }

    public void Kana12Input(GodanKey key, GodanDirection direction, bool shift = false)
    {
        if (key.Action(direction) is not { } action) return;
        if (action.Kind == GodanActionKind.Brackets) { BeginBracketConversion(action.Input); return; }
        if (EditKana(action.Kind)) return;
        if (action.Kind == GodanActionKind.Punctuation) { foreach (var c in action.Input) InputKanaOrKey(c == '、' ? ',' : c, shift); return; }
        var now = Environment.TickCount64;
        var order = direction == GodanDirection.Tap ? Kana12Keyboard.CycleOrder(key) : [];
        if (order.Length > 1 && ReferenceEquals(key, _cycleKey) && now - _cycleAt < 1200 && _cycleIndex + 1 < order.Length)
        {
            Key(VirtualKeys.Back); action = order[++_cycleIndex];
        }
        else { _cycleKey = key; _cycleIndex = 0; }
        _cycleAt = now;
        foreach (var c in action.Input) InputKanaOrKey(c, shift);
    }

    private void InputKanaOrKey(char value, bool shift)
    {
        if (value is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ' or 'ー')
        {
            if (ChoosingBrackets) Commit();
            _host.InsertKana(value, _field());
        }
        else
        {
            var character = shift ? char.ToUpperInvariant(value) : value;
            if (Character(character)) return;
            if (character == '～')
            {
                Commit();
                _output([new TextEdit(0, character.ToString())], null);
            }
            else if (English)
                _output([new TextEdit(0, character.ToString())], View);
        }
    }

    private bool EditKana(GodanActionKind kind)
    {
        KanaEdit? edit = kind switch
        {
            GodanActionKind.SmallLarge => KanaEdit.SmallLarge,
            GodanActionKind.CycleKana => KanaEdit.Cycle,
            GodanActionKind.Dakuten => KanaEdit.Voiced,
            GodanActionKind.Handakuten => KanaEdit.SemiVoiced,
            _ => null,
        };
        if (edit is not { } operation) return false;
        _cycleKey = null;
        _host.EditKana(operation);
        return true;
    }

    public void BeginBracketConversion(string pair)
    {
        Commit();
        string[] candidates = pair is "「」" or "｢｣" or "『』" or "【】"
            ? ["「」", "｢｣", "『』", "【】"] : ["()", "（）", "{}", "｛｝", "[]", "［］"];
        if (pair == "()" && _preferences.FullWidthParentheses) pair = "（）";
        if (pair == "[]" && _preferences.SquareBrackets) pair = "［］";
        var index = Array.IndexOf(candidates, pair);
        ShowBrackets(index < 0 ? [pair] : candidates, Math.Max(0, index));
    }
    private void ShowBrackets(IReadOnlyList<string> candidates, int index)
    {
        _brackets = new CompositionView(candidates[index], candidates, index, true, "Space 切替　Enter 確定");
        _output([], _brackets);
    }
    private void CommitBracket(string pair)
    {
        _brackets = null;
        _output([new TextEdit(0, pair, CaretBack: _preferences.CursorIntoBrackets ? 1 : 0)], null);
    }
    public void SelectPosition(int offset)
    {
        if (ChoosingBrackets || View is not { Converting: true, Clauses: { Count: > 0 } clauses, SelectedClause: >= 0 }) return;
        var target = 0;
        while (target < clauses.Count - 1 && offset >= clauses[target].Length)
            offset -= clauses[target++].Length;
        for (var i = 0; i < clauses.Count && View is { Converting: true } view && view.SelectedClause != target; i++)
        {
            var shift = _host.UsesAtokConversionKeys;
            Key(view.SelectedClause < target ? VirtualKeys.Right : VirtualKeys.Left, shift: shift);
            if (View?.SelectedClause == view.SelectedClause) break;
        }
    }
    public void Select(int index, string? selectedText = null) => Send(new ImeEvent.CandidateClicked(Math.Max(0, index)));
    public void SelectCandidateText(string candidate, string expectedText, int expectedClause)
    {
        if (View is not { Converting: true } view || view.Text != expectedText || view.SelectedClause != expectedClause) return;
        var index = view.Candidates.ToList().IndexOf(candidate);
        if (_brackets is not null && index >= 0) { CommitBracket(candidate); return; }
        if (index >= 0) Send(new ImeEvent.CandidateClicked(index) { CommitThroughClause = true });
    }
    public void SelectPrediction(int index, string expectedCandidate, string expectedText)
    {
        if (!IsCurrentPrediction(index, expectedCandidate, expectedText)) return;
        Send(new ImeEvent.CandidateClicked(index) { PreviewPrediction = true });
    }
    public void ForgetPrediction(int index, string expectedCandidate, string expectedText)
    {
        if (IsCurrentPrediction(index, expectedCandidate, expectedText)) _host.ForgetPrediction(index);
    }
    private bool IsCurrentPrediction(int index, string candidate, string text) =>
        View is { Converting: false, Predictions: { } predictions } view && view.Text == text &&
        index >= 0 && index < predictions.Count && predictions[index] == candidate;
    public void RejectAiCorrection() => ActiveCorrection?.Reject();
    public void Dispose()
    {
        _zenz?.Dispose();
        _nazunaTypo?.Dispose();
        Nazuna?.Dispose();
        _host.Dispose();
    }
}
