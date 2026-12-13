using Meltype.AndroidCore;
using Meltype.Dictionary;
using System.Text;

static class UserDictionaryTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture(MozcCandidateTests.SingleClause("てすと", "テスト"));
        var path = Path.Combine(fixture.DirectoryPath, "user-dictionary.json");
        try
        {
            var store = new AndroidUserDictionary(path);
            var json = "{\"JAJP_KEY\":[\"てすと\",\"あ\",\"\"],\"JAJP_VALUE\":[\"独自単語\",\"短い語\",\"\"],\"EN_KEY\":[\"てすと\"],\"EN_VALUE\":[\"独自単語\"]}";
            var result = store.Import(Encoding.UTF8.GetBytes(json));
            if (result.Added != 2 || store.Count != 2 || !store.Lookup("あ").Contains("短い語")) throw new Exception("Simeji import lost short or duplicate entries");
            if (store.Import(Encoding.UTF8.GetBytes(json)).Added != 0) throw new Exception("Repeated import duplicated entries");
            store.Add("カタカナ", "登録語");
            store.Add("あいさつ", "こんにちは\nよろしく");
            if (new AndroidUserDictionary(path).Lookup("あいさつ")[0] != "こんにちは\nよろしく") throw new Exception("Multiline phrase was lost");
            if (!new AndroidUserDictionary(path).Lookup("かたかな").Contains("登録語")) throw new Exception("Dictionary did not persist");
            var session = fixture.Session;
            session.RecreateHost();
            foreach (var c in "tesutoyou") session.Character(c);
            session.Space(false);
            if (session.View?.Text?.Contains("独自単語") == true)
                throw new Exception("Registered prefix overrode engine context: " + session.View.Text);
            session.RecreateHost();
            fixture.Clear();
            foreach (var c in "tesuto") session.Character(c);
            session.Space(false);
            fixture.WaitFor(() => session.View?.Candidates.Contains("独自単語") == true);
            var view = session.View ?? throw new Exception("Expected a conversion view");
            if (!view.Candidates.Contains("独自単語")) throw new Exception($"Registered word is absent from candidates: {view.Text}, converting={view.Converting}, candidates={string.Join("|", view.Candidates)}, predictions={string.Join("|", view.Predictions ?? [])}");
            session.SelectCandidateText("独自単語", view.Text, view.SelectedClause);
            if (fixture.Text != "独自単語" || session.View is not null)
                throw new Exception("Selected registered word was not committed");
            // 一覧・編集・削除
            var initial = store.Words;
            if (initial.Count != store.Count || !initial.Contains(new UserWord("あいさつ", "こんにちは\nよろしく"))) throw new Exception("Word list snapshot is wrong");
            if (!store.Update(new UserWord("あいさつ", "こんにちは\nよろしく"), "あいさつ", "挨拶")) throw new Exception("Update returned false");
            if (store.Lookup("あいさつ")[0] != "挨拶" || new AndroidUserDictionary(path).Lookup("あいさつ")[0] != "挨拶") throw new Exception("Updated word did not persist");
            if (store.Update(new UserWord("ない", "無い"), "あ", "悪") || store.Count != initial.Count) throw new Exception("Updating a missing word changed dictionary");
            if (!store.Remove(new UserWord("あいさつ", "挨拶")) || store.Lookup("あいさつ").Count != 0) throw new Exception("Remove failed");
            if (store.Remove(new UserWord("あいさつ", "挨拶"))) throw new Exception("Removing a missing word returned true");
            if (new AndroidUserDictionary(path).Lookup("あいさつ").Count != 0) throw new Exception("Removal did not persist");
            var before = store.Count;
            try { store.Import(Encoding.UTF8.GetBytes("{\"JAJP_KEY\":[\"てすと\"],\"JAJP_VALUE\":[]} ")); throw new Exception("Malformed arrays accepted"); }
            catch (InvalidDataException) { }
            if(store.Count != before) throw new Exception("Failed import changed dictionary");
            var utf16 = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("!Header\r\nゆにこーど\t文字コード\t名詞\r\n")).ToArray();
            if (store.Import(utf16).Added != 1) throw new Exception("UTF-16 dictionary import failed");
            var boundedCount = store.Count;
            var large = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Enumerable.Range(0, 800)
                .Select(i => new UserWord("てすと" + i, new string('字', 250) + i)),
                new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            try { store.Import(large); throw new Exception("Oversized saved dictionary accepted"); }
            catch (InvalidDataException) { }
            if (store.Count != boundedCount || new AndroidUserDictionary(path).Count != boundedCount) throw new Exception("Failed save damaged existing words");
            Console.WriteLine("PASS: Simeji/short readings, deduplication, persistence, live conversion, candidates, invalid import");
        }
        finally { if(File.Exists(path)) File.Delete(path); }
    }
}
