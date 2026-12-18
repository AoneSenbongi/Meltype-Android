// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Detection;
using Meltype.Libraries.Chars;

namespace Meltype.Ime;

/// <summary>ImeHost が使う OS 側の機能。1 つのフロント (TSF ではパイプのつながり = 1 つのアプリ) ごとに 1 つ。判断はしない。</summary>
public interface IImeEnvironment
{
    /// <summary>このフロントが Windows のどちらの入力方式 (設定「動作モード」) か。入力方式が 1 つしかない OS では null。</summary>
    InputMode? InputMethod { get; }

    /// <summary>ユーザーが登録した定型文。</summary>
    SnippetStore Snippets { get; }

    /// <summary>クリップボードの文字 (設定「クリップボードの文字を変換候補に出す」のときだけ、変換した瞬間に読む)。読めなければ null。</summary>
    string? ClipboardText { get; }

    /// <summary>
    /// Windows に登録されている Meltype IME が Meltype.exe と別のビルドなら、その Meltype IME を同梱した Meltype の版 (分からなければ "?")。
    /// 同じビルド・登録されていない・ほかの OS では null。キーを処理するスレッドで読むので、読むたびに I/O をしない。
    /// </summary>
    string? OtherTipVersion { get; }
}

/// <summary>
/// フロントからの出来事を受け取り、入力欄ごとの <see cref="ImeSession"/> に振り分ける。
/// 別の ImeHost の instance には触れない (TSF では、つなぎ直した DLL が古い入力の続きを拾わない・ほかのアプリの入力を読めない)。
/// 呼ぶスレッドは 1 つに決める (排他しない)。フロントは <see cref="MeltypeRuntime.CreateHost"/> で作る。
/// </summary>
public sealed class ImeHost
{
    private readonly IImeEnvironment _environment;
    private readonly SessionParts _parts;
    private readonly Func<Settings> _settings;
    private readonly Action<ImeKey>? _keyPressed;

    /// <param name="parts">入力欄の本体を作る部品 (<see cref="MeltypeRuntime.SessionParts"/>)。辞書・学習データ・変換エンジンは入力欄で共有する。</param>
    /// <param name="settings">設定 (config.json)。アプリ別設定は ImeSession が ImeField.App で反映する。フロントは読まない。</param>
    /// <param name="keyPressed">受け持つ入力欄で押したキー (打鍵数)。</param>
    internal ImeHost(IImeEnvironment environment, SessionParts parts, Func<Settings> settings, Action<ImeKey>? keyPressed = null)
    {
        _environment = environment;
        _parts = parts;
        _settings = settings;
        _keyPressed = keyPressed;
    }

    public const int Version = 1;

    /// <summary>1 つの ImeHost で持つ入力欄の数の上限 (TSF では 1 つのスレッドに 1 つなので、ふつうは 1 つ)。</summary>
    private const int MaxSessions = 16;

    // 入力欄ごとの状態。処理は ImeSession の関数が受け取って書き換える
    private readonly Dictionary<string, ImeSessionState> _sessions = [];
    private static long s_rev;

    public int SessionCount => _sessions.Count;

    /// <summary>JSON の出来事を処理する。読めない・版が違う出来事には、何も受け持たない応答を返す。</summary>
    public string Handle(string json) => (Parse(json) is { } e ? Handle(e) : Inactive()).ToJson();

