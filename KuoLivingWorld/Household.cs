using System.Reflection;
using HarmonyLib;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Items;

namespace KuoLivingWorld;

/// <summary>
/// (3.20.0) Whose crime is no crime, at the one place the game sets one (<c>CrimeSystem.SetPending</c>).
/// <list type="number">
/// <item>("i do not like how the faction you create doesnt actually treat you like the leader ... one of my people caught me taking a water jug and
/// decided it was time for me to die") What belongs to the player's own power is the player's: taking, opening, entering or freeing in its towns is no
/// crime against it, a take from its stores is no theft (<c>TheftVictim</c>) and there is no steal roll on its people. Striking, killing or kidnapping
/// them still is.</item>
/// <item>("Western Hive caravans that visit the Hub end up going to war with the HNO ... a member of the caravan getting locked into various buildings
/// at night and attack the door to get out causing a riot") Someone no player leads who is INSIDE a building and breaks its door is getting out, not
/// breaking in: no Burglary, unless the owner is an enemy of theirs.</item>
/// </list>
/// Read only; an error inside lets the game's rule run.
/// </summary>
static class Household
{
    internal static volatile bool Own = true, LockedIn = true;
    static int mine = -2;       // the index of the player's power in the relations (-2: not looked up in this world)

    internal static void Reset() => mine = -2;

    internal static string Install(Harmony harmony)
    {
        var set = AccessTools.Method(typeof(CrimeSystem), nameof(CrimeSystem.SetPending),
            [typeof(World), typeof(int), typeof(CrimeCode), typeof(int), typeof(CharacterId), typeof(float), typeof(bool), typeof(string), typeof(bool)]);
        var victim = AccessTools.Method(typeof(CrimeSystem), "TheftVictim", [typeof(World), typeof(int), typeof(StealSource)]);
        var roll = AccessTools.Method(typeof(CrimeSystem), "PendPickpocket", [typeof(World), typeof(int), typeof(int), typeof(CrimeSystem.TakeKind)]);
        if (set is null || victim is null || roll is null) return "off (not in this Meitou: CrimeSystem.SetPending, TheftVictim or PendPickpocket)";
        harmony.Patch(set, prefix: new HarmonyMethod(typeof(Household), nameof(NoCrime)));
        harmony.Patch(victim, prefix: new HarmonyMethod(typeof(Household), nameof(NoVictim)));
        harmony.Patch(roll, prefix: new HarmonyMethod(typeof(Household), nameof(NoRoll)));
        return "on";
    }

    /// <summary>Whether a faction is the player's own power (My Faction).</summary>
    internal static bool Mine(int faction)
    {
        if (!Own || faction < 0) return false;
        if (mine == -2)
        {
            if (TownHands.Data?.Relations is not { } r || KuoLivingWorldMod.Facts?.NationsByKey.GetValueOrDefault(Career.PlayerPower) is not { } n) return false;
            mine = n.Factions.Select(r.IndexOf).FirstOrDefault(i => i >= 0, -1);
        }
        return faction == mine;
    }

    static bool NoCrime(CrimeSystem __instance, World world, int culprit, CrimeCode code, int victimFaction, ref bool __result)
    {
        try { if (!Excused(__instance, world, culprit, code, victimFaction)) return true; }
        catch { return true; }
        __result = false;
        return false;
    }

    internal static bool Excused(CrimeSystem crimes, World world, int culprit, CrimeCode code, int victimFaction)
    {
        if (world.Characters.Cold(culprit) is not { } c) return false;
        if (c.IsPlayer) return OfGoods(code) && Mine(victimFaction);
        if (!LockedIn || code != CrimeCode.Burglary || world.Sight.BuildingOf(culprit) is null) return false;
        var r = crimes.Relations;
        return r.Contains(c.Faction) && r.Contains(victimFaction) && !r.IsHostile(c.Faction, victimFaction) && !r.IsHostile(victimFaction, c.Faction);
    }

    /// <summary>The crimes against property and order (not those against people).</summary>
    internal static bool OfGoods(CrimeCode code) => code is CrimeCode.Theft or CrimeCode.Looting or CrimeCode.Burglary or CrimeCode.Trespassing or CrimeCode.CropTheft
        or CrimeCode.Fencing or CrimeCode.UniformTheft or CrimeCode.Terrorism or CrimeCode.EscapingPrison;

    static bool NoVictim(World world, int faction, StealSource container, ref int __result)
    {
        if (faction != world.Player.Faction || !Mine(container.Owner)) return true;
        __result = -1;
        return false;
    }

    static bool NoRoll(World world, int thief, int owner, ref bool __result)
    {
        if (world.Characters.Cold(thief) is not { IsPlayer: true } || world.Characters.Cold(owner) is not { } o || !Mine(o.Faction)) return true;
        __result = false;
        return false;
    }
}

/// <summary>
/// (3.20.0, "Is adding 24 Ancient manufacturers necessary?") The weapon makers that were the same maker are one record now. A weapon of a save made before
/// names one of those that went: it gets the one that stayed (the facts' <c>merged_makers</c>), so its name and damage stay as they were.
/// </summary>
static class OldMakers
{
    static IReadOnlyDictionary<string, string> now = new Dictionary<string, string>();

    internal static string Install(Harmony harmony, IReadOnlyDictionary<string, string> merged)
    {
        now = merged;
        if (merged.Count == 0) return "on";
        var item = AccessTools.Method("Meitou.Simulation.Saving.SavedKit:ItemOf");
        if (item is null || item.ReturnType != typeof(ItemInstance)) return "off (SavedKit.ItemOf not found)";
        harmony.Patch(item, postfix: new HarmonyMethod(typeof(OldMakers), nameof(Made)));
        return "on";
    }

    static void Made(ItemInstance? __result)
    {
        if (__result is { CompanyId.Length: > 0 } i && now.TryGetValue(i.CompanyId, out var kept)) i.CompanyId = kept;
    }
}
