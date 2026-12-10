using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Crime;

namespace KuoLivingWorld;

/// <summary>
/// (3.2.0, a player report: "when I hand over bounties at the HNO, they get loose immediately and the guards have to pummel them to get them in
/// cages. Or they simply drop them outside the town again after the beating") A captive handed to a guard stays down.
/// <para>
/// A body whose knock-out ends on the shoulder rides on awake (<c>CarrySystem.KeepLinks</c>), unseen by the player: a long way to the bounty desk
/// is enough. A put-down knocks an enemy out again (<c>CarrySystem.Unlink</c>, <c>KnockOutHeld</c>: the put-down knock-out), but the dialogue's
/// hand-over (<c>ArrestSystem.TakeOver</c>: a bounty, an arrest, a slave sold) does not. Until 0.24.4 it dropped the body, so one who came round
/// stood up free beside the guard. Since 0.25.0 (#1784) the carrier holds him until the guard's lift takes him off the shoulder, and that lift
/// (<c>CarrySystem.Snatchable</c>) takes only a body that is down: one who came round is never taken, and stays on the carrier's shoulder
/// (KuoLivingWorldCheck handover --nohook). Here the hand-over knocks him out as the put-down does, with the game's own function and its own test of a friend
/// (never someone the carrier regards as one; nor a slave of the carrier's own faction, a little wider than the game's chained ones); a longer knock-out that is running stays. The rest of
/// the hand-over (the guard's orders, the pay) is the game's.
/// </para>
/// </summary>
static class HandOverHooks
{
    static readonly MethodInfo? TakeOver = AccessTools.Method(typeof(ArrestSystem), nameof(ArrestSystem.TakeOver),
        [typeof(World), typeof(CharacterId), typeof(CharacterId), typeof(bool)]);
    static readonly MethodInfo? Held = AccessTools.Method(typeof(CarrySystem), "KnockOutHeld", [typeof(CharacterCold), typeof(CharacterCold)]);
    static readonly MethodInfo? Regards = AccessTools.Method(typeof(CarrySystem), "RegardsBody", [typeof(World), typeof(int), typeof(int)]);

    static Action<CarrySystem, CharacterCold, CharacterCold>? knockOutHeld;
    static Func<CarrySystem, World, int, int, bool>? regardsBody;

    /// <summary>Installs the hook. The text says what is on (or why not) for the load line.</summary>
    internal static string Install(Harmony harmony)
    {
        if (TakeOver is null || TakeOver.ReturnType != typeof(bool)) return "off (ArrestSystem.TakeOver not found)";
        if (Held is null) return "off (CarrySystem.KnockOutHeld not found)";
        if (Regards is null || Regards.ReturnType != typeof(bool)) return "off (CarrySystem.RegardsBody not found)";
        knockOutHeld = AccessTools.MethodDelegate<Action<CarrySystem, CharacterCold, CharacterCold>>(Held);
        regardsBody = AccessTools.MethodDelegate<Func<CarrySystem, World, int, int, bool>>(Regards);
        harmony.Patch(TakeOver, prefix: new HarmonyMethod(typeof(HandOverHooks), nameof(Before)), postfix: new HarmonyMethod(typeof(HandOverHooks), nameof(After)));
        return "on";
    }

    /// <summary>Who the carrier holds as the hand-over starts, when a put-down would knock them out (none otherwise). Serial, in the tick.</summary>
    static void Before(ArrestSystem __instance, World world, CharacterId carrier, out CharacterId __state)
    {
        __state = CharacterId.None;
        var table = world.Characters;
        if (!Options.Snapshot.CaptivesHeld || __instance.Carry is not { } carry || regardsBody is null) return;
        if (!table.TryResolveNext(carrier, out int c) || table.Cold(c) is not { } cc || !table.TryResolveNext(cc.Carrying, out int b)
            || table.Cold(b) is not { } bc || (bc.SlaveState == 1 && bc.SlaveOwner == cc.Faction) || regardsBody(carry, world, c, b))
            return;
        __state = cc.Carrying;
    }

    /// <summary>The put-down's knock-out on the body just handed over (nothing when the hand-over was refused).</summary>
    static void After(ArrestSystem __instance, World world, CharacterId carrier, bool __result, CharacterId __state)
    {
        if (!__result || __state.IsNone || __instance.Carry is not { } carry || knockOutHeld is null) return;
        var table = world.Characters;
        if (table.TryResolveNext(carrier, out int c) && table.Cold(c) is { } cc && table.TryResolveNext(__state, out int b) && table.Cold(b) is { } bc)
            knockOutHeld(carry, cc, bc);
    }
}
