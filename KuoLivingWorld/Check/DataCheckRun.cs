using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>(3.1.1) The data-file check (<see cref="DataCheck"/>) on load orders a player can have: the Discord report's (Steam's requirement
/// chain added the original Kaizo beside Kaizo Expanded), the right one, the original alone, missing and misplaced requirements.</summary>
static class DataCheckRun
{
    static int passes, failures;

    static void Check(bool ok, string what)
    {
        if (ok) { passes++; Console.WriteLine($"pass  {what}"); }
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static readonly string[] Base = ["gamedata.base", "Newwworld.mod", "Dialogue.mod", "rebirth.mod", "Banner.mod"];     // (3.21.0) the banner mod is required too, above the big mods

    /// <summary>(Task 1.9c) Every method call in a type's compiled code (its nested types too, where lambdas go): (calling method, Type.Method).
    /// Reads call and callvirt tokens from the IL; a byte that only looks like one doesn't resolve and is skipped.</summary>
    internal static List<(string Caller, string Callee)> CallsIn(Type t)
    {
        var list = new List<(string, string)>();
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in new[] { t }.Concat(t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
            foreach (var m in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                byte[]? il = m.GetMethodBody()?.GetILAsByteArray();
                if (il is null) continue;
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x28 && il[i] != 0x6F) continue;
                    try
                    {
                        if (t.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1)) is { } callee)
                            list.Add((m.Name, $"{callee.DeclaringType?.Name}.{callee.Name}"));
                    }
                    catch (Exception) { }
                }
            }
        return list;
    }
    const string Kuo = "Kenshi Ultimate Overhaul.mod";

    static List<string> P(params string[] mods) => DataCheck.Problems([.. Base, .. mods], Kuo);

    internal static int Run()
    {
        var right = P("Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo);
        Check(right.Count == 0, $"the README's order: no warning{(right.Count > 0 ? ": " + string.Join(" | ", right) : "")}");

        var low = DataCheck.Problems([.. Base.Where(b => b != "Banner.mod"), "Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", "Banner.mod", Kuo], Kuo);
        Check(low.Count == 1 && low[0].Contains("(Banner) must load before Kaizo Expanded and Universal Wasteland Expansion: put it above them"), $"the banner mod below the big mods: one sentence: {string.Join(" | ", low)}");
        var noBanners = DataCheck.Problems([.. Base.Where(b => b != "Banner.mod"), "Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo], Kuo);
        Check(noBanners is ["Kenshi Ultimate Overhaul needs Sashimono: Banners of the Wasteland (Banner), which is not enabled."], $"the banner mod missing: one sentence with the name on its page: {string.Join(" | ", noBanners)}");
        Check(KuoLivingWorld.WarBanners.Wanted(10, 35) == 4 && KuoLivingWorld.WarBanners.Wanted(1, 5) == 1 && KuoLivingWorld.WarBanners.Wanted(10, 0) == 0 && KuoLivingWorld.WarBanners.Wanted(10, 100) == 10, "war banners: the share rounds up, 0 is none, 100 is everyone");

        // What the launcher's Arrange makes of Steam's subscriptions: the patch's .mod header needs Kaizo.mod, so it goes just before the patch.
        var both = P("Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "Kaizo.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo);
        Check(both.Count == 1 && both[0].Contains("original Kenshi Kaizo") && both[0].Contains("Disable Kaizo"),
            $"the report's order (the original Kaizo beside Kaizo Expanded): one warning that names it and says what to do: {string.Join(" | ", both)}");
        var bothFirst = P("Kaizo.mod", "Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo);
        Check(bothFirst.Count == 1 && bothFirst[0] == both[0], "  the same with the original Kaizo first");
        var lower = DataCheck.Problems([.. Base, "kaizo expanded.mod", "Universal Wasteland Expansion.mod", "KAIZO.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo], Kuo);
        Check(lower.Count == 1 && lower[0] == both[0], "  and whatever the case of the file names");

        var old = P("Kaizo.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo);
        Check(old.Count == 1 && old[0].Contains("needs Kaizo Expanded instead"), $"the original Kaizo alone (a 2.x list): one warning, use Kaizo Expanded: {string.Join(" | ", old)}");

        var noPatch = P("Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", Kuo);
        Check(noPatch.Count == 1 && noPatch[0].Contains("UWE - Kaizo Compatibility Patch") && noPatch[0].Contains(" is not enabled"),
            $"the patch missing: named: {string.Join(" | ", noPatch)}");
        var none = P(Kuo);
        Check(none.Count == 1 && none[0].Contains("Kaizo Expanded, Universal Wasteland Expansion and UWE - Kaizo Compatibility Patch") && none[0].Contains(" are not enabled"),
            $"all three missing: one sentence: {string.Join(" | ", none)}");

        var above = P("Kaizo Expanded.mod", Kuo, "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod");
        Check(above.Count == 1 && above[0].Contains("must load after Universal Wasteland Expansion and UWE - Kaizo Compatibility Patch"),
            $"KUO above two of them: the order warning names them: {string.Join(" | ", above)}");
        var unknownOwn = DataCheck.Problems([.. Base, "Kaizo Expanded.mod", Kuo, "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod"], null);
        Check(unknownOwn.Count == 0, "  no order warning when KUO's own file is unknown");
        var renamed = DataCheck.Problems([.. Base, "Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", "KuoRescueTest.mod"], "KuoRescueTest.mod");
        Check(renamed.Count == 0, "  KUO's own .mod under another name (a test copy): read by that name");
        var paths = DataCheck.Problems([.. Base, @"E:\x\Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo], @"C:\mods\Kenshi Ultimate Overhaul\Kenshi Ultimate Overhaul.mod");
        Check(paths.Count == 0, "  paths are read by their file name");

        // (KUO Standalone) another edition reads its own needs and conflicts from its facts' `edition` block
        var alone = new EditionFact
        {
            Name = "KUO: Standalone", File = "KUO Standalone.mod", IdSuffix = "-KUO Standalone.mod",
            Conflicts = [new() { File = Kuo, Say = "use one KUO" }, new() { File = "Universal Wasteland Expansion.mod", Say = "use the normal KUO" }],
        };
        List<string> S(params string[] mods) => DataCheck.Problems([.. Base, .. mods], "KUO Standalone.mod", alone);
        Check(S("KUO Standalone.mod").Count == 0, "standalone on its own: no warning (it needs no mods)");
        Check(S("Universal Wasteland Expansion.mod", "KUO Standalone.mod") is ["use the normal KUO"], "with UWE: one answer");
        Check(S("Universal Wasteland Expansion.mod", Kuo, "KUO Standalone.mod") is ["use one KUO"], "with both: still one answer, the first");
        var beside = P("Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo, "KUO Standalone.mod");
        Check(beside.Count == 1 && beside[0].Contains("KUO Standalone"), "the normal KUO warns too: only one of the two code mods runs, and it may be this one");
        Check(S("kenshi ultimate overhaul.mod", "KUO Standalone.mod") is ["use one KUO"], "  a conflict whatever the case of its file name");
        var needs = alone with { Required = ["Alpha Mod.mod", "Zeta Mod.mod"], Conflicts = [] };
        var none2 = DataCheck.Problems([.. Base, "KUO Standalone.mod"], "KUO Standalone.mod", needs);
        Check(none2 is ["KUO: Standalone needs Alpha Mod and Zeta Mod, which are not enabled."], $"an edition's missing requirements: one sentence with its name: {string.Join(" | ", none2)}");
        var one = DataCheck.Problems([.. Base, @"E:\y\zeta mod.mod", "KUO Standalone.mod"], "KUO Standalone.mod", needs);
        Check(one is ["KUO: Standalone needs Alpha Mod, which is not enabled."], $"  one missing: 'is': {string.Join(" | ", one)}");
        Check(DataCheck.Problems([.. Base, "Alpha Mod.mod", "Zeta Mod.mod", "KUO Standalone.mod"], "KUO Standalone.mod", needs).Count == 0, "  all there: no warning");
        var both2 = DataCheck.Problems([.. Base, Kuo, "KUO Standalone.mod"], "KUO Standalone.mod", needs with { Conflicts = alone.Conflicts });
        Check(both2.Count == 2 && both2[0] == "use one KUO" && both2[1].Contains("needs Alpha Mod and Zeta Mod"), "  a conflict first, then the requirements");

        // The normal KUO (no edition block) gets exactly the warnings it got before, word for word.
        string[][] orders =
        [
            ["Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo],
            ["Kaizo Expanded.mod", "Universal Wasteland Expansion.mod", "Kaizo.mod", "UWE - Kaizo Compatibility Patch.mod", Kuo],
            ["Kaizo.mod", "Universal Wasteland Expansion.mod", Kuo], [Kuo], ["Kaizo Expanded.mod", Kuo, "Universal Wasteland Expansion.mod", "UWE - Kaizo Compatibility Patch.mod"],
        ];
        Check(orders.All(o => DataCheck.Problems([.. Base, .. o], Kuo, null).SequenceEqual(P(o))), "no edition block: the normal KUO's check, unchanged");
        var unread = DataCheck.Session([.. Base, Kuo], Kuo, factsRead: false, null);
        Check(unread.SequenceEqual(P(Kuo)), $"facts missing or unreadable, our file is Kenshi Ultimate Overhaul.mod: the normal KUO's check ({unread.Count})");
        Check(DataCheck.Session([.. Base, "KUO Standalone.mod"], "KUO Standalone.mod", factsRead: false, null).Count == 0,
            "facts missing or unreadable under another file name: no warning that it needs UWE");
        var noFile = DataCheck.Session([.. Base], null, factsRead: false, null);
        Check(noFile.Count == 1 && noFile.SequenceEqual(DataCheck.Problems([.. Base], null)), $"facts missing or unreadable, no .mod in the folder: the normal KUO's check, as in 3.3.0: {string.Join(" | ", noFile)}");
        Check(DataCheck.Session([.. Base, Kuo], Kuo, factsRead: true, null).SequenceEqual(P(Kuo)), "  facts read, no edition: the normal KUO's check");
        Check(DataCheck.Session([.. Base, "Universal Wasteland Expansion.mod", "KUO Standalone.mod"], "KUO Standalone.mod", factsRead: true, alone) is ["use the normal KUO"],
            "  facts read with an edition: the edition's check");

        Facts();
        Repair();
        Import();
        Favour();
        Rising();
        Causes();

        Console.WriteLine($"datacheck: {passes} pass, {failures} fail");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>(Task 2.6a) "Those who serve earn their standing" on the engine's own settings page (ModSettingsGroup, as Shown builds it). The normal
    /// KUO's row keeps 3.4.0's hint word for word and shows only without an edition block; another edition shows a row with the same name whose hint
    /// names no UWE diplomat or town (Marsha, The Hub), and nothing else. Both rows are the one value the rule reads (ServiceStates.Refused), so a
    /// player's choice on either is kept. Initialize tells Options the edition before the page is made. Every static value is put back.</summary>
    static void Favour()
    {
        const string hint34 = "While you serve a nation, its diplomat (Marsha in The Hub, Koin in Heft) sells you no favour, and in the United Cities' service "
            + "Yamdu sells you no Traders Guild membership. Off: they sell it to you as to anyone.";
        bool was = Options.OtherEdition;
        try
        {
            var ctor = typeof(Meitou.Modding.ModSettingsGroup).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
            var o = new Options();
            var group = (Meitou.Modding.ModSettingsGroup?)ctor?.Invoke(["KuoCode", "Kenshi Ultimate Overhaul", o]);
            var rows = group?.Settings.Where(x => x.Label == "Those who serve earn their standing").ToList() ?? [];
            var normal = rows.FirstOrDefault(x => x.Key == nameof(Options.FavourEarned));
            var other = rows.FirstOrDefault(x => x.Key != nameof(Options.FavourEarned));
            Check(rows.Count == 2 && normal is not null && other is not null, $"favour: two rows named \"Those who serve earn their standing\": {string.Join(", ", rows.Select(r => r.Key))}");
            Check(normal?.Hint == hint34, $"  the normal KUO's row has 3.4.0's hint word for word: {normal?.Hint}");
            string hint = other?.Hint ?? "";
            Check(hint.Contains("Koin in Heft") && hint.Contains("Yamdu") && !hint.Contains("Marsha") && !hint.Contains("Hub"),
                $"  the other row's hint names Koin and Yamdu, and neither Marsha nor The Hub: {hint}");
            Check(hint == hint34.Replace("Marsha in The Hub, Koin in Heft", "Koin in Heft"), "  and is 3.4.0's hint with nothing else changed");
            Check(group is not null && group.Settings.All(x => x.Key is not (nameof(Options.FavourNormalShown) or nameof(Options.FavourEditionShown))),
                "  the rules that show them are not settings of their own (nothing saved)");
            Options.Use(null);
            bool normalKuo = normal?.Visible == true && other?.Visible == false;
            Options.Use(new EditionFact { Name = "KUO: Standalone", File = "KUO Standalone.mod", IdSuffix = "-KUO Standalone.mod", RepairTowns = false });
            bool edition = normal?.Visible == false && other?.Visible == true;
            Check(normalKuo, "  the normal KUO (no edition block) shows its own row only");
            Check(edition, "  an edition shows the other row only");
            o.FavourEarnedHere = false;
            bool off = !o.FavourEarned && !ServiceStates.Refused("n", "n", o);
            o.FavourEarned = true;
            Check(off && o.FavourEarnedHere && ServiceStates.Refused("n", "n", o), "  both rows are the one value the rule reads");
            var calls = CallsIn(typeof(KuoLivingWorldMod));
            Check(calls.Any(c => c.Caller == "Initialize" && c.Callee == "Options.Use") && calls.Any(c => c.Caller == "Initialize" && c.Callee == "ModContext.AddSettings"),
                "  Initialize tells Options the edition, and makes the page");
        }
        finally { Options.OtherEdition = was; }
        Check(Options.OtherEdition == was, "  every static value put back");
    }

    /// <summary>(Task 2.7) "A rising power makes enemies" is My Faction's setting: its only reader in this assembly is RealmApi.RisingPowerOn, which only
    /// My Faction's bridge calls (by reflection, from KuoCode), and another edition has no My Faction. So the row (its hint names My Faction) shows only
    /// on the normal KUO's page, word for word as in 3.8.0, and another edition hides it. If anything in KuoLivingWorld starts to read the setting, it
    /// does something without My Faction too and this check fails: then give the edition a hint of its own instead.</summary>
    static void Rising()
    {
        const string hint38 = "Your own power (Chronicle > My Faction): a nation near one of your towns that is not at war with you takes notice once your strength "
            + "reaches a quarter of its own, warns you, and may then declare war. Off: only the wars you choose.";
        bool was = Options.OtherEdition;
        try
        {
            var ctor = typeof(Meitou.Modding.ModSettingsGroup).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
            var group = (Meitou.Modding.ModSettingsGroup?)ctor?.Invoke(["KuoCode", "Kenshi Ultimate Overhaul", new Options()]);
            var rows = group?.Settings.Where(x => x.Label == "A rising power makes enemies").ToList() ?? [];
            var row = rows.FirstOrDefault();
            Check(rows.Count == 1 && row?.Key == nameof(Options.RisingPower), $"rising: one row named \"A rising power makes enemies\", the setting RisingPower: {string.Join(", ", rows.Select(r => r.Key))}");
            Check(row?.Hint == hint38, $"  its hint is 3.8.0's word for word: {row?.Hint}");
            Check(group is not null && group.Settings.All(x => x.Key != "RisingPowerShown"), "  the rule that shows it is not a setting of its own (nothing saved)");
            Options.Use(null);
            bool normalKuo = row?.Visible == true;
            Options.Use(new EditionFact { Name = "KUO: Standalone", File = "KUO Standalone.mod", IdSuffix = "-KUO Standalone.mod", RepairTowns = false });
            bool edition = row?.Visible == false;
            Check(normalKuo, "  the normal KUO (no edition block) shows it");
            Check(edition, "  an edition hides it (no My Faction there)");
            var readers = typeof(Options).Assembly.GetTypes().Where(t => !t.IsNested)
                .SelectMany(t => CallsIn(t).Where(c => c.Callee == "Options.get_RisingPower").Select(c => $"{t.Name}.{c.Caller}")).Distinct().ToList();
            Check(readers is ["RealmApi.get_RisingPowerOn"], $"  its only reader is RealmApi.RisingPowerOn: {string.Join(", ", readers)}");
            var users = typeof(Options).Assembly.GetTypes().Where(t => !t.IsNested)
                .SelectMany(t => CallsIn(t).Where(c => c.Callee == "RealmApi.get_RisingPowerOn").Select(c => $"{t.Name}.{c.Caller}")).Distinct().ToList();
            Check(users.Count == 0, $"  and nothing in KuoLivingWorld calls that (only My Faction's bridge, by reflection): {string.Join(", ", users)}");
        }
        finally { Options.OtherEdition = was; }
        Check(Options.OtherEdition == was, "  every static value put back");
    }

    /// <summary>(Task 7.0) KUO 3.9.0's "Nations of a common cause help each other" shows only when the facts in use (after the race layer) name a common
    /// cause: with none it would do nothing (an edition's facts may have none). Its hint stays 3.9.0's word for word. Initialize counts the causes after
    /// the race layer and before the page is made. Shown until counted (a page made without facts). Every static value is put back.</summary>
    static void Causes()
    {
        const string hint39 = "A nation under siege, or that has just lost a town, calls on the nations that share its cause (the Holy Nation Outlaws and the Flotsam "
            + "Ninjas against the Holy Nation; the Anti-Slavers and the Rebel Farmers against the United Cities). They count on each other's strength against the "
            + "common enemy for a while, and strike its nearest towns at the same time, which draws its armies off. Off: each fights alone (an alliance you broker "
            + "still holds).";
        bool was = Options.CausesInFacts;
        try
        {
            var ctor = typeof(Meitou.Modding.ModSettingsGroup).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
            var group = (Meitou.Modding.ModSettingsGroup?)ctor?.Invoke(["KuoCode", "Kenshi Ultimate Overhaul", new Options()]);
            var rows = group?.Settings.Where(x => x.Label == "Nations of a common cause help each other").ToList() ?? [];
            var row = rows.FirstOrDefault();
            Check(rows.Count == 1 && row?.Key == nameof(Options.CommonCause), $"causes: one row named \"Nations of a common cause help each other\", the setting CommonCause: {string.Join(", ", rows.Select(r => r.Key))}");
            Check(row?.Hint == hint39, $"  its hint is 3.9.0's word for word: {row?.Hint}");
            Check(group is not null && group.Settings.All(x => x.Key != nameof(Options.CommonCauseShown)), "  the rule that shows it is not a setting of its own (nothing saved)");
            Options.CausesInFacts = true;
            Check(row?.Visible == true, "  shown before the facts are counted");
            Options.UseCauses(2);
            bool two = row?.Visible == true;
            Options.UseCauses(0);
            bool none = row?.Visible == false;
            Check(two && none, "  shown with common causes in the facts (the normal KUO has two), hidden with none");
            var calls = CallsIn(typeof(KuoLivingWorldMod)).Where(c => c.Caller == "Initialize").Select(c => c.Callee).ToList();
            int race = calls.IndexOf("FactsFile.WithRaceLayer"), count = calls.IndexOf("Options.UseCauses"), page = calls.IndexOf("ModContext.AddSettings");
            Check(race >= 0 && count > race && page > count, $"  Initialize counts the causes after the race layer and before the page is made (calls {race}, {count}, {page})");
        }
        finally { Options.CausesInFacts = was; }
        Check(Options.CausesInFacts == was, "  every static value put back");
    }

    /// <summary>The `edition` block of kuo-world.json, written exactly as the toolchain's edition.facts_block writes it (json.dumps, snake_case keys).</summary>
    static void Facts()
    {
        const string standalone = """
            {"format": "kuo-world/5", "build": "x", "edition": {"name": "KUO: Standalone", "file": "KUO Standalone.mod", "id_suffix": "-KUO Standalone.mod",
             "required": [], "conflicts": [{"file": "Kenshi Ultimate Overhaul.mod", "say": "Use only one."}, {"file": "Universal Wasteland Expansion.mod", "say": "Use the normal KUO."}],
             "repair_towns": false}, "towns": [{"town": "t", "name": "T", "needs": "kenshi.races"}], "snapshot": {"unknown": 1}}
            """;
        var e = FactsFile.Parse(standalone).Edition;
        Check(e is { Name: "KUO: Standalone", File: "KUO Standalone.mod", IdSuffix: "-KUO Standalone.mod", Required.Count: 0, RepairTowns: false }
              && e.Conflicts is [{ File: "Kenshi Ultimate Overhaul.mod", Say: "Use only one." }, { File: "Universal Wasteland Expansion.mod", Say: "Use the normal KUO." }],
            "facts: the edition block reads (name, file, id_suffix, required, conflicts with file and say, repair_towns)");
        var r = FactsFile.Parse("""{"format": "kuo-world/5", "edition": {"name": "N", "file": "N.mod", "id_suffix": "-N.mod", "required": ["Alpha Mod.mod", "Zeta Mod.mod"], "conflicts": [], "repair_towns": true}}""").Edition;
        Check(r is { RepairTowns: true, Required: ["Alpha Mod.mod", "Zeta Mod.mod"], Conflicts.Count: 0 }, "  its requirements and repair_towns: true");
        var normal = FactsFile.Parse("""{"format": "kuo-world/5", "build": "x", "towns": [], "snapshot": {"unknown": 1}}""");
        Check(normal.Edition is null && normal.Format == "kuo-world/5", "  no edition block (the normal KUO): Edition is null, and unknown keys do no harm");
        Check(KuoLivingWorldMod.OwnFile(normal) == "Kenshi Ultimate Overhaul.mod", "  the normal KUO's messages name Kenshi Ultimate Overhaul.mod");
        var withEdition = FactsFile.Parse(standalone);
        Check(KuoLivingWorldMod.OwnFile(withEdition) == "KUO Standalone.mod", "  an edition's messages name its own .mod");
        var cut = withEdition.WithRaceLayer(false, out int dropped);
        Check(dropped == 1 && cut.Edition is { Name: "KUO: Standalone" }, "  the edition survives the race layer's cut");
        // (3.4.0) the diplomats' service states beside the edition block: an edition without the diplomats reads none, and claims none with no error
        Check(withEdition.ServiceStates.Count == 0 && normal.ServiceStates.Count == 0, "  no service_states (a package without the diplomats): none read");
        var both = FactsFile.Parse(standalone.Replace("\"snapshot\":", "\"service_states\": [{\"nation\": \"a\", \"state\": \"1-x.mod\"}], \"snapshot\":"));
        Check(both.Edition is { Name: "KUO: Standalone" } && both.ServiceStates is [{ Nation: "a", State: "1-x.mod" }]
              && both.WithRaceLayer(false, out _) is { Edition: not null, ServiceStates.Count: 1 }, "  the edition block and service_states read side by side, and both survive the race layer's cut");
        bool quiet = true;
        try { ServiceStates.Use([]); ServiceStates.Step(null!, "a"); }
        catch (Exception) { quiet = false; }
        Check(quiet, "  no service states claimed: each step does nothing, with no error");
    }

    /// <summary>The old-save town repair (TownRepair) and the envoys' flag fix (Envoys.Step) run only when the edition needs them: the normal KUO
    /// (no edition block) always, as before. Every static value changed here is put back.</summary>
    static void Repair()
    {
        var saved = new MemoryStream();
        TownRepair.Write(saved);
        var (ours, needed, pending) = (TownRepair.Ours, TownRepair.Needed, TownRepair.Pending);
        try
        {
            static MemoryStream Block(bool pending)
            {
                var s = new MemoryStream();
                bool was = TownRepair.Pending;
                TownRepair.Pending = pending;
                TownRepair.Write(s);
                TownRepair.Pending = was;
                s.Position = 0;
                return s;
            }
            MemoryStream Broken()
            {
                var s = new MemoryStream();
                using (var w = new BinaryWriter(s, Encoding.UTF8, leaveOpen: true)) { w.Write(0x4B555248); w.Write(1); w.Write(true); w.Write(5); }
                s.Position = 0;
                return s;
            }
            var politics = (PoliticsSystem)RuntimeHelpers.GetUninitializedObject(typeof(PoliticsSystem));
            var cases = new (string What, Func<bool> Read)[]
            {
                ("no block", () => { TownRepair.Read(new MemoryStream()); return TownRepair.Pending; }),
                ("a block that says pending", () => { TownRepair.Read(Block(true)); return TownRepair.Pending; }),
                ("a block that says done", () => { TownRepair.Read(Block(false)); return TownRepair.Pending; }),
                ("a broken block", () => { TownRepair.Read(Broken()); return TownRepair.Pending; }),
                ("PoliticsSystem.Read starts", () => { politics.Read(new MemoryStream()); return TownRepair.Pending; }),
            };
            bool[] today = [true, true, false, true, true];

            TownRepair.Use(null);
            Check(TownRepair.Needed && TownRepair.Ours == "-Kenshi Ultimate Overhaul.mod", "repair: no edition block: needed, our ids end in -Kenshi Ultimate Overhaul.mod");
            for (int i = 0; i < cases.Length; i++)
            {
                TownRepair.Pending = !today[i];
                Check(cases[i].Read() == today[i], $"  the normal KUO, {cases[i].What}: pending {today[i]}, as today");
            }
            TownRepair.Use(new EditionFact { Name = "N", IdSuffix = "-N.mod", RepairTowns = true });
            Check(TownRepair.Needed && TownRepair.Ours == "-N.mod", "repair: an edition that needs it: needed, its own id suffix");
            for (int i = 0; i < cases.Length; i++)
            {
                TownRepair.Pending = !today[i];
                Check(cases[i].Read() == today[i], $"  {cases[i].What}: pending {today[i]}, as today");
            }
            bool threw = false;
            try { PoliticsSystem.OldSaves(null!, null!); } catch (NullReferenceException) { threw = true; }
            Check(threw, "  the envoys' flag fix runs");

            TownRepair.Pending = true;
            TownRepair.Use(new EditionFact { Name = "KUO: Standalone", IdSuffix = "-KUO Standalone.mod", RepairTowns = false });
            Check(!TownRepair.Needed && TownRepair.Ours == "-KUO Standalone.mod" && !TownRepair.Pending,
                "repair: an edition that doesn't need it: not needed, its own id suffix, nothing pending");
            Check(TownRepair.Install(new HarmonyLib.Harmony("kuo.check.repair")) == "not needed", "  not installed: status 'not needed'");
            for (int i = 0; i < cases.Length; i++)
            {
                TownRepair.Pending = false;
                Check(!cases[i].Read(), $"  {cases[i].What}: never pending");
            }
            threw = false;
            try { PoliticsSystem.OldSaves(null!, null!); } catch (NullReferenceException) { threw = true; }
            Check(!threw, "  the envoys' flag fix never runs");
            // (Task 1.9c) the tick runs the envoys' flag fix only through OldSaves: merging the normal KUO's tick, which calls Envoys.Step, must
            // not bring the direct call back (found by reading the compiled calls, as the tick needs a whole game)
            var calls = CallsIn(typeof(PoliticsSystem));
            Check(calls.Any(c => c.Callee == "PoliticsSystem.OldSaves" && c.Caller != "OldSaves")
                  && !calls.Any(c => c.Callee == "Envoys.Step" && c.Caller != "OldSaves"),
                "  PoliticsSystem calls Envoys.Step only from OldSaves, and its tick calls OldSaves");
        }
        finally
        {
            TownRepair.Use(ours, needed);
            saved.Position = 0;
            TownRepair.Read(saved);
            TownRepair.Pending = pending;
        }
        Check(TownRepair.Ours == ours && TownRepair.Needed == needed && TownRepair.Pending == pending, "  every static value put back");
        Shown();
    }

    /// <summary>The town repair's setting on the engine's own settings page (ModSettingsGroup, built as SettingsCheck builds it): shown while the repair
    /// is needed (the normal KUO), hidden in an edition without it, with 3.3.0's hint word for word. The static values changed here are put back.</summary>
    static void Shown()
    {
        const string hint33 = "In a save made before 2.1.2, a town that lost its shopkeepers, barmen or guards to the overhaul (or whose bar or house one of the "
            + "overhaul's people had taken) is made afresh the first time it loads. Off: such towns stay as the save has them.";
        var (ours, needed, pending) = (TownRepair.Ours, TownRepair.Needed, TownRepair.Pending);
        try
        {
            var ctor = typeof(Meitou.Modding.ModSettingsGroup).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
            var group = (Meitou.Modding.ModSettingsGroup?)ctor?.Invoke(["KuoCode", "Kenshi Ultimate Overhaul", new Options()]);
            var row = group?.Settings.FirstOrDefault(x => x.Key == nameof(Options.RepairTowns));
            Check(row is not null && row.Hint == hint33, $"settings: the town repair's row has 3.3.0's hint word for word: {row?.Hint}");
            Check(group is not null && group.Settings.All(x => x.Key != nameof(Options.RepairTownsShown)), "  the rule that shows it is not a setting of its own (nothing saved)");
            TownRepair.Use(null);
            bool normal = row?.Visible == true;
            TownRepair.Use(new EditionFact { Name = "KUO: Standalone", IdSuffix = "-KUO Standalone.mod", RepairTowns = false });
            bool alone = row?.Visible == true;
            TownRepair.Use(new EditionFact { Name = "N", IdSuffix = "-N.mod", RepairTowns = true });
            bool other = row?.Visible == true;
            Check(normal, "  shown for the normal KUO (no edition block)");
            Check(!alone, "  hidden in an edition that doesn't need the repair");
            Check(other, "  shown in an edition that needs it");
        }
        finally
        {
            TownRepair.Use(ours, needed);
            TownRepair.Pending = pending;
        }
        Check(TownRepair.Ours == ours && TownRepair.Needed == needed && TownRepair.Pending == pending, "  every static value put back");
    }

    /// <summary>(3.5.0) "Keep your career when you import" and "Armies at war are not wanted" with and without an edition block. Both rows show on
    /// every edition's page, on by default (the town repair's rule hides only its own row). The career an import brings is read from the sidecar of
    /// the code mod that runs, by its own id (meitou-mods/KuoCode.dat for the normal KUO, meitou-mods/KuoStandalone.dat for KUO Standalone): a save
    /// made with the other edition has no such file, so the career starts afresh, with no error. With the file, an edition's facts bring the same
    /// career as the normal KUO's. Every static value changed here is put back; the test files are made beside the check and deleted.</summary>
    static void Import()
    {
        var (ours, needed, pending) = (TownRepair.Ours, TownRepair.Needed, TownRepair.Pending);
        var alone = new EditionFact { Name = "KUO: Standalone", File = "KUO Standalone.mod", IdSuffix = "-KUO Standalone.mod", RepairTowns = false };
        try
        {
            var ctor = typeof(Meitou.Modding.ModSettingsGroup).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(string), typeof(object)]);
            var group = (Meitou.Modding.ModSettingsGroup?)ctor?.Invoke(["KuoCode", "Kenshi Ultimate Overhaul", new Options()]);
            var rows = new[] { nameof(Options.CareerImport), nameof(Options.WarNoBounties) }.Select(k => group?.Settings.FirstOrDefault(x => x.Key == k)).ToList();
            var o = new Options();
            Check(rows.All(r => r is not null) && o.CareerImport && o.WarNoBounties, "import: both 3.5.0 settings are on KUO's page, on by default");
            foreach (var (what, e) in new (string, EditionFact?)[] { ("the normal KUO (no edition block)", null), ("an edition without the town repair", alone),
                                                                      ("an edition with the town repair", alone with { RepairTowns = true }) })
            {
                TownRepair.Use(e);
                Check(rows.All(r => r?.Visible == true), $"  both shown for {what}");
            }
        }
        finally
        {
            TownRepair.Use(ours, needed);
            TownRepair.Pending = pending;
        }
        Check(TownRepair.Ours == ours && TownRepair.Needed == needed && TownRepair.Pending == pending, "  every static value put back");

        // a career made with the normal KUO's test facts, as the import reads it (PoliticsSystem.SidecarEntry, then TakeCareer)
        string[] sites = ["T", "E"];
        var normal = WarRulesCheck.Facts(chance: 0);
        var edition = KuoLivingWorld.Facts.From(normal.File with { Edition = alone });
        var o2 = new Options();
        var g = new FakeWar();
        var c = new Chronicle(normal, sites, () => o2);
        var (w, k) = PoliticsSystem.Wire(normal, c, () => o2);
        c.Step(g);
        k.Serve(g, "N1");
        k.Earn(g, "N1", 120, "for the check");
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, c, w, k);
        byte[] entry = ms.ToArray();
        static byte[] Sidecar(string name, byte[] data)
        {
            var s = new MemoryStream();
            using (var bw = new BinaryWriter(s, Encoding.UTF8, leaveOpen: true)) { bw.Write(0x444D544Du); bw.Write(1); bw.Write(1); bw.Write(name); bw.Write(data.Length); bw.Write(data); }
            return s.ToArray();
        }
        string dir = Path.Combine(AppContext.BaseDirectory, "import-edition-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "meitou-mods"));
            File.WriteAllBytes(Path.Combine(dir, "meitou-mods", "KuoCode.dat"), Sidecar(PoliticsSystem.SystemName, entry));
            bool quiet = true;
            byte[]? fromOther = null;
            string why = "";
            try { fromOther = PoliticsSystem.SidecarEntry(dir, "KuoStandalone", out why); }
            catch (Exception) { quiet = false; }
            Check(quiet && fromOther is null && why.Contains("without the overhaul", StringComparison.Ordinal),
                $"import: KUO Standalone (code id KuoStandalone) importing a save of the normal KUO (only KuoCode.dat): no career, no error ({why})");
            Check(PoliticsSystem.SidecarEntry(dir, "KuoCode", out why) is { } same && same.SequenceEqual(entry), "  the normal KUO reads its own KuoCode.dat");
            File.Move(Path.Combine(dir, "meitou-mods", "KuoCode.dat"), Path.Combine(dir, "meitou-mods", "KuoStandalone.dat"));
            Check(PoliticsSystem.SidecarEntry(dir, "KuoStandalone", out why) is { } own && own.SequenceEqual(entry) && PoliticsSystem.SidecarEntry(dir, "KuoCode", out _) is null,
                "  KUO Standalone reads its own KuoStandalone.dat, and the normal KUO finds nothing in a KUO Standalone save");
        }
        finally { Directory.Delete(dir, recursive: true); }
        Check(!Directory.Exists(dir), "  the test files are gone");

        foreach (var (what, facts) in new[] { ("no edition block", normal), ("an edition block", edition) })
        {
            var o3 = new Options();
            var c3 = new Chronicle(facts, sites, () => o3);
            var (_, k3) = PoliticsSystem.Wire(facts, c3, () => o3);
            var g3 = new FakeWar();
            string note = PoliticsSystem.TakeCareer(facts, sites, k3, g3, entry, o3, out var lines);
            Check(k3.Served == "N1" && k3.Merit.GetValueOrDefault("N1") == k.Merit.GetValueOrDefault("N1") && k3.RankIn("N1") == k.RankIn("N1") && lines.Count > 0,
                $"import with {what}: the career comes (N1, {k3.Merit.GetValueOrDefault("N1")} merit, rank {k3.RankIn("N1")}; {note})");
            var off = new Options { CareerImport = false };
            var c4 = new Chronicle(facts, sites, () => off);
            var (_, k4) = PoliticsSystem.Wire(facts, c4, () => off);
            note = PoliticsSystem.TakeCareer(facts, sites, k4, new FakeWar(), entry, off, out lines);
            Check(k4.Served == "" && lines.Count == 0 && note.Contains("setting", StringComparison.Ordinal), $"  {what}, the setting off: the career starts afresh ({note})");
        }
    }
}
