// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Meltype.AndroidCore;
internal static class MozcCandidateTests
{
    public static void Run()
    {
        var context = new Meltype.Engine.AnswerContext("", "", "", false, false,
            (_, _, _) => null, _ => null, _ => Array.Empty<string>(), _ => false, (s, _) => s, _ => false);
        void Check(string expected, params Meltype.Engine.ConversionClause[] parts)
        {
            var result = Meltype.Engine.AnswerFixes.Fix(parts, string.Concat(parts.Select(p => p.Reading)), "", context);
            var actual = string.Concat(result.Select(p => p.Text));
            if (actual != expected) throw new Exception($"counter: {actual} != {expected}");
        }
        Check("2回まで実行していいよ", new("に", "二"), new("かいまで", "回まで"), new("じっこうしていいよ", "実行していいよ"));
        Check("2階まで上がる", new("にかいまで", "二回まで"), new("あがる", "上がる"));
        Check("3回試す", new("さんかい", "三回"), new("ためす", "試す"));
        Check("に回答する", new("に", "二"), new("かいとうする", "回答する"));
        Check("12回", new Meltype.Engine.ConversionClause("じゅうにかい", "十二回"));
        Check("1枚", new Meltype.Engine.ConversionClause("いちまい", "一枚"));
        using (var counts = new SessionFixture(input => input[1] switch
        {
            1 => N(1, 1),
            3 => B(5, G(2, S(4, "二"), S(6, "に")), G(2, S(4, "回まで"), S(6, "かいまで")),
                G(2, S(4, "実行していいよ"), S(6, "じっこうしていいよ"))).Concat(B(14, B(2, S(4, "二")))).ToArray(),
            _ => [],
        }))
        {
            foreach (var c in "nikaimadejikkoushiteiiyo") counts.Session.Character(c);
            if (!counts.WaitFor(() => counts.Text == "2回まで実行していいよ")) throw new Exception("counter live: " + counts.Text);
            counts.Session.Key(0x0d);
            if (counts.Text != "2回まで実行していいよ") throw new Exception("counter commit: " + counts.Text);
        }
        foreach (var fault in new[] { "", "stalled", "reading" })
        {
            var shifts=0;
            byte[] Transport(byte[] input)
            {
                var kind=input[1];
                if(kind==1) return N(1,1);
                if(kind!=3) return [];
                var merged=input.AsSpan().IndexOf(new byte[]{32,4})>=0;
                if(merged) shifts++;
                var reading=fault=="reading" ? "ごし" : "ごじ";
                return merged && fault!="stalled"
                    ? B(5,G(2,S(4,"五時"),S(6,reading))).Concat(B(14,B(2,S(4,"五時")),B(2,S(4,"誤字")),B(2,S(4,"護持")))).ToArray()
                    : B(5,G(2,S(4,"五"),S(6,"ご")),G(2,S(4,"時"),S(6,"じ"))).Concat(B(14,B(2,S(4,"五")))).ToArray();
            }
            var converter=new AndroidMozcConverter(Transport,learning:false);
            var clauses=converter.ConvertClauses("ごじ");
            if(clauses?.Count!=2 || shifts!=0) throw new Exception("Normal conversion segmentation changed");
            var words=converter.Candidates("ごじ");
            if(fault=="")
            {
                if(!words.Contains("誤字") || shifts!=1) throw new Exception("Whole-reading candidates lost 誤字 when engine split ご|じ");
                using var fixture = new SessionFixture(Transport);
                var live = fixture.Session;
                live.SetPreferences(new() { LearningEnabled = false });
                foreach(var c in "goji") live.Character(c);
                var inLiveBar = fixture.WaitFor(() => live.View?.Predictions?.Contains("誤字") == true ||
                    live.View?.Candidates.Contains("誤字") == true);
                live.Space(false);
                live.Key(0x25, shift: true);
                live.Key(0x27, shift: true);
                var afterResize = fixture.WaitFor(() => live.View?.Candidates.Contains("誤字") == true);
                if (!inLiveBar || !afterResize)
                    throw new Exception($"Whole-reading candidate 誤字: live bar={inLiveBar}, after Shift+Right={afterResize}.");
            }
            else if(words.Count!=0 || shifts!=1) throw new Exception("Invalid/no-growth candidate resize was accepted or retried");
        }
        Console.WriteLine("PASS: whole-reading goji homophones, unchanged automatic segmentation, bounded resize and reading validation");
    }
    internal static byte[] ThreeClauses(byte[] input) => input[1] switch
    {
        1 => N(1, 1),
        3 => B(5, G(2, S(4, "日本"), S(6, "にほん")), G(2, S(4, "語学"), S(6, "ごがく")),
            G(2, S(4, "学校"), S(6, "がっこう"))).Concat(B(14, B(2, S(4, "日本")))).ToArray(),
        _ => [],
    };

    internal static byte[] TwoClauses(byte[] input) => input[1] switch
    {
        1 => N(1, 1),
        3 => B(5, G(2, S(4, "日本"), S(6, "にほん")), G(2, S(4, "語学"), S(6, "ごがく")))
            .Concat(B(14, B(2, S(4, "日本")))).ToArray(),
        _ => [],
    };

    internal static Func<byte[], byte[]> SingleClause(string reading, string text, params string[] alternatives) => input => input[1] switch
    {
        1 => N(1, 1),
        3 => B(5, G(2, S(4, text), S(6, reading))).Concat(B(14, alternatives.Prepend(text).Select(candidate => B(2, S(4, candidate))).ToArray())).ToArray(),
        _ => [],
    };

    static byte[] V(int n){var b=new List<byte>();while(n>127){b.Add((byte)((n&127)|128));n>>=7;}b.Add((byte)n);return b.ToArray();}
    static byte[] N(int f,int n)=>V(f<<3).Concat(V(n)).ToArray();
    static byte[] B(int f,params byte[][] parts){var p=parts.SelectMany(x=>x).ToArray();return V((f<<3)|2).Concat(V(p.Length)).Concat(p).ToArray();}
    static byte[] S(int f,string s)=>B(f,Encoding.UTF8.GetBytes(s));
    static byte[] G(int f,params byte[][] p)=>V((f<<3)|3).Concat(p.SelectMany(x=>x)).Concat(V((f<<3)|4)).ToArray();
}
