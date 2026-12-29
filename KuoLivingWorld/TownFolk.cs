using System.Reflection;
using HarmonyLib;
using Meitou.Simulation.Population;

namespace KuoLivingWorld;

/// <summary>
/// (3.24.0, the swamp war) The Swampers and the gangs live in each other's towns: gang houses in Shark, Swamper bars and shops in nearly every gang town.
/// Once Big Grim's fall sets them at war, one blow in a street ends with the whole town on the few who are of the other people, shopkeepers and all
/// (measured in Blunt, Rot and Sludge, although Universal Wasteland Expansion lets these factions coexist). So in a war that a leader's fall starts
/// (<see cref="WarFact.WhenFallen"/>), whoever lives in a town the other side holds takes that town's side: the engine's own change of a squad's
/// faction, its shop with it. Not a leader of the overhaul, nor the squads that share his house, nor anyone who marches with an army.
/// </summary>
static class TownFolk
{
    static readonly MethodInfo? Defect = AccessTools.Method(typeof(PopulationSystem), "DefectSquad", [typeof(World), typeof(int), typeof(int)]);
    internal static int Turned;

    // per world: the side of each faction (0 none, 1, 2) in each such war, and the squads that did not turn (a boss's house) with the tick to ask again
    sealed class Memory { internal byte[][]? Sides; internal readonly Dictionary<int, long> Later = []; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, Memory> memories = new();
    const int AskAgain = 300;

    /// <summary>From the mod's serial step, every tick: in the first moments of a town one blow is enough. Two array reads a squad.</summary>
    internal static void Step(World world, PopulationSystem population, PopulationData data, Facts facts, Warfare wars)
    {
        if (Defect is null) return;
        var memory = memories.GetOrCreateValue(world);
        var file = facts.File.Wars;
        if (memory.Sides is not { } sides || sides.Length != file.Count)
        {
            sides = memory.Sides = new byte[file.Count][];
            for (int i = 0; i < file.Count; i++)
                sides[i] = file[i].WhenFallen is not { Length: > 0 } ? []
                    : [.. data.Factions.Select(f => facts.NationOf(f.Id)?.Key is { } k ? k == file[i].A ? (byte)1 : k == file[i].B ? (byte)2 : (byte)0 : (byte)0)];
        }
        for (int i = 0; i < sides.Length; i++)
        {
            var side = sides[i];
            if (side.Length == 0 || wars.Waits(i)) continue;
            List<(Squad Squad, int Holder)>? turn = null;
            foreach (var q in world.Squads.All)
            {
                if (q.Faction < 0 || q.Faction >= side.Length || side[q.Faction] == 0 || q.Town < 0 || q.Town >= data.Sites.Count || q.Dead) continue;
                int holder = data.FactionOfSite(q.Town);
                if (holder < 0 || holder >= side.Length || side[holder] == 0 || side[holder] == side[q.Faction]) continue;
                if (memory.Later.TryGetValue(q.Id, out long at) && world.Tick < at) continue;
                (turn ??= []).Add((q, holder));
            }
            if (turn is null) continue;
            foreach (var (q, holder) in turn)
                if (!Loyal(world, facts, q) && Defect.Invoke(population, [world, q.Id, holder]) is true) { Turned++; memory.Later.Remove(q.Id); }
                else memory.Later[q.Id] = world.Tick + AskAgain;
        }
    }

    /// <summary>A leader of the overhaul is in the squad, or in another that lives in the same house.</summary>
    static bool Loyal(World world, Facts facts, Squad q) =>
        Leads(world, facts, q) || q.HomeBuilding is { } home
        && world.Squads.All.Any(o => o.Id != q.Id && o.Town == q.Town && !o.Dead && o.HomeBuilding?.Key == home.Key && Leads(world, facts, o));

    static bool Leads(World world, Facts facts, Squad q) =>
        q.Members.Any(m => world.Characters.TryResolveNext(m, out int s) && world.Characters.Cold(s)?.RecordId is { Length: > 0 } id && facts.Leaders.ContainsKey(id));
}
