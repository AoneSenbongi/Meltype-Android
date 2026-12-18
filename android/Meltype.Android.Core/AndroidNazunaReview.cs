// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;

namespace Meltype.AndroidCore;

internal sealed class AndroidNazunaReview(
    Func<string, string[], CancellationToken, Task<double[]?>> score, Action<Action> dispatch,
    IDisposable? resource = null) : IDisposable
{
    private CancellationTokenSource? _pending;
    private bool _ranking;

    public async Task CompareLanguage(string raw, string kana, string left, string right,
        AndroidMozcConverter converter, Func<bool, bool> apply)
    {
        Cancel();
        _pending = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var token = _pending.Token;
        try
        {
            await Task.Delay(180, token).ConfigureAwait(false);
            var japanese = converter.Convert(kana) ?? kana;
            token.ThrowIfCancellationRequested();
            if (japanese == raw || japanese.Any(char.IsControl)) return;
            var (prompt, options) = Prose(left, right, [raw, japanese]);
            var scores = await score(prompt, options, token).ConfigureAwait(false);
            Complete(token, () =>
            {
                if (scores is not [var en, var ja] || !double.IsFinite(en - ja) || Math.Abs(en - ja) < 2) return "英日判定を維持";
                return apply(en > ja) ? (en > ja ? "文脈から英語を選択" : "文脈から日本語を選択") : "英日判定を破棄";
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Meltype.Diagnostics.Log.Warn("英日判定に失敗: " + ex.GetType().Name); }
    }

    public void Start(CompositionView view, string left, string right,
        Func<bool> stillCurrent, Func<int[], bool> apply)
    {
        Cancel();
        var candidates = view.Candidates.Take(8).ToArray();
        if (candidates.Length < 2 || candidates.Any(c => c.Length is < 1 or > 64 || c.Any(char.IsControl))) return;
        var (prompt, completions) = Prose(left, right, candidates);
        _pending = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        _ranking = true;
        NazunaChangeLog.RankingStatus("候補を採点中");
        _ = Rank(prompt, completions, candidates, stillCurrent, apply, _pending.Token);
    }

    internal static (string Prompt, string[] Completions) Prose(string left, string right, string[] candidates)
    {
        left = Clean(left, 64, tail: true);
        right = Clean(right, 24, tail: false);
        var prompt = " [表記:標準]" + (left.Length == 0 ? "" : " " + left);
        return (prompt, candidates.Select(c => (left.Length == 0 ? " " : "") + c + right).ToArray());
    }

    private static string Clean(string text, int length, bool tail)
    {
        var runes = string.Concat((tail ? text.EnumerateRunes().TakeLast(length) : text.EnumerateRunes().Take(length)));
        return new string(runes.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
    }

    private async Task Rank(string prompt, string[] completions, string[] candidates, Func<bool> stillCurrent,
        Func<int[], bool> apply, CancellationToken cancellation)
    {
        try
        {
            var scores = await score(prompt, completions, cancellation).ConfigureAwait(false);
            Complete(cancellation, () =>
            {
                if (!stillCurrent()) return "入力が変わったため採点結果を破棄";
                if (scores is null || scores.Length != candidates.Length) return "候補の採点結果なし";
                var order = Enumerable.Range(0, scores.Length).ToArray();
                var movable = order.Where(i => !candidates[i].Any(c => c is >= '\uff66' and <= '\uff9d')).ToArray();
                var sorted = movable.OrderByDescending(i => scores[i]).ToArray();
                for (var i = 0; i < movable.Length; i++) order[movable[i]] = sorted[i];
                if (order.SequenceEqual(Enumerable.Range(0, scores.Length))) return "採点完了・候補順は同じ";
                if (!apply(order)) return "候補順を反映できませんでした";
                NazunaChangeLog.Record(candidates, order);
                return "候補順を変更";
            });
        }
        catch (OperationCanceledException)
        {
            Complete(cancellation, () => "候補の採点が時間内に完了しませんでした");
        }
        catch (Exception error)
        {
            Meltype.Diagnostics.Log.Warn("Nazunaの候補採点に失敗: " + error.GetType().Name);
            Complete(cancellation, () => "候補の採点に失敗");
        }
    }

    private void Complete(CancellationToken cancellation, Func<string> result) => dispatch(() =>
    {
        if (_pending is null || _pending.Token != cancellation) return;
        _ranking = false;
        NazunaChangeLog.RankingStatus(cancellation.IsCancellationRequested ? "候補の採点が時間内に完了しませんでした" : result());
    });

    public void Cancel()
    {
        if (_ranking) NazunaChangeLog.RankingStatus("入力や変換の操作により採点を中断");
        _ranking = false;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
    }

    public void Dispose()
    {
        Cancel();
        resource?.Dispose();
    }
}
