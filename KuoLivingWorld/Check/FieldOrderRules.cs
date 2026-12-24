using System.Reflection;
using System.Text.Json;
using KuoLivingWorld;
using static KuoLivingWorldCheck.HandRules;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.10.0) Musters and the ambushes the player lays (a Discord request, 2026-12-08), over the common causes' fake world of four towns on the x axis:
/// the Big Realm (Bigwall x 100000, Bigpost x 150000), the Small Realm (Smallhold x 0) and the Third Realm (Thirdton x 180000), the Big Realm at war
/// with both, no cause. With every roll at 0.55 the Big Realm marches on Smallhold on the first political day and takes it on the second; at 0.999
/// nothing happens. The player serves the Big Realm unless a check says not. Musters: its muster town is Bigwall (its town nearest Smallhold).
/// </summary>
static class FieldOrderRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static JsonElement Rank(string name, int merit) => JsonDocument.Parse($"[\"{name}\", {merit}]").RootElement;

    const int S1 = 0, B1 = 1, B2 = 2, T1 = 3;
    static readonly string[] Records = ["S1", "B1", "B2", "T1"];

    static Facts FieldFacts(MusterRules? muster, SortieRules? sortie, string hidden = "") => KuoLivingWorld.Facts.From(new FactsFile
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
            new TownFact { Concealed = hidden == "S1", Town = "S1", Name = "Smallhold", Faction = "SF", Rows = [new RowFact { Record = "S1.held", Name = "Smallhold (held by Big)", Condition = "occupied", Faction = "BF" }] },
            new TownFact { Town = "B1", Name = "Bigwall", Faction = "BF", Rows = [] },
            new TownFact { Town = "B2", Name = "Bigpost", Faction = "BF", Rows = [new RowFact { Record = "B2.held", Name = "Bigpost (held by Third)", Condition = "occupied", Faction = "TF" }] },
            new TownFact { Concealed = hidden == "T1", Town = "T1", Name = "Thirdton", Faction = "TF", Rows = [new RowFact { Record = "T1.held", Name = "Thirdton (held by Big)", Condition = "occupied", Faction = "BF" }] },
        ],
        Nations =
        [
            new NationFact { Key = "big", Name = "The Big Realm", Factions = ["BF"] },
            new NationFact { Key = "small", Name = "The Small Realm", Factions = ["SF"], Patrol = "Small Realm patrol", Caravan = "Small Realm caravan" },
            new NationFact { Key = "third", Name = "The Third Realm", Factions = ["TF"] },
        ],
        Wars = [new WarFact { A = "big", B = "small", Chance = 0.9 }, new WarFact { A = "big", B = "third", Chance = 0.9 }],
        Skirmish = new SkirmishRules { LevyShare = 0.25 },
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
        Muster = muster,
        Sortie = sortie,
    });

    static Rig Make(Options? o = null, MusterRules? muster = null, SortieRules? sortie = null, double roll = 0.55, bool serve = true, float partyX = 100000,
        bool noMuster = false, bool noSortie = false, string hidden = "")
    {
        var options = o ?? new Options();
        var facts = FieldFacts(noMuster ? null : muster ?? new MusterRules(), noSortie ? null : sortie ?? new SortieRules(), hidden);
        var g = new FakeMap(Records, [0, 100000, 150000, 180000], new() { ["S1"] = "CS1", ["B2"] = "CB2", ["T1"] = "CT1" }) { ForceRoll = roll };
        g.Party.Add(new PartyMember(1, partyX, 0, 0, "PF", false));
        var c = new Chronicle(facts, Records, () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        if (serve) k.Serve(g, "big");
        return new Rig { G = g, C = c, W = w, K = k, O = options, F = facts };
    }

    /// <summary>As the game's tick: the chronicle's hour, the war's look, then the field orders (musters leaving, the ambush's clocks).</summary>
    static void Pass(Rig r, double hours, Action? each = null)
    {
        for (int i = 0; i < (int)Math.Round(hours * 10); i++)
        {
            r.G.GameHours += 0.1;
            each?.Invoke();
            var blows = r.G.TakePlayerBlows();
            if (blows.Count > 0) { r.W.PlayerBlows(r.G, blows); r.W.SortieBlows(r.G, blows); }
            r.C.Step(r.G);
            r.W.Watch(r.G);
            r.W.FieldOrders(r.G);
        }
    }

    static void FieldDays(Rig r, int days)
    {
        for (int d = 0; d < days; d++)
        {
            Pass(r, 12);
            foreach (var cp in r.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = r.G.GameHours; }
            Pass(r, 12);
        }
    }

    /// <summary>Hours until the first muster of the Big Realm is called (the first political day: hour 24).</summary>
    static void ToSummons(Rig r)
    {
        while (r.W.MustersNow.Count == 0 && r.W.Assaults.Count(a => a.Nation == "big") == 0 && r.G.GameHours < 30) Pass(r, 0.1);
    }

    static int MeritOf(Rig r, string nation) => r.K.Merit.GetValueOrDefault(nation);

    const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;

    static void Musters()
    {
        // 1. The Big Realm marches on Smallhold: the player who serves it and stands at Bigwall is summoned there first; nothing marches yet.
        var r = Make();
        ToSummons(r);
        Check(r.W.MustersNow.Count == 1 && r.W.MustersNow[0] is { Nation: "big", Town: "S1", At: "B1", Kind: OpKind.Siege, Need: 1 }
              && r.W.Assaults.Count(a => a.Nation == "big") == 0,
            "a march of the nation you serve, your people near: a muster at Bigwall, and no army on the road yet");
        var mu = r.W.MustersNow[0];
        double lead = mu.Due - r.G.GameHours;
        Check(lead >= 6 - 1e-9 && lead <= 7 + 1e-9 && Math.Abs(mu.Due - Math.Round(mu.Due)) < 1e-9,
            $"your people at the muster town: the army leaves at least lead_min_hours (6) later, on the hour ({lead:0.##} hours)");
        Check(News(r, "Muster: The Big Realm gather at Bigwall to march on Smallhold, held by The Small Realm. The army leaves on day 1 at")
              && News(r, "be there with 1 of your people on their feet"), "the summons is news: where, the target, when it leaves, how many");
        Check(r.G.Messages.Any(m => m.StartsWith("Muster: The Big Realm gather at Bigwall to march on Smallhold. Leaves on day 1 at", StringComparison.Ordinal)),
            "and the game's own message says it too");
        Check(r.W.Lines(r.G).Any(l => l.StartsWith("Army gathering at Bigwall for Smallhold: The Big Realm (leaves on day 1 at", StringComparison.Ordinal)),
            "the Wars page lists the army gathering");
        Check(r.W.Field(r.G) is { Muster.Length: > 0 } fv && fv.Muster.StartsWith("SUMMONED: the Big Realm gather at Bigwall to march on Smallhold", StringComparison.Ordinal)
              && fv.Muster.Contains("1 is there now", StringComparison.Ordinal) && fv.Duty.StartsWith("Muster at Bigwall on day 1 at", StringComparison.Ordinal),
            "the Field orders say the summons and who is there now; the chronicle box says where and when");
        int merit0 = MeritOf(r, "big");
        Pass(r, 8);
        Check(r.W.MustersNow.Count == 0 && r.W.Assaults.Count(a => a.Nation == "big" && a.Town == "S1") == 1, "at the hour the army leaves the muster");
        Check(r.G.FormedUp.Count == 1 && r.G.FormedUp[0].Site == B1 && r.G.FormedUp[0].Faction == "BF", "and forms up at the muster town (its squads put there)");
        Check(r.W.MustersAnswered == 1 && MeritOf(r, "big") == merit0 + 5 && News(r, "for answering the muster at Bigwall with 1 of your people (+5 merit"),
            "your people there: the muster is answered (+5 merit)");
        FieldDays(r, 2);
        Check(News(r, "The Big Realm have taken Smallhold by storm."), "the siege goes on as before after its muster");

        // 2. The player's people leave before the hour: the muster is missed (-10), with the count of failures.
        var miss = Make();
        ToSummons(miss);
        miss.G.Party[0] = miss.G.Party[0] with { X = 40000 };
        int m0 = MeritOf(miss, "big");
        Pass(miss, 8);
        Check(miss.W.MustersMissed == 1 && MeritOf(miss, "big") == m0 - 10 && News(miss, "for missing the muster at Bigwall")
              && News(miss, "That is 1 muster of the Big Realm failed in a row. 2 more and your commanders reprimand you."),
            "nobody at the muster town when the army leaves: missed (-10 merit), and the news counts it");
        Check(miss.W.Assaults.Count(a => a.Nation == "big" && a.Town == "S1") == 1, "the army marches anyway");

        var cancelled = Make();
        ToSummons(cancelled);
        cancelled.G.Party[0] = cancelled.G.Party[0] with { X = 40000 };
        cancelled.G.StartFails = "NoHome";
        int cancelledMerit = MeritOf(cancelled, "big");
        Pass(cancelled, 8);
        Check(cancelled.W.MustersNow.Count == 0 && cancelled.W.Assaults.All(a => a.Nation != "big")
              && cancelled.W.MustersMissed == 0 && cancelled.W.MusterFailures == 0 && MeritOf(cancelled, "big") == cancelledMerit,
            $"an army that cannot start its march dismisses the summons without a merit penalty or disciplinary strike ({cancelled.W.MustersNow.Count} pending, {cancelled.W.MustersMissed} misses, {cancelled.W.MusterFailures} strikes, merit {cancelledMerit} -> {MeritOf(cancelled, "big")})");

        // 3. Short: a Sergeant must bring 2; one is there (-5). A knocked-out one does not count.
        var shortR = Make();
        shortR.K.Earn(shortR.G, "big", 100, "for the checks");
        shortR.G.Party.Add(new PartyMember(2, 100000, 0, 0, "PF", false, Down: true));
        ToSummons(shortR);
        Check(shortR.W.MustersNow.Count == 1 && shortR.W.MustersNow[0].Need == 2, "a Sergeant is asked for 2 of their people");
        int s0 = MeritOf(shortR, "big");
        Pass(shortR, 8);
        Check(shortR.W.MustersShort == 1 && MeritOf(shortR, "big") == s0 - 5 && News(shortR, "with 1 of the 2 people a Sergeant must bring"),
            "one on their feet of the two asked (the other knocked out): short (-5 merit)");

        // 4. Too far: no muster, the army marches at once (as before).
        var far = Make(partyX: -300000);
        ToSummons(far);
        Check(far.W.MustersNow.Count == 0 && far.W.Assaults.Count(a => a.Nation == "big") == 1 && !News(far, "Muster:"),
            "your people too far to reach the muster town in lead_max_hours: no summons, the army marches at once");
        // a raid is mustered too, asking half (at least one)
        Check(new MusterRules().NeedFor(4, true) == 3 && new MusterRules().NeedFor(4, false) == 5 && new MusterRules().NeedFor(0, true) == 1
              && new MusterRules().NeedFor(99, false) == 8, "the people asked by rank: a raid half (at least one), the highest rank's for higher ones");

        // 4b. The setting "Raids are mustered too": a raid of the nation served musters with it on, marches at once with it off.
        var plan = typeof(Warfare).GetMethod("MusterPlan", Own)!;
        var raidOn = Make(roll: 0.999);
        var raidOff = Make(o: new Options { MusterRaids = false }, roll: 0.999);
        object? onPlan = plan.Invoke(raidOn.W, [raidOn.G, "big", "BF", OpKind.Raid, S1, -1]);
        object? offPlan = plan.Invoke(raidOff.W, [raidOff.G, "big", "BF", OpKind.Raid, S1, -1]);
        object? offSiege = plan.Invoke(raidOff.W, [raidOff.G, "big", "BF", OpKind.Siege, S1, -1]);
        Check(onPlan is not null && offPlan is null && offSiege is not null, "\"Raids are mustered too\" off: a raid marches at once, a siege still musters");

        // 5. The setting off, no service, no muster in the facts: the army marches at once.
        foreach (var (label, rig) in new[]
                 {
                     ("the setting off", Make(o: new Options { Musters = false })), ("serving no nation", Make(serve: false)),
                     ("no [muster] in the facts", Make(noMuster: true)), ("the career off", Make(o: new Options { CareerOn = false })),
                 })
        {
            ToSummons(rig);
            Check(rig.W.MustersNow.Count == 0 && rig.W.Assaults.Count(a => a.Nation == "big") == 1, $"{label}: no muster, the army marches at once");
        }

        // 6. A muster whose march is no longer possible is dismissed at once, without blame: a truce with the enemy.
        var tr = Make();
        ToSummons(tr);
        int t0 = MeritOf(tr, "big");
        var siege = new Assault { Nation = "small", Enemy = "big", Kind = OpKind.Siege };
        for (int i = 0; i < 3; i++) tr.W.Defeated(tr.G, siege, 0, tr.C.Day);
        Pass(tr, 8);
        Check(tr.W.Truce(0) && tr.W.MustersNow.Count == 0 && tr.W.Assaults.Count(a => a.Nation == "big" && a.Town == "S1") == 0
              && News(tr, "The Big Realm dismiss the muster at Bigwall: they are no longer at war with the Small Realm.")
              && MeritOf(tr, "big") == t0 && tr.W.MusterFailures == 0,
            "a truce before the hour: the muster is dismissed, nobody marches, no merit lost");

        // 7. The Big Realm starts nothing else while it musters (one operation at a time).
        var busy = Make();
        ToSummons(busy);
        Pass(busy, 5);
        Check(busy.W.MustersNow.Count == 1 && busy.W.Assaults.Count(a => a.Nation == "big") == 0, "a nation gathering an army starts no other operation");

        // 8. Failures in a row: the third brings a reprimand (-30 and the nation thinks less of you), the fifth a dismissal; an answer clears them.
        var rep = Make();
        ToSummons(rep);
        rep.G.Party[0] = rep.G.Party[0] with { X = 40000 };
        var missDays = (List<int>)typeof(Warfare).GetField("missDays", Own)!.GetValue(rep.W)!;
        typeof(Warfare).GetField("missNation", Own)!.SetValue(rep.W, "big");
        missDays.AddRange([rep.C.Day, rep.C.Day]);
        int r0 = MeritOf(rep, "big");
        Pass(rep, 8);
        Check(rep.W.Reprimands == 1 && MeritOf(rep, "big") == r0 - 10 - 30 && rep.G.PlayerRelation("BF") < 0
              && News(rep, "for failing 3 musters in a row: your commanders reprimand you"),
            "the third muster failed in a row: a reprimand (-30 merit, the nation thinks less of you)");
        var dis = Make();
        ToSummons(dis);
        dis.G.Party[0] = dis.G.Party[0] with { X = 40000 };
        var dd = (List<int>)typeof(Warfare).GetField("missDays", Own)!.GetValue(dis.W)!;
        typeof(Warfare).GetField("missNation", Own)!.SetValue(dis.W, "big");
        dd.AddRange([dis.C.Day, dis.C.Day, dis.C.Day, dis.C.Day]);
        Pass(dis, 8);
        Check(dis.W.Dismissals == 1 && dis.K.Served.Length == 0 && News(dis, "The Big Realm dismiss you from their service for failing 5 musters in a row."),
            "the fifth muster failed in a row: dismissed from the nation's service");
        var clear = Make();
        ToSummons(clear);
        var cd = (List<int>)typeof(Warfare).GetField("missDays", Own)!.GetValue(clear.W)!;
        typeof(Warfare).GetField("missNation", Own)!.SetValue(clear.W, "big");
        cd.AddRange([clear.C.Day, clear.C.Day]);
        Pass(clear, 8);
        Check(clear.W.MustersAnswered == 1 && clear.W.MusterFailures == 0 && clear.W.Reprimands == 0, "a muster answered clears the failures in a row");
        var old = Make();
        ToSummons(old);
        old.G.Party[0] = old.G.Party[0] with { X = 40000 };
        var od = (List<int>)typeof(Warfare).GetField("missDays", Own)!.GetValue(old.W)!;
        typeof(Warfare).GetField("missNation", Own)!.SetValue(old.W, "big");
        od.AddRange([old.C.Day - 40, old.C.Day - 40]);
        Pass(old, 8);
        Check(old.W.Reprimands == 0 && old.W.MusterFailures == 1, "failures older than forget_days are forgotten");

        // 9. Your own call is mustered too (Career > Call an assault), and while it gathers you cannot call another.
        var call = Make(roll: 0.999);
        call.K.Earn(call.G, "big", 100, "for the checks");
        Pass(call, 20);
        var targets = call.W.CallTargets(call.G, "big");
        Check(targets.Any(t => t.Town == "S1"), "the check's call: Smallhold can be called on");
        call.W.Call(call.G, "S1");
        Check(call.W.MustersNow.Count == 1 && call.W.MustersNow[0].Called && News(call, "At your call, the Big Realm gather at Bigwall to march on Smallhold"),
            "an assault you call is mustered first");
        Check(!call.W.CallState(call.G, call.O).Ok && call.W.CallState(call.G, call.O).Why.Contains("is gathering at its muster", StringComparison.Ordinal),
            "and while it gathers you cannot call another");

        // 10. Saved and loaded mid-muster: it survives and hashes alike; a version 6 block starts with none.
        var sv = Make();
        ToSummons(sv);
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, sv.C, sv.W, sv.K);
        ms.Position = 0;
        var back = Make();
        foreach (var kv in sv.G.Uniques) back.G.Uniques[kv.Key] = kv.Value;
        back.G.GameHours = sv.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, back.C, back.W, back.K);
        Check(notes.Count == 0 && back.W.MustersNow.Count == 1 && back.W.MustersNow[0].Due == sv.W.MustersNow[0].Due && HashOf(back) == HashOf(sv),
            $"a muster survives a save ({string.Join("; ", notes)})");
        var upgraded = Make(hidden: "S1");
        Check(upgraded.W.SortieTargets(upgraded.G).All(t => t.Town != "S1") &&
              upgraded.W.CallTargets(upgraded.G, "big").All(t => t.Town != "S1"),
            "the hidden stronghold cannot be selected for either field order");
        ms.Position = 0;
        upgraded.G.GameHours = sv.G.GameHours;
        Check(PoliticsSystem.ReadAll(ms, upgraded.C, upgraded.W, upgraded.K).Count == 0 &&
              upgraded.W.MustersNow.Count == 1 && upgraded.W.Knowledge("big", "S1") == 30,
            "a pre-intelligence muster retains its route after an upgrade");
        var mixed = Make(hidden: "T1");
        ToSummons(mixed);
        using var modern = new MemoryStream();
        PoliticsSystem.WriteAll(modern, mixed.C, mixed.W, mixed.K);
        modern.Position = 0;
        var loaded = Make(hidden: "T1");
        loaded.G.GameHours = mixed.G.GameHours;
        Check(PoliticsSystem.ReadAll(modern, loaded.C, loaded.W, loaded.K).Count == 0 &&
              loaded.W.Knowledge("big", "T1") is > 0 and < 30 && loaded.W.MustersNow.Count == 1 &&
              HashOf(mixed) == HashOf(loaded), "reports and a muster against another town survive together");
        var full = new MemoryStream();
        using (var bw = new BinaryWriter(full, System.Text.Encoding.UTF8, leaveOpen: true)) sv.W.Write(bw);
        var tail = new MemoryStream();
        using (var bw = new BinaryWriter(tail, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            typeof(Warfare).GetMethod("MusterWrite", Own)!.Invoke(sv.W, [bw]);
            typeof(Warfare).GetMethod("SortieWrite", Own)!.Invoke(sv.W, [bw]);
            typeof(Warfare).GetMethod("MusterCauseWrite", Own)!.Invoke(sv.W, [bw]);     // (3.10.5) version 8
        }
        byte[] v6 = full.ToArray()[..(int)(full.Length - tail.Length)];
        BitConverter.GetBytes(6).CopyTo(v6, 0);
        var bare = Make(noMuster: true, noSortie: true);
        var bareBlock = new MemoryStream();
        using (var bw = new BinaryWriter(bareBlock, System.Text.Encoding.UTF8, leaveOpen: true)) bare.W.Write(bw);
        Check(BitConverter.ToInt32(full.ToArray(), 0) == 8 && BitConverter.ToInt32(bareBlock.ToArray(), 0) == 6,
            "with musters or ambushes in the facts the wars block is version 8 (3.10.5); without (KUO Standalone's facts), version 6 as before");
        var older = Make();
        string? note = older.W.Read(new BinaryReader(new MemoryStream(v6)));
        Check(note is null && older.W.MustersNow.Count == 0 && older.W.MustersAnswered == 0 && older.W.SortieNow is null,
            $"a 3.9 save (wars version 6) loads with no muster and no ambush ({note ?? "no note"})");
        // every part of a muster is hashed
        ulong h0 = HashOf(sv);
        var m1 = sv.W.MustersNow[0];
        m1.Due++; bool dueIn = HashOf(sv) != h0; m1.Due--;
        m1.Need++; bool needIn = HashOf(sv) != h0; m1.Need--;
        m1.At = "B2"; bool atIn = HashOf(sv) != h0; m1.At = "B1";
        var ans = typeof(Warfare).GetField("mustersAnswered", Own)!;
        ans.SetValue(sv.W, 7); bool ansIn = HashOf(sv) != h0; ans.SetValue(sv.W, 0);
        Check(dueIn && needIn && atIn && ansIn && HashOf(sv) == h0, "a muster's hour, people asked, town and the counters are hashed");

        var twice = Make();
        ToSummons(twice);
        Check(HashOf(twice) == h0, "the same world twice: the same muster and the same hash");
    }

    static void Sorties()
    {
        // the world quiet (roll 0.999): the Small Realm holds Smallhold; the player's people at x -20000 (2 km from Smallhold's centre)
        var none = Make(roll: 0.999, serve: false, partyX: -20000);
        Check(!none.W.SortieState(none.G, none.O).Ok && none.W.SortieState(none.G, none.O).Why == "you serve no nation", "serving no nation: no ambush to lay");

        var r = Make(roll: 0.999, partyX: -20000);
        var view = r.W.SortieView(r.G);
        Check(view.Targets.Select(t => t.Town).SequenceEqual(["S1", "T1"]) && view.Targets[0].Label.StartsWith("Lie in wait near Smallhold  (held by the Small Realm, 0.5 km", StringComparison.Ordinal),
            "the towns of the enemies of the nation served, nearest first, with how far their roads are");
        r.W.LieInWait(r.G, "S1");
        Check(r.W.SortieNow is { Town: "S1", Phase: 0 } && News(r, "You set out to lie in wait on the roads near Smallhold, held by The Small Realm: reach them"),
            "the order is given: on the way, with the hour to reach the roads");
        Pass(r, 1);
        Check(r.W.SortieNow is { Phase: 0 }, "2 km out: not on the roads yet (1.5 km)");
        r.G.Party[0] = r.G.Party[0] with { X = -10000 };
        Pass(r, 0.2);
        Check(r.W.SortieNow is { Phase: 1 } && News(r, "Your people reach the roads near Smallhold and lie in wait until day"), "on the roads: lying in wait");
        // a town's own guard (not roaming) and a blow far off do not spring it
        r.G.Blows.Add(new PlayerBlow(10, "SF", true, X: -9000, Z: 0, Roam: 0));
        r.G.Blows.Add(new PlayerBlow(11, "SF", true, X: -90000, Z: 0, Roam: 1));
        Pass(r, 0.2);
        Check(r.W.SortieNow is { Phase: 1 } && r.W.SortiesStruck == 0, "a blow on a town's own people, or far from the roads, does not spring the ambush");
        double struckAt = r.G.GameHours;
        r.G.Blows.Add(new PlayerBlow(12, "SF", true, X: -9000, Z: 0, Roam: 1));
        Pass(r, 0.2);
        Check(r.W.SortieNow is { Phase: 2 } && News(r, "Your people fall on a Small Realm patrol near Smallhold: the fight is scored day"),
            "a patrol of the enemy struck on the roads: the ambush is sprung, and the news says when it is scored");
        r.G.Blows.Add(new PlayerBlow(13, "SF", false, X: -16000, Z: 0, Roam: 2));
        r.G.Blows.Add(new PlayerBlow(14, "SF", false, X: -8000, Z: 0, Roam: 1));
        Pass(r, 0.5);
        r.G.Blows.Add(new PlayerBlow(14, "SF", true, X: -8000, Z: 0, Roam: 1));
        Pass(r, 0.5);
        Check(r.W.SortieNow is { } s && s.Killed.SetEquals([12UL, 14UL]) && s.Downed.SetEquals([13UL]) && s.Caravan,
            "the fight counts the patrols' and caravans' people killed and knocked out (a knocked-out one later killed counts once, as killed)");
        Check(r.W.Field(r.G).Sortie.StartsWith("AMBUSH: fighting near Smallhold since day", StringComparison.Ordinal), "the Field orders show the fight and its count");
        int m0 = MeritOf(r, "big");
        Pass(r, 1.5);
        Check(r.W.SortieNow is null && Math.Abs(r.W.BestScore - 5.5) < 1e-9 && MeritOf(r, "big") == m0 + 11
              && News(r, "Your ambush near Smallhold is over: 2 killed and 1 knocked out, and a caravan's goods are left on the road. Score 5.5."),
            "two hours after the first blow it is scored: 2 killed, 1 knocked out, a caravan: 5.5 points, 11 merit");
        Check(r.G.GameHours - struckAt >= 2 - 1e-6 && r.G.GameHours - struckAt < 3.2, "the score comes fight_hours after the first blow");
        var pressure = (SortedDictionary<string, (int Points, int Day)>)typeof(Warfare).GetField("pressure", Own)!.GetValue(r.W)!;
        Check(pressure.TryGetValue("S1", out var p) && p.Points == 1, "the town's roads count one ambush more");
        r.W.LieInWait(r.G, "S1");
        Check(r.W.SortieNow is null && News(r, "You cannot lie in wait: your people rest after the last one; the next on day"), "the next one waits cooldown_hours");
        Check(r.W.Lines(r.G).Any(l => l.StartsWith("Your ambushes: 1 laid, 1 sprung, 5.5 points in all (best 5.5 near Smallhold", StringComparison.Ordinal)),
            "the Wars page counts the player's ambushes");

        // the setting "Ambush fight hours" (1 to 3): scored that long after the first blow; a fight under way keeps its hours
        var one = Make(roll: 0.999, partyX: -10000, o: new Options { AmbushFightHours = 1 });
        one.W.LieInWait(one.G, "S1");
        Pass(one, 0.2);
        one.G.Blows.Add(new PlayerBlow(31, "SF", true, X: -9000, Z: 0, Roam: 1));
        Pass(one, 0.2);
        one.O.AmbushFightHours = 3;
        Pass(one, 1.2);
        Check(one.W.SortieNow is null && News(one, "Your ambush near Smallhold is over: 1 killed and 0 knocked out. Score 1."),
            "\"Ambush fight hours\" 1: scored an hour after the first blow, the setting changed meanwhile ignored");
        var three = Make(roll: 0.999, partyX: -10000, o: new Options { AmbushFightHours = 3 });
        three.W.LieInWait(three.G, "S1");
        Pass(three, 0.2);
        three.G.Blows.Add(new PlayerBlow(32, "SF", true, X: -9000, Z: 0, Roam: 1));
        Pass(three, 2.6);
        bool stillOn = three.W.SortieNow is { Phase: 2 };
        Pass(three, 0.6);
        Check(stillOn && three.W.SortieNow is null && News(three, "the fight is scored 3 hours after the first blow"),
            "\"Ambush fight hours\" 3: still fighting after two and a half hours, scored after three");

        // never reached the roads: called off after reach_hours, no rest
        var lost = Make(roll: 0.999, partyX: -200000);
        lost.W.LieInWait(lost.G, "S1");
        Pass(lost, 25);
        Check(lost.W.SortieNow is null && News(lost, "Your people never reached the roads near Smallhold: the ambush is called off.")
              && lost.W.SortieState(lost.G, lost.O).Ok, "the roads never reached in reach_hours: called off, and another may be laid at once");

        // nobody came: given up after hunt_hours
        var quiet = Make(roll: 0.999, partyX: -10000);
        quiet.W.LieInWait(quiet.G, "S1");
        Pass(quiet, 13);
        Check(quiet.W.SortieNow is null && News(quiet, "No patrol or caravan of the enemy came by the roads near Smallhold in 12 hours: your people give up the ambush."),
            "nobody struck in hunt_hours: given up");

        // called off, the setting off, the rank, no block
        var off = Make(roll: 0.999, partyX: -10000);
        off.W.LieInWait(off.G, "S1");
        off.W.LieInWait(off.G, "");
        Check(off.W.SortieNow is null && News(off, "You call off the ambush near Smallhold."), "Call off ends it");
        off.W.LieInWait(off.G, "S1");
        off.O.Sorties = false;
        Pass(off, 0.2);
        Check(off.W.SortieNow is null && News(off, "The ambush near Smallhold is called off (setting).")
              && off.W.SortieState(off.G, off.O).Why.Contains("Ambushes you lay", StringComparison.Ordinal), "the setting off ends one and lays none");
        var ranked = Make(roll: 0.999, partyX: -10000, sortie: new SortieRules { Rank = 2 });
        Check(!ranked.W.SortieState(ranked.G, ranked.O).Ok, "below the design's rank: none to lay");
        var noBlock = Make(roll: 0.999, partyX: -10000, noSortie: true);
        Check(noBlock.W.SortieView(noBlock.G).Text.Length == 0 && !noBlock.W.SortieState(noBlock.G, noBlock.O).Ok, "no [sortie] in the facts: no such orders");
        var both = Make(roll: 0.999, noMuster: true, noSortie: true);
        Check(both.W.Field(both.G) == FieldView.Empty, "neither block: the Field orders are empty (the tab is not shown)");

        // saved mid-fight, loaded, hashed alike; every part hashed
        var sv = Make(roll: 0.999, partyX: -10000);
        sv.W.LieInWait(sv.G, "S1");
        Pass(sv, 0.2);
        sv.G.Blows.Add(new PlayerBlow(21, "SF", false, X: -9000, Z: 0, Roam: 2));
        Pass(sv, 0.2);
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, sv.C, sv.W, sv.K);
        ms.Position = 0;
        var back = Make(roll: 0.999, partyX: -10000);
        foreach (var kv in sv.G.Uniques) back.G.Uniques[kv.Key] = kv.Value;
        back.G.GameHours = sv.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, back.C, back.W, back.K);
        Check(notes.Count == 0 && back.W.SortieNow is { Phase: 2, Caravan: true } bs && bs.Downed.SetEquals([21UL]) && HashOf(back) == HashOf(sv),
            $"an ambush mid-fight survives a save ({string.Join("; ", notes)})");
        ulong h0 = HashOf(sv);
        var so = sv.W.SortieNow!;
        so.StruckAt++; bool atIn = HashOf(sv) != h0; so.StruckAt--;
        so.Killed.Add(99); bool killedIn = HashOf(sv) != h0; so.Killed.Remove(99);
        so.Caravan = false; bool carIn = HashOf(sv) != h0; so.Caravan = true;
        var laid = typeof(Warfare).GetField("sortiesLaid", Own)!;
        laid.SetValue(sv.W, 5); bool laidIn = HashOf(sv) != h0; laid.SetValue(sv.W, 1);
        Check(atIn && killedIn && carIn && laidIn && HashOf(sv) == h0, "an ambush's clock, its count, the caravan and the counters are hashed");
    }

    /// <summary>The toolchain's own key names (snake_case, as `kuo.py codelayer` writes them) reach every number: each set off its default.</summary>
    static void FromJson()
    {
        const string json = """
            {"format": "kuo-world/5",
             "muster": {"dismiss_after": 6, "forget_days": 31, "km_per_hour": 0.7, "lead_max_hours": 20.0, "lead_min_hours": 7.0, "men": [2, 2, 3, 4, 6, 9],
                        "merit_answered": 6, "merit_missed": -11, "merit_reprimand": -31, "merit_short": -6, "radius_share": 1.6, "raid_men_share": 0.4,
                        "raids": false, "relation_reprimand": 6.0, "reprimand_after": 4, "spare_hours": 2.0},
             "sortie": {"area": 12345.0, "caravan_points": 4.0, "cooldown_hours": 13.0, "down_points": 0.6, "hunt_hours": 11.0,
                        "kill_points": 1.5, "merit_max": 31, "merit_per_point": 2.5, "pressure": 2, "rank": 1, "reach_hours": 23.0, "towns": 7}}
            """;
        var f = FactsFile.Parse(json);
        Check(f.Muster is { DismissAfter: 6, ForgetDays: 31, KmPerHour: 0.7, LeadMaxHours: 20, LeadMinHours: 7, MeritAnswered: 6, MeritMissed: -11, MeritReprimand: -31,
                  MeritShort: -6, RadiusShare: 1.6, RaidMenShare: 0.4, Raids: false, RelationReprimand: 6, ReprimandAfter: 4, SpareHours: 2 } m && m.Men.SequenceEqual([2, 2, 3, 4, 6, 9]),
            "every [muster] number the toolchain writes is read");
        Check(f.Sortie is { Area: 12345, CaravanPoints: 4, CooldownHours: 13, DownPoints: 0.6, HuntHours: 11, KillPoints: 1.5, MeritMax: 31, MeritPerPoint: 2.5,
                  Pressure: 2, Rank: 1, ReachHours: 23, Towns: 7 },
            "every [sortie] number the toolchain writes is read");
        var none = FactsFile.Parse("""{"format": "kuo-world/5"}""");
        Check(none.Muster is null && none.Sortie is null, "facts without the blocks (KUO Standalone's): neither");
    }

    internal static int Run()
    {
        failures = passes = 0;
        FromJson();
        Musters();
        Sorties();
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      field orders: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
