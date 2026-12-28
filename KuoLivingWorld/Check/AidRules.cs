using System.Text.Json;
using KuoLivingWorld;
using static KuoLivingWorldCheck.HandRules;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.9.0) Nations of a common cause help each other, over a fake world of four towns on the x axis: the Big Realm (Bigwall x 100000, 20 squads, and its
/// outpost Bigpost x 150000, 2 squads), the Small Realm (Smallhold x 0, 6 squads) and the Third Realm (Thirdton x 180000, 10 squads). The Big Realm is
/// at war with both (chance 0.9); the Small and the Third Realm share a cause. Conquest rows: Smallhold and Thirdton by the Big Realm, Bigpost by the
/// Third Realm. Strengths: Big 88, Small 24, Third 40; a levy of a quarter of the men. With every roll at 0.55, the Big Realm marches on Smallhold (odds
/// 0.46, Thirdton only 0.23) on the first political day, and the Third Realm can raid Bigpost (30 000 away, odds 0.74) but storm nothing.
/// </summary>
static class AidRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static JsonElement Rank(string name, int merit) => JsonDocument.Parse($"[\"{name}\", {merit}]").RootElement;

    static Facts AidFacts(AidRules0? aid, bool cause, MusterRules? muster = null, AlliesRules? allies = null, CitiesRules? cities = null,
        SkirmishRules? skirmish = null, double warChance = 0.9, bool concealedCity = false)
    {
        var a = aid ?? new AidRules0();
        return KuoLivingWorld.Facts.From(new FactsFile
        {
            Format = FactsFile.ExpectedFormat,
            Factions = new() { ["BF"] = "The Big Folk", ["SF"] = "The Small Folk", ["TF"] = "The Third Folk" },
            Leaders =
            [
                new LeaderFact { Id = "LB", Name = "Lord Big", Faction = "BF" }, new LeaderFact { Id = "LS", Name = "Chief Small", Faction = "SF" },
                new LeaderFact { Id = "LT", Name = "Chief Third", Faction = "TF" },
            ],
            Towns =
            [
                new TownFact { Town = "S1", Name = "Smallhold", Faction = "SF", Rows = [new RowFact { Record = "S1.held", Name = "Smallhold (held by Big)", Condition = "occupied", Faction = "BF" }] },
                new TownFact { Concealed = concealedCity, Town = "B1", Name = "Bigwall", Faction = "BF", Rows = [] },
                new TownFact { Town = "B2", Name = "Bigpost", Faction = "BF", Rows = [new RowFact { Record = "B2.held", Name = "Bigpost (held by Third)", Condition = "occupied", Faction = "TF" }] },
                new TownFact { Town = "T1", Name = "Thirdton", Faction = "TF", Rows = [new RowFact { Record = "T1.held", Name = "Thirdton (held by Big)", Condition = "occupied", Faction = "BF" }] },
            ],
            Nations =
            [
                new NationFact { Key = "big", Name = "The Big Realm", Factions = ["BF"] },
                new NationFact { Key = "small", Name = "The Small Realm", Factions = ["SF"] },
                new NationFact { Key = "third", Name = "The Third Realm", Factions = ["TF"] },
            ],
            Wars = [new WarFact { A = "big", B = "small", Chance = warChance }, new WarFact { A = "big", B = "third", Chance = warChance }],
            Skirmish = skirmish ?? new SkirmishRules { LevyShare = 0.25 },
            Conquests =
            [
                new ConquestFact { Town = "S1", Name = "Smallhold", Nation = "big", Faction = "BF", Marker = "CS1", Record = "S1.held", DefenceSquads = 6 },
                new ConquestFact { Town = "B2", Name = "Bigpost", Nation = "third", Faction = "TF", Marker = "CB2", Record = "B2.held", DefenceSquads = 2 },
                new ConquestFact { Town = "T1", Name = "Thirdton", Nation = "big", Faction = "BF", Marker = "CT1", Record = "T1.held", DefenceSquads = 10 },
            ],
            WarCampaigns = new() { ["BF"] = "WARB", ["SF"] = "WARS", ["TF"] = "WART" },
            WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, TruceAfterDefeats = 3, TruceDays = 5, DefencePerSquad = 4, TruceRefuseRatio = 100 },
            Career = new CareerRules
            {
                Ranks = [Rank("Recruit", 0), Rank("Soldier", 40), Rank("Sergeant", 100), Rank("Captain", 200), Rank("Commander", 400)],
                Purse = [0, 0, 0, 0, 0], Stipend = [0, 0, 0, 0, 0], StipendDays = 7, FiefsPerRank = [0, 0, 0, 0, 0], FiefRank = 3,
                TributeDays = 7, TributePerSquad = 100,
            },
            Defence = new() { ["S1"] = 6, ["B1"] = 20, ["B2"] = 2, ["T1"] = 10 },
            Aid = new KuoLivingWorld.AidRules { PressedDays = a.PressedDays, PactDays = a.PactDays, Share = 0.15, DrawnShare = 0.25, DrawnHours = 12, StrikeOdds = 0.3 },
            CommonCauses = cause ? [new CauseFact { Key = "against-big", Name = "the Big Realm's enemies", Nations = ["small", "third"] }] : [],
            Muster = muster,
            Allies = allies ?? new KuoLivingWorld.AlliesRules(),
            Cities = cities ?? new CitiesRules(),
        });
    }

    /// <summary>The numbers a check changes.</summary>
    internal sealed record AidRules0(int PressedDays = 10, int PactDays = 30);

    static readonly string[] Records = ["S1", "B1", "B2", "T1"];

    internal static Rig Make(Options? o = null, AidRules0? aid = null, double roll = 0.55, bool cause = true, MusterRules? muster = null, string serve = "",
        float partyX = float.NaN, AlliesRules? allies = null, CitiesRules? cities = null, SkirmishRules? skirmish = null, double warChance = 0.9, bool concealedCity = false)
    {
        var options = o ?? new Options();
        var facts = AidFacts(aid, cause, muster, allies, cities, skirmish, warChance, concealedCity);
        var g = new FakeMap(Records, [0, 100000, 150000, 180000], new() { ["S1"] = "CS1", ["B2"] = "CB2", ["T1"] = "CT1" }) { ForceRoll = roll };
        var c = new Chronicle(facts, Records, () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        if (!float.IsNaN(partyX)) g.Party.Add(new PartyMember(1, partyX, 0, 0, "PF", false));
        if (serve.Length > 0) k.Serve(g, serve);
        return new Rig { G = g, C = c, W = w, K = k, O = options, F = facts };
    }

    /// <summary>(3.10.5) As the game's tick with the field orders: the chronicle's hour, the war's look, the musters leaving.</summary>
    static void FieldDays(Rig r, int days)
    {
        for (int d = 0; d < days * 2; d++)
        {
            for (int i = 0; i < 120; i++) { r.G.GameHours += 0.1; r.C.Step(r.G); r.W.Watch(r.G); r.W.FieldOrders(r.G); }
            if (d % 2 == 0) foreach (var cp in r.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = r.G.GameHours; }
        }
    }

    /// <summary>(3.10.5, a Discord report of 2026-12-14: "Flotsam got attacked and HNO tried to distract their attackers by sieging another place ...
    /// I'm allied with HNO but didn't get called up even though I'm relatively close") A strike on a second front of the nation the player serves
    /// musters first, as any march of its own; the cause is in the summons and in the march; the strike counts when it marches.</summary>
    static void SecondFrontMusters()
    {
        // (3.23.0) no requests here: the version 7 block below is cut from the end of the save
        var r = Make(new Options { HelpPowers = false }, muster: new MusterRules(), serve: "third", partyX: 180000);
        while (r.W.MustersNow.Count == 0 && r.G.GameHours < 48) { r.G.GameHours += 0.1; r.C.Step(r.G); r.W.Watch(r.G); r.W.FieldOrders(r.G); }
        var mu = r.W.MustersNow.FirstOrDefault(m => m.Nation == "third");
        bool summoned = mu is { Answers: "small", Defending: true, Town: "B2", At: "T1", Kind: OpKind.Raid };
        Check(summoned && News(r, "Muster: The Third Realm gather at Thirdton to raid Bigpost")
              && News(r, "Answering the call of the Small Realm, to draw its enemies away from them."),
            "a second front of the nation you serve, your people near: you are summoned, and the summons names the cause");
        Check(r.W.Assaults.All(a => a.Nation != "third") && r.W.Strikes == 0, "it has not marched yet, and is not yet counted as a strike");
        // a save and a load keep the cause (wars block version 8); a version 7 block loads with the muster answering no one
        if (summoned)
        {
            var full = new MemoryStream();
            using (var bw = new BinaryWriter(full, System.Text.Encoding.UTF8, leaveOpen: true)) r.W.Write(bw);
            var back = Make(muster: new MusterRules(), serve: "third", partyX: 180000);
            string? note = back.W.Read(new BinaryReader(new MemoryStream(full.ToArray())));
            Check(note is null && BitConverter.ToInt32(full.ToArray(), 0) == 8 && back.W.MustersNow.Count == 1
                  && back.W.MustersNow[0] is { Answers: "small", Defending: true }, $"the cause survives a save (wars version 8) ({note ?? "no note"})");
            var tail = new MemoryStream();
            using (var bw = new BinaryWriter(tail, System.Text.Encoding.UTF8, leaveOpen: true))
                typeof(Warfare).GetMethod("MusterCauseWrite", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(r.W, [bw]);
            byte[] v7 = full.ToArray()[..(int)(full.Length - tail.Length)];
            BitConverter.GetBytes(7).CopyTo(v7, 0);
            var older = Make(muster: new MusterRules(), serve: "third", partyX: 180000);
            string? n7 = older.W.Read(new BinaryReader(new MemoryStream(v7)));
            Check(n7 is null && older.W.MustersNow.Count == 1 && older.W.MustersNow[0].Answers == "", $"a 3.10.4 save (wars version 7) loads, its muster answering no one ({n7 ?? "no note"})");
        }
        FieldDays(r, 1);
        Check(News(r, "Answering the call of the Small Realm, the Third Realm send raiders against Bigpost") && r.W.Strikes == 1
              && News(r, "The Third Realm honour you for answering the muster at Thirdton"),
            "at its hour it marches as the second front it is, counts as one strike, and answering it earns merit");

        // (3.10.6) a second front is the player's choice: summoned, then away when it leaves: no merit lost, no failed muster, the march goes on
        var gone = Make(muster: new MusterRules(), serve: "third", partyX: 180000);
        while (gone.W.MustersNow.Count == 0 && gone.G.GameHours < 48) { gone.G.GameHours += 0.1; gone.C.Step(gone.G); gone.W.Watch(gone.G); gone.W.FieldOrders(gone.G); }
        Check(News(gone, "A second front: come if you can, missing it costs you nothing."), "the summons says a second front costs nothing to miss");
        int before = gone.K.Merit.GetValueOrDefault("third");
        gone.G.Party.Clear(); gone.G.Party.Add(new PartyMember(1, -900000, 0, 0, "PF", false));
        FieldDays(gone, 1);
        Check(gone.K.Merit.GetValueOrDefault("third") == before && gone.W.Strikes == 1 && News(gone, "A second front: nobody holds it against you.")
              && !News(gone, "for missing the muster") && !News(gone, "failed in a row"),
            $"missing a second front's muster: merit unchanged ({before} -> {gone.K.Merit.GetValueOrDefault("third")}), not a failed muster, the strike still marches");

        // the player far away (or serving another nation): it strikes at once, as before
        var far = Make(muster: new MusterRules(), serve: "third", partyX: -900000);
        FieldDays(far, 1);
        Check(far.W.MustersNow.Count == 0 && News(far, "Answering the call of the Small Realm, the Third Realm send raiders against Bigpost") && far.W.Strikes == 1,
            "your people too far to reach the muster town: the second front strikes at once");
        var other = Make(muster: new MusterRules(), serve: "small", partyX: 180000);
        FieldDays(other, 1);
        Check(other.W.MustersNow.All(m => m.Nation != "third") && News(other, "the Third Realm send raiders against Bigpost"),
            "a nation you do not serve strikes at once");
    }

    internal static int Run()
    {
        failures = passes = 0;
        SecondFrontMusters();

        // 1. Before any fight: no pact, each counts its own strength only.
        var r = Make();
        Check(r.W.PactsNow.Count == 0 && Math.Abs(r.W.Ratio(r.G, "small", "big", r.O) - 24.0 / 88) < 1e-9, "no pact before the enemy presses anyone");

        // 2. The Big Realm marches on Smallhold: the Small Realm calls on the Third Realm, which answers with a raid on Bigpost.
        Days(r, 1);
        Check(News(r, "With the Big Realm marching on Smallhold, the Small Realm call on the Third Realm for aid, and they answer: until day")
              && News(r, "the two stand together against the Big Realm, and each strikes at its towns when the other fights it."),
            "a besieged nation calls on its cause, and the call is news");
        Check(r.W.PactsNow.Count == 1 && r.W.PactsNow[0] is { A: "small", B: "third", Against: "big", Caller: "small" } && r.W.PactsMade == 1,
            "one pact of the two against the Big Realm, called by the Small Realm");
        Check(News(r, "Answering the call of the Small Realm, the Third Realm send raiders against Bigpost, held by The Big Realm, to draw its armies away from them."),
            "the partner strikes the enemy's town nearest to it at once (a raid: it can storm nothing)");
        Check(r.W.Strikes == 1, "one strike on a second front");
        Check(Math.Abs(r.W.Ratio(r.G, "small", "big", r.O) - (24 + 0.15 * 40) / 88.0) < 1e-9
              && Math.Abs(r.W.Ratio(r.G, "third", "big", r.O) - (40 + 0.15 * 24) / 88.0) < 1e-9,
            "each counts aid share of the other's strength against the common enemy");
        // the siege of Smallhold, decided on the second day: odds 0.61 alone (30 men against 24), 0.47 with a quarter drawn off (the raid ended an hour
        // and a half before, within drawn_hours); the roll of 0.55 decides between them
        Days(r, 1);
        Check(News(r, "The assault of The Big Realm on Smallhold is thrown back from the walls, with part of its strength drawn off by the Third Realm."),
            "a besieger struck on a second front is thrown back where it would have won");
        Check(r.W.Lines(r.G).Any(l => l.StartsWith("Common cause: The Small Realm and The Third Realm against the Big Realm until day", StringComparison.Ordinal)),
            "the Wars page shows the pact");

        // 3. The same world with the setting off: no pact, the Third Realm raids on its own, and the siege takes Smallhold.
        var off = Make(o: new Options { CommonCause = false });
        Days(off, 2);
        Check(off.W.PactsNow.Count == 0 && !News(off, "call on") && !News(off, "Answering the call"), "setting off: no call, no pact");
        Check(News(off, "The Big Realm have taken Smallhold by storm."), "setting off: the siege is fought at full strength and wins");
        Check(Math.Abs(off.W.Ratio(off.G, "third", "big", off.O) - off.W.Strength(off.G, "third", off.O) / Math.Max(1, off.W.Strength(off.G, "big", off.O))) < 1e-9,
            "setting off: no share of anyone's strength");

        // 4. No cause in the facts: the same as the setting off.
        var none = Make(cause: false);
        Days(none, 2);
        Check(none.W.PactsNow.Count == 0 && News(none, "The Big Realm have taken Smallhold by storm."), "no common cause in the facts: nothing changes");

        // 5. A pact runs its course: the world quiet after the first day, the pact (3 days) ends with news, and the ratio falls back.
        var t = Make(aid: new AidRules0(PactDays: 3));
        Days(t, 1);
        t.G.ForceRoll = 0.999;
        Days(t, 5);
        Check(t.W.PactsNow.Count == 0 && News(t, "The common cause of the Small Realm and the Third Realm against the Big Realm has run its course."),
            "a pact ends after its days, with news");
        Check(Math.Abs(t.W.Ratio(t.G, "small", "big", t.O) - t.W.Strength(t.G, "small", t.O) / Math.Max(1, t.W.Strength(t.G, "big", t.O))) < 1e-9,
            "and the share goes with it");

        // 6. A town lost to the enemy presses a nation for pressed_days: the call is made at the next political day.
        var lost = Make(o: new Options { CommonCause = false });
        Days(lost, 2);                                  // Smallhold taken (setting off)
        lost.O.CommonCause = true;
        lost.G.ForceRoll = 0.999;
        Days(lost, 1);
        Check(lost.W.PactsNow.Count == 1 && News(lost, "Having lost Smallhold to the Big Realm, the Small Realm call on the Third Realm for aid"),
            "a nation that lost a town to the enemy lately calls on its cause");
        var late = Make(o: new Options { CommonCause = false }, aid: new AidRules0(PressedDays: 1));
        Days(late, 2);
        late.G.ForceRoll = 0.999;
        Days(late, 3);
        late.O.CommonCause = true;
        Days(late, 1);
        Check(late.W.PactsNow.Count == 0, "a loss older than pressed_days presses no one");

        // 7. A truce of a member with the enemy ends the pact at once.
        var tr = Make();
        Days(tr, 1);
        tr.G.ForceRoll = 0.999;
        int d = tr.C.Day;
        var siege = new Assault { Nation = "third", Enemy = "big", Kind = OpKind.Siege };
        for (int i = 0; i < 3; i++) tr.W.Defeated(tr.G, siege, 1, d);
        Check(tr.W.Truce(1) && tr.W.PactsNow.Count == 0
              && News(tr, "Having made a truce with the Big Realm, the Third Realm leave their common cause with the Small Realm."),
            "a truce with the enemy ends the pact, with news");

        // 8. Saved and loaded: the pact, the strike's mark and the counters survive and hash alike; a version 5 block starts them empty.
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, r.C, r.W, r.K);
        ms.Position = 0;
        var back = Make();
        foreach (var kv in r.G.Uniques) back.G.Uniques[kv.Key] = kv.Value;
        back.G.GameHours = r.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, back.C, back.W, back.K);
        Check(notes.Count == 0 && back.W.PactsNow.Count == 1 && back.W.PactsNow[0].Until == r.W.PactsNow[0].Until && back.W.Strikes == r.W.Strikes
              && HandRules.HashOf(back) == HandRules.HashOf(r), $"the pact survives a save ({string.Join("; ", notes)})");
        // a 3.8.0 save: the same block as version 5, without the aid tail: it loads, with no pact and nothing marked
        var full = new MemoryStream();
        using (var bw = new BinaryWriter(full, System.Text.Encoding.UTF8, leaveOpen: true)) r.W.Write(bw);
        var tail = new MemoryStream();
        using (var bw = new BinaryWriter(tail, System.Text.Encoding.UTF8, leaveOpen: true))
            typeof(Warfare).GetMethod("AidWrite", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(r.W, [bw]);
        byte[] v5 = full.ToArray()[..(int)(full.Length - tail.Length)];
        BitConverter.GetBytes(5).CopyTo(v5, 0);
        var old = Make();
        string? oldNote = old.W.Read(new BinaryReader(new MemoryStream(v5)));
        Check(oldNote is null && old.W.PactsNow.Count == 0 && old.W.Strikes == 0 && old.W.PactsMade == 0 && old.W.Assaults.Count == r.W.Assaults.Count
              && old.W.Assaults.All(a => a.Answers.Length == 0 && !a.Defending),
            $"a 3.8.0 save (wars version 5) loads: its operations kept, no pact, nothing marked ({oldNote ?? "no note"}; {old.W.Assaults.Count} operations)");

        var two = Make();
        Days(two, 2);
        Check(HandRules.HashOf(two) == HandRules.HashOf(r), "the same world twice: the same pacts and the same hash");

        // (KUO Standalone, Task 7.0) every part of the common causes' state is in the war layer's hash (a save and load cannot show a part left out:
        // both sides would leave it out): a pact's days, a strike's mark, an operation's answer and its side, the counters.
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var hw = Make();
        Days(hw, 1);
        ulong hw0 = HandRules.HashOf(hw);
        var hwPact = hw.W.PactsNow[0];
        hwPact.Until++; bool untilIn = HandRules.HashOf(hw) != hw0; hwPact.Until--;
        hwPact.Caller = hwPact.Caller == "small" ? "third" : "small"; bool callerIn = HandRules.HashOf(hw) != hw0; hwPact.Caller = hwPact.Caller == "small" ? "third" : "small";
        var hwDrawn = (SortedDictionary<string, double>)typeof(Warfare).GetField("drawnUntil", Own)!.GetValue(hw.W)!;
        hwDrawn["big|nobody"] = 1; bool drawnIn = HandRules.HashOf(hw) != hw0; hwDrawn.Remove("big|nobody");
        var hwStrike = hw.W.Assaults.FirstOrDefault(a => a.Answers.Length > 0);
        bool answersIn = false, sideIn = false;
        if (hwStrike is not null)
        {
            string was = hwStrike.Answers;
            hwStrike.Answers = "nobody"; answersIn = HandRules.HashOf(hw) != hw0; hwStrike.Answers = was;
            hwStrike.Defending = !hwStrike.Defending; sideIn = HandRules.HashOf(hw) != hw0; hwStrike.Defending = !hwStrike.Defending;
        }
        var made = typeof(Warfare).GetField("pactsMade", Own)!;
        made.SetValue(hw.W, (int)made.GetValue(hw.W)! + 1); bool madeIn = HandRules.HashOf(hw) != hw0; made.SetValue(hw.W, (int)made.GetValue(hw.W)! - 1);
        var struck = typeof(Warfare).GetField("strikes", Own)!;
        struck.SetValue(hw.W, (int)struck.GetValue(hw.W)! + 1); bool strikesIn = HandRules.HashOf(hw) != hw0; struck.SetValue(hw.W, (int)struck.GetValue(hw.W)! - 1);
        Check(untilIn && callerIn && drawnIn && answersIn && sideIn && madeIn && strikesIn && HandRules.HashOf(hw) == hw0,
            $"every part of the common causes' state is hashed (pact days {untilIn}, caller {callerIn}, drawn mark {drawnIn}, an operation's answer {answersIn} " +
            $"and side {sideIn}, calls {madeIn}, strikes {strikesIn}; a strike under way: {hwStrike is not null})");

        // 9. The race layer's filter keeps a cause only with two nations the game has.
        var ff = new FactsFile
        {
            Format = FactsFile.ExpectedFormat,
            Nations = [new NationFact { Key = "a", Name = "A" }, new NationFact { Key = "b", Name = "B" }, new NationFact { Key = "c", Name = "C", Needs = "kenshi.races" }],
            CommonCauses = [new CauseFact { Key = "ab", Nations = ["a", "b", "c"] }, new CauseFact { Key = "ac", Nations = ["a", "c"] }],
        };
        var fl = ff.WithRaceLayer(false, out int dropped);
        Check(fl.CommonCauses.Count == 1 && fl.CommonCauses[0].Nations.SequenceEqual(["a", "b"]) && dropped >= 2,
            "without the race layer a cause loses its race nations, and one left with a single nation goes");

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      aid: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
