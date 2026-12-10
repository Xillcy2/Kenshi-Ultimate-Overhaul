using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Factions;

namespace KuoLivingWorld;

/// <summary>
/// (3.10.1, a Discord report of 2026-12-08: "the Skeletons in the Skeleton Enforcer HQ get aggressive immediately, which makes it hard to turn in
/// bounties ... 'You don't belong here, non-human'") People let visitors into a building its owner keeps open.
/// <para>
/// A town house is set up for the squad it is built for, and the original reads that one flag (the template's <c>public day</c>, building
/// <c>+0xc8</c>, vfunc 0x290) whenever one of its residents asks whether a visitor may be there: the shoo goal 283, the "you're not supposed to be
/// here" line at a player in the home (event 9), the trespass alarm. MeitouClient keeps the building's flag too (<c>FixtureRegistry.PublicDayOf</c>),
/// but gives each squad its OWN template's flag (<c>AiSystem.Attach</c>: <c>HomePublic = template.PublicDay</c>). The squads that live with the owner
/// (its <c>housemates</c>) have templates of their own, and UWE marks many of them private inside a building that is open: the Skeleton Enforcers'
/// barracks guards, apothecaries and corpse handlers in the Enforcers' house and the Skeleton HQ, the workers at the race tracks and others (36
/// housemates of 21 open buildings that towns house; none in the base game). In MeitouClient those squads throw every visitor out, and the Skeletons' shoo
/// line ends in an attack. Bar squads and roamers have no home in the original; MeitouClient gives them one (its own choice) and the same test.
/// </para>
/// Here, once a squad's AI is attached, its home counts as open when its own template says so (as before), when the building it was given is open by
/// its owner's flag (as the original reads it), or when MeitouClient chose the home itself (the original gives such a squad none). It never closes a
/// home: a private building whose housemates are marked public (102 housemates of 56 such
/// buildings in UWE, e.g. a bounty desk in Swamper Twinblade's HQ) stays as it is in
/// MeitouClient, where the original would make them all throw visitors out. The player's own squads are left alone (their buildings follow the
/// player's Open to public switch).
/// </summary>
static class HomeStrangers
{
    static readonly MethodInfo? Attach = AccessTools.Method(typeof(AiSystem), "Attach", [typeof(World), typeof(Squad)]);
    static readonly MethodInfo? Setter = AccessTools.PropertySetter(typeof(Blackboard), nameof(Blackboard.HomePublic));
    static Action<Blackboard, bool>? set;

    /// <summary>Squads whose home this opened, since the game started (for the status line and the checks).</summary>
    internal static int Opened;

    /// <summary>Installs the hook. The text says what is on (or why not) for the load line.</summary>
    internal static string Install(Harmony harmony)
    {
        if (Attach is null) return "off (AiSystem.Attach not found)";
        if (Setter is null || Setter.GetParameters() is not [{ ParameterType: var p }] || p != typeof(bool)) return "off (Blackboard.HomePublic cannot be set)";
        set = Setter.CreateDelegate<Action<Blackboard, bool>>();
        harmony.Patch(Attach, postfix: new HarmonyMethod(typeof(HomeStrangers), nameof(AttachPostfix)));
        return "on";
    }

    /// <summary>
    /// Whether a squad's home counts as open to visitors: its own template's <c>public day</c> (<paramref name="own"/>, MeitouClient's reading), or
    /// a home MeitouClient chose for it (<paramref name="given"/> false: a bar squad or roamer has none in the original), or the given building's own
    /// flag (<paramref name="building"/>: the template it was set up for; null when no setup wrote one) says open. Never false where
    /// <paramref name="own"/> is true.
    /// </summary>
    internal static bool PublicHome(bool own, bool given, bool? building) => own || !given || building == true;

    static void AttachPostfix(World world, Squad squad)
    {
        if (set is null || squad.Ai is not { OwnHome: { } home } board || board.HomePublic) return;
        if (world.Player.Faction >= 0 && squad.Faction == world.Player.Faction) return;
        if (!PublicHome(board.HomePublic, squad.HomeBuilding is not null, world.Fixtures.PublicDayOf(home.Key))) return;
        set(board, true);
        Opened++;
    }
}
