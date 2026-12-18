// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Engine;
using Meltype.Ime;
using Meltype.Input;

namespace Meltype.AndroidCore;

/// <summary>Meltype.Core 1.8.0 の共有ランタイムを Android Mozc と結ぶ。</summary>
public sealed class AndroidCoreHost : IDisposable
{
    private readonly MeltypeRuntime _runtime;
    private ImeHost _host;
    private readonly AndroidEnvironment _environment;
    private readonly object _gate = new();
    private readonly Action<Action> _dispatch;
    private string? _before, _after;
    private bool _disposed;
    private string? _beforeDeletion;
    private int _conversionRefreshQueued;
    private InputPreferences? _preferences;
    private Settings? _baseSettings, _androidSettings;

    private AndroidCoreHost(string directory, AndroidMozcHelper mozc, Action<IReadOnlyList<TextEdit>, CompositionView?> output,
        Action<Action> dispatch, Func<string?>? clipboard)
    {
        _dispatch = dispatch;
        AndroidLearningMigration.ImportLegacy(directory);
        var dictionary = new UserDictionary(Path.Combine(directory, "user-dictionary.json"),
            readWords: AndroidUserDictionary.ReadWords);
        _runtime = new MeltypeRuntime(directory, userDictionary: dictionary, learnEngine: (before, words) =>
        {
            if (Volatile.Read(ref _preferences)?.LearningEnabled != true) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (!Volatile.Read(ref _disposed) && Volatile.Read(ref _preferences)?.LearningEnabled == true)
                    mozc.Learn(before, words);
            });
        }, usePredictionHistory: false);
        _runtime.StartConverter(directory, mozc, useDesktopZenzai: false);
        _environment = new AndroidEnvironment(_runtime.Snippets, clipboard);
        _host = CreateHost();
        Output = output;
        _runtime.ConversionReady += OnConversionReady;
    }

    public Action<IReadOnlyList<TextEdit>, CompositionView?> Output { get; }
    public ImeOutput? Last { get; private set; }
    public string RawInput => _host.RawInput();
    public (string Reading, bool Typo)? ZenzReading() => _host.ZenzReading();
    internal string? LearnedReading() => _host.LearnedSpelling(RawInput)?.Kana;
    internal string? AmbiguousReading(string raw) => _host.AmbiguousReading(raw);
    internal bool ApplyLanguage(string raw, bool english) => ApplyLocalEdit(() => _host.ApplyLanguage(raw, english));
    public string? NazunaTypoReading() => _host.NazunaTypoReading();
    public bool ApplyNazunaTypoReading(string raw, string reading) => ApplyLocalEdit(() => _host.ApplyNazunaTypoReading(raw, reading));
    public (string Before, string After)? NazunaContext() => _host.NazunaContext();
    public bool ApplyNazunaOrder(IReadOnlyList<int> prefix) => ApplyLocalEdit(() => _host.ApplyNazunaOrder(prefix));
    public bool UsesAtokConversionKeys => CurrentSettings().AtokConversionKeys;

    private ImeHost CreateHost() => _runtime.CreateHost(_environment, CurrentSettings, () => true);

    private Settings CurrentSettings()
    {
        var settings = _runtime.Settings.Current;
        if (_preferences is not { } preferences) return settings;
        if (!ReferenceEquals(_baseSettings, settings) || _androidSettings is null)
        {
            _androidSettings = preferences.ApplyTo(settings);
            _baseSettings = settings;
        }
        return _androidSettings;
    }

    public void SetPreferences(InputPreferences preferences)
    {
        if (_preferences == preferences) return;
        _beforeDeletion = null;
        _preferences = preferences;
        _androidSettings = null;
    }

    private void OnConversionReady()
    {
        if (Interlocked.Exchange(ref _conversionRefreshQueued, 1) != 0) return;
        _dispatch(() =>
        {
            lock (_gate)
            {
                Interlocked.Exchange(ref _conversionRefreshQueued, 0);
                if (_disposed) return;
                var previous = Last?.Result.View;
                Last = _host.Handle(new ImeEvent.ConversionFinished());
                if (Last.Result.Commits.Count != 0 || !ReferenceEquals(previous, Last.Result.View))
                    Output(Last.Result.Commits, Last.Result.View);
            }
        });
    }

    public void RecreateHost()
    {
        lock (_gate)
        {
            if (Last?.Result.View is not null) Send(new ImeEvent.CommitRequested());
            _beforeDeletion = null;
            _host.CloseAll();
            _host = CreateHost();
            Last = null;
        }
    }

    public void SetUseZenzai(bool enabled) => _runtime.Settings.Edit(settings =>
    {
        var updated = settings.Clone();
        updated.UseZenzai = enabled;
        return updated;
    }, useUnsaved: true);

    public static AndroidCoreHost Open(string directory, Func<byte[], byte[]> transport,
        Action<IReadOnlyList<TextEdit>, CompositionView?> output, Action<Action>? dispatch = null,
        Func<string?>? clipboard = null)
    {
        Directory.CreateDirectory(directory);
        return new AndroidCoreHost(directory, new AndroidMozcHelper(transport), output, dispatch ?? (action => action()), clipboard);
    }

    public ImeOutput Send(ImeEvent e, string? committedText = null, string? spelling = null)
    {
        lock (_gate)
        {
            var withFacts = e with { Field = e.Field ?? new ImeField { Before = _before, After = _after, Composing = Last?.Result.View is not null, Traits = [] } };
            var allowed = _preferences?.LearningEnabled == true &&
                !withFacts.Field!.Traits.Any(t => t is ImeTrait.Private or ImeTrait.Email or ImeTrait.Numeric or ImeTrait.Password);
            if (!allowed || e is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.Escape }) _beforeDeletion = null;
            if (allowed && e is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.Back } && Last?.Result.View is { Converting: false, CaretBack: 0 })
            {
                var raw = RawInput;
                if (raw.Length is >= 4 and <= 32 && raw.All(char.IsAsciiLetterLower)) _beforeDeletion ??= raw;
            }
            // 削除や変換開始だけでは学習しない。本人が訂正した同じ入力の確定を待つ。
            var wrong = _beforeDeletion;
            var corrected = wrong != null && e is ImeEvent.CommittedByApp or ImeEvent.CandidateClicked or
                ImeEvent.CommitRequested or ImeEvent.KeyPressed { Key.Vk: VirtualKeys.Return } ? RawInput : null;
            var learn = wrong != null && corrected != null && _host.CanLearnCorrection(wrong, corrected);
            var opening = allowed && e is ImeEvent.KeyPressed { Key: { Shift: false } key } &&
                (key.Vk == VirtualKeys.Space || key.Ch == ' ') && Last?.Result.View is { Converting: false };
            var offer = allowed && e is ImeEvent.CandidateClicked or ImeEvent.CommitRequested ? _host.SpellingOffer() : null;
            var original = opening || offer != null ? RawInput : "";
            var fix = opening ? _host.LearnedSpelling(original) : null;
            Last = _host.Handle(withFacts);
            if (fix is { } proposal && Last.Result.View is { Converting: true })
                Last = _host.OfferSpelling(original, proposal.Right, spelling ?? proposal.Kana, proposal.Index) ?? Last;
            if (offer is { } shown && Last.Result.View == null && Last.Result.Commits is [{ Text: var committed }])
            {
                var accepted = committed == shown.Candidate;
                if (!accepted || shown.Changed || e is ImeEvent.CandidateClicked)
                    _runtime.Learning.Corrections.Feedback(original, shown.Right, accepted);
            }
            if (learn && Last.Result.View == null && (Last.Result.Commits.Count > 0 || !string.IsNullOrEmpty(committedText)))
                _runtime.Learning.Corrections.Remember(wrong!, corrected!, countChoice: true);
            if (Last.Result.View == null || Last.Result.Commits.Count > 0) _beforeDeletion = null;
            Output(committedText is null ? Last.Result.Commits : [new TextEdit(0, committedText)], Last.Result.View);
            return Last;
        }
    }

    public void SetSurrounding(string? before, string? after) { _before = before; _after = after; }

    public void CorrectTouchInput(IReadOnlyList<string> alternatives) => ApplyLocalEdit(() => _host.CorrectTouchInput(alternatives));
    public void ForgetPrediction(int index) => ApplyLocalEdit(() => _host.ForgetPrediction(index));
    public void EditKana(KanaEdit edit) => ApplyLocalEdit(() => _host.EditKana(edit));
    public void InsertKana(char kana, ImeField field) => ApplyLocalEdit(() => _host.InsertKana(kana, field));
    public void RestoreAutomaticMode() => ApplyLocalEdit(() => _host.RestoreAutomaticMode());

    private bool ApplyLocalEdit(Func<ImeOutput?> edit)
    {
        lock (_gate)
        {
            if (_disposed || edit() is not { } result) return false;
            Last = result;
            Output(result.Result.Commits, result.Result.View);
            return true;
        }
    }

    public void Dispose()
    {
        _runtime.ConversionReady -= OnConversionReady;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _runtime.Dispose();
        }
    }

    private sealed class AndroidEnvironment(SnippetStore snippets, Func<string?>? clipboard) : IImeEnvironment
    {
        public InputMode? InputMethod => null;
        public SnippetStore Snippets => snippets;
        public string? ClipboardText => clipboard?.Invoke();
        public string? OtherTipVersion => null;
    }

    private sealed class AndroidMozcHelper : IMozcHelper
    {
        private const char UnitSeparator = '\x1f';
        private const char RecordSeparator = '\x1e';
        private readonly AndroidMozcConverter _converter;
        private readonly AndroidMozcConverter _learner;

        public AndroidMozcHelper(Func<byte[], byte[]> transport)
        {
            _converter = new AndroidMozcConverter(transport, learning: false);
            _learner = new AndroidMozcConverter(transport);
        }
        public void Learn(string? before, IReadOnlyList<(string Reading, string Text)> words) =>
            _learner.Learn(before, words.Select(w => new AndroidMozcClause(w.Reading, w.Text)).ToArray());
        public bool IsInstalled => true;
        public int Launches => 1;
        public long WorkingSet => 0;
        public bool Start() => true;
        public string? Send(string request)
        {
            try
            {
                var fields = request.Split('\t', 3);
                if (fields.Length == 3 && fields[0] == "C")
                {
                    var clauses = _converter.ConvertClauses(fields[2], fields[1]);
                    if (clauses is null) return "";
                    // 短い同音語が一音ずつに分かれた場合、一文節に伸ばした候補も確認する。
                    // 第一候補が同じ場合だけまとめ、文脈で選んだ表記は優先する。
                    if (clauses is [{ Reading.Length: 1 }, { Reading.Length: 1 }])
                    {
                        var displayed = clauses[0].Text + clauses[1].Text;
                        var whole = _converter.Candidates(fields[2]);
                        if (whole.Count > 1 && whole[0] == displayed)
                            return fields[2] + UnitSeparator + string.Join(UnitSeparator, whole);
                    }
                    return string.Join(RecordSeparator, clauses.Select(clause =>
                    {
                        var candidates = _converter.Candidates(clause.Reading);
                        return clause.Reading + UnitSeparator + string.Join(UnitSeparator, candidates.Prepend(clause.Text).Distinct(StringComparer.Ordinal));
                    }));
                }
                if (fields.Length >= 2 && fields[0] == "R") return "";
                if (fields.Length >= 2 && fields[0] == "D") return "NG";
                return "";
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"Mozc JNI変換を処理できません: {ex.Message}"); return null; }
        }
        public void Reset() { }
        public void Dispose() { }
    }
}
