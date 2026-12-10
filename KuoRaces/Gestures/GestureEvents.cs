using System.Runtime.CompilerServices;
using Meitou.Simulation;

namespace KuoRaces.Gestures;

/// <summary>
/// R6 (plan kuo-races-R6-plan.md §2): where other parts of KUO tell the gestures that something happened (KuoLivingWorld's war: a town
/// stormed, an army marching). <see cref="Post"/> is called from a serial step of the same world (KuoLivingWorld's politics system); the
/// gestures system, which runs after it (SystemAnchor.End), takes the queue in the same tick. One queue per world (a check tool builds
/// several). Without Kenshi Races nothing takes the queue and it stays empty: posts are dropped while no gestures system is registered.
/// </summary>
public static class GestureEvents
{
    /// <summary>An event as posted: its key (fight_won, town_taken, march, recruit), the side's FACTION string id, the point (world X, Z) and a
    /// radius in metres (used when the design's is 0).</summary>
    public readonly record struct Posted(string Kind, string Faction, float X, float Z, float RadiusMetres);

    sealed class Queue
    {
        public readonly List<Posted> Items = [];
    }

    static readonly ConditionalWeakTable<World, Queue> Queues = new();

    /// <summary>Set by the gestures part when it registers its system: posts are kept only then.</summary>
    internal static volatile bool Listening;

    public static void Post(World world, string kind, string faction, float x, float z, float radiusMetres)
    {
        if (!Listening || world is null || string.IsNullOrEmpty(faction)) return;
        var q = Queues.GetOrCreateValue(world);
        lock (q.Items) q.Items.Add(new Posted(kind, faction, x, z, radiusMetres));
    }

    /// <summary>Takes the world's posts, oldest first.</summary>
    internal static List<Posted> Take(World world)
    {
        if (!Queues.TryGetValue(world, out var q)) return [];
        lock (q.Items)
        {
            if (q.Items.Count == 0) return [];
            var all = new List<Posted>(q.Items);
            q.Items.Clear();
            return all;
        }
    }
}

/// <summary>R6: the player chose a "Gesture: ..." row: his <see cref="Characters"/> play the verb's clip (KuoRaces' own command type, handled by
/// the gestures system's Inputs; engine docs/modding.md "Commands").</summary>
public sealed record GestureOrder(IReadOnlyList<CharacterId> Characters, string Verb) : SimCommand;
