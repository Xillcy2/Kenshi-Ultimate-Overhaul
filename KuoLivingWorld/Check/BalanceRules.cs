using System.Text.Json;
using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.8.0, the balance pass) The economy factor, the armies in the player's game (Army size, Squad size, Raid size), the garrisons counted in the
/// game, the purse and the pay line following the settings, "Serving makes enemies", and the rules of the player's own power: rank by towns held, no
/// merit or purse, tribute less the doctrine's upkeep, the war chest's town gate and doctrine price, an alliance partner's regard, peace by the truce
/// rule, the nations that notice a rising power, and breaking away with a nation's fiefs. A fake world of four towns on the x axis: Bigwall (big,
/// x 0, 20 squads), Smallhold (small, x 60000, 8 squads), Farkeep (big, x 400000, 20 squads) and Thirdton (small, x 30000, 12 squads); the player's
/// power ("my-faction") has a conquest row in Bigwall, Smallhold and Thirdton.
/// </summary>
static class BalanceRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static JsonElement Rank(string name, int merit) => JsonDocument.Parse($"[\"{name}\", {merit}]").RootElement;

    static readonly Dictionary<string, double> Ours = new()
    {
        [Economy.Global] = 1.0, [Economy.LootGear] = 0.15, [Economy.Sword] = 0.36, [Economy.Armour] = 0.54, ["loot price mult"] = 0.4,
    };

    sealed class Rig
    {
        public required FakeMap G;
        public required Chronicle C;
        public required Warfare W;
        public required Career K;
        public required Options O;
        public required Facts F;
    }

    static readonly string[] Records = ["B1", "S1", "B2", "T1"];

    static Facts RealmFacts(double myProwess = 1.2, double truceRefuseRatio = 1.5) => Facts.From(new FactsFile
    {
        Format = FactsFile.ExpectedFormat,
        Factions = new() { ["BF"] = "The Big Folk", ["SF"] = "The Small Folk", ["MF"] = "My Folk" },
        Leaders = [new LeaderFact { Id = "LB", Name = "Lord Big", Faction = "BF" }, new LeaderFact { Id = "LS", Name = "Chief Small", Faction = "SF" }],
        Towns =
        [
            new TownFact { Town = "B1", Name = "Bigwall", Faction = "BF", Rows = [new RowFact { Record = "B1.held", Name = "Bigwall (held by mine)", Condition = "occupied", Faction = "MF" }] },
            new TownFact { Town = "S1", Name = "Smallhold", Faction = "SF", Rows = [new RowFact { Record = "S1.held", Name = "Smallhold (held by mine)", Condition = "occupied", Faction = "MF" }] },
            new TownFact { Town = "B2", Name = "Farkeep", Faction = "BF", Rows = [] },
            new TownFact { Town = "T1", Name = "Thirdton", Faction = "SF", Rows = [new RowFact { Record = "T1.held", Name = "Thirdton (held by mine)", Condition = "occupied", Faction = "MF" }] },
        ],
        Nations =
        [
            new NationFact { Key = "big", Name = "The Big Realm", Factions = ["BF"] },
            new NationFact { Key = "small", Name = "The Small Realm", Factions = ["SF"] },
            new NationFact { Key = Career.PlayerPower, Name = "My Realm", Factions = ["MF"], Prowess = myProwess },
        ],
        Wars = [new WarFact { A = "big", B = "small", Chance = 0.5 }, new WarFact { A = Career.PlayerPower, B = "big", Chance = 0.2 }, new WarFact { A = Career.PlayerPower, B = "small", Chance = 0 }],
        Skirmish = new SkirmishRules { LevyShare = 0.25 },
        Conquests =
        [
            new ConquestFact { Town = "B1", Name = "Bigwall", Nation = Career.PlayerPower, Faction = "MF", Marker = "CB1", Record = "B1.held", DefenceSquads = 20 },
            new ConquestFact { Town = "S1", Name = "Smallhold", Nation = Career.PlayerPower, Faction = "MF", Marker = "CS1", Record = "S1.held", DefenceSquads = 8 },
            new ConquestFact { Town = "T1", Name = "Thirdton", Nation = Career.PlayerPower, Faction = "MF", Marker = "CT1", Record = "T1.held", DefenceSquads = 12 },
        ],
        WarCampaigns = new() { ["BF"] = "WARB", ["SF"] = "WARS", ["MF"] = "WARM" },
        WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, DefencePerSquad = 4, TruceRefuseRatio = truceRefuseRatio, TruceWeariness = 0.3 },
        Career = new CareerRules
        {
            Ranks = [Rank("Recruit", 0), Rank("Soldier", 40), Rank("Sergeant", 100), Rank("Captain", 200), Rank("Commander", 400), Rank("Marshal", 800)],
            Purse = [0, 500, 1500, 4000, 10000, 25000], Stipend = [0, 50, 150, 400, 900, 2000], StipendDays = 7, FiefsPerRank = [0, 0, 0, 1, 2, 4], FiefRank = 3,
            TributeDays = 7, TributePerSquad = 100,
        },
        Defence = new() { ["B1"] = 20, ["S1"] = 8, ["B2"] = 20, ["T1"] = 12 },
        Influence = new InfluenceRules(),
        AllianceOptions = [new AllianceFact { A = Career.PlayerPower, B = "small" }],
        Economy = new EconomyRules { Reference = Ours, WeaponShare = 0.68 },
        Realm = new RealmRules(),
    });

    static Rig Make(Options? o = null, double myProwess = 1.2, double truceRefuseRatio = 1.5)
    {
        var options = o ?? new Options();
        var facts = RealmFacts(myProwess, truceRefuseRatio);
        var g = new FakeMap(Records, [0, 60000, 400000, 30000], new() { ["B1"] = "CB1", ["S1"] = "CS1", ["T1"] = "CT1" }) { ForceRoll = 0.999 };
        var c = new Chronicle(facts, Records, () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new Rig { G = g, C = c, W = w, K = k, O = options, F = facts };
    }

    static void Days(Rig r, int days)
    {
        for (int i = 0; i < days * 240; i++)
        {
            r.G.GameHours += 0.1;
            r.C.Step(r.G);
        }
    }

    internal static int Run()
    {
        EconomyFactor();
        Armies();
        LiveDefence();
        PurseAndPay();
        ServingEnemies();
        PowerRank();
        PowerTribute();
        PowerGates();
        PeaceAndRising();
        BreakAway();
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      balance: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    static void EconomyFactor()
    {
        var rules = new EconomyRules { Reference = Ours, WeaponShare = 0.68 };
        double F(Dictionary<string, double> live) => Economy.Compute(rules, k => live.TryGetValue(k, out var v) ? v : null).Factor;
        Check(F(Ours) == 1, "the overhaul's own prices: factor 1");
        Check(Math.Abs(F(new(Ours) { [Economy.LootGear] = 0.25 }) - 1.67) < 0.01, $"vanilla's looted gear fraction (0.25): factor 1.67 (got {F(new(Ours) { [Economy.LootGear] = 0.25 })})");
        Check(Math.Abs(F(new(Ours) { [Economy.LootGear] = 0.0625 }) - 0.42) < 0.01, "UWE's looted gear fraction (0.0625): factor 0.42");
        Check(Math.Abs(F(new(Ours) { [Economy.Sword] = 0.72 }) - 1.68) < 0.01, "weapons sell for twice as much: factor 1 + the weapons' share (1.68)");
        Check(F(new(Ours) { [Economy.Global] = 10 }) == 4, "a factor above max is kept at max (4)");
        Check(F(new(Ours) { [Economy.LootGear] = 0 }) == 0.25, "looted gear worth nothing: kept at min (0.25)");
        Check(Economy.Compute(rules, _ => null).Factor == 1, "constants the game does not have: factor 1");
        Check(Economy.Compute(new EconomyRules(), _ => 9).Factor == 1, "no reference in the facts: factor 1");
        var r = Make();
        r.F.EconomyFactor = 1.5;
        Check(Economy.Pay(r.F, new Options { PayMultiplier = 2 }, 100) == 300 && Economy.Price(r.F, new Options { PayMultiplier = 2 }, 100) == 150,
            "a reward is times the pay setting and the economy factor; a price only times the factor");
        Check(Economy.Pay(r.F, new Options { EconomyFollows = false }, 100) == 100 && Economy.Price(r.F, new Options { EconomyFollows = false }, 100) == 100,
            "\"Prices and pay follow your game's economy\" off: the amounts as designed");
        Check(Economy.Line(r.F, new Options()).Contains("x1.5", StringComparison.Ordinal) && Economy.Line(r.F, new Options { EconomyFollows = false }).Contains("off", StringComparison.Ordinal),
            "the Career page's economy line shows the factor, or that it is off");
    }

    static void Armies()
    {
        var g = new FakeMap(Records, [0, 1, 2, 3], new()) { SquadSize = 2, RaidSize = 2 };
        Check(Warfare.SpawnScale(g, new Options()) == 1, "Squad size 2 and Raid size 2: an army is asked at its men x 2 / 2 (the engine adds the raid size)");
        Check(Warfare.SpawnScale(g, new Options { ArmiesFollowRaidSize = true }) == 2, "armies that follow the raid size: asked at x2 (x4 men in all)");
        Check(Warfare.SpawnScale(new FakeMap(Records, [0, 1, 2, 3], new()) { RaidSize = 0.5f }, new Options { ArmySize = 2 }) == 4,
            "Army size 2 with Raid size 0.5: asked at x4, so the engine makes twice the men");
        Check(Warfare.EngineUnit(g, new Options()) == 2 && Warfare.EngineUnit(g, new Options { ArmySize = 2 }) == 4,
            "what the engine reports is read back divided by Army size x Squad size");
        Check(Warfare.PlanScale(g, new Options()) == 1 && Warfare.PlanScale(g, new Options { ArmiesFollowRaidSize = true }) == 2,
            "the war plans with the raid size only when armies follow it");
        Check(Warfare.SpawnScale(new FakeMap(Records, [0, 1, 2, 3], new()) { RaidSize = 0 }, new Options()) == 1, "a raid size of 0 is not divided by");
        // an assault in the hand rules' world: launched with the scale, its men read back in the war's own men
        var o = new Options();
        var h = HandRules.Make(o, roll: 0.0);
        h.G.SquadSize = 2;
        h.G.RaidSize = 2;
        for (int i = 0; i < 240 && h.G.Camps.Count == 0; i++) { h.G.GameHours += 0.1; h.C.Step(h.G); h.W.Watch(h.G); }
        Check(h.G.Camps.Count > 0 && h.G.Camps[0].Scale == 1, $"a launched assault carries the spawn scale (got {(h.G.Camps.Count > 0 ? h.G.Camps[0].Scale : -1)})");
        if (h.G.Camps.Count > 0 && h.W.Assaults.Count > 0)
        {
            h.G.Camps[0].Men = 60;
            h.G.Camps[0].Standing = 60;
            h.G.GameHours += 0.1;
            h.W.Watch(h.G);
            Check(h.W.Assaults.Count == 0 || h.W.Assaults[0].Men == 30, $"60 men at Squad size 2 are 30 of the war's men (got {(h.W.Assaults.Count > 0 ? h.W.Assaults[0].Men : -1)})");
        }
    }

    static void LiveDefence()
    {
        var f = new FactsFile { Defence = new() { ["A"] = 5, ["B"] = 9, ["C"] = 3 }, Towns = [new TownFact { Town = "B", Name = "Bee" }] };
        var live = f.WithLiveDefence(t => t switch { "A" => 5, "B" => 14, _ => null }, out int counted, out int differ, out string example);
        Check(live.Defence["A"] == 5 && live.Defence["B"] == 14 && live.Defence["C"] == 3, "the game's count replaces the build's; a town the game lacks keeps the build's");
        Check(counted == 2 && differ == 1 && example == "Bee 9 -> 14", $"counted, differing and the largest change are reported ({counted}, {differ}, '{example}')");
        Check(FactsFile.BuiltTotal == 14 && FactsFile.LiveTotal == 19 && FactsFile.ScaleOf(14, 19) == 1.36, "the counted towns' squads in all: 14 in the build, 19 in the game (x1.36)");
        Check(FactsFile.ScaleOf(100, 1000) == 3 && FactsFile.ScaleOf(100, 10) == 0.5 && FactsFile.ScaleOf(0, 5) == 1, "the garrison scale is kept within 0.5 to 3 (1 when nothing was counted)");
        // an army's size limits follow it: the hand rules' Big Realm (160 men, a quarter levied: 40) under a cap of 30, and the cap doubled
        var h = HandRules.Make(new Options());
        int Army(Facts facts) => (int)typeof(Warfare).GetMethod("Army", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(h.W, [h.G, "big", h.O])!;
        h.F.GarrisonScale = 0.5;
        Check(Army(h.F) == 40, $"at scale 0.5 the cap is 40 (80 x 0.5): the Big Realm's levy of 40 fits (got {Army(h.F)})");
        h.F.GarrisonScale = 0.25;
        Check(Army(h.F) == 20, $"at scale 0.25 the cap is 20: the levy is cut to it (got {Army(h.F)})");
    }

    static void PurseAndPay()
    {
        var r = Make(new Options { PayMultiplier = 0 });
        r.K.Serve(r.G, "big");
        r.K.Earn(r.G, "big", 800, "test");
        Check(r.G.Money == 0, $"(3.2 bug) with the pay setting at 0 the purses pay nothing (got {r.G.Money})");
        r = Make(new Options { PayMultiplier = 2 });
        r.F.EconomyFactor = 0.5;
        r.K.Serve(r.G, "big");
        r.K.Earn(r.G, "big", 200, "test");
        Check(r.G.Money == 500 + 1500 + 4000, $"purses times the pay setting (2) and the economy factor (0.5): {500 + 1500 + 4000} (got {r.G.Money})");
        string lines = string.Join("\n", r.K.Lines());
        Check(lines.Contains("pay 400 cats every 7 days", StringComparison.Ordinal), $"the Career page's pay line shows the pay as paid (400 x 2 x 0.5) ({lines.Split('\n')[1]})");
        Check(lines.Contains("Economy: x0.5", StringComparison.Ordinal), "and the economy factor when it is not 1");
    }

    static void ServingEnemies()
    {
        var r = Make(new Options { ServingMakesEnemies = true });
        r.K.Serve(r.G, "big");
        r.K.Earn(r.G, "big", 100, "test");
        Check(r.G.Relation.GetValueOrDefault("SF") == -6 && r.G.Relation.GetValueOrDefault("MF") == 0,
            $"\"Serving makes enemies\": two ranks in the Big Realm cost 6 with the Small Realm, at war with it (got {r.G.Relation.GetValueOrDefault("SF")})");
        r = Make();
        r.K.Serve(r.G, "big");
        r.K.Earn(r.G, "big", 100, "test");
        Check(r.G.Relation.GetValueOrDefault("SF") == 0, "off by default: no one else minds");
    }

    static void PowerRank()
    {
        var r = Make();
        r.K.Serve(r.G, Career.PlayerPower);
        Check(r.K.Served == Career.PlayerPower && r.K.RankIn(Career.PlayerPower) == 0 && r.K.RankName(Career.PlayerPower) == "Founder",
            "a new power: its ruler is a Founder (rank 0), with no purse");
        r.K.Earn(r.G, Career.PlayerPower, 800, "test");
        Check(r.K.RankIn(Career.PlayerPower) == 0 && r.G.Money == 0 && r.K.Merit.GetValueOrDefault(Career.PlayerPower) == 0, "no merit and no purse from one's own power (3.7.0: 800 merit and 41,000 cats)");
        r.G.SetMarker("CS1", true);
        r.K.Hourly(r.G);
        Check(r.K.RealmTowns == 1 && r.K.RankIn(Career.PlayerPower) == 2 && r.K.RankName(Career.PlayerPower) == "Lord", "one town held: Lord, with the call rank");
        r.G.SetMarker("CB1", true);
        r.K.Hourly(r.G);
        Check(r.K.RealmTowns == 2 && r.K.RankName(Career.PlayerPower) == "Baron", "two towns: Baron");
        r.G.SetMarker("CT1", true);
        r.K.Hourly(r.G);
        Check(r.K.RankIn(Career.PlayerPower) == 4 && r.K.RankName(Career.PlayerPower) == "Count", "three towns: Count, with the alliance rank");
        Check(r.K.NeedRank(Career.PlayerPower, 5, "rule") == "your power must hold 5 towns to rule (it holds 3)", "a gate not met says how many towns");
        string lines = string.Join("\n", r.K.Lines());
        Check(lines.Contains("You rule My Realm as its Count", StringComparison.Ordinal) && lines.Contains("Next title: Sovereign at 5 towns", StringComparison.Ordinal),
            "the Career page shows the realm, its towns and the next title");
    }

    static void PowerTribute()
    {
        var r = Make(myProwess: 1.2);
        r.K.Serve(r.G, Career.PlayerPower);
        r.G.SetMarker("CS1", true);
        r.G.SetMarker("CB1", true);
        long before = r.G.Money;
        Days(r, 8);
        long want = (long)Math.Round((8 + 20) * 100 * 0.75 * (1 - 0.25));
        Check(r.G.Money - before == want, $"tribute every 7 days: (8 + 20 squads) x 100 x 0.75, less a Professional army's 25% upkeep = {want} (got {r.G.Money - before})");
        r = Make(new Options { ByStrength = false }, myProwess: 1.4);
        r.K.Serve(r.G, Career.PlayerPower);
        r.G.SetMarker("CS1", true);
        Days(r, 8);
        Check(r.G.Money == (long)Math.Round(8 * 100 * 0.75), "strength not deciding the war: no upkeep (the doctrine changes nothing)");
        r = Make();
        r.K.Serve(r.G, Career.PlayerPower);
        r.G.SetMarker("CS1", true);
        r.K.Serve(r.G, "big");
        Days(r, 8);
        Check(r.G.Money == 0 || r.G.Money == 50, $"serving another nation: the power's towns pay nothing (only the soldier's pay) (got {r.G.Money})");
    }

    static void PowerGates()
    {
        var r = Make(myProwess: 0.8);
        r.K.Serve(r.G, Career.PlayerPower);
        r.G.SetMarker("CS1", true);
        r.K.Hourly(r.G);
        var (ok, why) = r.W.ChestState(r.G, r.O);
        Check(!ok && why.Contains("must hold 2 towns", StringComparison.Ordinal), $"one town: no war chest yet ({why})");
        r.G.SetMarker("CT1", true);
        r.K.Hourly(r.G);
        Check(r.W.ChestState(r.G, r.O).Ok, "two towns: the war chest opens");
        r.G.Money = 100000;
        r.W.Recruit(r.G, 10);
        Check(r.G.Money == 100000 - 10 * 200, $"a Militia's recruits cost 200 cats each (got {100000 - r.G.Money} for 10)");
        r.F.EconomyFactor = 2;
        r.G.Money = 100000;
        r.W.Recruit(r.G, 10);
        Check(r.G.Money == 100000 - 10 * 400 || r.W.ChestState(r.G, r.O).Ok == false, "times the economy factor (2): 400 each");
        // an ally wants the power to count: Smallhold and Thirdton are the Small Realm's (no rows taken), the power holds Bigwall
        var a = Make();
        a.K.Serve(a.G, Career.PlayerPower);
        var partners = a.W.AlliancePartners(a.G, Career.PlayerPower);
        Check(partners.Count == 1 && partners[0].Why.Contains("worth an alliance", StringComparison.Ordinal), $"a power holding nothing is not worth an alliance ({(partners.Count > 0 ? partners[0].Why : "none")})");
        a.G.SetMarker("CB1", true);
        a.K.Hourly(a.G);
        partners = a.W.AlliancePartners(a.G, Career.PlayerPower);
        Check(partners.Count == 1 && !partners[0].Why.Contains("worth", StringComparison.Ordinal), $"holding Bigwall (80 men x 1.2 against the Small Realm's 80): worth it ({(partners.Count > 0 ? partners[0].Why : "none")})");
    }

    static void PeaceAndRising()
    {
        var r = Make();
        Check(r.W.PeaceAnswer(r.G, "big", 0).Accept, "no town taken from them: peace");
        // the Big Realm holds Farkeep and Bigwall (40 squads, 160 men); the power holds Smallhold (8 squads of its own row, 32 men x 1.2)
        r.G.SetMarker("CS1", true);
        var (ok, why) = r.W.PeaceAnswer(r.G, "big", 1);
        Check(!ok && why.Contains("times as strong", StringComparison.Ordinal), $"a town taken and they are much the stronger: refused ({why})");
        var weak = Make(truceRefuseRatio: 100);
        weak.G.SetMarker("CS1", true);
        Check(weak.W.PeaceAnswer(weak.G, "big", 1).Accept, "not strong enough to press it (refuse ratio not met): peace");
        Check(Make(new Options { ByStrength = false }).W.PeaceAnswer(r.G, "big", 3).Accept, "strength not deciding the war: 1.0's rule, peace");
        // a rising power: Thirdton (x 30000) is the power's, Smallhold (x 60000) the Small Realm's, within 45000; Farkeep (x 400000) is too far
        var s = Make();
        s.G.SetMarker("CT1", true);
        s.K.Hourly(s.G);
        var near = s.W.RisingNeighbours(s.G, s.K.RealmHeld);
        Check(near.Count == 1 && near[0].Nation == "small" && Math.Abs(near[0].Share - 48 * 1.2 / 32) < 0.01,
            $"the Small Realm, near Thirdton and at peace, sees the power at {48 * 1.2 / 32:0.##} of its strength ({string.Join(", ", near.Select(n => $"{n.Nation} {n.Share:0.##}"))})");
        Check(!near.Any(n => n.Nation == "big"), "the Big Realm is at war with the power already: not listed");
    }

    static void BreakAway()
    {
        var r = Make();
        r.K.Serve(r.G, "small");
        // a fief of the Small Realm: Smallhold (governed since a called assault); taken along when the player breaks away
        typeof(Career).GetField("fiefs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r.K)
            .GetType().GetMethod("Add")!.Invoke(typeof(Career).GetField("fiefs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r.K),
                [new Fief { Town = "S1", Nation = "small", Since = 1, LastTribute = 1 }]);
        var towns = r.K.TakeFiefsAway();
        foreach (var t in towns) r.W.SetTownConqueror(r.G, t, Career.PlayerPower);
        r.K.Serve(r.G, Career.PlayerPower);
        r.K.Hourly(r.G);
        Check(towns.Count == 1 && towns[0] == "S1" && r.K.Fiefs.Count == 0 && r.K.RealmTowns == 1 && r.K.Served == Career.PlayerPower,
            "breaking away: the fief becomes the power's town and the player rules the power");
        Check(!r.C.News.Any(n => n.Text.Contains("no longer govern", StringComparison.Ordinal)), "a fief taken along is not reported lost");
    }
}
