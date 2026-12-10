using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;

namespace KuoLivingWorld;

/// <summary>
/// (3.2.0, a player report: "the shopkeepers at the Tech Hunters base and at Bantam Knoll near the Hub seem to leave their positions to join in on
/// fights") A shopkeeper minds the shop.
/// <para>
/// The only fight goal of a keeper (the leader of a squad with a shop) is 143, protect own squad, as in the original: they join once one of their
/// guards is in a fight they sense, wherever that is. In a small town the guards' fights are outside the doors, so the keepers run out (119 to 250
/// units in the checks). Here that goal's finder (<c>AiSystem.ProtectScan</c>) counts for a keeper only the squad mates who are in the shop, and the
/// keeper themself only while someone attacks them. Everything else is the game's: the guards, which attacker a keeper fights, their own defence
/// (goals of their own), the first aid they give a hurt guard, and every other squad. A keeper whom nobody attacks, with no guard fighting in the
/// shop, has nothing left to protect and goes back to the counter.
/// </para>
/// The finder runs in the AI's parallel think: this only reads the last tick's state, as the finder does, and keeps nothing.
/// </summary>
static class ShopPosts
{
    /// <summary>Where the game knows no room for the home (an open stall, an interior not loaded): this far from the building counts as the shop
    /// (the people of the checked shops stand up to 136 from it).</summary>
    internal const float StallReach = 150;

    static readonly MethodInfo? Scan = AccessTools.Method(typeof(AiSystem), "ProtectScan", [typeof(World), typeof(int), typeof(TaskType), typeof(Squad)]);
    static AccessTools.FieldRef<AiSystem, CombatSystem?>? combatOf;
    static AccessTools.FieldRef<AiSystem, AggroSystem?>? aggroOf;

    /// <summary>Installs the hook. The text says what is on (or why not) for the load line.</summary>
    internal static string Install(Harmony harmony)
    {
        if (Scan is null || Scan.ReturnType != typeof((int, float, float))) return "off (AiSystem.ProtectScan not found)";
        if (AccessTools.Field(typeof(AiSystem), "_combat")?.FieldType != typeof(CombatSystem)
            || AccessTools.Field(typeof(AiSystem), "_aggro")?.FieldType != typeof(AggroSystem))
            return "off (AiSystem's combat or senses not found)";
        combatOf = AccessTools.FieldRefAccess<AiSystem, CombatSystem?>("_combat");
        aggroOf = AccessTools.FieldRefAccess<AiSystem, AggroSystem?>("_aggro");
        harmony.Patch(Scan, postfix: new HarmonyMethod(typeof(ShopPosts), nameof(ScanPostfix)));
        return "on";
    }

    static void ScanPostfix(AiSystem __instance, World world, int slot, TaskType type, Squad squad, ref (int, float, float) __result)
    {
        if (type != TaskType.ProtectOwnSquad || __result.Item1 < 0 || squad.Shop is null || squad.HomeBuilding is not { } home
            || squad.Leader.Slot != slot || !Options.Snapshot.ShopkeepersStay)
            return;
        var table = world.Characters;
        var prev = table.Previous;
        if ((uint)slot >= (uint)prev.Length || prev[slot].Generation != squad.Leader.Generation || table.Cold(slot) is not { IsPlayer: false }
            || squad.Faction == world.Player.Faction || combatOf!(__instance) is not { } fights || aggroOf!(__instance) is not { } look
            || look.SensesOf(slot) is not { } senses)
            return;

        // the finder's own loop over the squad (its gates, its values, the first of the best), over those at the shop alone
        int best = -1;
        float value = 0;
        bool member = false;
        foreach (var m in squad.Members)
        {
            if (m.Slot == __result.Item1) member = true;
            if ((uint)m.Slot >= (uint)prev.Length || !prev[m.Slot].Alive || prev[m.Slot].Generation != m.Generation
                || m.Slot != slot && !senses.Knows(m, now: true))
                continue;
            // the keeper counts only while someone attacks them: their own fight alone (0.01 to the finder) would keep them in it, and take them out
            // after the next one, once every guard's fight has moved off
            if (m.Slot == slot ? fights.AttackerCount(world, slot) == 0 : !AtShop(world, m.Slot, home)) continue;
            float v = fights.FightThreat(world, m.Slot, look.SensesOf(m.Slot));
            if (v > value) (best, value) = (m.Slot, v);
        }
        // no mate at all scored in the finder: its best is a slave the keeper owns (its fallback), who counts at the shop alone too
        if (!member)
        {
            if (!AtShop(world, __result.Item1, home)) __result = (-1, 0, 0);
            return;
        }
        __result = (best, value, 0);
    }

    static bool AtShop(World world, int slot, TownBuilding home)
    {
        if (world.Sight.HasRoom(home.Key)) return world.Sight.BuildingOf(slot) == home.Key;
        var p = world.Characters.Previous[slot].Position;
        return Vector2.DistanceSquared(new(p.X, p.Z), new(home.Position.X, home.Position.Z)) <= StallReach * StallReach;
    }
}
