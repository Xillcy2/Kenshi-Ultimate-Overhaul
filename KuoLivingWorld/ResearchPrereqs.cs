using System.Reflection;
using HarmonyLib;
using Meitou.Localisation;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Construction;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Production;

namespace KuoLivingWorld;

/// <summary>
/// Research needs its prerequisites (a player report: "researches can be started without the prerequisite").
/// <para>
/// Meitou 0.23.2 offers and queues a research when each unfinished requirement could itself be researched now (<c>ProductionSystem.Available</c>
/// checks requirements "leniently", one level deep), and a bench finishes the first queued research without checking anything
/// (<c>ProductionSystem.ResearchStep</c>). In UWE's tree that skips a prerequisite at every step: at a new game Tech Level 2 can be researched
/// without Small House and Cooking, Storage Boxes without Item Storage, and a research that needs a blueprint can be had without the blueprint.
/// Steam players describe the original game hiding a research until its prerequisite is done, and Meitou's own port of the queue's drag check
/// (<c>CanMoveResearch</c>) only allows a research ahead of an unfinished requirement that is queued before it.
/// </para>
/// <para>
/// With the setting on: a research is offered and queued only when every requirement is finished, or queued ahead of it (so a chain can still be
/// planned in one go: Small House, then Tech Level 2). A research that reaches the front of the queue with a requirement unfinished (its
/// requirement was cancelled, or the save was made before this) moves behind that requirement when it is queued, and otherwise leaves the queue
/// with its work kept and a message; queue it again once the requirement is done. Blueprint learning was already strict and is not touched.
/// Off: the game's own rule. Settings read the copy the politics tick takes (<see cref="Options.Snapshot"/>), so a change lands between ticks.
/// </para>
/// </summary>
static class ResearchPrereqs
{
    /// <summary>Public <c>ProductionSystem.Available(ResearchState, ResearchData)</c>: since Meitou 0.28 (a research state per player faction) the
    /// research list, its rows and the queue ask this one; <c>Available(World, ResearchData)</c> only forwards to it.</summary>
    static readonly MethodInfo? Available = AccessTools.Method(typeof(ProductionSystem), "Available", [typeof(ResearchState), typeof(ResearchData)]);
    static readonly MethodInfo? Step = AccessTools.Method(typeof(ProductionSystem), "ResearchStep");
    static readonly MethodInfo? Move = AccessTools.Method(typeof(ResearchState), "Move", [typeof(int), typeof(int)]);
    static readonly MethodInfo? Dequeue = AccessTools.Method(typeof(ResearchState), "Dequeue", [typeof(string)]);

    /// <summary>The game's records (set at install). Null: the patch does nothing.</summary>
    internal static GameDatabase? Db;

    /// <summary>Research facts by id, cached (null: not a RESEARCH record).</summary>
    static readonly Dictionary<string, ResearchData?> Cache = new(StringComparer.Ordinal);

    /// <summary>Whether the rule applies now (the setting, and a database to read).</summary>
    internal static bool On => Db is not null && Options.Snapshot.ResearchPrereqs;

    /// <summary>
    /// The engine members this needs, missing ones by name (empty: all there). Checked before patching so a Meitou update that renames one turns
    /// the fix off with a log line instead of failing to load.
    /// </summary>
    internal static List<string> Missing()
    {
        var gone = new List<string>();
        if (Available is null || Available.ReturnType != typeof(bool)) gone.Add("ProductionSystem.Available(ResearchState, ResearchData)");
        if (Step is null || Step.ReturnType != typeof(bool) || Step.GetParameters() is not [{ ParameterType: var w }, ..] || w != typeof(World))
            gone.Add("ProductionSystem.ResearchStep(World, ...)");
        if (Move is null) gone.Add("ResearchState.Move(int, int)");
        if (Dequeue is null || Dequeue.ReturnType != typeof(bool)) gone.Add("ResearchState.Dequeue(string)");
        return gone;
    }

    internal static string Install(Harmony harmony, GameDatabase db)
    {
        var gone = Missing();
        if (gone.Count > 0) return $"off (not in this Meitou: {string.Join(", ", gone)})";
        Db = db;
        Cache.Clear();
        harmony.Patch(Available, postfix: new HarmonyMethod(typeof(ResearchPrereqs), nameof(AvailablePostfix)));
        harmony.Patch(Step, prefix: new HarmonyMethod(typeof(ResearchPrereqs), nameof(StepPrefix)));
        return "on";
    }

    static ResearchData? Research(GameDatabase db, string id)
    {
        if (!Cache.TryGetValue(id, out var r))
            Cache[id] = r = db.Find(id) is { Type: FcsRecordType.Research } record ? ResearchData.From(record) : null;
        return r;
    }

