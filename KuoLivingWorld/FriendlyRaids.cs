using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorld;

/// <summary>
/// (3.25.0, a player report of 2026-12-29: "Mist Ghouls will attack your settlement even when you're at 30 opinion with them") A raid of the game asks only
/// how rich and how populous the player's town is, never what the raiders think of the player. With the setting on, a people that thinks well of the
/// player (<see cref="Friend"/> or more) finds no town of theirs to raid. Only hostile raids on the player; the engine's own search is asked first.
/// </summary>
static class FriendlyRaids
{
    internal const float Friend = 20;

    internal static string Install(Harmony harmony)
    {
        var find = AccessTools.Method(typeof(PopulationSystem), "FindTarget",
            [typeof(World), typeof(int), typeof(CampaignData), typeof(int), typeof(CampaignTown).MakeByRefType(), typeof(CampaignTown).MakeByRefType()]);
        if (find is null || find.ReturnType != typeof(bool)) return "off (not in this Meitou: PopulationSystem.FindTarget)";
        harmony.Patch(find, postfix: new HarmonyMethod(typeof(FriendlyRaids), nameof(Found)));
        return "on";
    }

    static void Found(int faction, CampaignData c, int enemy, ref bool __result, ref CampaignTown target, ref CampaignTown home)
    {
        if (!__result || !c.IsHostile || !Options.Snapshot.FriendsDontRaid || PoliticsSystem.Current is not { } ps || TownHands.Data?.Relations is not { } r) return;
        if (enemy != ps.Game.PlayerFaction || faction == enemy || r.AtWar(faction, enemy) || r.Get(faction, enemy) < Friend) return;
        __result = false;
        target = home = CampaignTown.None;
    }
}
