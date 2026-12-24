using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;

namespace KuoMyFaction;

public sealed class MyFactionMod : IMod {
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    /// <summary>Runs before KUO builds its Chronicle for a world: extends the facts once.</summary>
    static bool ctorSeen;
    public static void PoliticsCtor(object[] __args) { if (!ctorSeen) { ctorSeen = true; Diag.Write("PoliticsSystem constructor reached: a world is being built"); } Injector.Apply(__args[0]); }

    /// <summary>Skips KUO's automatic assault turn for the player's power (the nation is its second argument). Everyone else runs as KUO wrote it.</summary>
    public static bool TryAssaultPrefix(object[] __args) => SiegeRules.KuoAutoAssaults || __args.Length < 2 || __args[1] as string != Ids.NationKey;

    /// <summary>(KUO 3.13.5) The data phase's part of the race and gear choices: the gear templates (<see cref="Loadouts.EditData"/>). The entry mod
    /// calls it once the faction's own records are in the data.</summary>
    public static void EditGearData(ModDataContext c) {
        try { Loadouts.EditData(c); } catch (Exception e) { c.LogError("My Faction gear: the gear templates could not be made (" + e.Message + "); gear choices are off."); }
    }

    public void Initialize(ModContext ctx) {
        Diag.Init(ctx.Folder); Diag.Write("Initialize reached; folder " + ctx.Folder);
        Injector.Ctx = ctx; Injector.Known = id => ctx.Data.Find(id) != null;
        Injector.Log = s => { ctx.Log(s); Diag.Write(s); }; Injector.LogErr = s => { ctx.LogError(s); Diag.Write("ERROR " + s); };
        Assembly klw = AssemblyLoadContext.GetLoadContext(typeof(MyFactionMod).Assembly)?.Assemblies.FirstOrDefault(a => a.GetName().Name == "KuoLivingWorld");
        try {   // KUO's assembly from KuoCode's own load context, not whichever copy is found first
            if (klw == null && ctx.HasDependency("KuoCode")) {
                var dep = ctx.Dependency<object>("KuoCode");
                klw = AssemblyLoadContext.GetLoadContext(dep.GetType().Assembly)?.Assemblies.FirstOrDefault(a => a.GetName().Name == "KuoLivingWorld");
                Diag.Write("KuoCode dependency found; KuoLivingWorld in its context: " + (klw != null));
            } else Diag.Write("KuoCode is not a loaded dependency");
        } catch (Exception e) { Diag.Write("dependency lookup failed (falling back to a search): " + e.Message); }
        if (!Bridge.Init(klw)) { Injector.Status = "KUO is not what this prototype was built against. Missing: " + string.Join("; ", Bridge.Missing); Injector.LogErr("KuoMyFaction: " + Injector.Status + ". My Faction stays off."); return; }
        Diag.Write("Bridge ok: every KUO member resolved; tab handler = " + Bridge.TabHandler.Name);
        try {
            var h = ctx.Harmony;
            h.Patch(Bridge.PoliticsSystem.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)[0], prefix: new HarmonyMethod(typeof(MyFactionMod).GetMethod(nameof(PoliticsCtor))));
            h.Patch(Bridge.ChronicleView.GetMethod("Window", All), postfix: new HarmonyMethod(typeof(View).GetMethod(nameof(View.WindowPostfix))));
            h.Patch(Bridge.TabHandler, prefix: new HarmonyMethod(typeof(View).GetMethod(nameof(View.TabPrefix))));
            // KUO's automatic assault turn: not for the player's power (SiegeRules.KuoAutoAssaults)
            var tryAssault = Bridge.Klw.GetType("KuoLivingWorld.Warfare", false)?.GetMethod("TryAssault", All);
            if (tryAssault != null && tryAssault.GetParameters().Length > 1 && tryAssault.GetParameters()[1].ParameterType == typeof(string))
                h.Patch(tryAssault, prefix: new HarmonyMethod(typeof(MyFactionMod).GetMethod(nameof(TryAssaultPrefix))));
            else Injector.LogErr("KuoMyFaction: KUO's Warfare.TryAssault(IWar, string, ...) was not found; KUO may launch automatic assaults for your power.");
            // the assault panel draws inside KUO's Chronicle overlay; without that method only the panel is missing
            var build = Bridge.ChronicleView.GetMethod("Build", All, null, new[] { typeof(Meitou.Game.Ui.UiFrameContext) }, null);
            if (build != null && build.ReturnType == typeof(Meitou.Game.Ui.UiNode)) h.Patch(build, postfix: new HarmonyMethod(typeof(AssaultHud).GetMethod(nameof(AssaultHud.BuildPostfix))));
            else Injector.LogErr("KuoMyFaction: KUO's ChronicleView.Build(UiFrameContext) was not found; the assault panel stays off (sieges still work).");
            // (KUO 3.13.5) race and gear of the power's new people: the gear needs the look-roll hook, race works without it
            try { var why = Loadouts.Install(ctx); if (why != null) Injector.LogErr("KuoMyFaction: gear choices are off: " + why + " (race choices still work)."); }
            catch (Exception e) { Injector.LogErr("KuoMyFaction: gear choices are off: " + e.Message); }
            ctx.AddSystem("KuoMyFaction", _ => { Faction.Reset(); Conquest.ResetSession(); Injector.ApplyChoices(Faction.Committed); return new MyFactionSystem(ctx); }, SystemAnchor.End);
            if (Bridge.Optional.Count > 0) Injector.LogErr("KuoMyFaction: taking towns in person is off, this KUO build lacks: " + string.Join("; ", Bridge.Optional));
            ctx.AddDebugCommand("My Faction: found or update (type the name in the field; empty keeps the name in the tab)", dc => {
                if (!Injector.Ready) return "My Faction is off: see the log for why.";
                var d = Faction.Draft.Copy(); if (!string.IsNullOrWhiteSpace(dc.Field)) d.CustomName = dc.Field.Trim();
                if (d.NameOk) { dc.Enqueue(FoundCommand.From(d, dc.Tick)); return "Sent: " + d.DisplayName; }
                return "Not sent: the name is not usable (" + (Names.Clean(d.CustomName).Length == 0 ? "none typed" : Names.Problem(Names.Clean(d.CustomName))) + ").";
            }, true);
            ctx.AddDebugCommand("My Faction: status", dc => !Injector.Ready ? "My Faction is off: see the log for why." : Faction.Committed.Founded ? $"You lead {Faction.Committed.DisplayName}; at war with [{string.Join(", ", Faction.Committed.Enemies)}]." : "Not founded yet (Chronicle > My Faction).", false);
            ctx.AddDebugCommand("My Faction: towns (siege status)", dc => !Conquest.Available ? "Taking towns is off: " + Conquest.Unavailable
                : string.Join(" | ", Conquest.TabLines), false);
            Injector.Log("KuoMyFaction " + Diag.Version + " ready: patches installed.");
        } catch (Exception e) { Injector.Status = "could not install: " + e.Message; Injector.LogErr("KuoMyFaction: could not install, My Faction stays off: " + e); }
    }
}
