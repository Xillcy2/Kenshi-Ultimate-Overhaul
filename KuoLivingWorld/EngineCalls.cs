using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Ai;

namespace KuoLivingWorld;

/// <summary>
/// Engine calls the overhaul makes in one place. Newest Meitou only (built and tested on 0.23.1): the engine's current signature is called directly.
/// </summary>
static class EngineCalls
{
    /// <summary>The package's record id and the off-screen job for a new platoon of <paramref name="template"/> and faction
    /// <paramref name="faction"/> (an index into the population's factions; -1 none). The faction's record id gives the platoon the AI fallback
    /// packages a new platoon starts with, as the engine's own spawns do.</summary>
    internal static (string? Package, PlatoonJob Job) NewPlatoonPackage(PopulationData data, SquadTemplate template, int faction)
    {
        var (package, job) = PlatoonJobs.For(data.Ai, template,
            faction >= 0 && faction < data.Factions.Count ? data.Factions[faction].Id : null);
        return (package?.Id, job);
    }
}
