using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>A town its table gives to an enemy when its ruler falls (Stack to the Shek when Seta falls), stormed by its original nation: without a
/// "held again" row the nation never marches on it (a win could not be recorded); with one, one win gives it the town; when the ruler comes back
/// the row ends and the town is restored. A conquest is still won back as before.</summary>
static class RetakeCheck
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "pass" : "FAIL")}  {what}");
        if (ok) passes++; else failures++;
    }

    sealed record Rig(FakeWar G, Chronicle C, Warfare W, Career? K = null);

    static Rig Make(bool ownRow)
    {
        var f0 = WarRulesCheck.Facts();
        var file = f0.File with
        {
            // a second leader of the Townsfolk stays free, so their garrisons are not abandoned (Warfare.Abandon)
            Leaders = [.. f0.File.Leaders, new LeaderFact { Id = "L1b", Name = "Lady Lantern", Faction = "F1" }],
            Towns = [.. f0.File.Towns.Select(t => t.Town != "T" ? t : t with
            {
                Rows = [.. t.Rows, new RowFact { Record = "T.fallen", Name = "Testville (override) raiders", Condition = "occupied", Faction = "F2" },
                        new RowFact { Record = "T.again", Name = "Testville (held again by N1)", Condition = "normal", Faction = "F1" }],
            })],
            Conquests = ownRow
                ? [.. f0.File.Conquests, new ConquestFact { Town = "T", Name = "Testville", Nation = "N1", Faction = "F1", Marker = "CN", Record = "T.again", DefenceSquads = 3, Order = 1 }]
                : f0.File.Conquests,
        };
        var facts = Facts.From(file);
        var o = new Options { ByStrength = false, Skirmishes = false };
        var g = new FakeWar { FallsWithRuler = true, ForceRoll = 0.0 };
        var c = new Chronicle(facts, ["T", "E"], () => o);
        var (w, _) = PoliticsSystem.Wire(facts, c, () => o);
        c.Step(g);
        return new Rig(g, c, w);
    }

    /// <summary>(Task 5.1 Step 4b) Both towns claimed by the Third Realm (N3, its head L3): each table gives its town to the claimant while that claim is
    /// on and L3 lives free ("T.claim", "E.claim"). Testville's table puts the Raiders' conquest row (CT) and the Third Realm's own "held again" row
    /// (C3, <c>again</c>) first. Only the Raiders and the Third Realm are at war (the Townsfolk, Testville's own nation, stay out of it); the claimant
    /// marches from Emberhold.</summary>
    sealed class Claim { public bool T = true, E = true; }

    /// <param name="fourth">(Task 5.1) Adds a Fourth Realm (N4, no town) at war with the Raiders, with a conquest row of its own at Emberhold only: it
    /// has no claimant's row, so it has nowhere to march from.</param>
    static Rig MakeClaimed(Claim claim, bool fourth = false, bool keepLast = false)
    {
        var f0 = WarRulesCheck.Facts();
        var file = f0.File with
        {
            Factions = fourth ? new(f0.File.Factions) { ["F3"] = "The Claimants", ["F4"] = "The Far Folk" } : new(f0.File.Factions) { ["F3"] = "The Claimants" },
            Leaders = [.. f0.File.Leaders, new LeaderFact { Id = "L3", Name = "Regent Rook", Faction = "F3", Rank = "head" }],
            Towns = [.. f0.File.Towns.Select(t => t with
            {
                Rows = t.Town == "T"
                    ? [.. t.Rows, new RowFact { Record = "T.won3", Name = "Testville (held again by N3)", Condition = "occupied", Faction = "F3" },
                       new RowFact { Record = "T.claim", Name = "Testville (claimed by N3)", Condition = "occupied", Faction = "F3", Claim = new ClaimFact { Power = "N3", People = "keep" } }]
                    : [.. t.Rows, new RowFact { Record = "E.claim", Name = "Emberhold (claimed by N3)", Condition = "occupied", Faction = "F3", Claim = new ClaimFact { Power = "N3", People = "keep" } }],
            })],
            Nations = fourth
                ? [.. f0.File.Nations, new NationFact { Key = "N3", Name = "The Third Realm", Factions = ["F3"], KeepLastTown = keepLast }, new NationFact { Key = "N4", Name = "The Fourth Realm", Factions = ["F4"] }]
                : [.. f0.File.Nations, new NationFact { Key = "N3", Name = "The Third Realm", Factions = ["F3"], KeepLastTown = keepLast }],
            Wars = fourth ? [new WarFact { A = "N2", B = "N3", Chance = 1 }, new WarFact { A = "N2", B = "N4", Chance = 1 }] : [new WarFact { A = "N2", B = "N3", Chance = 1 }],
            Conquests = fourth
                ? [.. f0.File.Conquests, new ConquestFact { Town = "T", Name = "Testville", Nation = "N3", Faction = "F3", Marker = "C3", Record = "T.won3", DefenceSquads = 3, Order = 1, Again = true },
                   new ConquestFact { Town = "E", Name = "Emberhold", Nation = "N4", Faction = "F4", Marker = "C4", Record = "E.won4", DefenceSquads = 3, Order = 1 }]
                : [.. f0.File.Conquests, new ConquestFact { Town = "T", Name = "Testville", Nation = "N3", Faction = "F3", Marker = "C3", Record = "T.won3", DefenceSquads = 3, Order = 1, Again = true }],
            WarCampaigns = fourth ? new(f0.File.WarCampaigns) { ["F3"] = "WAR3", ["F4"] = "WAR4" } : new(f0.File.WarCampaigns) { ["F3"] = "WAR3" },
        };
        var facts = Facts.From(file);
        var o = new Options { ByStrength = false, Skirmishes = false };
        var g = new FakeWar
        {
            ForceRoll = 0.0,
            Tables = (w, site) => site == 0
                ? (w.Unique("CT").State == 0 ? "T.held" : w.Unique("C3").State == 0 ? "T.won3" : claim.T && w.Unique("L3").State == 1 ? "T.claim" : "T")
                : (w.Unique("CE").State == 0 ? "E.held" : claim.E && w.Unique("L3").State == 1 ? "E.claim" : "E"),
        };
        var c = new Chronicle(facts, ["T", "E"], () => o);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => o);
        c.Step(g);
        return new Rig(g, c, w, k);
    }

    /// <summary>Only the Third Realm's marches on Testville arrive.</summary>
    static bool ClaimantOnTestville(FakeWar.Camp cp) => cp.Faction == "F3" && cp.Target == 0;

    static void Days(Rig r, double days, Func<FakeWar.Camp, bool>? arrives = null)
    {
        for (int tick = 0; tick < (int)Math.Round(days * 240); tick++)
        {
            r.G.GameHours += 0.1;
            r.C.Step(r.G);
            r.W.Watch(r.G);
            foreach (var cp in r.G.Camps.Where(cp => cp.Phase == 0 && (arrives?.Invoke(cp) ?? true))) { cp.Phase = 1; cp.PhaseStart = r.G.GameHours; }
        }
    }

    static string Holder(Rig r) => r.C.HoldingNow(r.G, 0).Faction ?? "";
    static int Wins(Rig r, string to) => r.W.Ledger.Count(e => e.Assault && e.Town == "T" && e.To == to);

    /// <summary>Only the Townsfolk's marches on Testville arrive (the Raiders' own sieges would take it again: a real war, not this check's question).</summary>
    static bool OursOnTestville(FakeWar.Camp cp) => cp.Faction == "F1" && cp.Target == 0;

    internal static int Run()
    {
        var a = Make(ownRow: false);
        a.G.Set("L1", 0);
        Check(Holder(a) == "F2" && a.G.Unique("CT").State == 1, "its ruler falls: the table gives the town to the Raiders, with no marker dead");
        // (KUO Standalone) the Career page's called assault asks the same: a town that cannot be won back is not offered
        Check(!a.W.CallTargets(a.G, "N1").Any(t => t.Town == "T"), "without a row to record it, the Career page offers no call on it");
        Days(a, 40);
        // (3.22.0) then conquered over it by a third people, still with no row of its own: ending that conquest gives it to the Raiders, not to its nation
        var x = Make(ownRow: false);
        x.G.Set("CT", 0);
        Check(x.W.CallTargets(x.G, "N1").Any(t => t.Town == "T"), "taken with its ruler free: it can be won back");
        x.G.Set("L1", 0);
        Check(x.G.Unique("CT").State == 0 && !x.W.CallTargets(x.G, "N1").Any(t => t.Town == "T"), "taken, and its ruler gone: ending the conquest would not give it back, so it is not offered");
        Check(x.G.Unique("CT").State == 0 && x.G.Unique("L1").State == 0, "and asking changed nothing");
        Check(Wins(a, "N1") == 0 && !a.C.News.Any(n => n.Text.Contains("win back Testville") || n.Text.Contains("won back Testville")),
            "without a row to record it, no march to win it back and no false news in 40 days");

        var b = Make(ownRow: true);
        b.G.Set("L1", 0);
        Check(b.W.CallTargets(b.G, "N1").Any(t => t.Town == "T" && t.Retake), "with its own row the Career page offers a call to win it back");
        Days(b, 40, OursOnTestville);
        Check(Wins(b, "N1") == 1, $"with its own row the town is won back once in 40 days (won back {Wins(b, "N1")} time(s))");
        Check(Holder(b) == "F1" && b.G.Unique("CN").State == 0, "the table answers the winner, through its own row");
        Check(b.C.News.Count(n => n.Text.Contains("have won back Testville")) == 1, "the chronicle says it once");
        b.G.Set("L1", 1);
        Days(b, 1.5, _ => false);
        Check(b.G.Unique("CN").State == 1 && b.G.SiteNext(0) is null or "T" && Holder(b) == "F1", "the ruler is back: the row ends, the town is restored");
        b.G.Set("L1", 0);
        Check(Holder(b) == "F2", "a later fall counts again");

        var c = Make(ownRow: false);
        c.G.SetMarker("CT", true);
        Check(Holder(c) == "F2", "a conquest: the Raiders hold the town by their marker");
        Days(c, 3, OursOnTestville);
        Check(Wins(c, "N1") == 1 && c.G.Unique("CT").State == 1, "a conquest is won back as before, with no row of its own");

        // (Task 5.1 Step 4b) Claimants: a power's claim gives it a town no marker of which is dead; its own "held again" row (again) lets it win the town
        // back from an enemy, as a conquest of its own, and ends as the original nation's does: the claim gives it the town anyway, or its head is gone.
        var claimA = new Claim();
        var d = MakeClaimed(claimA);
        Check(Holder(d) == "F3", "a claim gives the town to the claimant, with no marker dead");
        d.G.SetMarker("CT", true);
        Check(Holder(d) == "F2", "the enemy takes the claimed town (its marker)");
        Days(d, 3, ClaimantOnTestville);
        Check(Wins(d, "N3") == 1 && Holder(d) == "F3", $"the claimant wins it back once in 3 days ({Wins(d, "N3")} time(s))");
        Check(d.G.Unique("C3").State == 1 && d.G.Unique("CT").State == 1 && Holder(d) == "F3",
            "the next day its own marker is alive again: the claim already gives it the town");
        Check(d.C.News.Count(n => n.Text.Contains("have taken Testville by storm")) == 1 && !d.C.News.Any(n => n.Text.Contains("won back Testville")),
            "the claimant's win is news of a conquest, never \"won back\" (it was not the town's own nation)");

        var claimB = new Claim();
        var e = MakeClaimed(claimB);
        e.G.SetMarker("CT", true);
        claimB.T = false;                      // Testville's claim stops holding (its head still lives; Emberhold's still holds)
        Days(e, 3, ClaimantOnTestville);
        Check(Wins(e, "N3") == 1 && e.G.Unique("C3").State == 0 && Holder(e) == "F3",
            "the claim no longer holds but the head lives: the marker stays and the claimant keeps the town by conquest");
        claimB.T = true;
        e.G.Set("L3", 0);                      // the claimant's head dies
        Days(e, 1.5, _ => false);
        Check(e.G.Unique("C3").State == 1 && Holder(e) == "F1" && e.C.News.Any(n => n.Text.Contains("abandon Testville")),
            "the claimant's head dies: its conquests end (Abandon) and the town follows its table without the claim");

        // (Task 5.1) A claimant whose only town falls (no claim on Emberhold) still marches from its claim on Testville to win it back; a nation with no
        // town and no claimant's row of its own (the Fourth Realm: only the Third Realm's row is at Testville) has nowhere to march from.
        var claimF = new Claim { E = false };
        var lone = MakeClaimed(claimF, fourth: true);
        lone.G.SetMarker("CT", true);
        Check(Holder(lone) == "F2" && lone.C.HoldingNow(lone.G, 1).Faction == "F2", "the claimant's only town falls: it holds no town");
        Check(lone.W.CallTargets(lone.G, "N3").Any(t => t.Town == "T"), "it can still be called on to win it back: it marches from its claim");
        Check(lone.W.CallTargets(lone.G, "N4").Count == 0, "a nation with no town and no claimant's row of its own has nowhere to march from");
        Days(lone, 3, ClaimantOnTestville);
        Check(Wins(lone, "N3") == 1 && Holder(lone) == "F3", $"the claimant with no town left wins it back once in 3 days ({Wins(lone, "N3")} time(s))");

        // (Task 5.5) keep_last_town: the Raiders never storm the Third Realm's last town (Meitou raises an army only from a nation's own towns, so a
        // nation that lost its last one could never march again); while it holds two, either can be stormed.
        var keepOne = MakeClaimed(new Claim { E = false }, keepLast: true);
        keepOne.G.Set("L3", 1);
        Check(keepOne.C.HoldingNow(keepOne.G, 1).Faction != "F3" && Holder(keepOne) == "F3", "the Third Realm holds Testville alone");
        Check(!keepOne.W.CallTargets(keepOne.G, "N2").Any(t => t.Town == "T"), "keep_last_town: its last town is no target for its enemy");
        Days(keepOne, 20, cp => cp.Faction == "F2" && cp.Target == 0);
        Check(Holder(keepOne) == "F3" && !keepOne.G.Camps.Any(cp => cp.Faction == "F2" && cp.Target == 0),
            "keep_last_town: in 20 days no march on its last town, and it keeps it");
        var keepTwo = MakeClaimed(new Claim(), keepLast: true);
        Check(Holder(keepTwo) == "F3" && keepTwo.C.HoldingNow(keepTwo.G, 1).Faction == "F3", "the Third Realm holds both towns");
        Check(keepTwo.W.CallTargets(keepTwo.G, "N2").Any(t => t.Town == "T"), "keep_last_town: with two towns, either can be stormed");
        var plainOne = MakeClaimed(new Claim { E = false });
        Check(plainOne.W.CallTargets(plainOne.G, "N2").Any(t => t.Town == "T"), "without the flag its last town can be stormed, as before");
        var kparsed = FactsFile.Parse("""{"nations": [{"key": "N3", "keep_last_town": true}, {"key": "N4"}]}""");
        Check(kparsed.Nations is [{ KeepLastTown: true }, { KeepLastTown: false }], "the facts' \"keep_last_town\" reads as NationFact.KeepLastTown, false when left out");

        // (Task 7.2, review R1 I-1) a won siege that leaves the town with its holder pays merit for beating the garrison, never "for the taking",
        // and gives no town to govern; a siege that takes the town still does both.
        var career = MakeClaimed(new Claim());
        var k = career.K!;
        k.Serve(career.G, "N2");
        k.Earn(career.G, "N2", 5000, "for the check");
        k.AssaultEnded(career.G, new Assault { Nation = "N2", Faction = "F2", Town = "T", Enemy = "N3", PlayerSaw = true, Kind = OpKind.Siege, Called = true }, 0, true, held: false);
        Check(k.Fiefs.Count == 0 && career.C.News.Any(n => n.Text.Contains("for beating the garrison of Testville"))
            && !career.C.News.Any(n => n.Text.Contains("for the taking of Testville") || n.Text.Contains("you called")),
            "a won siege that cannot hold the town: merit for beating its garrison, no \"taking\", no called bonus, no town to govern");
        k.AssaultEnded(career.G, new Assault { Nation = "N2", Faction = "F2", Town = "T", Enemy = "N3", PlayerSaw = true, Kind = OpKind.Siege }, 0, true);
        Check(k.Fiefs.Any(f => f.Town == "T") && career.C.News.Any(n => n.Text.Contains("for the taking of Testville")),
            $"a siege that takes it still pays for the taking and gives it to govern ({k.Fiefs.Count} town(s) governed)");

        // (Task 7.2, review R1 I-2) keep_last_town at the moment of victory: a siege picked while the keep-last nation held two towns (as two sieges,
        // its enemy's own and one the player called, or a common cause's strike, can be) arrives when the town is its last: beaten, but kept.
        var claimTwo = new Claim();
        var two = MakeClaimed(claimTwo, keepLast: true);
        Days(two, 1, _ => false);
        Check(two.W.Assaults.Any(a => a.Nation == "N2" && a.Kind == OpKind.Siege && a.Town == "T") && two.C.HoldingNow(two.G, 1).Faction == "F3",
            "the Raiders march on Testville while the Third Realm holds both its towns");
        claimTwo.E = false;                    // Emberhold leaves the Third Realm by its table (no storm): Testville is now its last town
        Days(two, 3, cp => cp.Faction == "F2" && cp.Target == 0);
        Check(Holder(two) == "F3" && two.C.HoldingNow(two.G, 1).Faction != "F3" && two.C.News.Any(n => n.Text.Contains("hold on to their last town")),
            $"keep_last_town at victory: the siege beats the garrison but the Third Realm keeps its last town, and the news says why ({Holder(two)})");
        Check(two.W.Won == 0 && Wins(two, "N2") == 0, $"the Wars page counts no assault that took a town ({two.W.Won})");

        // (Task 7.2, review R1 M-1) a claimant whose head is gone has nothing to march from: no march that can only fail (the engine raises an army
        // only from a nation's own towns: "NoHome"), and no Career call against its claim's town
        var noHead = MakeClaimed(new Claim { E = false });
        noHead.G.SetMarker("CT", true);
        noHead.G.Set("L3", 0);
        Days(noHead, 5, _ => false);
        Check(!noHead.G.Camps.Any(cp => cp.Faction == "F3") && noHead.W.CallTargets(noHead.G, "N3").Count == 0,
            $"a claimant with no town and no free head never marches in 5 days and is offered no call ({noHead.G.Camps.Count(cp => cp.Faction == "F3")} march(es))");

        // The facts' own words: "again" is read from the facts file (snake case), and false when left out.
        var parsed = FactsFile.Parse("""{"conquests": [{"town": "T", "nation": "N3", "marker": "C3", "again": true}, {"town": "E", "nation": "N1", "marker": "CE"}]}""");
        Check(parsed.Conquests is [{ Again: true }, { Again: false }], "the facts' \"again\" reads as ConquestFact.Again, false when left out");

        // Abandon ends a claimant's conquests only if the registry knows its head: in the facts in use (kuo-world.json), every nation with a claim row
        // or an "again" row has a leader of its own factions.
        string real = Environment.GetEnvironmentVariable("KUO_WORLD") ?? Path.Combine(AppContext.BaseDirectory, "kuo-world.json");
        if (File.Exists(real))
        {
            var f = FactsFile.Parse(File.ReadAllText(real));
            var claimants = f.Nations.Where(n => f.Conquests.Any(c => c.Again && c.Nation == n.Key)
                || f.Towns.Any(t => t.Rows.Any(r => r.Claim?.Power == n.Key))).ToList();
            var headless = claimants.Where(n => !f.Leaders.Any(l => l.Faction is not null && n.Factions.Contains(l.Faction))).Select(n => n.Key).ToList();
            Check(headless.Count == 0, $"every claimant nation of the facts in use has its head in the registry ({claimants.Count} claimant nation(s): " +
                $"{string.Join(", ", claimants.Select(n => n.Key))}; without a head: {string.Join(", ", headless)})");
            // (Task 7.2, review R1 M-5) an edition's facts (KUO Standalone's) have claimants: 0 there means the check looked at nothing
            Check(f.Edition is null || claimants.Count > 0, $"an edition's facts name at least one claimant nation ({claimants.Count})");
        }
        else Console.WriteLine($"note      {real} not found: the claimants' heads were not looked up");

        Console.WriteLine($"retake: {passes} pass, {failures} fail");
        return failures == 0 ? 0 : 1;
    }
}
