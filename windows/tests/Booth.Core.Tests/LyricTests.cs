using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Music;

namespace Booth.Core.Tests;

public class SyllableTests
{
    [Theory]
    [InlineData("I'm driving home without you", 7)]
    [InlineData("Every light I pass is burning", 8)]
    [InlineData("the little table is broken", 8)]
    [InlineData("you wanted more than I needed", 8)]
    [InlineData("I couldn't say it, didn't try", 8)]
    [InlineData("Rain-soaked, rolling (rolling)...", 6)]
    [InlineData("", 0)]
    [InlineData("... — !", 0)]
    public void CountsEnglish(string line, int n) => Assert.Equal(n, Syllables.Count(line, LyricLanguage.English));

    [Theory]
    [InlineData("tere bina dil nahi lagta", 9)]
    [InlineData("dil-e-nadaan tujhe hua kya hai", 10)]
    [InlineData("tanhai", 3)]
    [InlineData("koi", 2)]
    public void CountsRomanUrduAndHindi(string line, int n)
    {
        Assert.Equal(n, Syllables.Count(line, LyricLanguage.Urdu));
        Assert.Equal(n, Syllables.Count(line, LyricLanguage.Hindi));
    }
}

public class HumReaderTests
{
    /// Sings "da" on each note: a voice-like tone that closes before every syllable, with vibrato, a little noise, and a breath per line.
    static float[] Hum(double[][] lines, double[][] beats, double noise = 0.003)
    {
        const double rate = VocalAnalyzer.Rate;
        var rnd = new Random(7);
        var x = new List<float>(new float[(int)(0.4 * rate)]);
        double phase = 0;
        for (var l = 0; l < lines.Length; l++)
        {
            for (var n = 0; n < lines[l].Length; n++)
            {
                var len = (int)(beats[l][n] * rate);
                for (var i = 0; i < len; i++)
                {
                    var t = i / rate;
                    var f = 440 * Math.Pow(2, (lines[l][n] - 69 + 0.3 * Math.Sin(2 * Math.PI * 5.4 * t) * Math.Clamp((t - 0.2) / 0.2, 0, 1)) / 12);
                    phase += 2 * Math.PI * f / rate;
                    double y = 0;
                    for (var h = 1; h <= 8; h++) y += Math.Sin(h * phase + h) / h;
                    var open = Math.Clamp((t - 0.05) / 0.02, 0.05, 1) * Math.Clamp((len - i) / rate / 0.02, 0.05, 1);
                    x.Add((float)(0.12 * y * open));
                }
            }
            x.AddRange(new float[(int)(0.6 * rate)]);
        }
        return x.Select(v => v + (float)((rnd.NextDouble() - 0.5) * 2 * noise)).ToArray();
    }

    const double Q = 0.36;
    static readonly double[][] Notes = [[60, 62, 64, 64, 62, 60, 62], [60, 60, 60, 67, 65], [64, 64, 62, 62, 60, 59, 60, 60]];
    static readonly double[][] Beats = [[Q, Q, Q, Q, Q, Q, 0.9], [Q, Q, Q, Q, 0.9], [Q / 2, Q / 2, Q, Q, Q, Q, Q, 1.2]];

    [Theory]
    [InlineData(-12)]
    [InlineData(0)]
    [InlineData(7)]
    public void HearsSyllablesLinesAndHeldNotes(int transpose)
    {
        var lines = HumReader.Read(Hum(Notes.Select(l => l.Select(n => n + transpose).ToArray()).ToArray(), Beats));
        Assert.Equal([7, 5, 8], lines.Select(l => l.Notes.Count));
        Assert.All(lines, l => Assert.Equal([l.Notes.Count], l.HeldAt));
        Assert.Equal("• • • • —", lines[1].Rhythm);
        Assert.InRange(lines[0].Start, 0.3, 0.6);
        Assert.InRange(lines[1].Notes[3].Midi, 66 + transpose, 68 + transpose);
    }

    [Fact]
    public void SilenceAndNoiseHaveNoTune()
    {
        Assert.Empty(HumReader.Read(new float[24_000]));
        var rnd = new Random(1);
        Assert.Empty(HumReader.Read(Enumerable.Range(0, 24_000).Select(_ => (float)(rnd.NextDouble() - 0.5) * 0.01f).ToArray()));
        Assert.Empty(HumReader.Read(Array.Empty<float>()));
    }

    [Fact]
    public void ALongRunWithoutABreathIsCutIntoSingableLines()
    {
        var n = Enumerable.Range(0, 24).Select(i => 60.0 + i % 5).ToArray();
        var lines = HumReader.Read(Hum([n], [n.Select(_ => 0.3).ToArray()]));
        Assert.Equal(24, lines.Sum(l => l.Notes.Count));
        Assert.All(lines, l => Assert.InRange(l.Notes.Count, 2, HumReader.LongestLine));
    }
}