    /// <summary>
    /// Whether <paramref name="requirement"/> is met for a research that would stand at queue index <paramref name="at"/>: a RESEARCH finished or
    /// queued before <paramref name="at"/>; another record (a BUILDING) unlocked, or enabled by a research queued before <paramref name="at"/>; a
    /// record the data does not hold counts as met (the engine skips it too).
    /// </summary>
    internal static bool Met(GameDatabase db, ResearchState state, string requirement, int at)
    {
        var record = db.Find(requirement);
        if (record is null) return true;
        var queue = state.Queue;
        int limit = Math.Min(at, queue.Count);
        if (record.Type == FcsRecordType.Research)
        {
            if (state.IsDone(requirement)) return true;
            for (int i = 0; i < limit; i++)
                if (queue[i].Id == requirement) return true;
            return false;
        }

        if (state.IsUnlocked(requirement)) return true;
        for (int i = 0; i < limit; i++)
            if (Research(db, queue[i].Id) is { } r && r.EnableBuildings.Contains(requirement, StringComparer.Ordinal)) return true;
        return false;
    }

    /// <summary>The requirements of <paramref name="r"/> not met for a place at queue index <paramref name="at"/>.</summary>
    internal static List<string> Unmet(GameDatabase db, ResearchState state, ResearchData r, int at)
    {
        var unmet = new List<string>();
        foreach (var req in r.Requirements)
            if (!Met(db, state, req, at)) unmet.Add(req);
        return unmet;
    }

    /// <summary>The engine said "available": also every requirement finished or already queued (a new entry goes at the end of the queue).</summary>
    static void AvailablePostfix(ResearchState state, ResearchData r, ref bool __result)
    {
        if (!__result || !On) return;
        try
        {
            if (Unmet(Db!, state, r, int.MaxValue).Count > 0) __result = false;
        }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"research prerequisites: {e.GetType().Name} {e.Message} (the game's own rule used)");
        }
    }

    /// <summary>Before a bench works the queue: put its front right (<see cref="FixFront"/>).</summary>
    static void StepPrefix(World world)
    {
        if (!On || world.Research.Queue.Count == 0) return;
        try { FixFront(Db!, world); }
        catch (Exception e)
        {
            KuoLivingWorldMod.Context?.LogError($"research prerequisites: {e.GetType().Name} {e.Message} (the queue left as it is)");
        }
    }

    /// <summary>
    /// Until the first queued research has every requirement finished: when all its unfinished requirements are queued behind it, it moves just
    /// behind the last of them; otherwise it leaves the queue (its seconds kept, as a cancel keeps them) and the player is told why. At most one
    /// pass per queued entry, so requirements that need each other cannot loop: what is left unmet after that leaves the queue. Returns how many
    /// entries moved and left.
    /// </summary>
    internal static (int Moved, int Removed) FixFront(GameDatabase db, World world)
    {
        var state = world.Research;
        int moved = 0, removed = 0;
        for (int pass = state.Queue.Count; pass > 0 && state.Queue.Count > 0; pass--)
        {
            string id = state.Queue[0].Id;
            if (Research(db, id) is not { } r) return (moved, removed); // not research: the engine drops it itself
            var unmet = Unmet(db, state, r, 0);
            if (unmet.Count == 0) return (moved, removed);

            int last = -1;
            bool allQueued = true;
            var missing = new List<string>();
            foreach (var req in unmet)
            {
                int at = QueuedAt(db, state, req);
                if (at < 0) { allQueued = false; missing.Add(req); }
                else last = Math.Max(last, at);
            }

            if (allQueued && last > 0 && pass > 1)
            {
                Move!.Invoke(state, [0, last]);
                moved++;
                continue;
            }

            Dequeue!.Invoke(state, [id]);
            removed++;
            // name what is not queued at all (the reason); requirements that need each other are all queued: name them all
            var named = missing.Count > 0 ? missing : unmet;
            world.Post($"{ShownText.Record(id, r.Name)} left the research queue: research {string.Join(", ", named.Select(u => Name(db, u)))} first.");
        }

        return (moved, removed);
    }

    /// <summary>Where requirement <paramref name="req"/> stands in the queue (a research, or one enabling the building), -1 when nowhere.</summary>
    static int QueuedAt(GameDatabase db, ResearchState state, string req)
    {
        bool research = db.Find(req) is { Type: FcsRecordType.Research };
        var queue = state.Queue;
        for (int i = queue.Count - 1; i >= 0; i--)
        {
            if (research ? queue[i].Id == req
                : Research(db, queue[i].Id) is { } r && r.EnableBuildings.Contains(req, StringComparer.Ordinal))
                return i;
        }

        return -1;
    }

    static string Name(GameDatabase db, string id) => db.Find(id) is { } record ? ShownText.Record(id, record.Name) : id;
}
