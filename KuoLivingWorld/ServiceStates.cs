namespace KuoLivingWorld;

/// <summary>
/// (3.4.0, Discord 2026-12-01: "Bought a lot of rep with the HNO yesterday, don't know if that's supposed to be possible. I'm also in their
/// employment as a simple recruit atm") A nation's diplomat sells its favour to outsiders, not to whoever serves it. The conversations are data
/// (toolchain/kuo/diplomats.py): the lines that lead to a sale want a world state of ours to be false, our own lines want it to be true. Each
/// state's conditions contradict each other, so it is never true by itself; this claims it (<c>ModContext.AddWorldState</c>) and sets it while
/// the player serves that nation. At any other time no value is set, so nothing is hashed or saved and the data answers: no. The engine keeps
/// the value in its own block of the mod's save data; the next tick sets it again from the career in any case. No state of our own.
/// </summary>
static class ServiceStates
{
    static IReadOnlyList<(string Nation, ModWorldState State)> claimed = [];

    /// <summary>Claims the facts' states. A state that cannot be claimed (an older .mod, another mod's claim) leaves that diplomat as in the base.</summary>
    internal static string Register(ModContext c, Facts facts)
    {
        var list = new List<(string, ModWorldState)>();
        var problems = new List<string>();
        foreach (var f in facts.File.ServiceStates)
        {
            if (!facts.NationsByKey.ContainsKey(f.Nation)) continue;
            try { list.Add((f.Nation, c.AddWorldState(f.State))); }
            catch (ArgumentException e) { problems.Add($"{f.Nation}: {e.Message}"); }
        }
        Use(list);
        if (problems.Count > 0) c.LogError($"diplomats: {string.Join("; ", problems)} Someone who serves that nation can still buy its favour.");
        return problems.Count > 0 ? $"{list.Count} of {list.Count + problems.Count}" : list.Count > 0 ? "on" : "none in the facts";
    }

    /// <summary>The claimed states (also for the offline check, which has no mod context).</summary>
    internal static void Use(IReadOnlyList<(string Nation, ModWorldState State)> states) => claimed = states;

    internal static bool Refused(string nation, string served, Options o) => o.CareerOn && o.FavourEarned && served == nation;

    /// <summary>Serial (Inputs), before the population refreshes the world states.</summary>
    internal static void Step(World world, string served)
    {
        foreach (var (nation, state) in claimed)
        {
            bool refused = Refused(nation, served, Options.Snapshot);
            if (refused == (state.Value(world) == true)) continue;
            if (refused) state.Set(world, true);
            else state.Clear(world);
        }
    }
}
