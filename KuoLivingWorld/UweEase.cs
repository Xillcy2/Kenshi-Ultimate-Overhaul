using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Gameplay.Economy;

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
    internal static bool SmithBenches, BaseCopper;
    internal static string Books = BooksUwe;
    static bool uweCopper;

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
        (SmithBenches, BaseCopper, Books) = (false, false, BooksUwe);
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
        return on.Count > 0 ? string.Join("; ", on) : "all as UWE";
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