public class LyricTextTests
{
    const string Song = "[Verse]\nold one\nold two\n\n[Chorus]\nsing it";

    [Fact]
    public void ReplacesOnlyThePart()
    {
        Assert.Equal("[Verse]\nnew\n\n[Chorus]\nsing it", LyricText.Put(Song, "verse", ["new"]).Replace("[verse]", "[Verse]"));
        Assert.Equal("[Verse]\nold one\nold two\n\n[Chorus]\nnew", LyricText.Put(Song, "Chorus", ["new"]));
        Assert.Equal(Song + "\n\n[Bridge]\nnew", LyricText.Put(Song, "Bridge", ["new"]));
        Assert.Equal("[Verse]\nnew", LyricText.Put("", "Verse", ["new"]));
    }

    [Fact]
    public void KeepsTypedWordsWithoutHeadings() => Assert.Equal("my own words\n\n[Verse]\nnew", LyricText.Put("my own words\n", "Verse", ["new"]));

    [Fact]
    public void ReadsOnePart()
    {
        Assert.Equal("old one\nold two", LyricText.Get(Song, "Verse"));
        Assert.Equal("", LyricText.Get(Song, "Verse 2"));
        Assert.Equal("[Chorus]\nsing it", LyricText.Without(Song, "Verse"));
        Assert.Equal("old one\nold two", LyricText.Get(Song.Replace("\n", "\r\n"), "Verse"));
    }
}

public class LyricWriterTests
{
    static readonly LyricAsk Ask = new([new(3, [3]), new(4, [])], "Verse", LyricLanguage.English, "leaving home", "Mellow", "[Chorus]\nstay");

    /// Answers in order, and keeps what was asked.
    static JsonCall Fake(List<string> asked, params object[] answers)
    {
        var next = new Queue<object>(answers);
        return (_, prompt, _, _) =>
        {
            asked.Add(prompt);
            return next.Dequeue() is var a && a is Exception e ? Task.FromException<(string, TokenUse)>(e) : Task.FromResult(((string)a, new TokenUse(100, 10)));
        };
    }

    static string Ideas(params string[][] ideas) =>
        new JsonObject { ["ideas"] = new JsonArray(ideas.Select(i => (JsonNode)new JsonObject { ["lines"] = new JsonArray(i.Select(t => (JsonNode)t).ToArray()) }).ToArray()) }.ToJsonString();

    [Fact]
    public async Task SendsLinesThatDontFitBackAndPutsTheBestIdeaFirst()
    {
        List<string> asked = [];
        var r = await LyricWriter.WriteAsync(Fake(asked,
            Ideas(["cold blue rain", "I walked away from you tonight"], ["one two three", "one two three four"]),
            """{"lines":[{"id":1,"text":"I walked away"}]}"""), Ask, 1);
        Assert.Equal(2, r.Calls);
        Assert.Equal(new TokenUse(200, 20), r.Usage);
        Assert.Contains("\"I walked away from you tonight\" has 8, needs 4 syllables", asked[1]);
        Assert.DoesNotContain("1. \"cold blue rain\"", asked[1]);
        Assert.Equal(2, r.Ideas.Count);
        Assert.Contains(r.Ideas, i => i.SequenceEqual(["cold blue rain", "I walked away"]));
    }

    [Fact]
    public async Task ARewordThatIsWorseIsIgnored()
    {
        var r = await LyricWriter.WriteAsync(Fake([],
            Ideas(["cold blue rain", "I walked away from you"]),
            """{"lines":[{"id":1,"text":"I walked away from you and every light we knew"},{"id":9,"text":"stray"}]}"""), Ask, 1);
        Assert.Equal(["cold blue rain", "I walked away from you"], r.Ideas[0]);
    }

    [Fact]
    public async Task IdeasThatFitDontCostASecondCall()
    {
        var r = await LyricWriter.WriteAsync(Fake([], Ideas(["cold blue rain", "I walked away"])), Ask, 2);
        Assert.Equal(1, r.Calls);
    }

    [Fact]
    public async Task AFailedRewordKeepsTheIdeas()
    {
        var r = await LyricWriter.WriteAsync(Fake([], Ideas(["cold blue rain", "I walked away from you tonight"]), new InvalidOperationException("rate limit")), Ask, 1);
        Assert.Single(r.Ideas);
        Assert.Equal(1, r.Calls);
    }

