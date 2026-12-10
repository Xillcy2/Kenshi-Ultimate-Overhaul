using System.Numerics;
using KuoLivingWorld;
using Meitou.Simulation;

namespace KuoLivingWorldCheck;

/// <summary>A game with one town T whose table answers from one leader and one recovery marker, as the overhaul's tables do.</summary>
sealed class FakeGame : IPolitics
{
    public double GameHours { get; set; } = 7;
    public long UniquesVersion { get; private set; } = 1;
    public readonly Dictionary<string, (byte, bool)> Uniques = new(StringComparer.Ordinal);
    public string Current = "T";

    public (byte State, bool Player) Unique(string id) => Uniques.TryGetValue(id, out var u) ? u : ((byte)1, false);
    public bool Known(string id) => Uniques.ContainsKey(id);
    public void Set(string id, byte state, bool player = false) { Uniques[id] = (state, player); UniquesVersion++; }
    public int SiteCount => 2;
    public string SiteRecord(int site) => site == 0 ? "T" : "OTHER";
    public string SiteCurrent(int site) => site == 0 ? Current : "OTHER";
    public Vector3 SitePosition(int site) => new(site * 1000, 0, 0);

    /// <summary>The table: leader L alive -> the placed record; jailed -> occupied by F2; dead -> ruins, or resettled once marker M is dead.</summary>
    public string? SiteNext(int site)
    {
        if (site != 0) return null;
        string want = Unique("L").State switch
        {
            1 => "T",
            2 => "OCC",
            _ => Unique("M").State == 0 ? "RES" : "RUIN",
        };
        return want == Current ? null : want;
    }

    public void SetMarker(string id, bool dead) => Set(id, dead ? (byte)0 : (byte)1);
}

