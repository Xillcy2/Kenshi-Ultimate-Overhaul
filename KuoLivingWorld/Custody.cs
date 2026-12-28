using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;

namespace KuoLivingWorld;

/// <summary>
/// (3.22.0, a player: "I can just pull Seta into the fray and the sheks will take care of him ... Seta should've been in their prison tho") A leader of the
/// overhaul counts as a prisoner from the moment an enemy guard lifts him, and his towns fall then. The guard still has to walk him to a cage: when the
/// player leaves before that, the engine unloads the guard, puts the leader down where they were, and keeps him as a free man of his own town's squad,
/// so he is in no prison when the player comes back. Now the guard's last step is made for him once nobody is near enough to see it: the cage the guard
/// would pick, the engine's own lock-up (its sentence, its bounty claim, its split of the prisoner's squad). Nothing is changed while the player is near.
/// Setting: "Captured leaders stay captured" (<see cref="Options.CaptivesStay"/>).
/// </summary>
static class Custody
{
    /// <summary>Out of sight: 250 m from every player character and from the camera.</summary>
    const float Far = 2500f;
    const int Every = 15;
    static readonly MethodInfo? Cage = AccessTools.Method(typeof(ArrestSystem), "GuardCage");
    static readonly MethodInfo? LockUp = AccessTools.Method(typeof(ArrestSystem), "LockUp");
    internal static int Jailed;

    internal static string Status => Cage is null || LockUp is null ? "off (not in this Meitou: ArrestSystem.GuardCage, LockUp)" : "on";

    /// <summary>From the mod's serial step.</summary>
    internal static void Step(World world, Facts facts)
    {
        if (world.Tick % Every != 0 || Cage is null || LockUp is null || !Options.Snapshot.CaptivesStay) return;
        List<(string Id, CharacterId Who)>? held = null;
        foreach (var (id, e) in world.Uniques.All)
            if (e.State == UniqueState.Imprisoned && !e.Handle.IsNone && facts.Leaders.ContainsKey(id)) (held ??= []).Add((id, e.Handle));
        if (held is null) return;
        var table = world.Characters;
        foreach (var (id, who) in held)
        {
            if (!table.TryResolveNext(who, out int t) || table.Cold(t) is not { IsImprisoned: false } leader || leader.CarriedBy.IsNone
                || !table.TryResolveNext(leader.CarriedBy, out int g) || table.Cold(g) is not { IsPlayer: false } guard || guard.Faction == leader.Faction) continue;
            var at = table.Next[t].Position;
            if (Watched(world, at) || world.SystemOf<ArrestSystem>() is not { } arrests || world.SystemOf<CarrySystem>() is not { } carry) continue;
            var by = leader.CarriedBy;
            // his arrest order may be over already (the guard still holds him): then the lock-up's own steps, as ArrestSystem.LockUp makes them
            var arrest = arrests.Arrests.FirstOrDefault(a => a.Target == who && a.Guard == by);
            if (Cage.Invoke(arrests, [world, g, arrest]) is not Fixture cage) continue;      // no free cage: the engine's own way
            if (arrest is not null) LockUp.Invoke(arrests, [world, arrest, g, t, cage]);
            else
            {
                carry.LetGo(world, g);
                if (!world.Fixtures.Imprison(world, who, cage, TownHands.Data?.Bodies.Constants.PrisonTime ?? 1f, by)) continue;
                arrests.Deeds?.Caged(world, g, t);
                arrests.Claim(world, g, who, cage);
            }
            if (!leader.IsImprisoned) continue;
            Jailed++;
            KuoLivingWorldMod.Context?.Log($"{leader.Name} was on the way to a cell when you left: {guard.Name} has locked them up");
        }
    }

    static bool Watched(World world, Vector3 at)
    {
        bool Near(Vector3 p) => Vector2.DistanceSquared(new(p.X, p.Z), new(at.X, at.Z)) < Far * Far;
        if (world.ViewPosition is { } view && Near(view)) return true;
        var table = world.Characters;
        for (int i = 0; i < table.HighWater; i++)
            if (table.Next[i].Alive && table.Cold(i) is { IsPlayer: true } && Near(table.Next[i].Position)) return true;
        return false;
    }
}
