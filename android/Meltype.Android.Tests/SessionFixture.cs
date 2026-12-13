// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;

internal sealed class SessionFixture : IDisposable
{
    public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "meltype-android-tests-" + Guid.NewGuid());
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _updates = new();
    public AndroidInputSession Session { get; }

    public bool WaitFor(Func<bool> condition) => SpinWait.SpinUntil(() =>
    {
        while (_updates.TryDequeue(out var update)) update();
        return condition();
    }, TimeSpan.FromSeconds(3));
    public List<TextEdit> Edits { get; } = [];
    private string _committed = "";
    private string _preedit = "";
    public string Text => _committed + _preedit;

    public SessionFixture(Func<byte[], byte[]>? transport = null, Func<string?>? clipboard = null, IContextEvaluator? zenz = null,
        Func<Meltype.Ime.ImeField>? field = null)
    {
        Directory.CreateDirectory(DirectoryPath);
        Session = new AndroidInputSession(DirectoryPath, transport ?? (_ => []), (edits, view) =>
        {
            Edits.AddRange(edits);
            foreach (var edit in edits)
                _committed = _committed[..Math.Max(0, _committed.Length - edit.DeleteBefore)] + edit.Text;
            _preedit = view?.Text ?? "";
        }, field: field ?? (() => new() { ShowTypingCandidates = true }), dispatch: _updates.Enqueue, clipboard: clipboard, zenz: zenz);
        Session.SetPreferences(new() { LearningEnabled = false });
    }

    public void Clear()
    {
        _committed = _preedit = "";
        Edits.Clear();
    }

    public void Dispose()
    {
        Session.Dispose();
        Directory.Delete(DirectoryPath, recursive: true);
    }
}
