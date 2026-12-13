// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
using System.Net.Http.Json;
using System.Text.Json;

internal static class ModelBoundaryTests
{
    private sealed class Choice : IContextEvaluator
    {
        public List<ContextRequest> Requests { get; } = [];
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
        {
            Requests.Add(request);
            return Task.FromResult<string?>(request.Candidates.Last());
        }
    }

    private static void Equal(string expected, string? actual)
    { if (expected != actual) throw new Exception($"Model boundary expected '{expected}', got '{actual}'"); }

    public static void Run()
    {
        var request=new ContextRequest("","型番「","」です。",["a7f1か","a7f1ka"],ModelBoundary:new("a7f1","ka","か"));
        foreach(var candidate in request.Candidates)
            if(!ZenzCandidateRules.AllowsCandidate(request,candidate))throw new Exception("Legal boundary candidate rejected");
        foreach(var candidate in new[]{"a7f2ka","a7f1kaです","お願いします","a7f1","a7f1に"})
            if(ZenzCandidateRules.AllowsCandidate(request,candidate))throw new Exception("Boundary changed protected text");
        if(ZenzCandidateRules.AllowsCandidate(request with{Reading="カ"},"a7f1ka") ||
            ZenzCandidateRules.AllowsCandidate(request with{RomanTypo=true},"a7f1ka"))throw new Exception("Malformed boundary accepted");
        foreach(var raw in new[]{"a7f1ka","konoa7f1kadesu","a7f1s","a1","n78","a7f1katob7f1ka"})
        foreach(var shown in new[]{false,true})
        {
            var model = new Choice();
            using var fixture = new SessionFixture(zenz: model, field: () => new()
            {
                Before = "型番「", After = "」です。", ShowTypingCandidates = true,
            });
            var session = fixture.Session;
            session.SetPreferences(new() { LearningEnabled = false, LocalZenz = true, EnterCommitsAsShown = shown });
            foreach (var c in raw) session.Character(c);
            var before = session.View ?? throw new Exception("Expected a model-number composition");
            session.Commit();
            Equal(before.Text, fixture.Text);
            if (model.Requests.Any(request => request.ModelBoundary is not null))
                throw new Exception("Android injected model-boundary candidates");
        }
        using var english = new SessionFixture(zenz: new Choice());
        english.Session.SetEnglish(true);
        foreach (var c in "a7f1ka")
            if (english.Session.Character(c)) throw new Exception("English model number was intercepted");
        Console.WriteLine("PASS: model boundary rules protect literals; Android retains normal candidates and commit without injected suggestions");
    }

    private sealed class LocalModel(HttpClient client) : IContextEvaluator
    {
        public List<string> Results { get; } = [];
        public async Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
        {
            if (request.Candidates.Any(c => !ZenzCandidateRules.AllowsCandidate(request, c))) return null;
            using var response = await client.PostAsJsonAsync("completion", new
            {
                prompt = ZenzCandidateRules.Prompt(request), grammar = ZenzCandidateRules.Grammar(request),
                n_predict = 128, temperature = 0, seed = 1, cache_prompt = false
            }, cancellation);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellation);
            var result = ZenzCandidateRules.LiteralPrefix(request) + json.GetProperty("content").GetString();
            Results.Add(result);
            return result;
        }
    }

    public static void RunLocalModel(string endpoint)
    {
        var uri=new Uri(endpoint);
        if(!uri.IsLoopback || uri.Scheme!="http")throw new Exception("Use a local fixed-input test server");
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=uri,Timeout=TimeSpan.FromSeconds(5)};
        foreach(var left in new[]{"型番「","製品の型番は","使えるのは"})
        {
            var request=new ContextRequest("",left,"です。",["a7f1か","a7f1ka"],ModelBoundary:new("a7f1","ka","か"));
            var result=new LocalModel(client).EvaluateAsync(request,CancellationToken.None).GetAwaiter().GetResult();
            if(result is null || !request.Candidates.Contains(result))throw new Exception("Invalid bounded model result");
            Console.WriteLine(JsonSerializer.Serialize(new{left,result,androidCandidateInjection=false}));
        }
    }
}
