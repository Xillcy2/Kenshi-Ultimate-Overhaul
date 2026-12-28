using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorld;

/// <summary>
/// (Standalone 1.6.2, a player report: "I or someone else has taken every holy nation outpost and, somehow, they are still sending massive, regular raids
/// to my base") A nation that holds no town sends no more raids on the player's towns.
/// <para>
/// The engine raises a raid from any placed town whose record still names the faction (<c>PopulationSystem.FindTarget</c>), and that is not who holds
/// it: ruins nobody lives in keep the name of the people who lost them, and so do places the overhaul never hands over (Narko's Trap, Ruined Holy
/// Outpost). So a beaten nation always had somewhere to march from, and a leader of its people in the player's cage brought up to a hundred men every six
/// days for good. The overhaul's chronicle knows who holds which town; a nation without one finds no home for a raid on the player here. It raids again
/// once it holds a town (a comeback, a town given back). Only hostile raids on the player, only the overhaul's nations: other peoples (bandits, tribes)
/// and the nations' wars with each other keep their own rules. Read only.
/// </para>
/// </summary>
static class HomelessRaids
{
    internal static string Install(Harmony harmony)
    {
        var find = AccessTools.Method(typeof(PopulationSystem), "FindTarget",
            [typeof(World), typeof(int), typeof(CampaignData), typeof(int), typeof(CampaignTown).MakeByRefType(), typeof(CampaignTown).MakeByRefType()]);
        if (find is null || find.ReturnType != typeof(bool)) return "off (not in this Meitou: PopulationSystem.FindTarget)";
        harmony.Patch(find, postfix: new HarmonyMethod(typeof(HomelessRaids), nameof(Found)));
        return "on";
    }

    static void Found(int faction, CampaignData c, int enemy, ref bool __result, ref CampaignTown target, ref CampaignTown home)
    {
        if (!__result || !c.IsHostile || !Options.Snapshot.BeatenNationsStop || PoliticsSystem.Current is not { } ps) return;
        try
        {
            if (enemy != ps.Game.PlayerFaction || ps.FactsNow.NationOf(ps.Game.FactionId(faction)) is not { } nation) return;
            if (nation.Key == Career.PlayerPower || ps.War.HoldsTown(ps.Game, nation.Key)) return;
            __result = false;
            target = home = CampaignTown.None;
        }
        catch (Exception e) { KuoLivingWorldMod.Context?.LogError($"raids of beaten nations: {e.GetType().Name} {e.Message} (the game's own rule used)"); }
    }
}
