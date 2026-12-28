using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorld;

/// <summary>
/// (3.14.0, a player report: "the scorched ones attacked me to 'Free their leader' when I havent even left the leviathan coast") Rescuers come only
/// where their leader is held. The rescue raids are gated on "imprisoned by the player", and the engine keeps that mark from the moment one of the
/// player's people carried the leader until he is free again: handed to another faction's jail, he still brought a rescue on the player's base every
/// six days. With the setting on, a rescue (and each later wave) also needs the leader in the player's hands now: in a cage or restraint the player
/// owns, or on the shoulder of one of the player's people. A leader who is not in the loaded world is not held here, so no rescue comes here.
/// </summary>
static class RescueGate
{
    internal const string NamePrefix = "KUO raid: rescue";

    /// <summary>The overhaul's rescue raids and the leader each comes for.</summary>
    internal static Dictionary<string, string> Leaders = new(StringComparer.Ordinal);

    internal static string Install(Harmony harmony, GameDatabase db)
    {
        Leaders = Read(db);
        if (Leaders.Count == 0) return "none in the data";
        var gate = AccessTools.Method(typeof(PopulationSystem), "WorldStatesPass", [typeof(World), typeof(CampaignData), typeof(CampaignTown)]);
        if (gate is null || gate.ReturnType != typeof(bool)) return "off (not in this Meitou: PopulationSystem.WorldStatesPass)";
        harmony.Patch(gate, postfix: new HarmonyMethod(typeof(RescueGate), nameof(Gate)));
        return "on";
    }

    internal static Dictionary<string, string> Read(GameDatabase db)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in db.OfType(FcsRecordType.FactionCampaign))
            if (r.BaseName.StartsWith(NamePrefix, StringComparison.Ordinal) && r.GetReferences("specific target NPC") is [var leader, ..])
                all[r.StringId] = leader.TargetStringId;
        return all;
    }

    static void Gate(World world, CampaignData c, ref bool __result)
    {
        if (!__result || !Options.Snapshot.RescuesNeedCaptive || !Leaders.TryGetValue(c.Id, out var leader)) return;
        try { __result = Held(world, leader); }
        catch (Exception e) { KuoLivingWorldMod.Context?.LogError($"rescue raids: {e.GetType().Name} {e.Message} (the game's own rule used)"); }
    }

    internal static bool Held(World world, string leader)
    {
        if (world.Uniques.Find(leader) is not { Handle.IsNone: false } e) return false;
        var table = world.Characters;
        if (!table.TryResolveNext(e.Handle, out int slot) || table.Cold(slot) is not { } cold) return false;
        if (cold.IsImprisoned)
            return cold.InWhat is { } cage && world.Fixtures.Find(cage) is { Owner: >= 0 } f && world.Players.Of(f.Owner) is not null;
        return !cold.CarriedBy.IsNone && table.TryResolveNext(cold.CarriedBy, out int by) && table.Cold(by) is { IsPlayer: true };
    }
}
