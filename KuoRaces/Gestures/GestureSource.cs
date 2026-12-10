using System.Diagnostics;
using System.Runtime.CompilerServices;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;

namespace KuoRaces.Gestures;

/// <summary>What the source answers from: the plays the serial step published (slot to play), and the clips to play by index (a Kenshi
/// Races technique, or a test run's vanilla ANIMATION record by name).</summary>
public sealed class Published(IReadOnlyDictionary<int, Play> plays, CatalogClip[] clips, CombatTechnique?[] techniques, string?[] vanilla,
    float movingSpeed)
{
    public static readonly Published None = new(new Dictionary<int, Play>(), [], [], [], 0.5f);

    public IReadOnlyDictionary<int, Play> Plays { get; } = plays;
    public CatalogClip[] Clips { get; } = clips;
    public CombatTechnique?[] Techniques { get; } = techniques;
    public string?[] Vanilla { get; } = vanilla;
    public float MovingSpeedSquared { get; } = movingSpeed * movingSpeed;
}

/// <summary>
/// The combat-move source (engine: AddCombatMove; plan GEST-1): looks up the table its world's serial step published and answers the clip
/// at its progress, nothing else. Asked in the parallel animation step for every stepping character every tick, so it only reads: the
/// published table (swapped whole between ticks), and the character's settled speed (the last finished tick), so a character who starts
/// to walk drops the clip at once (a whole-body clip would glide him, R0 Q2). One table per world: a check tool builds several worlds.
/// </summary>
public static class GestureSource
{
    sealed class Holder
    {
        public volatile Published Table = Published.None;
    }

    static readonly ConditionalWeakTable<World, Holder> Tables = new();

    /// <summary>Test runs: the source times itself (a status line reports it).</summary>
    internal static volatile bool Measure;
    internal static long Calls, Answers, Elapsed;

    public static void Publish(World world, Published table) => Tables.GetOrCreateValue(world).Table = table;

    public static CombatMove? Answer(World world, CharacterId id, long tick)
    {
        if (!Measure) return Look(world, id, tick);
        long t0 = Stopwatch.GetTimestamp();
        var m = Look(world, id, tick);
        Interlocked.Add(ref Elapsed, Stopwatch.GetTimestamp() - t0);
        Interlocked.Increment(ref Calls);
        if (m is not null) Interlocked.Increment(ref Answers);
        return m;
    }

    static CombatMove? Look(World world, CharacterId id, long tick)
    {
        if (!Tables.TryGetValue(world, out var h)) return null;
        var t = h.Table;
        if (t.Plays.Count == 0 || !t.Plays.TryGetValue(id.Slot, out var p) || p.Generation != id.Generation) return null;
        if (tick < p.Start || tick >= p.End || (uint)p.Clip >= (uint)t.Clips.Length) return null;
        var prev = world.Characters.Previous;
        if ((uint)id.Slot >= (uint)prev.Length || prev[id.Slot].Velocity.LengthSquared() > t.MovingSpeedSquared) return null;
        var clip = t.Clips[p.Clip];
        float seconds = (tick - p.Start) * world.TickSeconds;
        float progress = clip.Seconds > 0 ? seconds % clip.Seconds / clip.Seconds : 0;
        if (t.Techniques[p.Clip] is { } technique) return new CombatMove(technique, progress);
        return t.Vanilla[p.Clip] is { } name ? CombatMove.Clip(name, progress) : null;
    }
}
