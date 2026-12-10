using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace KuoLookalikes;

/// <summary>
/// Kuo Lookalikes: Kenshi Ultimate Overhaul's Lookalikes (CHARACTER records with the bool field <c>kuo lookalike</c>) cannot die until they
/// join the player: a death of one who has never been in the player's faction becomes a knockout instead (death rule A; the data mod's own rule B
/// brings a dead one back, for players without MeitouClient). Once recruited they are mortal like anyone else, also after leaving the squad.
/// (3.9.0) Knocking a Lookalike out yourself counts as beating them for their "beat me first" join line, whatever their escorts do (Beaten.cs).
/// Needs the overhaul's .mod enabled; on its own it finds no Lookalikes and does nothing.
/// </summary>
public sealed class KuoLookalikesMod : IMod
{
    internal static ModContext? Context;

    public void Initialize(ModContext c)
    {
        Context = c;
        if (Patches.Missing().ToList() is { Count: > 0 } missing)
        {
            c.LogError($"this game lacks {string.Join(", ", missing)}: Kuo Lookalikes is off (it needs a rebuild for this version)");
            return;
        }
        c.AddSystem("kuo lookalikes", build => Keeper.Current = new Keeper(build.Data.Db, c), SystemAnchor.End);
        c.Harmony.PatchAll(typeof(KuoLookalikesMod).Assembly);
        string beaten = BlowHook.Install(c.Harmony);    // (3.9.0) knocking out a Lookalike counts as beating them
        c.AddDebugCommand("Kuo Lookalikes: status", d => Keeper.Current?.Status() ?? "Kuo Lookalikes: no world yet");
        c.Log($"ready: Lookalikes fall unconscious instead of dying until they join you; a Lookalike you knock out counts as beaten: {beaten}");
    }
}

/// <summary>The members patched, by name; a missing one turns the mod off with a log line instead of a crash.</summary>
static class Patches
{
    internal static readonly (Type Type, string Method)[] Targets =
    [
        (typeof(MedicalState), "Die"),
        (typeof(MedicalState), nameof(MedicalState.Decapitate)),
        (typeof(MedicalState), nameof(MedicalState.BeingEaten)),
        (typeof(MedicalState), nameof(MedicalState.KnockOut)),
    ];

    internal static IEnumerable<string> Missing() => Targets.Where(t => AccessTools.Method(t.Type, t.Method) is null).Select(t => $"{t.Type.Name}.{t.Method}");
}

/// <summary>
/// A protected Lookalike that would die is clamped back from death's door and knocked out (runs in the parallel body step on that person's own
/// MedicalState only; the protected set is replaced whole in the serial step, never changed in place).
/// </summary>
[HarmonyPatch(typeof(MedicalState), "Die")]
static class Unconscious
{
    static bool Prefix(MedicalState __instance, List<MedicalEvent>? events)
    {
        if (Keeper.Current?.Protects(__instance) != true) return true;
        try
        {
            Keeper.Clamp(__instance);
            __instance.KnockOut(Keeper.KnockoutSeconds, events);
            Keeper.Current?.Caught();
        }
        catch (Exception e)
        {
            KuoLookalikesMod.Context?.LogError($"could not hold a Lookalike back from death (they die): {e.Message}");
            return true;
        }
        return false;
    }
}

/// <summary>No head comes off a protected Lookalike who did not die.</summary>
[HarmonyPatch(typeof(MedicalState), nameof(MedicalState.Decapitate))]
static class KeepHead
{
    static bool Prefix(MedicalState __instance) => __instance.Dead || Keeper.Current?.Protects(__instance) != true;
}

/// <summary>A protected Lookalike is never "eaten alive" (the meal would end as if they had died).</summary>
[HarmonyPatch(typeof(MedicalState), nameof(MedicalState.BeingEaten))]
static class NotEaten
{
    static void Postfix(MedicalState __instance, ref bool __result)
    {
        if (__result && !__instance.Dead && Keeper.Current?.Protects(__instance) == true) __result = false;
    }
}