    /// <summary>JSON の出来事を読む。読めない・要る値が無い・知らない項目や値 (出来事・入力欄の性質の名前) がある出来事なら、警告をログに出して null。</summary>
    public static ImeEvent? Parse(string json)
    {
        ImeEvent? e;
        try
        {
            e = JsonSerializer.Deserialize(json, ImeJsonContext.Default.ImeEvent);
        }
        // type の無い JSON は NotSupportedException になる (ImeEvent は abstract)
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            Diagnostics.Log.Warn($"フロントから読めない出来事が届いたので、受け持ちません: {ex.Message}");
            return null;
        }
        // 文字列の名前のほかに数も読めてしまうので、名前の無い値も知らない値として扱う
        if (e?.Field?.Traits.Any(trait => !Enum.IsDefined(trait)) == true)
        {
            Diagnostics.Log.Warn("フロントから知らない値の出来事が届いたので、受け持ちません");
            return null;
        }
        return e;
    }

    /// <summary>フロントがいなくなった (TSF のパイプが切れた): 入力欄をすべて閉じる。</summary>
    public void CloseAll()
    {
        var env = new ImeEnv(_environment, _parts, _settings());
        foreach (var session in _sessions.Values)
        {
            ImeSession.Close(session, env);
        }
        _sessions.Clear();
    }

    public ImeOutput Handle(ImeEvent e)
    {
        var output = Respond(e);
        if (e is ImeEvent.KeyPressed pressed && output.State.HandlesInput) _keyPressed?.Invoke(pressed.Key);
        return output;
    }

    /// <summary>組み込みフロントの予測候補から、学習した語を削除する。</summary>
    public ImeOutput? ForgetPrediction(int index, string instance = "") =>
        EditLocalComposition(instance, (state, env) => CompositionController.ForgetPrediction(state, env, index));

    /// <summary>組み込みフロントのかな編集キーを適用する。</summary>
    public ImeOutput? EditKana(KanaEdit edit, string instance = "") =>
        EditLocalComposition(instance, (state, env) => CompositionController.EditKana(state, env, edit));

    /// <summary>表示設定に関係なく現在の打鍵を返す。</summary>
    public string RawInput(string instance = "") =>
        _sessions.TryGetValue(instance, out var session) &&
        session.Composition.Scene is CompositionScene.WithInput { Input: var input }
            ? input.Text.TypedRaw : "";

    private static readonly Lazy<RomajiTypoCorrector> ZenzTypos =
        new(() => RomajiTypoCorrector.Load(new RomajiDetector()));

    /// <summary>未確定の読みと、見つかった場合はローマ字誤字の修正案を返す。</summary>
    public (string Reading, bool Typo)? ZenzReading(string instance = "")
    {
        if (!_sessions.TryGetValue(instance, out var session) ||
            session.Composition.Scene is not CompositionScene.Typing { Input: var input } ||
            input.ModeByKey || input.Reconversion is not null ||
            input.Text is not { Mode: DisplayMode.Auto, Caret: null, Settled: null } text) return null;
        var raw = text.TypedRaw;
        if (raw.Length is < 2 or > 64) return null;
        if (raw.All(KanaChars.IsHiraganaOrLongMark)) return (raw, false);
        if (!raw.All(char.IsAsciiLetterLower)) return null;

        var settings = _settings();
        if (!settings.AutoDetection) return null;
        var env = new ImeEnv(_environment, _parts, settings);
        var composition = ImeSession.Env(session, env);
        var words = composition.Detector.Words;
        if (words.IsKnownEnglishWord(CompositionText.LearnedLanguages(composition), raw)) return null;
        var reading = words.Romaji.ConvertLenient(raw, final: true);
        if (reading.All(KanaChars.IsHiraganaOrLongMark)) return (reading, false);
        if (composition.Services.UserDictionary?.Lookup(reading).Count > 0) return null;
        var correction = raw.Length >= 4 ? ZenzTypos.Value.Fix(raw, final: true) : null;
        return correction is { } fix ? (fix.Kana, true) : null;
    }

    private static bool OneEdit(string a, string b)
    {
        if (a.Length < b.Length) return OneEdit(b, a);
        if (a == b || a.Length - b.Length > 1) return false;
        int i = 0;
        while (i < b.Length && a[i] == b[i]) i++;
        if (a.Length > b.Length) return a.AsSpan(i + 1).SequenceEqual(b.AsSpan(i));
        return a.AsSpan(i + 1).SequenceEqual(b.AsSpan(i + 1)) ||
            i + 1 < b.Length && a[i] == b[i + 1] && a[i + 1] == b[i] &&
            a.AsSpan(i + 2).SequenceEqual(b.AsSpan(i + 2));
    }

    internal bool CanLearnCorrection(string wrong, string right, string instance = "")
    {
        if (wrong.Length is < 4 or > 32 || right.Length is < 4 or > 32 ||
            !wrong.All(char.IsAsciiLetterLower) || !right.All(char.IsAsciiLetterLower) || !OneEdit(wrong, right) ||
            !_sessions.TryGetValue(instance, out var session) ||
            session.Composition.Scene is not CompositionScene.WithInput { Input: var input } ||
            input.Reconversion != null || input.ModeByKey || input.Text.Caret != null ||
            input.Text.Mode != DisplayMode.Auto || CompositionPredictions.SelectedPrediction(input) != null) return false;
        var env = ImeSession.Env(session, new ImeEnv(_environment, _parts, _settings()));
        if (!CompositionLifecycle.Learning(session.Composition, input, env)) return false;
        var words = env.Detector.Words;
        var learned = CompositionText.LearnedLanguages(env);
        bool KnownEnglish(string raw) => words.IsKnownEnglishWord(learned, raw) || env.Services.UserDictionary?.Lookup(raw).Count > 0;
        if (KnownEnglish(wrong) || KnownEnglish(right)) return false;
        var mistaken = words.Romaji.ConvertLenient(wrong, final: true);
        var corrected = words.Romaji.ConvertLenient(right, final: true);
        return mistaken != corrected && corrected.All(KanaChars.IsHiraganaOrLongMark) &&
            env.Services.UserDictionary?.Lookup(mistaken).Count is not > 0 &&
            !ZenzTypos.Value.IsKnownReading(mistaken) && ZenzTypos.Value.IsKnownReading(corrected);
    }

    internal (string Right, string Kana, int Index)? LearnedSpelling(string raw, string instance = "")
    {
        if (raw.Length is < 4 or > 32 || _parts.Services.Corrections?.Correction(raw) is not { } fix ||
            !CanLearnCorrection(raw, fix.Right, instance)) return null;
        return (fix.Right, _parts.Detector.Words.Romaji.ConvertLenient(fix.Right, final: true), fix.Index);
    }

    internal ImeOutput? OfferSpelling(string raw, string right, string candidate, int index, string instance = "") =>
        EditLocalComposition(instance, (state, env) =>
        {
            if (state.Scene is not CompositionScene.Converting scene || scene.Input.Text.TypedRaw != raw ||
                !CompositionLifecycle.Learning(state, scene.Input, env)) return false;
            var open = scene.Conversion;
            var normal = string.Concat(open.ChosenClauses.Select(c => c.Text));
            if (normal == candidate || open.Clauses.Any(c => c is Clause.Fixed or Clause.Rewritten)) return false;
            var choices = open.Clauses is [Clause.Whole previous]
                ? new Dictionary<string, IReadOnlyList<Clause>>(previous.Alternatives)
                : new Dictionary<string, IReadOnlyList<Clause>> { [normal] = open.Clauses };
            var items = open.Clauses.Count == 1 ? open.SelectedClause.Candidates.ToList() : new List<string> { normal };
            if (!items.Contains(raw)) { items.Add(raw); choices[raw] = [new Clause.Fixed(raw, true, [raw])]; }
            items.Remove(candidate);
            items.Insert(Math.Min(index, items.Count), candidate);
            choices[candidate] = [new Clause.Fixed(candidate, false, [candidate]) { NotLearned = [candidate] }];
            var whole = new Clause.Whole(raw, items, choices) { Raw = raw, Spelling = (right, candidate) };
            CompositionLifecycle.Update(state, scene, new Conversion([whole], open.StartedBy, open.PreferJapanese)
                { Expansions = open.Expansions });
            return true;
        });

    internal (string Right, string Candidate, bool Changed)? SpellingOffer(string instance = "")
    {
        if (!_sessions.TryGetValue(instance, out var session) ||
            session.Composition.Scene is not CompositionScene.Converting { Conversion: var open } ||
            open.Clauses is not [Clause.Whole { Spelling: { } fix }]) return null;
        return (fix.Right, fix.Candidate, open.SelectedClause.Changed);
    }

    internal string? AmbiguousReading(string raw, string instance = "")
    {
        if (raw.Length is < 3 or > 24 || !raw.All(char.IsAsciiLetterLower) ||
            !_sessions.TryGetValue(instance, out var session) ||
            session.Composition.Scene is not CompositionScene.Typing { Input: var input } ||
            input.ModeByKey || input.Reconversion is not null || CompositionPredictions.SelectedPrediction(input) != null ||
            input.Text is not { Mode: DisplayMode.Auto, Caret: null, Settled: null } text ||
            text.LanguageHint?.Keys == text.Keys || text.TypedRaw != raw) return null;
        var settings = _settings();
        if (!settings.AutoDetection) return null;
        var env = ImeSession.Env(session, new ImeEnv(_environment, _parts, settings));
        var learned = CompositionText.LearnedLanguages(env);
        if (learned.Get(raw) != null || !env.Detector.Words.IsKnownEnglishWord(learned, raw)) return null;
        var kana = CompositionText.AllKana(CompositionText.Read(text, env), env, final: true);
        if (kana.Length < 2 || !kana.All(KanaChars.IsHiraganaOrLongMark) ||
            env.Services.UserDictionary?.Lookup(raw).Count > 0 || env.Services.UserDictionary?.Lookup(kana).Count > 0) return null;
        return kana;
    }

    internal ImeOutput? ApplyLanguage(string raw, bool english, string instance = "") =>
        AmbiguousReading(raw, instance) == null ? null : EditLocalComposition(instance, (state, _) =>
        {
            if (state.Scene is not CompositionScene.Typing { Input: var input }) return false;
            CompositionLifecycle.UpdateInput(state, input, input with
            {
                Text = input.Text with { LanguageHint = (input.Text.Keys, english) }, Predictions = null
            });
            return true;
        });

    public string? NazunaTypoReading(string instance = "")
    {
        var raw = RawInput(instance);
        if (_parts.Services.UserDictionary?.Lookup(raw).Count > 0) return null;
        return ZenzReading(instance) is { Typo: true } proposal ? proposal.Reading : null;
    }

    public ImeOutput? ApplyNazunaTypoReading(string raw, string reading, string instance = "") =>
        EditLocalComposition(instance, (state, _) =>
        {
            if (state.Scene is not CompositionScene.Typing { Input: var input } ||
                input.Text.TypedRaw != raw || input.Text.Caret is not null ||
                reading.Length == 0 || !reading.All(KanaChars.IsHiraganaOrLongMark)) return false;
            CompositionLifecycle.UpdateInput(state, input, input with
            {
                Text = input.Text with { Keys = [.. reading.Select(ch => new TypedKey.Reading(ch))] },
                Predictions = null,
            });
            return true;
        });

    /// <summary>タッチ配列が示した打ち間違いを、入力中の読みへ反映する。</summary>
    public ImeOutput? CorrectTouchInput(IReadOnlyList<string> alternatives, string instance = "") =>
        EditLocalComposition(instance, (state, env) => CompositionController.CorrectTouchInput(state, env, alternatives));

    /// <summary>明示変換中の日本語文節について、候補の比較に使う文節内の文脈を取得する。</summary>
    public (string Before, string After)? NazunaContext(string instance = "")
    {
        if (!_sessions.TryGetValue(instance, out var session) ||
            session.Composition.Scene is not CompositionScene.Converting { Conversion: var conversion } ||
            conversion.SelectedClause is not { Clause: Clause.Japanese clause, Edit.Choice: null } chosen ||
            _parts.Services.UserDictionary?.Lookup(clause.Reading).Contains(chosen.Text) == true ||
            (_settings().LearningEnabled && !ImeFields.ForbidsLearning(session.Field) &&
             _parts.Services.History?.Repeated(clause.Reading) == chosen.Text)) return null;
        var parts = conversion.ChosenClauses;
        return (string.Concat(parts.Take(conversion.Selected).Select(c => c.Text)),
            string.Concat(parts.Skip(conversion.Selected + 1).Select(c => c.Text)));
    }

    public ImeOutput? ApplyNazunaOrder(IReadOnlyList<int> prefix, string instance = "") =>
        EditLocalComposition(instance, (state, _) =>
        {
            if (state.Scene is not CompositionScene.Converting scene ||
                scene.Conversion.SelectedClause is not { Clause: Clause.Japanese clause, Edit.Choice: null } chosen ||
                prefix.Count is < 2 or > 8 || prefix.Count > chosen.Listed.Count ||
                !prefix.Order().SequenceEqual(Enumerable.Range(0, prefix.Count))) return false;

            var ranked = prefix.Select(index => chosen.Listed[index]).Concat(chosen.Listed.Skip(prefix.Count)).ToArray();
            CompositionLifecycle.Update(state, scene, scene.Conversion with
            {
                Expansions = scene.Conversion.Expansions.SetItem(clause, ranked)
            });
            return true;
        });

    public ImeOutput? RestoreAutomaticMode(string instance = "") =>
        EditLocalComposition(instance, (state, _) => CompositionController.RestoreAutomaticMode(state));

    public ImeOutput? CommitThroughSelectedClause(string instance = "") =>
        EditLocalComposition(instance, CompositionController.CommitThroughSelectedClause);

    /// <summary>フリック配列から入力したかなを打鍵済みの読みとして入れる。</summary>
    public ImeOutput? InsertKana(char kana, ImeField field, string instance = "")
    {
        var current = _settings();
        if (!ImeFields.IsActive(_environment, current, field)) return null;
        var env = new ImeEnv(_environment, _parts, current);
        if (!_sessions.TryGetValue(instance, out var session))
        {
            if (field.Composing || _sessions.Count >= MaxSessions) return null;
            _sessions[instance] = session = ImeSession.Create(env);
        }
        session.Field = field;
        if (field.Traits.Contains(ImeTrait.Private)) CompositionController.MarkPrivate(session.Composition);
        return ImeSession.EditLocalComposition(session, env, (state, composition) =>
            CompositionController.InsertKana(state, composition, kana), NextRev());
    }

    private ImeOutput? EditLocalComposition(string instance, Func<CompositionState, CompositionEnv, bool> edit) =>
        _sessions.TryGetValue(instance, out var session)
            ? ImeSession.EditLocalComposition(session, new ImeEnv(_environment, _parts, _settings()), edit, NextRev())
            : null;

    private ImeOutput Respond(ImeEvent e)
    {
        if (e.Version != Version)
        {
            Diagnostics.Log.Warn($"フロントのプロトコルの版 ({e.Version}) が本体 ({Version}) と違うので、受け持ちません");
            return Inactive();
        }
        var id = e.Instance;
        // 1 つの出来事の中の判断は、ここで 1 回読んだ設定でそろえる
        var current = _settings();
        var env = new ImeEnv(_environment, _parts, current);
        if (e is ImeEvent.InstanceDestroyed)
        {
            if (_sessions.Remove(id, out var closing)) ImeSession.Close(closing, env, e.Field);
            return Inactive();
        }
        if (!_sessions.TryGetValue(id, out var session))
        {
            var active = ImeFields.IsActive(_environment, current, e.Field);
            // フロントは変換中なのに入力の続きが無い (つなぎ直した): 新しく始めると変換中の文字を消したり置き換えたりするので受け持たない
            // (フロントは変換中の文字をそのまま確定し、キーをアプリに通す)
            if (!active || e is not (ImeEvent.KeyPressed or ImeEvent.ModeToggleRequested or ImeEvent.JapaneseModeSelected or ImeEvent.AlphanumericModeSelected) ||
                e.Field?.Composing == true || _sessions.Count >= MaxSessions)
            {
                // 入力欄に入ったら、前にその入力欄で切り替えたモードにする (切り替えたのは、キーでセッションを作ってから)
                var open = e is ImeEvent.WithCaret { Caret.FocusEntered: true } && active && InputModes.LearnedMode(env, e.Field) is { } learned ? learned : e.ImeOpen ?? true;
                return new(ImeStates.InitialState(active, open, current.ForApp(e.Field?.App), ImeFields.IsGame(current, e.Field), ImeFields.AnnouncesFocus(e), NextRev()), Pass);
            }
            session = ImeSession.Create(env);
            _sessions[id] = session;
        }
        return ImeSession.Handle(session, env, e, NextRev());
    }

    private static long NextRev() => Interlocked.Increment(ref s_rev);

    private static SessionResult Pass => new(false, [], null);

    private static ImeOutput Inactive() =>
        new(new ImeState { Capture = new ImeCapture(), Revision = NextRev() }, Pass);
}
