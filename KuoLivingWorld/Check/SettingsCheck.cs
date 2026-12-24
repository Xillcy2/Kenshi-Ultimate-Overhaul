using Meitou.Data.Ui;
using Theme = ModWindowStyling.MeitouWindowTheme;
using System.Reflection;
using Meitou.Modding;

namespace KuoLivingWorldCheck;

/// <summary>The settings page as the game builds it (ModSettingsGroup, through its internal constructor): every marked property of Options is a
/// setting the engine accepts (a bad attribute would cost the whole page). Since 3.1.0 the page names no gesture (KUO alone has no race layer
/// and no gestures; their page is the KUO Kenshi Races add-on's, checked by KuoRacesCheck).</summary>
static class SettingsCheck
{
    static int passes, failures;

    static void Check(bool ok, string what)
    {
        if (ok) { passes++; Console.WriteLine($"pass  {what}"); }
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    internal static int Run()
    {
        var options = new KuoLivingWorld.Options();
        ModSettingsGroup? group = null;
        try
        {
            var ctor = typeof(ModSettingsGroup).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
            group = (ModSettingsGroup?)ctor?.Invoke(["KuoCode", "Kenshi Ultimate Overhaul", options]);
        }
        catch (TargetInvocationException e) { Check(false, $"the engine refuses the settings: {e.InnerException?.Message}"); }
        Check(group is not null, "the engine builds the settings group from Options");
        if (group is not null)
        {
            Check(!options.MeitouTheme && group.Settings.Count(x => x.Key == "MeitouTheme") == 1, "KUO theme is opt-in");
            var harmony = new HarmonyLib.Harmony("kuo.check.theme");
            var painter = typeof(Meitou.Game.Rendering.Ui.UiPainter);
            var composer = painter.Assembly.GetType("Meitou.Game.Ui.Hud.HudComposer", true)!;
            foreach (var (type, method, prefix) in new[] { (painter, "Draw", "Paint"), (composer, "DrawControlSlice", "PaintNative") })
            {
                var target = HarmonyLib.AccessTools.Method(type, method);
                harmony.Patch(target, prefix: new HarmonyLib.HarmonyMethod(typeof(Theme), prefix));
                Check(harmony.GetPatchedMethods().Contains(target), $"theme binds to {method}");
                harmony.Unpatch(target, HarmonyLib.HarmonyPatchType.All, harmony.Id);
            }
            var live = KuoLivingWorld.Options.Live;
            var button = new UiControl("KuoLivingWorld:test", "Button", new(0,0,120,32), "", "", "", true, new Dictionary<string,string>(), default)
                with { Skin = Theme.Button, Caption = "Open", Action = "open" };
            var foreign = button with { Name = "KuoLivingWorldOther:test" };
            IReadOnlyList<UiControl> original = [button, foreign];
            foreach (bool on in new[] { false, true, false })
            {
                live.MeitouTheme = on;
                var drawn = original;
                Theme.Paint(ref drawn, default, null);
                Check(on ? drawn.Count == 3 && drawn[0].Pickable == false && drawn[1].Action == button.Action && drawn[2] == foreign
                         : ReferenceEquals(drawn, original), $"theme {on} preserves input and other mods");
            }
            var g = group.Settings.Where(s => s.Key.StartsWith("Gesture") || (s.SubGroup ?? "").Contains("Gesture") || (s.SubGroup ?? "").Contains("Kenshi Races")).ToList();
            Check(g.Count == 0, $"(3.1.0) KUO's page names no gesture and no Kenshi Races sub-group (the add-on's page has them){(g.Count > 0 ? ": " + string.Join(", ", g.Select(s => s.Key)) : "")}");
            Check(group.Settings.Count > 0 && group.Settings.Any(s => s.Key == "Recovery") && group.Settings.Any(s => s.Key == "ResearchPrereqs"),
                $"  and the overhaul's own settings stay ({group.Settings.Count})");
        }
        // (1.6.0) the Army Recruiters' hooks bind on this game: by name alone, Kept was ambiguous on 0.23.1 and turned the whole part off
        var kept = HarmonyLib.AccessTools.Method(typeof(Meitou.Simulation.Population.PopulationSystem), "Kept", [typeof(Meitou.Simulation.Factions.Platoon)]);
        var finish = HarmonyLib.AccessTools.Method(typeof(Meitou.Simulation.Population.PopulationSystem), "FinishRoamer");
        Check(kept is not null && kept.ReturnType == typeof(bool) && finish is not null, "the Army Recruiters' hooks (PopulationSystem.Kept(Platoon), FinishRoamer) bind on this game");
        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      settings: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