static class Rules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    internal static Facts Facts() => KuoLivingWorld.Facts.From(new FactsFile
    {
        Format = FactsFile.ExpectedFormat,
        Factions = new() { ["F1"] = "The Townsfolk", ["F2"] = "The Raiders" },
        Leaders = [new LeaderFact { Id = "L", Name = "Lord Lantern", Faction = "F1" }],
        Towns =
        [
            new TownFact
            {
                Town = "T", Name = "Testville", Faction = "F1", Restored = "T.restored",
                Rows =
                [
                    new RowFact { Record = "OCC", Name = "Testville (taken)", Condition = "occupied", Faction = "F2" },
                    new RowFact { Record = "RUIN", Name = "Testville (ruins)", Condition = "ruined" },
                    new RowFact { Record = "RES", Name = "Testville (resettled)", Condition = "resettled", Faction = "F1" },
                ],
            },
        ],
        Recovery = [new ClockFact { Town = "T", Name = "Testville", Marker = "M", Fact = "WS", Ruined = ["RUIN"], Resettled = ["RES"], Days = 3, Faction = "F1" }],
    });

    static Chronicle Make(FakeGame g, Options? o = null)
    {
        var options = o ?? new Options();
        return new Chronicle(Facts(), ["T", "OTHER"], () => options);
    }

    static void Hours(Chronicle c, FakeGame g, int hours)
    {
        for (int i = 0; i < hours; i++)
        {
            g.GameHours += 1;
            // A zone load the next hour after the table answers (the player passes by): the town takes its next record.
            if (g.SiteNext(0) is { } next && g.GameHours % 24 == 12) g.Current = next;
            c.Step(g);
        }
    }

    static ulong HashOf(Chronicle c)
    {
        var h = new StateHasher();
        c.Hash(ref h);
        return h.Value;
    }

    internal static int Run()
    {
        // 1. baseline
        var g = new FakeGame();
        var c = Make(g);
        c.Step(g);
        Check(c.News.Count == 1 && c.News[0].Kind == NewsKind.Note, "a new game writes the opening note and nothing else");
        Check(c.TrackedSites == 1, "only the town the facts know is tracked");
        Hours(c, g, 30);
        Check(c.News.Count == 1, "a quiet day and a half writes no news");

        var transfer = new FakeGame();
        var transferNews = Make(transfer);
        transferNews.Step(transfer);
        transfer.Set("L", 2);
        Hours(transferNews, transfer, 24);
        Check(transferNews.News.Any(n => n.Kind == NewsKind.Town &&
            n.Text.Contains("fallen to The Raiders. Previously held by The Townsfolk.", StringComparison.Ordinal)),
            "town handover news identifies the old and new holders");

        // 2. the leader dies by the player's hand
        g.Set("L", 0, player: true);
        Hours(c, g, 1);
        Check(c.News.Any(n => n.Kind == NewsKind.Death && n.Text.Contains("Lord Lantern of The Townsfolk is dead, killed by your people")), "the death is news");
        Hours(c, g, 24);
        Check(c.News.Any(n => n.Kind == NewsKind.Town && n.Text.Contains("Testville has fallen and lies in ruins")), "the political day tells of the fall");
        Check(c.Published.Sites.Single().RecoveryDays == 3, "an active recovery clock publishes its remaining days");
        transfer.Set("L", 0);
        Hours(transferNews, transfer, 24);
        Hours(transferNews, transfer, 24);
        Check(transferNews.Published.Sites.Single().RecoveryDays == 2, "the countdown follows the political day");
        Check(c.News.Any(n => n.Kind == NewsKind.Recovery && n.Text.Contains("about 3 days")), "the ruin's clock starts and says when");
        Check(c.Clocks.ContainsKey("T"), "the clock runs");

        // 3. the days pass: the marker dies, the table answers resettled
        Hours(c, g, 24 * 4);
        Check(g.Unique("M").State == 0, "after the clock's days the marker unique dies");
        Check(c.News.Any(n => n.Text.Contains("Settlers of The Townsfolk have returned to Testville")), "the resettling is news");
        Check(!c.Clocks.ContainsKey("T"), "a resettled town has no clock");
        Check(c.Published.Sites.Single().Condition == "resettled", "the view shows the town resettled");

        // 4. save and load: the same state, the same future
        var ms = new MemoryStream();
        c.Write(ms);
        var g2 = new FakeGame { GameHours = g.GameHours, Current = g.Current };
        foreach (var (k, v) in g.Uniques) g2.Uniques[k] = v;
        var c2 = Make(g2);
        ms.Position = 0;
        Check(c2.Read(ms) is null, "the saved chronicle reads back");
        Check(HashOf(c2) == HashOf(c), "the loaded chronicle hashes as the saved one");
        Check(c2.News.Count == c.News.Count && c2.News.Last().Text == c.News.Last().Text, "the news survive the save");
        Hours(c, g, 48);
        Hours(c2, g2, 48);
        Check(HashOf(c2) == HashOf(c), "after the load both go on the same way");

        // 5. the way back: the leader is (as if) freed from death's state by another rule: the ruin no longer holds, the marker lives again
        g.Set("L", 2);
        Hours(c, g, 30);
        Check(c.News.Any(n => n.Kind == NewsKind.Capture), "a capture is news");
        Check(c.News.Any(n => n.Text.Contains("Testville has fallen to The Raiders")), "the table's next answer is news");
        Check(g.Unique("M").State == 1, "a ruin that no longer holds gives its marker back its life");

        // 6. determinism: the same game twice gives the same hash
        ulong Play()
        {
            var gg = new FakeGame();
            var cc = Make(gg);
            cc.Step(gg);
            Hours(cc, gg, 20); gg.Set("L", 0); Hours(cc, gg, 24 * 6); gg.Set("L", 2); Hours(cc, gg, 30);
            return HashOf(cc);
        }
        Check(Play() == Play(), "two runs of the same game hash alike");

        // 7. recovery off: no clock, the marker never dies
        var g3 = new FakeGame();
        var c3 = Make(g3, new Options { Recovery = false });
        c3.Step(g3);
        g3.Set("L", 0);
        Hours(c3, g3, 24 * 10);
        Check(g3.Unique("M").State == 1 && c3.Clocks.Count == 0, "with recovery off ruins stay ruins");

        // 8. the days setting overrides the town's own
        var g4 = new FakeGame();
        var c4 = Make(g4, new Options { RecoveryDays = 7 });
        c4.Step(g4);
        g4.Set("L", 0);
        Hours(c4, g4, 24 * 5);
        Check(g4.Unique("M").State == 1, "7 days set: after 5 the marker still lives");
        Hours(c4, g4, 24 * 4);
        Check(g4.Unique("M").State == 0, "7 days set: after 9 it is dead");

        // 9. a save of another version starts afresh instead of reading garbage
        var bad = new MemoryStream();
        new BinaryWriter(bad).Write(99);
        bad.Position = 0;
        Check(Make(new FakeGame()).Read(bad) is { } why && why.Contains("afresh"), "an unknown save version is refused with a reason");

        // 9b. a jailed leader whose entry is gone for a moment (a load, before the game re-seeds its start prisoners) is not "free again"
        var g6 = new FakeGame();
        g6.Set("L", 2);
        var c6 = Make(g6);
        c6.Step(g6);
        g6.Uniques.Remove("L");
        Hours(c6, g6, 3);
        Check(!c6.News.Any(n => n.Kind == NewsKind.Freed), "an absent entry right after a load is no release");
        g6.Set("L", 1);
        Hours(c6, g6, 1);
        Check(c6.News.Any(n => n.Kind == NewsKind.Freed), "a real release is still news");

        // 9c. a save made without the mod: the game re-seeds its start prisoners after the chronicle's first look; that is no capture
        var g7 = new FakeGame();
        var c7 = Make(g7);
        c7.Step(g7);                                  // baseline: L absent (the game has no entry yet)
        Hours(c7, g7, 2);
        g7.Set("L", 2);                               // the re-seed, within the first day
        Hours(c7, g7, 1);
        Check(!c7.News.Any(n => n.Kind == NewsKind.Capture), "a start prisoner re-seeded after an imported save's first look is no capture");
        g7.Set("L", 1);
        Hours(c7, g7, 1);
        g7.Set("L", 2);
        Hours(c7, g7, 1);
        Check(c7.News.Any(n => n.Kind == NewsKind.Capture), "a later capture of the same leader is news");
        var g8 = new FakeGame();
        var c8 = Make(g8);
        c8.Step(g8);
        Hours(c8, g8, 2);
        g8.Set("L", 2, player: true);                 // the player's own capture on the first day is always news
        Hours(c8, g8, 1);
        Check(c8.News.Any(n => n.Kind == NewsKind.Capture && n.Text.Contains("by your hand")), "the player's capture on the first day is news");

        // 10. news are capped
        var g5 = new FakeGame();
        var c5 = Make(g5, new Options { NewsKept = 50 });
        c5.Step(g5);
        for (int i = 0; i < 40; i++) { g5.Set("L", (byte)(i % 2 == 0 ? 2 : 1)); Hours(c5, g5, 1); }
        Check(c5.News.Count <= 50, "the chronicle keeps at most the news the setting allows");

        // 10b. (Kenshi Races R5) the race marker: dead from the first look while the race layer is on, alive again while it is off
        foreach (bool on in new[] { true, false })
        {
            var gm = new FakeGame();
            var fm = KuoLivingWorld.Facts.From(Facts().File with { RaceMarkers = [new RaceMarkerFact { Id = "RM", Name = "race marker", Faction = "F2" }] });
            fm.RaceLayerOn = on;
            var cm = new Chronicle(fm, ["T", "OTHER"], () => new Options());
            if (!on) gm.Set("RM", 0);                       // a save played with the race layer, loaded without it
            cm.Step(gm);
            Check(gm.Unique("RM").State == (on ? 0 : 1), $"with the race layer {(on ? "on" : "off")} the race marker is {(on ? "dead" : "alive")} at the first look");
            gm.Set("RM", (byte)(on ? 1 : 0));               // something else changed it: the next hour puts it back
            Hours(cm, gm, 2);
            Check(gm.Unique("RM").State == (on ? 0 : 1), $"  and stays {(on ? "dead" : "alive")} hour after hour");
            Check(cm.News.All(n => !n.Text.Contains("race marker")), "  the chronicle never names it");
        }

        // 11. the real facts file parses
        string? real = Environment.GetEnvironmentVariable("KUO_WORLD") ?? Path.Combine(AppContext.BaseDirectory, "kuo-world.json");
        if (File.Exists(real))
        {
            var f = FactsFile.Parse(File.ReadAllText(real));
            var facts = KuoLivingWorld.Facts.From(f);
            Check(facts.Problems.Count == 0, $"kuo-world.json reads cleanly ({string.Join("; ", facts.Problems)})");
            Check(f.Towns.Count > 200 && f.Leaders.Count > 100, $"kuo-world.json has the tables ({f.Towns.Count}) and the registry ({f.Leaders.Count})");
            Check(f.Towns.All(t => t.Rows.All(r => r.Record.Length > 0)), "every outcome names its record");
            Console.WriteLine($"facts     {f.Towns.Count} towns, {f.Towns.Sum(t => t.Rows.Count)} outcomes, {f.Leaders.Count} leaders, {f.Recovery.Count} clocks");
            // (Kenshi Races R4) the peoples' facts only with the race layer
            int nL = f.Leaders.Count(l => l.Needs == "kenshi.races"), nT = f.Towns.Count(t => t.Needs == "kenshi.races"), nC = f.Recovery.Count(c => c.Needs == "kenshi.races");
            // (Kenshi Races R5) and the nations, wars and neutral powers only the race layer brings
            int nN = f.Nations.Count(n => n.Needs == "kenshi.races"), nW = f.Wars.Count(w => w.Needs == "kenshi.races"), nU = f.Neutrals.Count(u => u.Needs == "kenshi.races");
            var off = f.WithRaceLayer(false, out int dropped);
            Check(nL > 0 && nT > 0 && nC > 0 && dropped == nL + nT + nC + nN + nW + nU && off.Leaders.All(l => l.Needs is null) && off.Towns.All(t => t.Needs is null)
                  && off.Recovery.All(c => c.Needs is null), $"without the race layer the peoples' {nL} heads, {nT} homes and {nC} clocks are left out");
            var offKeys = off.Nations.Select(n => n.Key).ToHashSet();
            Check(nN == 2 && nW == 1 && nU == 2 && off.Nations.All(n => n.Needs is null) && off.Neutrals.All(u => u.Needs is null)
                  && off.Wars.All(w => offKeys.Contains(w.A) && offKeys.Contains(w.B)) && off.Conquests.All(c => offKeys.Contains(c.Nation)),
                  $"  and its {nN} nations, {nW} war and {nU} neutral powers, with nothing left that names them");
            Check(f.RaceMarkers.Count == 1 && off.RaceMarkers.Count == 1 && f.Leaders.All(l => f.RaceMarkers.All(m => m.Id != l.Id)),
                  "the race marker is in the facts with and without the race layer, never a leader");
            Check(f.Towns.Any(t => t.Rows.Any(r => r.Faction is not null && f.RaceMarkers.Any(m => m.Faction == r.Faction))),
                  "a table row of the race marker's faction (the Throne of the Crab under the Tidebound) is in the facts");
            Check(ReferenceEquals(f.WithRaceLayer(true, out int none), f) && none == 0, "with the race layer every fact stays");
            var offFacts = KuoLivingWorld.Facts.From(off);
            Check(offFacts.Problems.Count == 0 && nT == f.Towns.Count - off.Towns.Count, "  and the facts without them read cleanly");
        }
        else Console.WriteLine($"note      {real} not found: the real facts were not read");

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      rules: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
