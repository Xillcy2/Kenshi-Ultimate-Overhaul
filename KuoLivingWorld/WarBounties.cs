using System.Reflection;
using HarmonyLib;
using Meitou.Simulation.Crime;

namespace KuoLivingWorld;

/// <summary>
/// (3.5.0, a Discord report of 2026-12-02: "HN ended up attacking Hub and their army got crushed, except everyone involved had bounties (even holy
/// chosen fodder!) so I basically got a free 20k + cats for picking up and dropping bodies off at the police station ... if I just happen to be
/// present for a defense of a faction I'm not even affiliated with I shouldn't be able to claim bounties like that") An army of the overhaul's war
/// is not made wanted by the town it fights.
/// <para>
/// The game's own rule (<c>CrimeSystem.Hit</c>, the original's hit outcome, Verified in Meitou's notes): a landed melee blow between a town's
/// police-like guard and anyone else gives the other a pending Assault against the guard's faction, booked at once, whatever the two factions think of
/// each other, and whichever of them struck. It was made for a brawl in a bar. A war host storming a town trades hundreds of blows with its guards, so
/// every soldier who fought there ended up wanted by the town, and anyone could carry the bodies to its police for the bounty. The engine already sets
/// no Assault for an attack order on someone whose faction is hostile to the attacker's (<c>CrimeSystem.Assault</c>, an engine choice); this hook
/// reads the guards' rule the same way for the overhaul's war hosts only: no Assault is set (<c>CrimeSystem.SetPending</c>) on a soldier of a war
/// host (a squad of a platoon on one of the overhaul's war campaigns: a siege, a raid or a joint march) against the faction it marches on, or a
/// faction it is hostile to or at war with. No Assault, so nothing to book: not by the guard who traded the blow, and not by a witness later.
/// </para>
/// <para>
/// Everything else stays the game's: other crimes (theft, looting), a soldier who assaults a neutral or a friend, the game's own raids and patrols,
/// the player's characters, and bounties booked before this hook (a body already wanted stays wanted). A soldier still takes no bounty of his own
/// people (the setter refuses a victim of the culprit's own faction). Read only, in the step that sets the crime: nothing is changed but the crime
/// that is not set. A missing member turns the hook off with a log line; an error inside lets the game's rule run.
/// </para>
/// </summary>
static class WarBounties
{
    /// <summary>The setting as the tick read it (<see cref="Options.WarNoBounties"/>).</summary>
    internal static volatile bool On = true;

    static readonly MethodInfo? Setter = AccessTools.Method(typeof(CrimeSystem), nameof(CrimeSystem.SetPending),
        [typeof(World), typeof(int), typeof(CrimeCode), typeof(int), typeof(CharacterId), typeof(float), typeof(bool), typeof(string), typeof(bool)]);

    /// <summary>Installs the hook; the text says what is on (or why not) for the load line.</summary>
    internal static string Install(Harmony harmony)
    {
        if (Setter is null || Setter.ReturnType != typeof(bool)) return "off (CrimeSystem.SetPending not found)";
        harmony.Patch(Setter, prefix: new HarmonyMethod(typeof(WarBounties), nameof(Prefix)));
        return "on";
    }

    static bool Prefix(CrimeSystem __instance, World world, int culprit, CrimeCode code, int victimFaction, ref bool __result)
    {
        if (!On || code != CrimeCode.Assault) return true;
        try
        {
            if (!AtWarWith(world, __instance.Relations, culprit, victimFaction)) return true;
        }
        catch
        {
            return true;    // never into the crime step: the game's rule then
        }
        __result = false;
        return false;
    }

    /// <summary>Whether the character in <paramref name="culprit"/> is a soldier of one of the overhaul's war hosts fighting
    /// <paramref name="victimFaction"/> as an enemy: the faction its campaign marches on, or one its own faction is hostile to (either way) or at war
    /// with. Not the player's characters.</summary>
    internal static bool AtWarWith(World world, FactionRelations relations, int culprit, int victimFaction)
    {
        if (victimFaction < 0 || world.Characters.Cold(culprit) is not { IsPlayer: false, SquadId: >= 0 } c) return false;
        if (world.Squads.Find(c.SquadId) is not { PlatoonId: >= 0 } squad || world.Platoons.Find(squad.PlatoonId)?.Campaign is not { } inst) return false;
        if (!WarHold.Campaigns.Contains(inst.CampaignId)) return false;
        if (victimFaction == inst.Enemy) return true;
        int f = c.Faction;
        if (f == victimFaction || !relations.Contains(f) || !relations.Contains(victimFaction)) return false;
        return relations.IsHostile(f, victimFaction) || relations.IsHostile(victimFaction, f) || relations.AtWar(f, victimFaction);
    }
}
