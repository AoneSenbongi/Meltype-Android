// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

if (args is ["--import-dictionary", var source, var target])
{
    var store = new AndroidUserDictionary(target);
    var result = store.Import(File.ReadAllBytes(source));
    Console.WriteLine($"Imported: {result.Added}, skipped: {result.Skipped}, total: {store.Count}");
    return 0;
}
if (args is ["--zenz-boundary-local", var endpoint])
{
    ModelBoundaryTests.RunLocalModel(endpoint);
    return 0;
}
if (args is ["--zenz-model", var model, var runtime])
{
    AndroidZenzTests.RunNative(model, runtime);
    return 0;
}
if (args is ["--godan-zenz-native", var gm, var gr, var gp])
{
    GodanZenzTests.RunNative(gm, gr, gp);
    return 0;
}
if (args is ["--unified"]) { UnifiedKeyboardTests.Run(); return 0; }
if (args.Length != 0)
{
    Console.Error.WriteLine("Unknown Android test option.");
    return 2;
}

(Action Run, string Name)[] tests =
[
    (PunctuationSyncTests.Run, nameof(PunctuationSyncTests)),
    (TransferTests.Run, nameof(TransferTests)),
    (NazunaRankingLogTests.Run, nameof(NazunaRankingLogTests)),
    (RuleBasedCorrectionTests.Run, nameof(RuleBasedCorrectionTests)),
    (PersonalRomajiTests.Run, nameof(PersonalRomajiTests)),
    (PersonalTypoLearningTests.Run, nameof(PersonalTypoLearningTests)),
    (SemanticLearningTests.Run, nameof(SemanticLearningTests)),
    (TouchCorrectionTests.Run, nameof(TouchCorrectionTests)),
    (GodanCorrectionTests.Run, nameof(GodanCorrectionTests)),
    (GodanEditingTests.Run, nameof(GodanEditingTests)),
    (ClauseEditingTests.SingleKana, "SingleKana"),
    (ClauseEditingTests.Arrows, "Arrows"),
    (ClauseEditingTests.English, "English"),
    (ConversionSelectionTests.Run, nameof(ConversionSelectionTests)),
    (ClauseReviewTests.Run, nameof(ClauseReviewTests)),
    (CorrectedWordBoundaryTests.Run, nameof(CorrectedWordBoundaryTests)),
    (NeuralConversionTests.Run, nameof(NeuralConversionTests)),
    (ZenzEvaluationTests.Run, nameof(ZenzEvaluationTests)),
    (GodanZenzTests.Run, nameof(GodanZenzTests)),
    (UnifiedKeyboardTests.Run, nameof(UnifiedKeyboardTests)),
    (AndroidZenzTests.Run, nameof(AndroidZenzTests)),
    (CandidateDisplayTests.Run, nameof(CandidateDisplayTests)),
    (AdaptiveInputTests.Run, nameof(AdaptiveInputTests)),
    (EditorCompositionTests.Run, nameof(EditorCompositionTests)),
    (LiveConversionTests.Run, nameof(LiveConversionTests)),
    (ModelBoundaryTests.Run, nameof(ModelBoundaryTests)),
    (TypingTimingTests.Run, nameof(TypingTimingTests)),
    (TypingPauseTests.Run, nameof(TypingPauseTests)),
    (ModelNumberTests.Run, nameof(ModelNumberTests)),
    (DomainDictionaryTests.Run, nameof(DomainDictionaryTests)),
    (GodanPrototypeTests.Run, nameof(GodanPrototypeTests)),
    (GodanSettingsTests.Run, nameof(GodanSettingsTests)),
    (GodanBracketTests.Run, nameof(GodanBracketTests)),
    (GodanSymbolCompositionTests.Run, nameof(GodanSymbolCompositionTests)),
    (GodanSymbolTests.Run, nameof(GodanSymbolTests)),
    (BracketConversionTests.Run, nameof(BracketConversionTests)),
    (Feature130Tests.Run, nameof(Feature130Tests)),
    (InputSettingTests.Run, nameof(InputSettingTests)),
    (AndroidUpdateTests.Run, nameof(AndroidUpdateTests)),
    (GodanKeyboardTests.Run, nameof(GodanKeyboardTests)),
    (InputPersonalizationTests.Run, nameof(InputPersonalizationTests)),
    (KeyboardAppearanceTests.Run, nameof(KeyboardAppearanceTests)),
    (KeyboardInteractionTests.Run, nameof(KeyboardInteractionTests)),
    (KeyEventInputTests.Run, nameof(KeyEventInputTests)),
    (MozcCandidateTests.Run, nameof(MozcCandidateTests)),
    (MozcReuseTests.Run, nameof(MozcReuseTests)),
    (NumericKeyboardTests.Run, nameof(NumericKeyboardTests)),
    (PasswordKeyboardTests.Run, nameof(PasswordKeyboardTests)),
    (ReleaseDefaultsTests.Run, nameof(ReleaseDefaultsTests)),
    (ReleasePushTests.Run, nameof(ReleasePushTests)),
    (UpdateReleaseNotesTests.Run, nameof(UpdateReleaseNotesTests)),
    (UserDictionaryTests.Run, nameof(UserDictionaryTests)),
];
var failed = 0;
foreach (var (run, name) in tests)
{
    try { run(); }
    catch (Exception error)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name}: {error}");
    }
}
Console.WriteLine($"Android Core 1.8 tests: {tests.Length - failed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
