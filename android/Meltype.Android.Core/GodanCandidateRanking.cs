// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Meltype.Composition;

namespace Meltype.AndroidCore;

// Owner-thread polling; no editor access, files or learning.
internal sealed class GodanCandidateRanking(IContextEvaluator evaluator)
{
    private readonly ContextEvaluation _evaluation = new(evaluator, debounceMs:0,timeoutMs:6000);
    private string? _key;
    public bool Pending => _evaluation.Pending;
    public void Update(ContextRequest? request)
    {
        if(request is null) { Reset(); return; }
        var key=JsonSerializer.Serialize(new {request.Reading,request.Left,request.Right,
            Candidates=request.Candidates.Order(StringComparer.Ordinal),
            Readings=request.ReadingCandidates?.OrderBy(c=>c.Text,StringComparer.Ordinal).ThenBy(c=>c.Reading,StringComparer.Ordinal)});
        if(key==_key)return;
        _key=key;
        _evaluation.Update(request,Environment.TickCount64);
    }
    public string? Poll(long now) => _evaluation.Poll(now);
    public void Reset() { _key=null;_evaluation.Reset(); }
}
