using HarmonyLib;
using KuoLookalikes;

namespace KuoLivingWorldCheck;

/// <summary>
/// (KUO Standalone, Task 7.0) KUO 3.9.0's beating rule (KuoLookalikes, Beaten.cs) offline, without the game's data: the engine member the blow hook
/// patches binds on the Meitou this is built against, the Lookalikes' start installs it (read from the compiled calls, as the start needs a game), and
/// installing it puts the postfix on that member (patched here and taken off again). What the hook then books on a real engine and real data is
/// <see cref="BeatenRun"/> (<c>beaten</c>), which needs UWE and Kaizo.
/// </summary>
static class BeatenHook
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    internal static int Run()
    {
        failures = passes = 0;
        Check(BlowHook.Blow is not null, "the blow hook's engine member binds on this Meitou (FactionDeeds.Blow, seven parameters)");
        var calls = DataCheckRun.CallsIn(typeof(KuoLookalikesMod));
        Check(calls.Any(c => c.Caller == "Initialize" && c.Callee == "BlowHook.Install"), "the Lookalikes' start installs the blow hook");
        var harmony = new Harmony("kuo.check.beatenhook");
        try
        {
            string on = BlowHook.Install(harmony);
            var info = BlowHook.Blow is null ? null : Harmony.GetPatchInfo(BlowHook.Blow);
            Check(on == "on" && BlowHook.Installed && info is not null
                  && info.Postfixes.Any(p => p.owner == harmony.Id && p.PatchMethod.DeclaringType == typeof(BlowHook) && p.PatchMethod.Name == "Postfix"),
                $"installing it puts its postfix on FactionDeeds.Blow ({on}; postfixes: {string.Join(", ", info?.Postfixes.Select(p => $"{p.owner} {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name}") ?? [])})");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
        Check(BlowHook.Blow is null || Harmony.GetPatchInfo(BlowHook.Blow) is not { } left || !left.Postfixes.Any(p => p.owner == harmony.Id),
            "and it is taken off again (nothing of this check stays patched)");
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      beaten hook: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
