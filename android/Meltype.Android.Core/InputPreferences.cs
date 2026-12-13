// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;

namespace Meltype.Config;

public sealed record InputPreferences
{
    public string Comma { get; init; } = "，";
    public string Period { get; init; } = "．";
    public bool LearningEnabled { get; init; } = true;
    public bool CalculatorCandidates { get; init; } = true;
    public bool ConsonantAbbreviations { get; init; } = false;
    public bool ClipboardCandidates { get; init; } = false;
    public bool Predictions { get; init; } = true;
    public bool EnglishNamePredictions { get; init; } = true;
    public bool ShowCandidatesWhileTyping { get; init; } = true;
    public bool LiveConversion { get; init; } = true;
    public bool FullWidthParentheses { get; init; } = true;
    public bool CursorIntoBrackets { get; init; } = true;
    public bool SquareBrackets { get; init; } = false;
    public bool FullWidthSlash { get; init; } = false;
    public bool LaughterAfterKana { get; init; } = true;
    public bool FullWidthSpaceByDefault { get; init; } = false;
    public bool ShiftSpaceHalfWidth { get; init; } = false;
    public bool EnterCommitsAsShown { get; init; } = false;
    public bool FunctionKeysAffectSelectedClause { get; init; } = false;
    public bool AlphanumericKeyStartsAsTyped { get; init; } = false;
    public bool EnglishFirstInput { get; init; } = false;
    public bool ContextualLearning { get; init; } = false;
    public bool ShowTypedKeys { get; init; } = false;
    public TypedKeysStyle? TypedKeys { get; init; }
    public TypedKeysStyle EffectiveTypedKeys() => TypedKeys is { } style && Enum.IsDefined(style)
        ? style : ShowTypedKeys ? TypedKeysStyle.Keys : TypedKeysStyle.Off;
    public bool LocalZenz { get; init; } = true;
    public bool LocalNazuna { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ZenzEnabled => LocalZenz && !LocalNazuna;

    public bool ConversionStartsAtLastClause { get; init; }
    public bool AtokConversionKeys { get; init; }
    public bool ZSymbols { get; init; } = true;
    public bool SpaceAroundNumbers { get; init; }
    public bool KeigoMode { get; init; }
    public bool EnglishMentions { get; init; } = true;
    public bool AutoDetection { get; init; } = true;

    public Settings ApplyTo(Settings baseline)
    {
        var settings = baseline.Clone();
        settings.TypedKeys = EffectiveTypedKeys();
        settings.PredictiveCandidates = Predictions;
        settings.LiveConversion = LiveConversion;
        settings.AutoDetection = AutoDetection;
        settings.EnglishMentions = EnglishMentions;
        settings.KeigoMode = KeigoMode;
        settings.SpaceAroundNumbers = SpaceAroundNumbers;
        settings.ZSymbols = ZSymbols;
        settings.AtokConversionKeys = AtokConversionKeys;
        settings.ConversionStartsAtLastClause = ConversionStartsAtLastClause;
        settings.EnglishNamePredictions = EnglishNamePredictions;
        settings.CalculatorCandidates = CalculatorCandidates;
        settings.ConsonantAbbreviations = ConsonantAbbreviations;
        settings.LaughterAfterKana = LaughterAfterKana;
        settings.ClipboardCandidates = ClipboardCandidates;
        settings.LearningEnabled = LearningEnabled;
        settings.ContextualLearning = ContextualLearning;
        settings.EnglishFirstInput = EnglishFirstInput;
        settings.FunctionKeysAffectSelectedClause = FunctionKeysAffectSelectedClause;
        settings.AlphanumericKeyStartsAsTyped = AlphanumericKeyStartsAsTyped;
        settings.CursorIntoBrackets = CursorIntoBrackets;
        settings.UseZenzai = ZenzEnabled;
        settings.SpaceWidth = FullWidthSpaceByDefault ? SpaceWidth.FullWidth :
            ShiftSpaceHalfWidth ? SpaceWidth.HalfWidth : SpaceWidth.Standard;
        settings.Punctuation = (Comma, Period) switch
        {
            ("，", "．") => PunctuationStyle.FullWidthCommaPeriod,
            ("，", "。") => PunctuationStyle.FullWidthCommaKuten,
            ("、", "．") => PunctuationStyle.ToutenFullWidthPeriod,
            (",", ".") => PunctuationStyle.Ascii,
            (",", "。") => PunctuationStyle.AsciiCommaKuten,
            (",", "．") => PunctuationStyle.AsciiCommaFullWidthPeriod,
            ("、", ".") => PunctuationStyle.ToutenAsciiPeriod,
            ("，", ".") => PunctuationStyle.FullWidthCommaAsciiPeriod,
            _ => PunctuationStyle.Japanese,
        };
        SetSymbol("()", "（）", FullWidthParentheses);
        SetSymbol("[]", "［］", SquareBrackets);
        SetSymbol("/", "／", FullWidthSlash);
        return settings;

        void SetSymbol(string key, string value, bool enabled)
        {
            if (enabled) settings.Symbols[key] = value;
            else settings.Symbols.Remove(key);
        }
    }
    public InputPreferences Validate() => this with
    {
        LocalZenz = ZenzEnabled,
        Comma = Comma is "、" or "，" or "," ? Comma : "，",
        Period = Period is "。" or "．" or "." ? Period : "．"
    };
}

public sealed class InputPreferenceStore(string path)
{
    private readonly object _gate = new();
    public InputPreferences Current
    {
        get
        {
            lock (_gate)
            {
                try
                {
                    if (!File.Exists(path)) return new();
                    if (new FileInfo(path).Length > 4096) return new() { LearningEnabled = false, LocalZenz = false };
                    using var document = JsonDocument.Parse(File.ReadAllText(path));
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        return new() { LearningEnabled = false, LocalZenz = false };
                    var preferences = document.RootElement.Deserialize<InputPreferences>() ??
                        new InputPreferences { LearningEnabled = false, LocalZenz = false };
                    if (!document.RootElement.TryGetProperty(nameof(InputPreferences.LocalZenz), out _))
                        preferences = preferences with { LocalZenz = false };
                    return preferences.Validate();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                { return new() { LearningEnabled = false, LocalZenz = false }; }
            }
        }
    }
    public void Save(InputPreferences value)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(value.Validate()));
                File.Move(temp, path, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}

public sealed record InputFeatureSetting(string Key, string Section, string Title,
    Func<InputPreferences, bool> Read, Func<InputPreferences, bool, InputPreferences> Write);
public static class InputFeatureSettings
{
    public static IReadOnlyList<InputFeatureSetting> All { get; } =
    [
        new("ShowCandidatesWhileTyping", "変換候補", "入力中の変換候補を表示する", p => p.ShowCandidatesWhileTyping, (p, value) => p with { ShowCandidatesWhileTyping = value }),
        new("LiveConversion", "変換候補", "ライブ変換", p => p.LiveConversion, (p, value) => p with { LiveConversion = value }),
        new("Predictions", "変換候補", "語句・英単語の予測候補を表示する", p => p.Predictions, (p, value) => p with { Predictions = value }),
        new("EnglishNamePredictions", "変換候補", "予測候補に英字の社名・サービス名を含める", p => p.EnglishNamePredictions, (p, value) => p with { EnglishNamePredictions = value }),
        new("AutoDetection", "変換候補", "日本語と英語を自動で判定する", p => p.AutoDetection, (p, value) => p with { AutoDetection = value }),
        new("EnglishMentions", "変換候補", "@の後ろを英字のままにする", p => p.EnglishMentions, (p, value) => p with { EnglishMentions = value }),
        new("KeigoMode", "変換候補", "敬語に変換する", p => p.KeigoMode, (p, value) => p with { KeigoMode = value }),
        new("CalculatorCandidates", "変換候補", "計算結果を候補に出す", p => p.CalculatorCandidates, (p, value) => p with { CalculatorCandidates = value }),
        new("ConsonantAbbreviations", "変換候補", "子音の略入力を候補に出す", p => p.ConsonantAbbreviations, (p, value) => p with { ConsonantAbbreviations = value }),
        new("ClipboardCandidates", "変換候補", "読みからクリップボードを変換する", p => p.ClipboardCandidates, (p, value) => p with { ClipboardCandidates = value }),
        new("FullWidthParentheses", "記号・空白", "丸括弧を全角にする", p => p.FullWidthParentheses, (p, value) => p with { FullWidthParentheses = value }),
        new("CursorIntoBrackets", "記号・空白", "括弧の確定後に内側へ移動する", p => p.CursorIntoBrackets, (p, value) => p with { CursorIntoBrackets = value }),
        new("SquareBrackets", "記号・空白", "角括弧を［ ］にする", p => p.SquareBrackets, (p, value) => p with { SquareBrackets = value }),
        new("FullWidthSlash", "記号・空白", "スラッシュを全角にする", p => p.FullWidthSlash, (p, value) => p with { FullWidthSlash = value }),
        new("LaughterAfterKana", "記号・空白", "かなの後のwを笑いとして残す", p => p.LaughterAfterKana, (p, value) => p with { LaughterAfterKana = value }),
        new("FullWidthSpaceByDefault", "記号・空白", "通常の空白を全角にする", p => p.FullWidthSpaceByDefault, (p, value) => p with { FullWidthSpaceByDefault = value }),
        new("ShiftSpaceHalfWidth", "記号・空白", "Shiftと空白で半角スペースを入れる", p => p.ShiftSpaceHalfWidth, (p, value) => p with { ShiftSpaceHalfWidth = value }),
        new("SpaceAroundNumbers", "記号・空白", "数字の前後に空白を入れる", p => p.SpaceAroundNumbers, (p, value) => p with { SpaceAroundNumbers = value }),
        new("ZSymbols", "記号・空白", "zと記号の組み合わせで特殊記号を入力する", p => p.ZSymbols, (p, value) => p with { ZSymbols = value }),
        new("EnterCommitsAsShown", "入力操作", "表示どおりに確定する", p => p.EnterCommitsAsShown, (p, value) => p with { EnterCommitsAsShown = value }),
        new("FunctionKeysAffectSelectedClause", "入力操作", "文字種の変更は選択文節だけに適用する", p => p.FunctionKeysAffectSelectedClause, (p, value) => p with { FunctionKeysAffectSelectedClause = value }),
        new("AlphanumericKeyStartsAsTyped", "入力操作", "英数字の文字種変更は打ったままから始める", p => p.AlphanumericKeyStartsAsTyped, (p, value) => p with { AlphanumericKeyStartsAsTyped = value }),
        new("EnglishFirstInput", "入力操作", "英字を中心に入力する", p => p.EnglishFirstInput, (p, value) => p with { EnglishFirstInput = value }),
        new("AtokConversionKeys", "入力操作", "ATOK風の変換キー操作を使う", p => p.AtokConversionKeys, (p, value) => p with { AtokConversionKeys = value }),
        new("ConversionStartsAtLastClause", "入力操作", "最後の文節から変換を始める", p => p.ConversionStartsAtLastClause, (p, value) => p with { ConversionStartsAtLastClause = value }),
        new("ContextualLearning", "辞書・学習", "英語・日本語の学習を前の文脈で分ける", p => p.ContextualLearning, (p, value) => p with { ContextualLearning = value }),
        new("LocalZenz", "端末内AI", "zenzで文脈変換・誤字補正する", p => p.LocalZenz, (p, value) => p with { LocalZenz = value }),
    ];
}