    [Fact]
    public async Task TheWrongNumberOfLinesIsTriedOnceMoreThenToldPlainly()
    {
        var ok = await LyricWriter.WriteAsync(Fake([], Ideas(["just one line"]), Ideas(["cold blue rain", "I walked away"])), Ask, 1);
        Assert.Equal(2, ok.Calls);
        var e = await Assert.ThrowsAsync<LyricException>(() => LyricWriter.WriteAsync(Fake([], "sorry, no", "{\"ideas\":[]}"), Ask, 1));
        Assert.Equal((2, 220L), (e.Calls, e.Usage.Total));
    }

    [Fact]
    public async Task OtherLinesComeBestFittingFirstWithoutTheOneAlreadyThere()
    {
        var r = await LyricWriter.OtherLinesAsync(Fake([], """{"lines":["I walked away","a much longer line than that","1. \"we said goodbye\"","so long"]}"""),
            Ask, ["cold blue rain", "I walked away"], 1);
        Assert.Equal("we said goodbye", r.Lines[0]);
        Assert.DoesNotContain("I walked away", r.Lines);
    }

    [Fact]
    public void ThePromptHasTheRhythmTheThemeAndTheLanguage()
    {
        var p = LyricWriter.IdeasPrompt(Ask with { Language = LyricLanguage.Urdu });
        Assert.Contains("1. 3 syllables, held: 3", p);
        Assert.Contains("2. 4 syllables\n", p);
        Assert.Contains("<about>leaving home</about>", p);
        Assert.Contains("Urdu, in Roman letters", p);
        Assert.Contains("[Chorus]", p);
    }

    [Theory]
    [InlineData("<think>{\"ideas\":1}</think>{\"ideas\":[{\"lines\":[\"a\",\"b\"]}]}", 1)]
    [InlineData("```json\n{\"ideas\":[{\"lines\":[\"a\",\"b\"]},{\"lines\":[\"a\"]},7]}\n```", 1)]
    [InlineData("{\"ideas\":[{\"lines\":[\"a\",", 0)]
    [InlineData("[1]", 0)]
    [InlineData("", 0)]
    public void ReadsWhatModelsReallySend(string json, int ideas) => Assert.Equal(ideas, LyricWriter.ParseIdeas(json, 2).Count);

    [Fact]
    public void TheMonthlyBudgetHolds()
    {
        var now = DateTime.Now;
        var ledger = new UsageLedger { Entries = [new UsageEntry { At = now, Input = 299_000 }] };
        AskVerdict Check(Budget b) => AskGuard.CheckBudget("writing the verse", ledger, b, (1_000, 8_000), now).Verdict;
        Assert.Equal(AskVerdict.Confirm, Check(new Budget()));
        Assert.Equal(AskVerdict.Block, Check(new Budget(MonthlyTokens: 200_000)));
        Assert.Equal(AskVerdict.Confirm, Check(new Budget(MonthlyTokens: 1_000_000, ConfirmAbove: 5_000)));
        Assert.Equal(AskVerdict.Send, Check(new Budget(MonthlyTokens: 1_000_000)));
    }

    // ---------- the call itself ----------

    /// An OpenAI-compatible server that takes only `knows` as answer format.
    static (HttpListener Server, string Url, List<string> Bodies) Server(string knows)
    {
        var port = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var p = ((IPEndPoint)port.LocalEndpoint).Port;
        port.Stop();
        var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{p}/");
        server.Start();
        List<string> bodies = [];
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await server.GetContextAsync(); } catch { return; }
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = await reader.ReadToEndAsync();
                bodies.Add(body);
                var format = JsonNode.Parse(body)!["response_format"]?["type"]?.ToString() ?? "text";
                if (format != knows) ctx.Response.StatusCode = 400;
                var json = format != knows ? """{"error":{"message":"unknown format"}}"""
                    : """{"choices":[{"message":{"content":"{\"ok\":1}"}}],"usage":{"prompt_tokens":50,"completion_tokens":5}}""";
                await ctx.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(json));
                ctx.Response.Close();
            }
        });
        return (server, $"http://127.0.0.1:{p}/v1", bodies);
    }

    [Theory]
    [InlineData("json_schema", 1)]
    [InlineData("json_object", 2)]
    [InlineData("text", 3)]
    public async Task LocalServersGetTheAnswerFormatTheyKnow(string knows, int requests)
    {
        var (server, url, bodies) = Server(knows);
        try
        {
            var (json, use) = await JsonAsk.Local(url, "qwen3:4b", false)("sys", "ask", new JsonObject { ["type"] = "object" }, default);
            Assert.Equal("{\"ok\":1}", json);
            Assert.Equal(55, use.Total);
            Assert.Equal(requests, bodies.Count);
        }
        finally { server.Stop(); }
    }

    [Fact]
    public Task LocalModeRefusesAnyOtherComputer() =>
        Assert.ThrowsAnyAsync<Exception>(() => JsonAsk.Local("https://api.openai.com/v1", "m", false)("s", "p", [], default));
}
