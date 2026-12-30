using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Gameplay.Economy;
using Meitou.Simulation.Locks;

namespace KuoLivingWorld;

/// <summary>
/// (3.14.0, Discord feedback of 2026-12-22/23: "made plate beating a labour skill", "I have to spend ancient science books on storage", "nerf the sell
/// price of copper and make it take longer to mine") UWE's slower crafting, copper and research, each with a setting that gives the base game's rule
/// back. Every one is off at first: UWE's balance stays unless the player asks. The records themselves are not touched; the engine's readers of them
/// (<c>MachineData.From</c>, <c>TradeCulture.From</c>, <c>ResearchData.From</c>) are corrected as they read, and only where UWE's own value is still
/// there, so another mod's value is kept. The choices are taken once, at the start of the game (<see cref="Install"/>): the engine keeps what it read
/// for the whole world, so a change in play would mix the two rules.
/// </summary>
static class UweEase
{
    internal const string Copper = "42158-gamedata.base", CopperMine = "42251-gamedata.base", AncientBook = "43953-rebirth.mod";
    internal const string Marker = "5037887-Universal Wasteland Expansion.mod";     // UWE's Item Storage (Medium)
    /// <summary>The functionalities UWE moved from armour smithing (8) to labouring (3): plate beating, chainmail sheets, leather tanning.</summary>
    internal static readonly HashSet<string> Benches = new(StringComparer.Ordinal) { "2290-gamedata.base", "2291-gamedata.base", "2928-gamedata.base" };
    internal const int Labouring = 3, ArmourSmith = 8;
    internal const float UweCopperRate = 43, BaseCopperRate = 72;

    internal const string BooksUwe = "As UWE", BooksStorage = "None for storage", BooksEarly = "None up to tech level 3", BooksFewer = "Half as many";

    /// <summary>The choices in force this session.</summary>
    internal static bool SmithBenches, BaseCopper, BaseLocks, BaseLoot;
    internal static string Books = BooksUwe;
    static bool uweCopper;

    /// <summary>(3.15.0, Discord: "Including the stealing nerf?") What looted and stolen goods sell for: the overhaul's share of the price (UWE's is lower
    /// still) and the base game's.</summary>
    internal const float KuoLoot = 0.4f, KuoLootGear = 0.15f, BaseLootMult = 0.5f, BaseLootGear = 0.25f;

