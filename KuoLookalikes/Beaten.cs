using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Factions;

namespace KuoLookalikes;

/// <summary>
/// (KUO 3.9.0, a player's report: "Some of the npcs that need to be beat to recruit can't be recruited even after I beat them several times. I've only
/// had success with one from deadcat.") A Lookalike who joins after a beating asks for the game's "defeated my squad" memory of you (DC 23 HAS_TAG, tag
/// 7). The engine writes that memory only at a melee blow that leaves someone out cold while EVERY member of the victim's squad is down at that moment
/// (<c>SquadDefeat.After</c>): escorts that wake up or run off, a last man who drops from bleeding after the blows, or a crossbow bolt ending the fight
/// all leave the Lookalike "unbeaten" however often he is knocked down. All 84 Lookalikes who join by a beating bring 1 to 3 escorts (50 bring three:
/// bosses, captains, noble guards); Deadcatun's Ginro the Unpaid brings two fishermen, the one a player could beat.
/// Now knocking out the Lookalike himself counts: once he is out cold and the last blow that landed on him (melee or bolt) was one of your people's,
/// within <see cref="Keeper.BeatenHours"/>, his squad remembers that you defeated it, as the engine does after a whole-squad beating. The engine's own
/// rule stays as it is. The blows are seen here (the combat step's serial phase) and booked by <see cref="Keeper"/> in its tick.
/// </summary>
static class BlowHook
{
    internal static readonly System.Reflection.MethodInfo? Blow = AccessTools.Method(typeof(FactionDeeds), "Blow",
        [typeof(World), typeof(int), typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool)]);

    internal static bool Installed { get; private set; }

    internal static string Install(Harmony harmony)
    {
        if (Blow is null) return "off (FactionDeeds.Blow not found): a Lookalike counts as beaten only by the game's own rule";
        harmony.Patch(Blow, postfix: new HarmonyMethod(typeof(BlowHook), nameof(Postfix)));
        Installed = true;
        return "on";
    }

    static void Postfix(World world, int striker, int victim)
    {
        if (Keeper.Current is not { } k) return;
        try
        {
            var table = world.Characters;
            if (striker == victim || table.Cold(victim) is not { } v || !k.IsLookalike(v.RecordId)) return;
            bool player = world.Player.Includes(table.Cold(striker));
            k.Hit(table.IdOf(victim), table.IdOf(striker), player, world.GameHours);
        }
        catch
        {
            // never into the combat step
        }
    }
}
