// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

if (args is ["--import-dictionary", var source, var target])
{
    var store = new AndroidUserDictionary(target);
    var result = store.Import(File.ReadAllBytes(source));
    Console.WriteLine($"Imported: {result.Added}, skipped: {result.Skipped}, total: {store.Count}");
    return 0;
}
if (args.Length != 0)
{
    Console.Error.WriteLine("Unknown Android test option.");
    return 2;
}

Console.WriteLine("Core 1.8 Android suite. Pre-1.8 session tests awaiting migration are listed in the project file.");

(Action Run, string Name)[] tests =
[
    (AdaptiveInputTests.Run, nameof(AdaptiveInputTests)),
    (EditorCompositionTests.Run, nameof(EditorCompositionTests)),
    (LiveConversionTests.Run, nameof(LiveConversionTests)),
    (ModelNumberTests.Run, nameof(ModelNumberTests)),
    (DomainDictionaryTests.Run, nameof(DomainDictionaryTests)),
    (GodanBracketTests.Run, nameof(GodanBracketTests)),
    (GodanSymbolCompositionTests.Run, nameof(GodanSymbolCompositionTests)),
    (GodanSymbolTests.Run, nameof(GodanSymbolTests)),
    (BracketConversionTests.Run, nameof(BracketConversionTests)),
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