    /// <summary>(3.15.0) Each people whose locks UWE made harder: its lock level and spread now, and the base game's (a people the base game lacks: the
    /// game's own default).</summary>
    internal static readonly Dictionary<string, (int Level, int Random, int BaseLevel, int BaseRandom)> Locks = new(StringComparer.Ordinal)
    {
        ["10-UC Warring Factions.mod"] = (80, 15, 40, 10),
        ["1083-gamedata.base"] = (70, 25, 25, 10),
        ["1084-gamedata.base"] = (75, 20, 55, 20),
        ["1085-gamedata.base"] = (55, 10, 40, 10),
        ["1088-gamedata.base"] = (70, 25, 55, 20),
        ["11-UC Warring Factions.mod"] = (80, 15, 40, 10),
        ["11624-Dialogue (10).mod"] = (70, 25, 40, 20),
        ["12-UC Warring Factions.mod"] = (80, 15, 40, 10),
        ["1214-gamedata.base"] = (70, 25, 40, 10),
        ["1229-gamedata.base"] = (70, 25, 50, 20),
        ["1233-gamedata.base"] = (70, 25, 40, 10),
        ["14459-rebirth.mod"] = (75, 20, 40, 10),
        ["1531900-Highlanders.mod"] = (70, 25, 40, 10),
        ["1531903-Northern Hivers.mod"] = (60, 15, 40, 10),
        ["1532482-__May 18 2.mod"] = (65, 20, 40, 10),
        ["1533842-Midland Hivers.mod"] = (60, 15, 40, 10),
        ["1533849-Northern Bandits Expanded.mod"] = (65, 20, 40, 10),
        ["1533851-Northern Bandits Expanded.mod"] = (65, 20, 40, 10),
        ["1533874-rebirth.mod"] = (80, 25, 55, 22),
        ["1535107-Mist Ghouls.mod"] = (75, 20, 40, 10),
        ["16855-gamedata.base"] = (70, 25, 40, 10),
        ["16860-gamedata.base"] = (55, 20, 40, 10),
        ["18000-gamedata.base"] = (60, 15, 40, 10),
        ["18007-rebirth.mod"] = (55, 10, 40, 10),
        ["18011-rebirth.mod"] = (55, 10, 40, 10),
        ["18891-rebirth.mod"] = (60, 15, 40, 10),
        ["235863755-Kenshi Ultimate Overhaul.mod"] = (70, 25, 40, 10),
        ["261462374-Kenshi Ultimate Overhaul.mod"] = (70, 25, 40, 10),
        ["2757337-Narko's Disciples.mod"] = (60, 15, 40, 10),
        ["2757432-Dune Rebels.mod"] = (60, 15, 40, 10),
        ["2757451-Hook Rebels.mod"] = (60, 15, 40, 10),
        ["2757483-Bele'coz.mod"] = (60, 15, 40, 10),
        ["2757484-Shek Hunters.mod"] = (60, 15, 40, 10),
        ["2758392-Bandits Expansion.mod"] = (65, 20, 40, 10),
        ["2759167-Bandits Expansion.mod"] = (75, 20, 40, 10),
        ["2760605-Minor Factions Expansion.mod"] = (90, 10, 40, 10),
        ["40551-rebirth.mod"] = (70, 25, 40, 10),
        ["41162-Dialogue.mod"] = (60, 15, 30, 20),
        ["42022-rebirth.mod"] = (60, 15, 30, 15),
        ["42085-rebirth.mod"] = (75, 20, 40, 10),
        ["42088-rebirth.mod"] = (80, 20, 40, 10),
        ["42097-rebirth.mod"] = (60, 15, 40, 10),
        ["42264-gamedata.base"] = (50, 10, 40, 10),
        ["48671-rebirth.mod"] = (75, 25, 40, 25),
        ["48708-rebirth.mod"] = (75, 20, 40, 10),
        ["48743-Dialogue.mod"] = (55, 20, 40, 10),
        ["48753-Dialogue.mod"] = (50, 20, 40, 10),
        ["48760-Dialogue.mod"] = (50, 20, 40, 10),
        ["48791-Dialogue.mod"] = (50, 20, 40, 10),
        ["48814-Dialogue.mod"] = (50, 20, 40, 10),
        ["49356-rebirth.mod"] = (90, 10, 44, 22),
        ["49377-rebirth.mod"] = (60, 15, 40, 10),
        ["5007591-Holy Order of Chitrin.mod"] = (90, 10, 40, 10),
        ["5008655-HTDEnforcers.mod"] = (75, 20, 40, 10),
        ["5008721-Kaizo.mod"] = (55, 20, 40, 10),
        ["5022175-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["5028502-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["5028503-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["5031158-Universal Wasteland Expansion.mod"] = (75, 25, 40, 10),
        ["5031184-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["5031428-Universal Wasteland Expansion.mod"] = (65, 20, 40, 10),
        ["5033966-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["5034100-Universal Wasteland Expansion.mod"] = (90, 10, 40, 10),
        ["5034101-Universal Wasteland Expansion.mod"] = (75, 25, 40, 10),
        ["50358-rebirth.mod"] = (70, 25, 40, 10),
        ["5035866-Universal Wasteland Expansion.mod"] = (75, 20, 40, 10),
        ["5037186-Universal Wasteland Expansion.mod"] = (75, 20, 40, 10),
        ["5039229-Universal Wasteland Expansion.mod"] = (90, 10, 40, 10),
        ["5039631-Universal Wasteland Expansion.mod"] = (90, 10, 40, 10),
        ["5039654-Universal Wasteland Expansion.mod"] = (90, 10, 40, 10),
        ["5039655-Universal Wasteland Expansion.mod"] = (90, 10, 40, 10),
        ["5060742-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["5062129-Universal Wasteland Expansion.mod"] = (80, 20, 40, 10),
        ["5066146-Universal Wasteland Expansion.mod"] = (75, 25, 40, 10),
        ["5066880-Universal Wasteland Expansion.mod"] = (70, 25, 40, 10),
        ["513-gamedata.base"] = (60, 15, 40, 10),
        ["51331-rebirth.mod"] = (85, 15, 40, 10),
        ["51646-Dialogue.mod"] = (40, 10, 20, 10),
        ["51707-rebirth.mod"] = (70, 25, 40, 10),
        ["54297-rebirth.mod"] = (65, 20, 20, 10),
        ["54587-rebirth.mod"] = (70, 25, 40, 10),
        ["55101-rebirth.mod"] = (65, 20, 25, 10),
        ["56108-rebirth.mod"] = (75, 20, 40, 10),
        ["56777-Dialogue.mod"] = (70, 25, 40, 10),
        ["57737-rebirth.mod"] = (65, 20, 55, 10),
        ["58229-Dialogue.mod"] = (70, 25, 60, 10),
        ["62792-rebirth.mod"] = (65, 20, 40, 10),
        ["62805-rebirth.mod"] = (70, 25, 40, 10),
        ["62806-rebirth.mod"] = (65, 20, 40, 10),
        ["63028-Dialogue.mod"] = (65, 20, 44, 15),
        ["65955726-Kenshi Ultimate Overhaul.mod"] = (80, 25, 40, 10),
        ["66292-rebirth.mod"] = (65, 20, 40, 10),
        ["67313658-Kenshi Ultimate Overhaul.mod"] = (60, 15, 40, 10),
        ["96261-rebirth.mod"] = (65, 20, 30, 10),
        ["97613-rebirth.mod"] = (65, 20, 40, 10),
        ["defaultEmpireFactionSID"] = (70, 25, 30, 10),
    };

    /// <summary>The larger item storages: what "None for storage" frees.</summary>
    internal static readonly HashSet<string> Storage = new(StringComparer.Ordinal)
    {
        "5037887-Universal Wasteland Expansion.mod", "5037888-Universal Wasteland Expansion.mod", "5037889-Universal Wasteland Expansion.mod",
    };

    /// <summary>The research UWE adds that costs ancient science books, at tech level 3 or below, and the storages.</summary>
    internal static readonly HashSet<string> Early = new(StringComparer.Ordinal)
    {
        "5033297-Universal Wasteland Expansion.mod",
        "5033471-Universal Wasteland Expansion.mod",
        "5037676-Universal Wasteland Expansion.mod",
        "5037688-Universal Wasteland Expansion.mod",
        "5037887-Universal Wasteland Expansion.mod",
        "5037888-Universal Wasteland Expansion.mod",
        "5037889-Universal Wasteland Expansion.mod",
        "5038628-Universal Wasteland Expansion.mod",
        "5039135-Universal Wasteland Expansion.mod",
        "5054678-Universal Wasteland Expansion.mod",
        "5054679-Universal Wasteland Expansion.mod",
        "5061426-Universal Wasteland Expansion.mod",
        "5061427-Universal Wasteland Expansion.mod",
        "5061429-Universal Wasteland Expansion.mod",
        "5061430-Universal Wasteland Expansion.mod",
        "5061432-Universal Wasteland Expansion.mod",
        "5067953-Universal Wasteland Expansion.mod",
        "5067954-Universal Wasteland Expansion.mod",
        "5067955-Universal Wasteland Expansion.mod",
    };

    /// <summary>The rest of the research UWE adds that costs ancient science books (tech level 4 and up).</summary>
    internal static readonly HashSet<string> Late = new(StringComparer.Ordinal)
    {
        "1533878-Farming Expansion - Oatstraws.mod",
        "1533912-Farming Crops Enhanced.mod",
        "2758270-Farming Crops Enhanced.mod",
        "2758354-Farming Crops Enhanced.mod",
        "2758355-Farming Crops Enhanced.mod",
        "2758356-Farming Crops Enhanced.mod",
        "2758386-Farming Crops Enhanced.mod",
        "2758387-Farming Crops Enhanced.mod",
        "2758388-Farming Crops Enhanced.mod",
        "2758948-Farming Crops Enhanced.mod",
        "2758949-Farming Crops Enhanced.mod",
        "2758959-Farming Crops Enhanced.mod",
        "2758967-Farming Crops Enhanced.mod",
        "5007374--test new crops.mod",
        "5007379--test new crops.mod",
        "5007387--test new crops.mod",
        "5007417-Universal Wasteland Expansion.mod",
        "5007423--test new crops.mod",
        "5026844-Universal Wasteland Expansion.mod",
        "5029072-Universal Wasteland Expansion.mod",
        "5033298-Universal Wasteland Expansion.mod",
        "5033299-Universal Wasteland Expansion.mod",
        "5033305-Universal Wasteland Expansion.mod",
        "5033306-Universal Wasteland Expansion.mod",
        "5033307-Universal Wasteland Expansion.mod",
        "5033313-Universal Wasteland Expansion.mod",
        "5033314-Universal Wasteland Expansion.mod",
        "5033988-Universal Wasteland Expansion.mod",
        "5033989-Universal Wasteland Expansion.mod",
        "5033990-Universal Wasteland Expansion.mod",
        "5037677-Universal Wasteland Expansion.mod",
        "5037678-Universal Wasteland Expansion.mod",
        "5037685-Universal Wasteland Expansion.mod",
        "5037687-Universal Wasteland Expansion.mod",
        "5037689-Universal Wasteland Expansion.mod",
        "5037690-Universal Wasteland Expansion.mod",
        "5038421-Universal Wasteland Expansion.mod",
        "5038550-Universal Wasteland Expansion.mod",
        "5038580-Universal Wasteland Expansion.mod",
        "5038616-Universal Wasteland Expansion.mod",
        "5038618-Universal Wasteland Expansion.mod",
        "5038619-Universal Wasteland Expansion.mod",
        "5038629-Universal Wasteland Expansion.mod",
        "5038675-Universal Wasteland Expansion.mod",
        "5038730-Universal Wasteland Expansion.mod",
        "5038760-Universal Wasteland Expansion.mod",
        "5038796-Universal Wasteland Expansion.mod",
        "5038797-Universal Wasteland Expansion.mod",
        "5038861-Universal Wasteland Expansion.mod",
        "5038874-Universal Wasteland Expansion.mod",
        "5038891-Universal Wasteland Expansion.mod",
        "5038991-Universal Wasteland Expansion.mod",
        "5038994-Universal Wasteland Expansion.mod",
        "5038995-Universal Wasteland Expansion.mod",
        "5038999-Universal Wasteland Expansion.mod",
        "5039000-Universal Wasteland Expansion.mod",
        "5039136-Universal Wasteland Expansion.mod",
        "5039138-Universal Wasteland Expansion.mod",
        "5039240-Universal Wasteland Expansion.mod",
        "5053712-Universal Wasteland Expansion.mod",
        "5054669-Universal Wasteland Expansion.mod",
        "5054673-Universal Wasteland Expansion.mod",
        "5054674-Universal Wasteland Expansion.mod",
        "5054675-Universal Wasteland Expansion.mod",
        "5054676-Universal Wasteland Expansion.mod",
        "5054677-Universal Wasteland Expansion.mod",
        "5054680-Universal Wasteland Expansion.mod",
        "5054681-Universal Wasteland Expansion.mod",
        "5054682-Universal Wasteland Expansion.mod",
        "5054683-Universal Wasteland Expansion.mod",
        "5054684-Universal Wasteland Expansion.mod",
        "5054685-Universal Wasteland Expansion.mod",
        "5061428-Universal Wasteland Expansion.mod",
        "5061431-Universal Wasteland Expansion.mod",
        "5061433-Universal Wasteland Expansion.mod",
        "5061434-Universal Wasteland Expansion.mod",
        "5063347-Universal Wasteland Expansion.mod",
        "99178-Space Lettuce's Farming Expansion.mod",
    };

    /// <summary>Takes the settings and hooks the readers. A reader is hooked only for a choice that is on.</summary>
    internal static string Install(Harmony harmony, GameDatabase db, Options o)
    {
        (SmithBenches, BaseCopper, BaseLocks, BaseLoot, Books) = (false, false, false, false, BooksUwe);
        Houses(db, 100);
        if (db.Find(Marker) is null) return "none (no UWE)";
        uweCopper = Math.Abs((db.Find(CopperMine)?.GetFloat("production mult") ?? 0) - UweCopperRate) < 0.01f;
        var on = new List<string>();
        if (o.SmithBenches || o.BaseCopper)
        {
            Hook(harmony, typeof(MachineData), nameof(MachineData.From), nameof(Machine));
            if (o.BaseCopper) Hook(harmony, typeof(TradeCulture), nameof(TradeCulture.From), nameof(Prices));
            (SmithBenches, BaseCopper) = (o.SmithBenches, o.BaseCopper);
            if (SmithBenches) on.Add("plates, chainmail and leather train armour smithing");
            if (BaseCopper) on.Add("copper as in the base game" + (uweCopper ? "" : " (prices only: another mod set the mining rate)"));
        }
        if (o.AncientBooks is BooksStorage or BooksEarly or BooksFewer)
        {
            Hook(harmony, typeof(ResearchData), nameof(ResearchData.From), nameof(Research));
            Books = o.AncientBooks;
            on.Add($"ancient science books: {Books}");
        }
        if (o.BaseLocks)
        {
            harmony.Patch(AccessTools.Method(typeof(FixtureRegistry), nameof(FixtureRegistry.RollLevel)) ?? throw new MissingMethodException(nameof(FixtureRegistry), nameof(FixtureRegistry.RollLevel)),
                prefix: new HarmonyMethod(typeof(UweEase), nameof(Lock)));
            BaseLocks = true;
            on.Add("locks as in the base game");
        }
        if (o.BaseLoot)
        {
            Hook(harmony, typeof(PriceConstants), nameof(PriceConstants.From), nameof(Loot));
            BaseLoot = true;
            on.Add("looted and stolen goods sell as in the base game");
        }
        if (o.HousePrices is > 0 and not 100)
        {
            int n = Houses(db, o.HousePrices);
            on.Add($"houses at {o.HousePrices}% of UWE's price ({n} peoples)");
        }
        return on.Count > 0 ? string.Join("; ", on) : "all as UWE";
    }

    const string HouseMult = "building cost mult";
    static readonly Dictionary<GameRecord, float> houses = [];

    /// <summary>(3.25.0) The house prices. The game works the price out in two places, the label on the house and the sale (which refuses a price that is
    /// not its own), and both read this one number of the owner's faction, so it is the number itself that changes. 100 puts every one back.</summary>
    static int Houses(GameDatabase db, int percent)
    {
        var floats = AccessTools.Field(typeof(GameRecord), "_floats") ?? throw new MissingFieldException(nameof(GameRecord), "_floats");
        foreach (var (r, was) in houses) ((Dictionary<string, float>)floats.GetValue(r)!)[HouseMult] = was;
        houses.Clear();
        if (percent == 100) return 0;
        foreach (var f in db.OfType(FcsRecordType.Faction))
        {
            if (floats.GetValue(f) is not Dictionary<string, float> d || !d.TryGetValue(HouseMult, out float was)) continue;
            houses[f] = was;
            d[HouseMult] = was * percent / 100f;
        }
        return houses.Count;
    }

    static void Hook(Harmony harmony, Type type, string method, string postfix) =>
        harmony.Patch(AccessTools.Method(type, method) ?? throw new MissingMethodException(type.Name, method), postfix: new HarmonyMethod(typeof(UweEase), postfix));

    static void Machine(ref MachineData? __result)
    {
        if (__result is not { Functionality: { } f } m) return;
        if (SmithBenches && m.Stat == Labouring && Benches.Contains(f)) __result = m with { Stat = ArmourSmith };
        else if (BaseCopper && uweCopper && f == CopperMine)
            __result = m with { Rate = m.Rate * (BaseCopperRate / UweCopperRate), OutputValue = m.OutputValue * (BaseCopperRate / UweCopperRate) };
    }

    /// <summary>No town pays less than full price for raw copper (one that pays more keeps its price).</summary>
    static void Prices(TradeCulture? __result)
    {
        if (BaseCopper && __result?.Prices is Dictionary<string, float> prices && prices.TryGetValue(Copper, out float p) && p < 1) prices[Copper] = 1;
    }

    /// <summary>A lock made for a people whose lock level is still UWE's rolls with the base game's.</summary>
    static void Lock(ref FactionData? faction)
    {
        if (BaseLocks && faction is { } f && Locks.TryGetValue(f.Id, out var l) && f.DoorsLockLevel == l.Level && f.LockLevelRandom == l.Random)
            faction = f with { DoorsLockLevel = l.BaseLevel, LockLevelRandom = l.BaseRandom };
    }

    /// <summary>The share of the price a looted or stolen thing brings, each only where the overhaul's own value still stands.</summary>
    static void Loot(ref PriceConstants __result)
    {
        if (!BaseLoot) return;
        if (Math.Abs(__result.LootPriceMult - KuoLoot) < 0.001f) __result = __result with { LootPriceMult = BaseLootMult };
        if (Math.Abs(__result.LootPriceMultGear - KuoLootGear) < 0.001f) __result = __result with { LootPriceMultGear = BaseLootGear };
    }

    static void Research(ref ResearchData __result)
    {
        if (Books == BooksUwe) return;
        string id = __result.Id;
        bool none = Books == BooksStorage ? Storage.Contains(id) : Early.Contains(id);
        bool half = Books == BooksFewer && Late.Contains(id);
        if (!none && !half) return;
        __result = __result with
        {
            Cost = [.. __result.Cost.Where(c => !none || c.Item1 != AncientBook).Select(c => half && c.Item1 == AncientBook ? (c.Item1, (c.Item2 + 1) / 2) : c)],
        };
    }
}
