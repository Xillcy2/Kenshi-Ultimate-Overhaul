using System.Text.Json;
using KuoLivingWorld;
using Meitou.Simulation;

namespace KuoLivingWorldCheck;

/// <summary>
/// (1.2.0) The player's hand in the war, over a fake world of four towns on the x axis: the Big Realm (Bigwall x 60000 and Bigkeep x 200000, 20 squads
/// each), the Small Realm (Smallhold x 0, 8 squads: its main town, with a reinforced row) and the Third Realm (Thirdton x 80000, 12 squads). The Big
/// Realm is at war with both (chance 0.5: a roll of 0.999 keeps the world quiet); the Small and Third Realms may ally against it. Conquest rows:
/// Smallhold and Thirdton by the Big Realm, Bigwall by the Small Realm, Bigkeep by the Third Realm. Strengths at the start: Big 160, Small 32
/// (guerrilla, 0.2), Third 48 (raiding, 0.3); a levy of a quarter of the men, so the Big Realm's army (40) can storm Smallhold and Thirdton.
/// </summary>
static class HandRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static JsonElement Rank(string name, int merit) => JsonDocument.Parse($"[\"{name}\", {merit}]").RootElement;

    internal sealed class Rig
    {
        public required FakeMap G;
        public required Chronicle C;
        public required Warfare W;
        public required Career K;
        public required Options O;
        public required Facts F;
    }

    static Facts HandFacts(InfluenceRules? influence = null, double truceRefuseRatio = 1.5) => KuoLivingWorld.Facts.From(new FactsFile
    {
        Format = FactsFile.ExpectedFormat,
        Factions = new() { ["BF"] = "The Big Folk", ["SF"] = "The Small Folk", ["TF"] = "The Third Folk", ["XF"] = "Slaves", ["PF"] = "Prison Camp" },
        Leaders =
        [
            new LeaderFact { Id = "LB", Name = "Lord Big", Faction = "BF" }, new LeaderFact { Id = "LS", Name = "Chief Small", Faction = "SF" },
            new LeaderFact { Id = "LT", Name = "Chief Third", Faction = "TF" },
        ],
        Towns =
        [
            new TownFact { Town = "S1", Name = "Smallhold", Faction = "SF", Rows =
                [new RowFact { Record = "S1.held", Name = "Smallhold (held by Big)", Condition = "occupied", Faction = "BF" },
                 new RowFact { Record = "S1.reinforced", Name = "Smallhold (reinforced)", Condition = "reinforced", Faction = "SF" }] },
            new TownFact { Town = "B1", Name = "Bigwall", Faction = "BF", Rows = [new RowFact { Record = "B1.held", Name = "Bigwall (held by Small)", Condition = "occupied", Faction = "SF" }] },
            new TownFact { Town = "B2", Name = "Bigkeep", Faction = "BF", Rows = [new RowFact { Record = "B2.held", Name = "Bigkeep (held by Third)", Condition = "occupied", Faction = "TF" }] },
            new TownFact { Town = "T1", Name = "Thirdton", Faction = "TF", Rows = [new RowFact { Record = "T1.held", Name = "Thirdton (held by Big)", Condition = "occupied", Faction = "BF" }] },
        ],
        Nations =
        [
            new NationFact { Key = "big", Name = "The Big Realm", Factions = ["BF"] },
            new NationFact { Key = "small", Name = "The Small Realm", Factions = ["SF"] },
            new NationFact { Key = "third", Name = "The Third Realm", Factions = ["TF"] },
        ],
        Wars = [new WarFact { A = "big", B = "small", Chance = 0.5 }, new WarFact { A = "big", B = "third", Chance = 0.5 }],
        Skirmish = new SkirmishRules { LevyShare = 0.25 },
        Conquests =
        [
            new ConquestFact { Town = "S1", Name = "Smallhold", Nation = "big", Faction = "BF", Marker = "CS1", Record = "S1.held", DefenceSquads = 20 },
            new ConquestFact { Town = "B1", Name = "Bigwall", Nation = "small", Faction = "SF", Marker = "CB1", Record = "B1.held", DefenceSquads = 8 },
            new ConquestFact { Town = "B2", Name = "Bigkeep", Nation = "third", Faction = "TF", Marker = "CB2", Record = "B2.held", DefenceSquads = 12 },
            new ConquestFact { Town = "T1", Name = "Thirdton", Nation = "big", Faction = "BF", Marker = "CT1", Record = "T1.held", DefenceSquads = 20 },
        ],
        WarCampaigns = new() { ["BF"] = "WARB", ["SF"] = "WARS", ["TF"] = "WART" },
        // (3.7.0) the Big Realm is five times the Small Realm: it refuses the Small Realm a truce unless a check raises truce_refuse_ratio
        WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, TruceAfterDefeats = 3, TruceDays = 5, DefencePerSquad = 4, TruceRefuseRatio = truceRefuseRatio },
        Career = new CareerRules
        {
            Ranks = [Rank("Recruit", 0), Rank("Soldier", 40), Rank("Sergeant", 100), Rank("Captain", 200), Rank("Commander", 400)],
            Purse = [0, 0, 0, 0, 0], Stipend = [0, 0, 0, 0, 0], StipendDays = 7, FiefsPerRank = [0, 0, 0, 0, 0], FiefRank = 3,
            TributeDays = 7, TributePerSquad = 100,
        },
        Defence = new() { ["S1"] = 8, ["B1"] = 20, ["B2"] = 20, ["T1"] = 12 },
        Influence = influence ?? new InfluenceRules(),
        AllianceOptions = [new AllianceFact { A = "small", B = "third" }],
        Deeds =
        [
            new DeedFact { Nation = "small", Kind = "freed_slaves", Factions = ["XF"] },
            new DeedFact { Nation = "third", Kind = "freed_captives", From = "big", Prisons = ["PF"] },
        ],
        Reinforced = [new ReinforceFact { Town = "S1", Name = "Smallhold", Nation = "small", Faction = "SF", Marker = "RS1", Record = "S1.reinforced", Squads = 4 }],
    });

    static readonly string[] Records = ["S1", "B1", "B2", "T1"];
    const int S1 = 0, B1 = 1, B2 = 2, T1 = 3;

    internal static Rig Make(Options? o = null, InfluenceRules? influence = null, double roll = 0.999, double truceRefuseRatio = 1.5)
    {
        var options = o ?? new Options();
        var facts = HandFacts(influence, truceRefuseRatio);
        var g = new FakeMap(Records, [0, 60000, 200000, 80000], new() { ["S1"] = "CS1", ["B1"] = "CB1", ["B2"] = "CB2", ["T1"] = "CT1" }, new() { ["S1"] = "RS1" })
        { ForceRoll = roll };
        var c = new Chronicle(facts, Records, () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new Rig { G = g, C = c, W = w, K = k, O = options, F = facts };
    }

    internal static void Pass(Rig r, double hours)
    {
        for (int i = 0; i < (int)Math.Round(hours * 10); i++)
        {
            r.G.GameHours += 0.1;
            r.C.Step(r.G);
            r.W.Watch(r.G);
        }
    }

    /// <summary>Days, every camp on the march put at its town at noon.</summary>
    internal static void Days(Rig r, int days)
    {
        for (int d = 0; d < days; d++)
        {
            Pass(r, 12);
            foreach (var cp in r.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = r.G.GameHours; }
            Pass(r, 12);
        }
    }

    internal static ulong HashOf(Rig r)
    {
        var h = new StateHasher();
        r.C.Hash(ref h);
        r.W.Hash(ref h);
        r.K.Hash(ref h);
        return h.Value;
    }

    internal static bool News(Rig r, string text, NewsKind? kind = null) =>
        r.C.News.Any(n => (kind is null || n.Kind == kind) && n.Text.Contains(text, StringComparison.Ordinal));

    internal static int Count(Rig r, string text) => r.C.News.Count(n => n.Text.Contains(text, StringComparison.Ordinal));

    // ---------------------------------------------------------------- (3.7.0) truces: who asks, who agrees, who regroups

    /// <summary>(3.7.0, a player's report: "do you think it's weird that the HN could get the HNO to agree to a truce after messing up 3 small raids?")
    /// The Small Realm (strength 32) and the Big Realm (160) at war (war 0); the Big Realm and the Third Realm (48) too (war 1). Defeats are booked
    /// straight onto the war layer, as Finish books them.</summary>
    static void Truces()
    {
        // 51. Raids beaten off count half: five of them are not yet three defeats.
        var r = Make();
        int day = r.C.Day;
        var raid = new Assault { Nation = "small", Enemy = "big", Kind = OpKind.Raid };
        for (int i = 0; i < 5; i++) r.W.Defeated(r.G, raid, 0, day);
        Check(!r.W.Truce(0) && !r.W.Regrouping(0, "small", day) && r.W.SetbacksInHalves(0, "small") == 5 && !News(r, "truce"),
            "five raids beaten off are two and a half defeats: no one reconsiders the war yet");
        // 52. The sixth: the weaker side asks; the Big Realm, five times as strong and unhurt, refuses and presses on; the Small Realm regroups.
        r.W.Defeated(r.G, raid, 0, day);
        Check(!r.W.Truce(0) && News(r, "The Small Realm ask the Big Realm for a truce and are refused (they are 5 times as strong and press their advantage)"),
            "the much stronger side refuses a truce");
        Check(r.W.Regrouping(0, "small", day) && r.W.Regrouping(0, "small", day + 4) && !r.W.Regrouping(0, "small", day + 5) && r.W.InForce(0, "small")
              && r.W.SetbacksInHalves(0, "small") == 0, "refused, the asker regroups for regroup_days and its count starts again");
        Check(News(r, $"They send no attack against the Big Realm until day {day + 5}, and then march in force."), "the regroup is news, with its day");
        Check(r.W.Lines(r.G).Any(l => l.Contains($"regrouping until day {day + 5}, then marching in force")), "the Wars page shows the regroup");
        // 53. Asked again within truce_ask_days: it does not ask; it regroups again.
        var siege = new Assault { Nation = "small", Enemy = "big", Kind = OpKind.Siege };
        for (int i = 0; i < 3; i++) r.W.Defeated(r.G, siege, 0, day + 2);
        Check(!r.W.Truce(0) && News(r, $"the Big Realm refused them a truce on day {day}"), "a refused side does not ask again before truce_ask_days");
        // 54. A side that is not overwhelmed agrees (truce_refuse_ratio raised): the truce comes and the regroups end.
        var a = Make(truceRefuseRatio: 100);
        int d2 = a.C.Day;
        for (int i = 0; i < 3; i++) a.W.Defeated(a.G, siege, 0, d2);
        Check(a.W.Truce(0) && News(a, "The Small Realm ask for a truce (they are the weaker side, 0.2 to 1) and the Big Realm agree"),
            "a weaker side that is not refused gets its truce");
        // 55. The stronger side beaten three times does not ask for a truce: it regroups and comes back in force.
        var b = Make();
        int d3 = b.C.Day;
        var big = new Assault { Nation = "big", Enemy = "small", Kind = OpKind.Siege };
        for (int i = 0; i < 3; i++) b.W.Defeated(b.G, big, 0, d3);
        Check(!b.W.Truce(0) && b.W.Regrouping(0, "big", d3) && b.W.InForce(0, "big")
              && News(b, "The Big Realm pull back to regroup (they are still the stronger side, 5 to 1, and can afford their losses)"),
            "the stronger side does not beg for a truce: it regroups");
        Check(!b.W.Regrouping(1, "big", d3), "its other war goes on");
        // 56. War-weary, even the stronger side asks, and an enemy that is not much the stronger agrees.
        var c = Make();
        int d4 = c.C.Day;
        c.W.AddLoss(c.G, "big", 70);
        var vsThird = new Assault { Nation = "big", Enemy = "third", Kind = OpKind.Siege };
        for (int i = 0; i < 3; i++) c.W.Defeated(c.G, vsThird, 1, d4);
        Check(c.W.Truce(1) && !c.W.Truce(0) && News(c, "The Big Realm ask for a truce (they have lost 44% of their men) and the Third Realm agree"),
            $"a war-weary side asks and gets its truce ({c.W.Weariness(c.G, "big"):P0} lost)");
        // 57. Without strength deciding the war, 1.0's rule: three defeats and the truce comes.
        var o = Make(o: new Options { ByStrength = false });
        int d5 = o.C.Day;
        for (int i = 0; i < 3; i++) o.W.Defeated(o.G, siege, 0, d5);
        Check(o.W.Truce(0) && News(o, "The Small Realm ask for a truce: The Big Realm and The Small Realm lay down their arms"), "by_strength off: the old truce");
        // 58. Saved and loaded: the regroup, the in-force march and the refused ask survive and hash alike.
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, r.C, r.W, r.K);
        ms.Position = 0;
        var back = Make();
        foreach (var kv in r.G.Uniques) back.G.Uniques[kv.Key] = kv.Value;
        back.G.GameHours = r.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, back.C, back.W, back.K);
        Check(notes.Count == 0 && back.W.Regrouping(0, "small", day + 6) == r.W.Regrouping(0, "small", day + 6) && back.W.InForce(0, "small")
              && HashOf(back) == HashOf(r), $"the regroup survives a save ({string.Join("; ", notes)})");
    }

    // ---------------------------------------------------------------- part 1: the war's turns, and the strong side's answer

    static void Turns()
    {
        // 21. The baseline: the first look of a world is no news.
        var m = Make();
        Days(m, 2);
        Check(m.W.PostureOf(m.G, "small", "big", m.O) == Posture.Guerrilla && m.W.PostureOf(m.G, "third", "big", m.O) == Posture.Raiding,
            $"the fake world's postures: the Small Realm guerrilla ({m.W.Ratio(m.G, "small", "big", m.O):0.00}), the Third Realm raiding");
        Check(m.W.Shifts == 0 && !m.C.News.Any(n => n.Text.Contains(" now ", StringComparison.Ordinal)), "no news of postures at the baseline");

        // 21b. The baseline is the world's first political hour: recruits paid in its first day are news at its first political day.
        var early = Make();
        early.K.Serve(early.G, "small");
        early.G.Money = 100000;
        Pass(early, 1.2);                    // the first political hour: the looks are taken
        early.W.Recruit(early.G, 10);
        Pass(early, 18);                     // the first political day
        Check(News(early, "Swelled by new recruits, the Small Realm now raid the Big Realm's towns."), "recruits paid in a world's first day are news at its first political day");
        var late = Make();
        late.K.Serve(late.G, "small");
        late.G.Money = 100000;
        late.W.Recruit(late.G, 10);          // before the first political hour: part of the first look
        Pass(late, 19);
        Check(late.W.Shifts == 0, "what was so before the world's first political hour is the baseline, no news");

        // 21c. (2.1.0) A nation storms an enemy's towns only with a conquest row for one; else its news of the war's turns says raids.
        Check(m.W.Storms("small", "big") && m.W.Storms("big", "small") && !m.W.Storms("small", "third") && !m.W.Storms("third", "small"),
            "a nation storms an enemy's towns only where it has a conquest row (the Small Realm: Bigwall; none against the Third Realm)");

        // 22. Recruits lift a posture: news with the cause, the day after.
        m.K.Serve(m.G, "small");
        m.G.Money = 100000;
        m.W.Recruit(m.G, 10);
        Check(m.W.PostureOf(m.G, "small", "big", m.O) == Posture.Raiding, $"10 recruits lift the Small Realm to raiding ({m.W.Ratio(m.G, "small", "big", m.O):0.000})");
        Days(m, 1);
        Check(News(m, "Swelled by new recruits, the Small Realm now raid the Big Realm's towns.", NewsKind.War), "the rise is news, with its cause (recruits)");
        Check(m.W.Shifts == 1, "one turn");
        // the strong side answers: the Big Realm turns on the rising Small Realm
        Check(News(m, "Alarmed by the rise of the Small Realm, the Big Realm turn their armies on them."), "the strong side's answer is news");
        Check(m.W.Focus("big") == "small", "and the Big Realm marches on the Small Realm first");

        // 23. Recruits fade: the posture falls back, with its cause.
        int before = m.W.Shifts;
        Days(m, 12);
        Check(m.W.Shifts == before + 1 && News(m, "With their new recruits gone, the Small Realm are reduced to ambushes on the Big Realm's roads."),
            $"faded recruits drop the posture back, with its cause ({m.W.RecruitsIn("small"):0.0} left)");
        Check(Count(m, "Alarmed by the rise") == 1, "a fall brings no answer");

        // 24. The cause: the part of the ratio that moved most.
        var was = new SideLook(Posture.Offensive, 100, 0, 0, 1, 0, 160, 0, 0, 1, 0);
        var now = was with { Posture = Posture.Raiding, Loss = 20, EnemyRecruits = 5 };
        Check(Warfare.Cause(was, now, rise: false) == (true, "losses"), "a fall from losses names the losses");
        var up = was with { Posture = Posture.Raiding, EnemyMen = 220 };
        Check(Warfare.Cause(was, up, rise: false) == (false, "towns"), "a fall from the enemy's towns names the enemy's towns");
        var ally = new SideLook(Posture.Guerrilla, 32, 0, 0, 1, 0, 160, 0, 0, 1, 0) with { };
        Check(Warfare.Cause(ally, ally with { Posture = Posture.Raiding, Ally = 10 }, rise: true) == (true, "allies"), "a rise from allies names the allies");

        // 25. The strong side's march: its rising enemy's towns first, though another enemy's town is nearer (Thirdton 20 km from Bigwall).
        var f0 = Make(roll: 0.1);
        Pass(f0, 17.2);
        var first = f0.G.Camps.FirstOrDefault(cp => cp.Faction == "BF");
        Check(first is not null && first.Target == T1, $"without an answer the Big Realm marches on the nearest enemy town, Thirdton (target {first?.Target})");
        var f1 = Make(roll: 0.999);
        f1.K.Serve(f1.G, "small");
        f1.G.Money = 100000;
        Days(f1, 1);
        f1.W.Recruit(f1.G, 10);
        Days(f1, 1);
        f1.G.ForceRoll = 0.1;
        Pass(f1, 17.2);
        var answer = f1.G.Camps.FirstOrDefault(cp => cp.Faction == "BF");
        Check(f1.W.Focus("big") == "small" && answer is not null && answer.Target == S1, $"turned on the Small Realm, it marches on Smallhold first (target {answer?.Target})");

        // 26. Settings off: no news of turns, no answer.
        var off = Make(new Options { PostureNews = false });
        off.K.Serve(off.G, "small");
        off.G.Money = 100000;
        Days(off, 1);
        off.W.Recruit(off.G, 10);
        Days(off, 2);
        Check(off.W.Shifts == 0 && off.W.Focus("big") is null, "with the news of turns off there is no news and no answer");
        var calm = Make(new Options { StrongReact = false });
        calm.K.Serve(calm.G, "small");
        calm.G.Money = 100000;
        Days(calm, 1);
        calm.W.Recruit(calm.G, 10);
        Days(calm, 2);
        Check(calm.W.Shifts == 1 && calm.W.Focus("big") is null && !News(calm, "Alarmed"), "with the strong side's answer off the turn is news, with no answer");
        var weak = Make(new Options { ByStrength = false });
        Days(weak, 3);
        Check(weak.W.Shifts == 0, "without strength deciding the war there are no turns");
    }

    // ---------------------------------------------------------------- part 2: the assault the player calls

    static void Calls()
    {
        // 27. Only from Sergeant.
        var m = Make();
        m.K.Serve(m.G, "small");
        Days(m, 1);
        m.W.Call(m.G, "B1");
        Check(!m.G.Camps.Any() && News(m, "You cannot call an assault: only a Sergeant or higher may call one (you are a Recruit)."), "a Recruit cannot call an assault");

        // 28. A Sergeant sees the towns its nation could storm, nearest first.
        m.K.Earn(m.G, "small", 100, "for the checks");
        var targets = m.W.CallTargets(m.G, "small");
        Check(targets.Count == 1 && targets[0].Town == "B1" && !targets[0].Retake, $"the Small Realm could storm Bigwall (its conquest row) and nothing else ({targets.Count})");
        var hand = m.W.Hand(m.G);
        Check(hand.Targets.Count == 1 && hand.Targets[0].Label.StartsWith("Bigwall", StringComparison.Ordinal) && hand.Call.StartsWith("As a Sergeant", StringComparison.Ordinal),
            $"the Career page offers it ({hand.Call})");

        // 29. The call: the nation's own army marches, though its posture (guerrilla) would never storm Bigwall.
        m.W.Call(m.G, "B1");
        var camp = m.G.Camps.FirstOrDefault(cp => cp.Faction == "SF");
        Check(camp is not null && camp.Target == B1 && camp.Forces == m.W.Army(m.G, "small", m.O), $"at the call the Small Realm's army marches on Bigwall (forces {camp?.Forces})");
        Check(m.W.Assaults.Any(a => a.Called && a.Town == "B1") && News(m, "At your call, the Small Realm march on Bigwall"), "it is a called assault, and news says who called it");
        Check(m.W.PostureOf(m.G, "small", "big", m.O) == Posture.Guerrilla, "the posture is unchanged: the gates are waived for this assault only");

        // 30. One at a time.
        m.W.Call(m.G, "B1");
        Check(m.G.Camps.Count(cp => cp.Faction == "SF") == 1 && News(m, "the assault you called on Bigwall is under way"), "one called assault at a time");

        // 30b. (KUO Standalone, step 6 live finding) The engine finds no town to march from ("NoHome"): the player reads why in words. A town
        // the nation is due but the player stands in changes only once the player leaves it (the engine never swaps a loaded town's people).
        var nh = Make();
        nh.K.Serve(nh.G, "small");
        nh.K.Earn(nh.G, "small", 100, "for the checks");
        Days(nh, 1);
        nh.G.StartFails = "NoHome";
        nh.W.Call(nh.G, "B1");
        Check(!nh.G.Camps.Any() && News(nh, "cannot answer your call to march on Bigwall: they hold no town their army can march from")
            && !nh.C.News.Any(n => n.Text.Contains("NoHome", StringComparison.Ordinal)), "a call the engine cannot start for want of a home says so in words");
        nh.G.SetMarker("CS1", true);       // Smallhold is now due to the Big Realm (its conquest row), and the player stands in it
        nh.G.PlayerSite = S1;
        Check(nh.W.NoHomeWords(nh.G, "big") == "Smallhold becomes theirs only once you leave it (the game changes a town's people when nobody is there to see it)",
            $"when the town they are due is the one the player stands in, the words say to leave it ({nh.W.NoHomeWords(nh.G, "big")})");
        nh.G.PlayerSite = -1;
        Check(nh.W.NoHomeWords(nh.G, "big").StartsWith("they hold no town", StringComparison.Ordinal), "with the player away, the plain words");

        // 31. With the player in the town the fight decides it: won, the town changes hands, merit for the assault and for the call.
        m.G.PlayerSite = B1;
        m.G.Defenders = 0;
        if (camp is not null) { camp.Phase = 1; camp.PhaseStart = m.G.GameHours; camp.Loaded = true; }
        Pass(m, 0.5);
        Check(camp is { EndedVictory: true } && m.W.Ledger.Any(e => e.Town == "B1" && e.To == "small" && e.Assault), "the called assault the player stood at is won by the fight: Bigwall changes hands");
        Check(m.K.Merit.GetValueOrDefault("small") == 100 + 40 + 60 && m.W.CallsWon == 1, $"merit for the assault and for the call ({m.K.Merit.GetValueOrDefault("small")})");
        Check(News(m, "for the assault on Bigwall you called"), "the call's merit is news");
        m.G.PlayerSite = -1;
        m.G.Defenders = -1;

        // 31b. A called assault the player waits for at its town is not met in the field (the fight at the town decides it); without the player it
        // can be, as any march.
        var fw = Make();
        fw.K.Serve(fw.G, "small");
        fw.K.Earn(fw.G, "small", 100, "for the checks");
        Days(fw, 1);
        fw.G.PlayerSite = B1;
        fw.W.Call(fw.G, "B1");
        fw.G.ForceRoll = 0.1;                // the interception roll (0.35) passes
        Pass(fw, 1);
        Check(fw.W.Battles == 0 && fw.W.Assaults.Any(x => x.Called && !x.Met), "with the player at the town, the called march is not met in the field");
        var fa = Make();
        fa.K.Serve(fa.G, "small");
        fa.K.Earn(fa.G, "small", 100, "for the checks");
        Days(fa, 1);
        fa.W.Call(fa.G, "B1");
        fa.G.ForceRoll = 0.1;
        Pass(fa, 1);
        Check(fa.W.Battles == 1, "without the player there it can be, as any march");
        // 31c. A march the player is with (a squad of it within 300 m of a player character, loaded or a stand-in on the road) is seen: it is not
        // met in the field, called or not (live run 2026-11-13: the called army was broken by the unseen roll while the player walked with it).
        var fm = Make();
        fm.K.Serve(fm.G, "small");
        fm.K.Earn(fm.G, "small", 100, "for the checks");
        Days(fm, 1);
        fm.G.PlayerMarching = true;
        fm.W.Call(fm.G, "B1");
        fm.G.ForceRoll = 0.1;
        Pass(fm, 1);
        Check(fm.W.Battles == 0 && fm.W.Assaults.Any(x => x.Called && !x.Met), "with the player marching with it, the called march is not met in the field");
        fm.G.PlayerMarching = false;
        Pass(fm, 1);
        Check(fm.W.Battles == 1, "the player gone, the march can be met again (the roll was not spent)");

        // 32. Every call_cooldown_days.
        m.W.Call(m.G, "B1");
        Check(News(m, "You cannot call an assault: you may call the next one on day"), "the next call waits its days");

        // 33. Without the player there it is the ordinary unseen roll; a loss counts as a defeat; three bring a truce, and no call during a truce.
        var u = Make(influence: new InfluenceRules { CallCooldownDays = 0 }, truceRefuseRatio: 100);   // (3.7.0) the Big Realm agrees
        u.K.Serve(u.G, "small");
        u.K.Earn(u.G, "small", 100, "for the checks");
        Days(u, 1);
        for (int i = 0; i < 3; i++)
        {
            u.W.Call(u.G, "B1");
            foreach (var cp in u.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = u.G.GameHours; }
            Pass(u, 4);
        }
        Check(u.W.Lost == 3 && !u.W.Ledger.Any() && News(u, "The assault of The Small Realm on Bigwall is thrown back from the walls"),
            $"unseen, the called assaults are rolled like any other and lost ({u.W.Lost})");
        Check(u.W.Truce(0) && u.W.CallTargets(u.G, "small").Count == 0, "three lost in a row bring a truce, and nothing can be called against the enemy in it");
        u.W.Call(u.G, "B1");
        Check(u.G.Camps.Count(cp => cp.Faction == "SF") == 3 && News(u, "The Small Realm cannot storm Bigwall now."), "a call during a truce is refused");

        // 34. A town held after a taking cannot be called against for the 8 days.
        var h = Make(roll: 0.0);
        h.K.Serve(h.G, "third");
        h.K.Earn(h.G, "third", 100, "for the checks");
        for (int i = 0; i < 4 && !h.W.Ledger.Any(e => e.Town == "T1"); i++) Days(h, 1);
        int taken = h.W.Ledger.FirstOrDefault(e => e.Town == "T1").Day;
        Check(h.W.Ledger.Any(e => e.Town == "T1" && e.To == "big"), "the Big Realm takes Thirdton");
        h.G.ForceRoll = 0.999;
        Check(!h.W.CallTargets(h.G, "third").Any(t => t.Town == "T1"), "Thirdton is held: no call to win it back in the days after");
        while (h.C.Day < taken + 8) Pass(h, 1);
        Check(h.W.CallTargets(h.G, "third").Any(t => t.Town == "T1" && t.Retake), $"after 8 days the Third Realm may be called to win it back (day {h.C.Day})");

        // 35. The setting off: no call.
        var off = Make(new Options { CallAssaults = false });
        off.K.Serve(off.G, "small");
        off.K.Earn(off.G, "small", 100, "for the checks");
        Days(off, 1);
        off.W.Call(off.G, "B1");
        Check(!off.G.Camps.Any() && News(off, "calling assaults is off"), "with calling assaults off nothing is called");

        // 36. A called assault survives the save.
        var a = Make();
        a.K.Serve(a.G, "small");
        a.K.Earn(a.G, "small", 100, "for the checks");
        Days(a, 1);
        a.W.Call(a.G, "B1");
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Make();
        b.G.GameHours = a.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Check(notes.Count == 0 && b.W.Assaults.Any(x => x.Called && x.Town == "B1") && b.W.Calls == 1, $"the called assault and the tally survive the save ({string.Join("; ", notes)})");
    }

    // ---------------------------------------------------------------- part 3: the war chest

    static void Chest()
    {
        // 37. Recruits cost money: refused without it, paid with it.
        var m = Make();
        m.K.Serve(m.G, "third");
        Days(m, 1);
        m.W.Recruit(m.G, 10);
        Check(m.W.RecruitsIn("third") == 0 && News(m, "10 recruits cost 4000 cats; you have 0."), "recruits need the money first");
        m.G.Money = 50000;
        double army0 = m.W.Army(m.G, "third", m.O), strength0 = m.W.Strength(m.G, "third", m.O);
        m.W.Recruit(m.G, 20);
        Check(m.W.RecruitsIn("third") == 20 && m.G.Money == 50000 - 8000 && News(m, "Your silver puts 20 new recruits in the Third Realm's ranks (8000 cats)."),
            "20 recruits for 8000 cats, and the news");
        Check(m.W.Strength(m.G, "third", m.O) == strength0 + 20 && m.W.Army(m.G, "third", m.O) > army0,
            $"recruits count in its strength and its army ({strength0} -> {m.W.Strength(m.G, "third", m.O)}, army {army0} -> {m.W.Army(m.G, "third", m.O)})");

        // 38. At most half its men; in steps.
        m.W.Recruit(m.G, 50);
        Check(m.W.RecruitsIn("third") == 20 && News(m, "The Third Realm can take no more recruits now"), "no more than half its men (48: 24) in recruits, in steps of 10");
        var hand = m.W.Hand(m.G);
        Check(hand.Offers.Count == 0 && hand.Chest.Contains("Their ranks are full for now.", StringComparison.Ordinal), "the Career page says the ranks are full");

        // 39. They fade.
        Days(m, 1);
        Check(Math.Abs(m.W.RecruitsIn("third") - 20 * 0.97) < 1e-9, $"recruits fade 3% a day ({m.W.RecruitsIn("third"):0.00})");

        // 40. Arms: prowess for 30 days, then worn out.
        double s1 = m.W.Strength(m.G, "third", m.O);
        m.W.Arm(m.G);
        Check(Math.Abs(m.W.Strength(m.G, "third", m.O) - s1 * 1.15) < 1e-6 && m.G.Money == 50000 - 8000 - 20000, "arms for 20000 cats: prowess 1 -> 1.15");
        Check(m.W.Hand(m.G).Arms.StartsWith("Arm them again", StringComparison.Ordinal), "the Career page offers to arm them again");
        Days(m, 31);
        Check(News(m, "The arms paid for the Third Realm are worn out") && Math.Abs(m.W.Strength(m.G, "third", m.O) - (48 + m.W.RecruitsIn("third"))) < 1e-6,
            "after 30 days the arms are worn out (news)");

        // 41. Off: nothing. Recruits do not count with both their parts off; no paying with the war chest off; nothing without strength.
        var o = Make();
        o.K.Serve(o.G, "third");
        o.G.Money = 50000;
        Days(o, 1);
        o.W.Recruit(o.G, 10);
        o.O.WarChest = false;
        o.O.Deeds = false;
        Check(o.W.Strength(o.G, "third", o.O) == 48, "with the war chest and the deeds off the recruits change nothing");
        o.W.Recruit(o.G, 10);
        Check(o.W.RecruitsIn("third") == 10 && News(o, "paying for recruits and arms is off"), "with the war chest off no recruits are paid for");
        var w = Make(new Options { ByStrength = false });
        w.K.Serve(w.G, "third");
        w.G.Money = 50000;
        Days(w, 1);
        w.W.Recruit(w.G, 10);
        Check(w.W.RecruitsIn("third") == 0 && w.G.Money == 50000 && News(w, "strength does not decide the war in this game"), "without strength deciding the war no money is taken");
    }

    // ---------------------------------------------------------------- part 4: alliances the player brokers

    static Rig Allied(InfluenceRules? influence = null, double truceRefuseRatio = 1.5)
    {
        var m = Make(influence: influence, truceRefuseRatio: truceRefuseRatio);
        m.K.Serve(m.G, "small");
        m.K.Earn(m.G, "small", 400, "for the checks");
        m.G.Money = 100000;
        Days(m, 1);
        m.W.Broker(m.G, "third");
        return m;
    }

    static void Allies()
    {
        // 42. Only from Commander; not with a nation that counts you an enemy; money first.
        var low = Make();
        low.K.Serve(low.G, "small");
        low.K.Earn(low.G, "small", 200, "for the checks");
        low.G.Money = 100000;
        Days(low, 1);
        low.W.Broker(low.G, "third");
        Check(low.W.AlliancesNow.Count == 0 && News(low, "only a Commander or higher may broker one (you are a Captain)"), "a Captain cannot broker an alliance");
        var foe = Make();
        foe.K.Serve(foe.G, "small");
        foe.K.Earn(foe.G, "small", 400, "for the checks");
        foe.G.Money = 100000;
        foe.G.Relation["TF"] = -60;
        Days(foe, 1);
        foe.W.Broker(foe.G, "third");
        Check(foe.W.AlliancesNow.Count == 0 && News(foe, "they count you an enemy"), "no alliance with a nation that counts you an enemy");
        var poor = Make();
        poor.K.Serve(poor.G, "small");
        poor.K.Earn(poor.G, "small", 400, "for the checks");
        Days(poor, 1);
        poor.W.Broker(poor.G, "third");
        Check(poor.W.AlliancesNow.Count == 0 && News(poor, "Brokering the alliance costs 10000 cats; you have 0."), "an alliance costs money first");

        // 43. Brokered: news, the engine's relations between the allies' factions friendly, each counts a share of the other's strength.
        var m = Allied();
        Check(m.W.AlliancesNow.Count == 1 && m.G.Money == 90000 && News(m, "Through your offices, the Small Realm and the Third Realm ally against the Big Realm"),
            "a Commander brokers the alliance (news, 10000 cats)");
        Check(m.G.RelationOf("SF", "TF") == 50 && m.G.RelationOf("TF", "SF") == 50, "the allies' factions are friends in the engine (50 both ways)");
        Check(Math.Abs(m.W.Ratio(m.G, "small", "big", m.O) - (32 + 0.15 * 48) / 160) < 1e-9 && Math.Abs(m.W.Ratio(m.G, "third", "big", m.O) - (48 + 0.15 * 32) / 160) < 1e-9,
            $"against the common enemy each counts 15% of the other's strength ({m.W.Ratio(m.G, "small", "big", m.O):0.000}, {m.W.Ratio(m.G, "third", "big", m.O):0.000})");
        Check(m.W.Army(m.G, "small", m.O) == Make().W.Army(Make().G, "small", m.O), "but not in its army");
        Check(m.W.Lines(m.G).Any(l => l.StartsWith("Alliance: The Small Realm and The Third Realm against The Big Realm", StringComparison.Ordinal)), "the Wars page shows the alliance");
        Check(m.W.Hand(m.G).Partners.Count == 1 && m.W.Hand(m.G).Partners[0].Label.Contains("allied now", StringComparison.Ordinal), "the Career page says they are allied");

        // 44. A joint assault: the ally marches on the same town; the two attacks add in the unseen roll.
        m.K.Earn(m.G, "small", 0, "");
        m.W.Call(m.G, "B1");
        var main = m.G.Camps.FirstOrDefault(cp => cp.Faction == "SF");
        var join = m.G.Camps.FirstOrDefault(cp => cp.Faction == "TF");
        Check(join is not null && join.Target == B1 && m.W.Assaults.Any(a => a.Kind == OpKind.Support && a.Joins == "small") && m.W.Joints == 1,
            "the ally marches on the same town (its own war assault)");
        Check(News(m, "Keeping their alliance, the Third Realm march with the Small Realm on Bigwall."), "the joint march is news");
        foreach (var cp in m.G.Camps) { cp.Phase = 1; cp.PhaseStart = m.G.GameHours; }
        Pass(m, 0.2);
        Check(News(m, "The Third Realm have reached Bigwall and join the siege of the Small Realm."), "the ally joins the siege");
        // alone, 30 men against Bigwall's 80 win at odds 0.12; with the ally's 30 at 0.36: a roll of 0.2 tells them apart
        m.G.ForceRoll = 0.2;
        Pass(m, 3.5);
        Check(main is { EndedVictory: true } && join is { EndedVictory: true, EndedQuiet: true } && m.W.Ledger.Any(e => e.Town == "B1" && e.To == "small"),
            "together they take the town the Small Realm alone could not; the ally's campaign ends with it");
        Pass(m, 1);
        Check(!m.W.Assaults.Any() && !News(m, "to join the siege of Bigwall"), "the ally's march ends once, with no word of it scattering");
        var alone = Make();
        alone.K.Serve(alone.G, "small");
        alone.K.Earn(alone.G, "small", 400, "for the checks");
        Days(alone, 1);
        alone.W.Call(alone.G, "B1");
        foreach (var cp in alone.G.Camps) { cp.Phase = 1; cp.PhaseStart = alone.G.GameHours; }
        Pass(alone, 0.2);
        alone.G.ForceRoll = 0.2;
        Pass(alone, 3.5);
        Check(alone.G.Camps.Count == 1 && alone.G.Camps[0].EndedDefeat, "without the ally the same roll loses");

        // 45. A truce with the common enemy ends the alliance; the relations go back.
        var t = Allied(new InfluenceRules { CallCooldownDays = 0 }, truceRefuseRatio: 100);   // (3.7.0) the Big Realm agrees
        for (int i = 0; i < 3; i++)
        {
            t.W.Call(t.G, "B1");
            foreach (var cp in t.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = t.G.GameHours; }
            Pass(t, 4);
        }
        Check(t.W.Truce(0) && t.W.AlliancesNow.Count == 0 && News(t, "Having made a truce with the Big Realm, the Small Realm leave their alliance with the Third Realm."),
            "a truce with the common enemy ends the alliance");
        Check(t.G.RelationOf("SF", "TF") == 0 && t.G.RelationOf("TF", "SF") == 0, "and the relations are what they were");

        // 46. It runs its days.
        var d = Allied();
        Days(d, 61);
        Check(d.W.AlliancesNow.Count == 0 && News(d, "The alliance of the Small Realm and the Third Realm has run its course.") && d.G.RelationOf("SF", "TF") == 0,
            "after 60 days the alliance has run its course");

        // 47. The setting off: the alliance ends, the share counts no more.
        var off = Allied();
        off.O.Alliances = false;
        Check(Math.Abs(off.W.Ratio(off.G, "small", "big", off.O) - 32.0 / 160) < 1e-9, "with alliances off the share counts no more");
        Days(off, 1);
        Check(off.W.AlliancesNow.Count == 0 && off.G.RelationOf("SF", "TF") == 0, "and the alliance ends at the next political day");

        // 48. A save: the alliance survives and the relations are made friendly again in the loaded world; another world of the session that holds no
        // alliance gets the relations back as they were.
        var a = Allied();
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Make();
        b.G.GameHours = a.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Pass(b, 1);
        Check(notes.Count == 0 && b.W.AlliancesNow.Count == 1 && b.G.RelationOf("SF", "TF") == 50 && b.G.RelationOf("TF", "SF") == 50,
            $"the alliance survives the save and its relations are set again ({string.Join("; ", notes)})");
        var facts = HandFacts();
        var options = new Options();
        var other = new Chronicle(facts, Records, () => options);
        var (ow, _) = PoliticsSystem.Wire(facts, other, () => options);
        other.Step(b.G);
        b.G.GameHours += 1.1;
        other.Step(b.G);
        Check(ow.AlliancesNow.Count == 0 && b.G.RelationOf("SF", "TF") == 0 && b.G.RelationOf("TF", "SF") == 0,
            "a world without the alliance loaded in the same session gets the relations back");
    }

    // ---------------------------------------------------------------- part 5: recruits from deeds, reinforced towns

    static PartyMember Member(ulong key, int site, byte slave = 0, string? faction = "PLAYER") => new(key, new[] { 0f, 60000f, 200000f, 80000f }[site], 0, slave, faction, false);

    static void Deeds()
    {
        // 49. Freed slaves brought to a town of the nation the deed names: men_per_freed each, once each.
        var m = Make();
        Days(m, 1);
        m.G.Party.Add(Member(11, S1, slave: 1));
        m.G.Party.Add(Member(12, S1, slave: 3));
        m.G.Party.Add(Member(13, S1, slave: 0, faction: "XF"));
        m.G.Party.Add(Member(14, S1));
        m.G.Party.Add(Member(15, B1, slave: 1));
        Pass(m, 1.1);
        Check(m.W.RecruitsIn("small") == 6 && m.W.Rallied == 6 && News(m, "The 3 freed slaves you brought to Smallhold tell their story: 6 men join the Small Realm."),
            $"a slave, an ex-slave and one of the slave faction brought to Smallhold: 6 men for the Small Realm ({m.W.RecruitsIn("small")})");
        Check(!m.W.Counted(14) && !m.W.Counted(15), "a free man of the player's, and a slave in another nation's town, do not count");
        Pass(m, 3);
        Check(m.W.RecruitsIn("small") == 6, "each person counts once");
        m.G.Party.Clear();
        m.G.Party.Add(Member(16, S1, slave: 2));
        Pass(m, 1.1);
        Check(m.W.RecruitsIn("small") == 8 && News(m, "The freed slave you brought to Smallhold tells their story: 2 men join the Small Realm."), "an escaped slave counts too (one: its own words)");

        // 50. Freed captives: seen held in a town of the captor (loaded), later brought to the deed nation's town.
        var c = Make();
        Days(c, 1);
        c.G.LoadedSites.Add(B1);
        c.G.Captives[B1] = [21, 22];
        Pass(c, 1.1);
        c.G.LoadedSites.Clear();
        c.G.Party.Add(Member(21, T1));
        c.G.Party.Add(Member(23, T1));
        Pass(c, 1.1);
        Check(c.W.RecruitsIn("third") == 2 && c.W.Counted(21) && !c.W.Counted(23) && News(c, "The freed captive you brought to Thirdton tells their story: 2 men join the Third Realm."),
            "a captive of the Big Realm's town brought to Thirdton: 2 men; someone never seen held does not count");
        var notLoaded = Make();
        Days(notLoaded, 1);
        notLoaded.G.Captives[B1] = [31];
        Pass(notLoaded, 1.1);
        notLoaded.G.Party.Add(Member(31, T1));
        Pass(notLoaded, 1.1);
        Check(notLoaded.W.RecruitsIn("third") == 0, "captives are noted only in a loaded town (its people are in the world)");

        // 51. A leader of an enemy jailed by the player: people rally to the nation served.
        var r = Make();
        r.K.Serve(r.G, "third");
        Days(r, 1);
        r.G.Set("LB", 2, player: true);
        Pass(r, 1.1);
        Check(r.W.RecruitsIn("third") == 10 && News(r, "Word that Lord Big is in your hands spreads: 10 men rally to the Third Realm."), "jailing the enemy's leader rallies 10 men");
        r.G.Set("LS", 2, player: true);
        Pass(r, 1.1);
        Check(r.W.RecruitsIn("third") == 10, "jailing a leader of a nation not at war with the one you serve rallies no one");
        var nobody = Make();
        Days(nobody, 1);
        nobody.G.Set("LB", 2, player: true);
        Pass(nobody, 1.1);
        Check(nobody.W.RecruitsIn("third") == 0 && nobody.W.RecruitsIn("small") == 0, "serving no one, no one rallies");

        // 52. The deeds off: nothing counts.
        var off = Make(new Options { Deeds = false });
        off.K.Serve(off.G, "third");
        Days(off, 1);
        off.G.Party.Add(Member(41, S1, slave: 1));
        off.G.Set("LB", 2, player: true);
        Pass(off, 2.2);
        Check(off.W.RecruitsIn("small") == 0 && off.W.RecruitsIn("third") == 0 && off.W.Rallied == 0, "with the deeds off no one counts");
    }

    static void Reinforced()
    {
        // 53. A nation with recruits of a quarter of its men or more: its main town's marker dies (the reinforced row), news; fewer: it lives again.
        var m = Make();
        m.K.Serve(m.G, "small");
        m.G.Money = 100000;
        Days(m, 1);
        m.W.Recruit(m.G, 10);
        Days(m, 1);
        Check(m.G.Unique("RS1").State == 0 && m.G.SiteNext(S1) == "S1.reinforced", "10 recruits of 32 men: Smallhold's reinforced row holds");
        Check(News(m, "The Small Realm station their new recruits at Smallhold: more soldiers stand at its gates."), "and it is news");
        Days(m, 1);
        Check(!m.C.News.Any(n => n.Kind == NewsKind.Town && n.Text.Contains("Smallhold", StringComparison.Ordinal)),
            "the political day tells no change of hands for it (the same people hold the town)");
        Check(m.W.Strength(m.G, "small", m.O) == (32 + m.W.RecruitsIn("small")), "the reinforced row adds nothing to the strength (the recruits already count)");
        Days(m, 12);
        Check(m.G.Unique("RS1").State == 1 && News(m, "With fewer recruits in their ranks, the extra soldiers of the Small Realm leave Smallhold."),
            $"the recruits faded below a quarter: the marker lives, the extra soldiers leave ({m.W.RecruitsIn("small"):0.0})");
        // a town its nation does not hold is not reinforced
        var t = Make();
        t.K.Serve(t.G, "small");
        t.G.Money = 100000;
        Days(t, 1);
        t.W.Recruit(t.G, 10);
        t.G.Set("CS1", 0);
        Days(t, 1);
        Check(t.G.Unique("RS1").State == 1, "Smallhold held by the Big Realm is not reinforced");
        var off = Make(new Options { ReinforcedTowns = false });
        off.K.Serve(off.G, "small");
        off.G.Money = 100000;
        Days(off, 1);
        off.W.Recruit(off.G, 10);
        Days(off, 1);
        Check(off.G.Unique("RS1").State == 1 && !News(off, "station their new recruits"), "with reinforced towns off the marker lives");
    }

    static void Saves()
    {
        // 54. The version 3 block: every part of the hand survives the save.
        var a = Make();
        a.K.Serve(a.G, "small");
        a.K.Earn(a.G, "small", 400, "for the checks");
        a.G.Money = 100000;
        Days(a, 1);
        a.W.Recruit(a.G, 10);
        a.W.Arm(a.G);
        a.W.Broker(a.G, "third");
        a.G.Party.Add(Member(51, S1, slave: 1));
        a.G.LoadedSites.Add(B1);
        a.G.Captives[B1] = [52];
        Days(a, 2);
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Make();
        foreach (var kv in a.G.Uniques) b.G.Uniques[kv.Key] = kv.Value;
        b.G.GameHours = a.G.GameHours;
        foreach (var kv in a.G.FactionRelation) b.G.FactionRelation[kv.Key] = kv.Value;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Check(notes.Count == 0 && b.W.RecruitsIn("small") == a.W.RecruitsIn("small") && b.W.AlliancesNow.Count == 1 && b.W.Counted(51) && b.W.Focus("big") == a.W.Focus("big")
              && b.W.Rallied == a.W.Rallied && b.W.Shifts == a.W.Shifts, $"recruits, arms, the alliance, the deeds, the answer and the tallies survive ({string.Join("; ", notes)})");
        Check(HashOf(a) == HashOf(b), "the loaded hand hashes as the saved one");
        // 1.1.0's version 2 wars block loads, with the hand empty
        var v2 = new MemoryStream();
        using (var w = new BinaryWriter(v2, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(-PoliticsSystem.SaveVersion);
            w.Flush();
            a.C.Write(v2);
            w.Write(2); w.Write(true); w.Write(3); w.Write(1);    // 1.1.0's wars block: version 2, declared, 3 won, 1 lost
            for (int i = 0; i < 6; i++) w.Write(0);             // no assaults, next days, truces, defeats in a row, takings, ledger
            w.Write(1); w.Write("big"); w.Write(12.5);          // losses
            w.Write(0); w.Write(0);                             // pressure, plundered
            for (int i = 0; i < 6; i++) w.Write(0);             // the skirmish tallies
            w.Flush();
            a.K.Write(w);
        }
        v2.Position = 0;
        var c = Make();
        var n2 = PoliticsSystem.ReadAll(v2, c.C, c.W, c.K);
        Check(n2.Count == 0 && c.W.Won == 3 && c.W.LossOf("big") == 12.5 && c.W.RecruitsIn("small") == 0 && c.W.AlliancesNow.Count == 0 && c.W.Calls == 0,
            $"a 1.1.0 save's wars load, the hand empty ({string.Join("; ", n2)})");

        // 55. Determinism: the same world and acts give the same war.
        ulong Run1()
        {
            var r = Make(roll: 0.3);
            r.K.Serve(r.G, "small");
            r.K.Earn(r.G, "small", 400, "for the checks");
            r.G.Money = 100000;
            Days(r, 1);
            r.W.Recruit(r.G, 10);
            r.W.Broker(r.G, "third");
            r.W.Call(r.G, "B1");
            Days(r, 6);
            return HashOf(r);
        }
        Check(Run1() == Run1(), "two runs of the same world and acts agree");
    }

    internal static int Run()
    {
        Turns();
        Calls();
        Chest();
        Allies();
        Deeds();
        Reinforced();
        Saves();
        Truces();
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      hand: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
