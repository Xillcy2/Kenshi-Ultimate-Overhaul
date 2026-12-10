using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>(KUO Standalone, Task 5.4) A new game in a world built for it, with no save read: the Wanderer start (<see cref="Start"/>), which the base
/// game has, its squad placed by the engine's own <c>PopulationSystem.StartPlayer</c> and the character creation closed, as <c>RecruiterRun</c> first
/// did it. Shared by <c>recruiters &lt;order&gt; --fresh</c> and <c>longrun &lt;order&gt; --fresh</c>.</summary>
static class NewGame
{
    internal const string Start = "1980-gamedata.base";

    internal static void Begin(World world, Meitou.Data.GameDatabase db)
    {
        var start = db.Find(Start) ?? throw new InvalidDataException("Wanderer start is missing");
        world.Systems.OfType<PopulationSystem>().Single().StartPlayer(world, NewGameStart.From(start));
        world.Player.InCreation = false;
    }
}
