// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
using Meltype.Detection;

namespace Meltype.Composition;

/// <summary>The only permitted spelling change at a model-number boundary.</summary>
public sealed record ModelNumberBoundary(string Model, string RawSuffix, string KanaSuffix)
{
    public bool IsValid() => Model.Length is > 0 and <= 32 &&
        Regex.IsMatch(Model, @"\A(?:[A-Za-z]{1,2}[0-9]+){2,}[A-Za-z]*\z") &&
        RawSuffix.Length is >= 2 and <= 3 && RawSuffix.All(char.IsAsciiLetterLower) &&
        KanaSuffix.Length is > 0 and <= 2 && KanaSuffix.All(c => c is >= 'ぁ' and <= 'ゖ') &&
        new RomajiDetector().ConvertLenient(RawSuffix, true) == KanaSuffix;

}
