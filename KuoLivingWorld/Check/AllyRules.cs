using KuoLivingWorld;
using static KuoLivingWorldCheck.HandRules;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.11.0) Allies of the player and fighting near the cities, over the common-cause checks' world (<see cref="AidRules"/>): Smallhold x 0 (the Small
/// Realm, 6 squads), Bigwall x 100000 (the Big Realm, 20 squads), Bigpost x 150000 (the Big Realm, 2), Thirdton x 180000 (the Third Realm, 10). The Big
/// Realm is at war with both others. With every roll at 0.55 and wars at chance 0.9, the Big Realm marches on Smallhold on the first political day; the
/// siege is decided on the second, and alone it takes the town (30 men against 24).
/// </summary>
static class AllyRules
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    // the Third Realm can reach Smallhold (180 000 away) only with a wide reach; no common cause, so nothing else draws it in
    static readonly AlliesRules Wide = new() { Reach = 200000 };

    static Rig Relief(float relation, bool playerThere = true, Options? o = null, AlliesRules? allies = null)
    {
        var r = AidRules.Make(o: o, cause: false, allies: allies ?? Wide);
        if (playerThere) r.G.PlayerSite = 0;          // the player's people stand in Smallhold
        r.G.Relation["TF"] = relation;
        return r;
    }

    static Assault? Column(Rig r) => r.W.Assaults.FirstOrDefault(a => a.Kind == OpKind.Relief);

    internal static int Run()
    {
        failures = passes = 0;

        // 1. Allied (relation 60: chance 0.6 against a roll of 0.55), the player in the town: a relief column, and it saves the town.
        var r = Relief(60);
        Days(r, 1);
        var col = Column(r);
        Check(col is { Nation: "third", Joins: "big", Town: "S1", Enemy: "big" } && r.W.Reliefs == 1
              && News(r, "Allied to you, the Third Realm send a relief column to Smallhold against the Big Realm."),
            "a siege of the town you stand in: your ally at war with the attackers sends a relief column, with news");
        Check(r.G.Camps.Any(c => c.Faction == "TF" && c.Target == 0), "the column is the ally's own war assault, started at the town");
        Days(r, 1);
        Check(News(r, "The relief column of the Third Realm reaches Smallhold and stands against the Big Realm."), "the column's arrival is news");
        Check(News(r, "The assault of The Big Realm on Smallhold is thrown back from the walls")
              && News(r, "Smallhold holds against the Big Realm, with the Third Realm at its side.") && r.W.ReliefsHeld == 1,
            "unseen, the column's men add to the defence: the siege that takes the town alone is thrown back");
        Check(Column(r) is null && r.G.Camps.Where(c => c.Faction == "TF" && c.Target == 0).All(c => c.Phase == 2 && c.EndedQuiet),
            "the column goes home with the attack it came for, quietly");

        // 2. The same siege with the setting off: no column, and the town falls (the 3.10.6 behaviour).
        var off = Relief(60, o: new Options { AlliesRelieve = false });
        Days(off, 2);
        Check(Column(off) is null && !News(off, "relief column") && News(off, "The Big Realm have taken Smallhold by storm."),
            "setting \"Allies come to your aid\" off: no relief, the siege takes the town");

        // 3. Not allied, or allied at a chance the roll misses, or the player elsewhere: no column.
        var cold = Relief(40);
        Days(cold, 1);
        Check(Column(cold) is null && cold.W.Reliefs == 0, "relation 40 (below the ally threshold 50): no relief");
        var half = Relief(50);
        Days(half, 1);
        Check(Column(half) is null, "relation 50: chance 0.5, the roll of 0.55 misses: no relief (the chance grows with the relation)");
        var sure = Relief(100);
        Days(sure, 1);
        Check(Column(sure) is not null, "relation 100: always");
        var away = Relief(100, playerThere: false);
        Days(away, 1);
        Check(Column(away) is null, "the player elsewhere and the town not theirs: no relief");
        var far = Relief(100, allies: new AlliesRules { Reach = 60000 });
        Days(far, 1);
        Check(Column(far) is null, "the ally's nearest town beyond reach (180 km away, reach 6 km): no relief");

        // 4. An ally the town's holder is hostile to does not come (its men would fight the town's own people).
        var foes = Relief(100);
        foes.G.Hostility.Add(("TF", "SF"));
        Days(foes, 1);
        Check(Column(foes) is null, "an ally hostile to the town's holder sends no column");

        // 5. The column and its link to the attack survive a save, and hash alike.
        var s = Relief(100);
        Days(s, 1);
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, s.C, s.W, s.K);
        ms.Position = 0;
        var back = AidRules.Make(cause: false, allies: Wide);
        foreach (var kv in s.G.Uniques) back.G.Uniques[kv.Key] = kv.Value;
        back.G.GameHours = s.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, back.C, back.W, back.K);
        Check(notes.Count == 0 && Column(back) is { Nation: "third", Joins: "big", Town: "S1" } && HashOf(back) == HashOf(s),
            $"a relief column survives a save ({string.Join("; ", notes)})");

        // 6. Prices: a shop of the player's ally sells for less and buys for more, scaled from the threshold to 100.
        var p = new AlliesRules();
        Check(Warfare.PriceFactor(p, 49, false) == 1 && Warfare.PriceFactor(p, 49, true) == 1, "below the ally threshold: the game's prices");
        Check(Math.Abs(Warfare.PriceFactor(p, 50, false) - 0.9) < 1e-9 && Math.Abs(Warfare.PriceFactor(p, 50, true) - 1.1) < 1e-9,
            "at the threshold: 10% off what you buy, 10% more for what you sell");
        Check(Math.Abs(Warfare.PriceFactor(p, 75, false) - 0.85) < 1e-9 && Math.Abs(Warfare.PriceFactor(p, 100, false) - 0.8) < 1e-9
              && Math.Abs(Warfare.PriceFactor(p, 100, true) - 1.2) < 1e-9, "at 75: 15%; at 100: 20%");
        Check(Warfare.PriceFactor(p, 100, false) > 0 && Warfare.PriceFactor(p with { BuyDiscount = 5, BuyDiscountMax = 5 }, 100, false) >= 0.1 - 1e-9,
            "a discount never makes anything free (at most 90% off)");

        // 7. Cities: the wars quiet (chance 0.5 against the roll 0.55: no one marches by itself), the player stands in Bigwall, a city of 20 squads.
        //    Its outskirts draw a raid of the nearest nation at war with the Big Realm (the Third Realm, 80 km off with a wide reach); its whole
        //    garrison with the walls (raid_defence 0.6 x 20 x 4 x 1.5 = 72 against a band of 8: odds 0.012) would turn every raid away.
        var wide = new SkirmishRules { LevyShare = 0.25, Reach = 200000 };
        var city = new CitiesRules { PlayerChance = 1, PlayerMinOdds = 0.05 };
        Rig Town(Options? o = null, bool there = true, bool walled = true, bool concealed = false)
        {
            var t = AidRules.Make(o: o, cause: false, skirmish: wide, cities: city, warChance: 0.5, concealedCity: concealed);
            if (walled) t.G.WalledSites.Add(1);
            if (there) t.G.PlayerSite = 1;
            return t;
        }
        var hidden = Town(concealed: true);
        Days(hidden, 1);
        Check(hidden.W.CityRaids == 0 && !News(hidden, "send raiders against Bigwall"),
            "the player standing in a concealed city does not reveal it to enemies");
        var c1 = Town();
        Days(c1, 1);
        Check(News(c1, "The Third Realm send raiders against Bigwall, held by The Big Realm.") && c1.W.CityRaids == 1,
            "a city you stand in draws a raid on its outskirts from the nearest nation at war with its holder");
        Check(c1.W.Assaults.Count(a => a.Kind == OpKind.Raid) == 1, "one raid a day, not one per enemy");
        var c2 = Town(o: new Options { CityRaids = false });
        Days(c2, 1);
        Check(c2.W.CityRaids == 0 && !News(c2, "send raiders against Bigwall"), "setting \"Raids reach the cities\" off: no raid comes to the city");
        var c3 = Town(there: false);
        Days(c3, 1);
        Check(c3.W.CityRaids == 0, "the player elsewhere: the city draws no raid");
        var c4 = Town(walled: false);
        Days(c4, 1);
        Check(c4.W.CityRaids == 0, "a town without walls draws none (only cities and capitals)");

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      allies and cities: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
