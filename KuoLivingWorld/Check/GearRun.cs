using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace KuoLivingWorldCheck;

/// <summary>
/// (KUO 3.13.5, a player: "can I choose the race and gear of my conquered towns' guards and of my armies?") The My Faction race and gear choices,
/// headless, with the edition's code mod loaded the way the game loads it (its data phase on the data as it is read, then its start):
///  1. the data phase made one gear template per gear choice, each a copy of its soldier with the faction's colour record and no prosthetics;
///  2. a founded power with chosen race and gear: looks rolled through the game's own look source for the faction's fighters and civilians, as a
///     town makes them (town gear) and as an army makes them (army gear): race, armour from the template's lists, armour dyed with the faction's
///     colour record, the person's own record kept; a civilian keeps their own gear; another faction's people and unique people are untouched;
///  3. the same with "as they come" and "their own": nothing changes (the look equals the engine's own roll);
///  4. a real platoon of the faction made in the world (a mod platoon, realised near the player): its people have the chosen race and army gear.
/// Nothing is written but the console.
/// </summary>
static class GearRun
{
    static World? s_current;
    static int fails;
    static void Check(bool ok, string what) { if (!ok) fails++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")}      {what}"); }

    internal static int Run(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("gear <order.json> <save folder>"); return 2; }
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        string save = Path.GetFullPath(args[1]);
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        if (order.TryGetProperty("mods", out var extra))
            lo.Entries.AddRange(extra.EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        string kuoPath = Path.GetFullPath(kuo.GetProperty("path").GetString()!);
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, kuoPath));
        var folder = Path.GetDirectoryName(kuoPath)!;
        var mod = new ModInfo(Path.GetFileName(folder), kuoPath, ModSource.Local);

        // the data phase as the game runs it (ModDataPhase): the mods' code loads while the data is read, their EditData edits it
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare([mod]); host.EditData(d, new HashSet<string>(StringComparer.Ordinal) { mod.Name }); });
        if (host is null) { Console.Error.WriteLine("no data phase ran"); return 1; }
        var setup = Determinism.SetupFrom(install, lo, db);
        host.Start(new ModHostOptions([mod], setup.Db, setup.Data, () => s_current));
        foreach (var notice in host.Notices) Console.WriteLine($"mods      {notice}");
        if (host.Mods.Count == 0) { Console.Error.WriteLine("the code mod did not load"); return 1; }

        // the faction's types from the mod's own assembly (KuoMyFaction.dll, or KuoStandalone.dll that compiles the same source)
        var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetType("KuoMyFaction.Loadouts") != null);
        if (asm is null) { Console.Error.WriteLine("the My Faction part with Loadouts is not loaded"); return 1; }
        var ids = asm.GetType("KuoMyFaction.Ids")!;
        string F(string n) => (string)ids.GetField(n)!.GetValue(null)!;
        string faction = F("Faction"), scheme = F("ColourScheme");
        var loadouts = asm.GetType("KuoMyFaction.Loadouts")!;
        var gearList = ((Array)loadouts.GetField("Gear")!.GetValue(null)!).Cast<object>().Select(t => ((string, string))t).ToArray();
        var raceList = ((Array)loadouts.GetField("Races")!.GetValue(null)!).Cast<object>().Select(t => ((string, string[]))t).ToArray();
        string Template(int i) => (string)loadouts.GetMethod("TemplateId")!.Invoke(null, [i])!;
        Console.WriteLine($"case      {mod.Name}: faction {faction}, {gearList.Length - 1} gear choices, {raceList.Length - 1} race choices");

        // 1. the templates
        for (int i = 1; i < gearList.Length; i++)
        {
            var t = db.Find(Template(i)); var src = db.Find(gearList[i].Item2);
            Check(t is { Type: FcsRecordType.Character } && t.FirstTarget("color") == scheme && t.ReferenceCount("robot limbs") == 0 && !t.GetBool("unique")
                  && src != null && t.ReferenceCount("clothing") == src.ReferenceCount("clothing") && t.ReferenceCount("weapons") == src.ReferenceCount("weapons"),
                $"gear template {gearList[i].Item1} ({Template(i)}): a copy of {gearList[i].Item2}, coloured by the faction, no prosthetics");
        }

        // a world from the save, so KUO's facts are in place and the power can be founded
        var (world, _) = Open(setup, host, SaveGame.Load(SaveFolder.Open(save)));
        var choicesT = asm.GetType("KuoMyFaction.FactionChoices")!;
        var factionT = asm.GetType("KuoMyFaction.Faction")!;
        var injector = asm.GetType("KuoMyFaction.Injector")!;
        Check((bool)injector.GetField("Ready")!.GetValue(null)!, "the player's power is in KUO's facts");
        void Commit(int race, int townGear, int armyGear, bool founded = true)
        {
            var c = Activator.CreateInstance(choicesT)!;
            choicesT.GetProperty("Founded")!.SetValue(c, founded); choicesT.GetProperty("CustomName")!.SetValue(c, "Gear Test Banner");
            choicesT.GetProperty("Race")!.SetValue(c, race); choicesT.GetProperty("TownGear")!.SetValue(c, townGear); choicesT.GetProperty("ArmyGear")!.SetValue(c, armyGear);
            factionT.GetField("Committed")!.SetValue(null, c);
            injector.GetMethod("ApplyChoices")!.Invoke(null, [c]);
        }

        var pop = world.SystemOf<PopulationSystem>()!;
        var data = setup.Data;
        var looks = data.Appearances!;
        var customize = loadouts.GetMethod("Customize")!;
        int fIndex = data.FactionIndex(faction);
        // the faction's own people: the soldiers and townsfolk its generated squads are made of
        var templates = db.Records.Values.Where(r => r.Type == FcsRecordType.SquadTemplate && r.FirstTarget("faction") == faction).ToList();
        var members = templates.SelectMany(t => t.GetReferences("squad").Concat(t.GetReferences("squad2")).Select(m => (t, m.TargetStringId)))
            .Select(x => (Template: x.t.StringId, Record: db.Find(x.TargetStringId)))
            .Where(x => x.Record is { Type: FcsRecordType.Character } && !x.Record.GetBool("unique")).DistinctBy(x => x.Record!.StringId).ToList();
        int Cls(GameRecord r) => r.GetInt("NPC class", 2);
        var townSet = (HashSet<string>)loadouts.GetMethod("TownTemplates", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [db])!;
        // the faction's war campaign and the templates its armies march with: they must not count as a town's own people
        var campaign = db.Find(F("Campaign"));
        var campSquads = campaign == null ? [] : campaign.ReferenceLists.SelectMany(l => campaign.GetReferences(l)).Select(r => db.Find(r.TargetStringId))
            .Where(r => r is { Type: FcsRecordType.SquadTemplate }).Select(r => r!.StringId).Distinct().ToList();
        Console.WriteLine($"campaign  {campaign?.Name ?? "none"}: {campSquads.Count} squad templates, {campSquads.Count(townSet.Contains)} of them also a town's own people");
        Check(campSquads.Count == 0 || campSquads.Any(t => !townSet.Contains(t)), "the faction's armies march with templates that are not a town's own people (army gear)");
        var fighters = members.Where(x => Cls(x.Record!) is 1 or 2 && townSet.Contains(x.Template)).Take(12).ToList();
        var civilians = members.Where(x => Cls(x.Record!) is 3 or 4).Take(4).ToList();
        Console.WriteLine($"people    {templates.Count} squad templates of the faction; {fighters.Count} fighter and {civilians.Count} civilian records looked at");
        Check(fighters.Count > 0, "the faction has fighters to look at");

        // a look rolled exactly as PopulationSystem.CreateLook does: the customizers (here ours alone), then the look source
        CharacterAppearance? Roll(string record, string? template, string? fid, int site, int seed)
        {
            var ctx = new SpawnContext(record, template, fid, fid == null ? -1 : data.FactionIndex(fid), site, false, false, seed);
            var opts = (SpawnOptions?)customize.Invoke(null, [ctx, SpawnOptions.Default]);
            return opts is { HasLookOverrides: true } ? looks.Create(record, fid, seed, template, opts) : looks.Create(record, fid, seed, template);
        }
        string Armour(CharacterAppearance? a) => a?.Loadout is { } l ? string.Join(",", l.Clothing.Select(c => c.Record.StringId).OrderBy(s => s)) : "";
        bool FromList(CharacterAppearance? a, GameRecord gear) {
            var allowed = gear.GetReferences("clothing").Select(r => r.TargetStringId).ToHashSet();
            return a?.Loadout is { } l && l.Clothing.Count > 0 && l.Clothing.All(c => allowed.Contains(c.Record.StringId));
        }
        // dyed with the faction's colour record, except a piece with a colour of its own (the engine keeps an item's own colour: ColourOf)
        bool Dyed(CharacterAppearance? a) => a?.Loadout is { } l && l.Clothing.Where(c => c.Colour != null)
            .All(c => c.Colour!.StringId == scheme || Meitou.Data.Gameplay.ItemColours.Of(db, c.Record) is { } own && own.StringId == c.Colour.StringId);

        // 2. chosen race and gear: Shek (4), samurai in towns (3), paladins in the field (5)
        Commit(4, 3, 5);
        var shek = "5276-chareditor.mod";
        var samurai = db.Find(Template(3))!; var paladin = db.Find(Template(5))!;
        int seed = 9100;
        foreach (var (tmpl, rec) in fighters)
        {
            var own = looks.Create(rec!.StringId, faction, seed, tmpl);
            var town = Roll(rec.StringId, tmpl, faction, 5, seed);
            var army = Roll(rec.StringId, campSquads.FirstOrDefault(t => !townSet.Contains(t)) ?? "no-such-template", faction, 5, seed + 1);   // a platoon homed at a town
            Check(town?.Race.StringId == shek && army?.Race.StringId == shek, $"{rec.Name}: Shek in town and army");
            Check(FromList(town, samurai) && FromList(army, paladin), $"{rec.Name}: samurai armour in town [{Armour(town)}], paladin armour in the army [{Armour(army)}]");
            Check(Dyed(town) && Dyed(army), $"{rec.Name}: dyed armour wears the faction's colours");
            seed += 7;
            _ = own;
        }
        foreach (var (tmpl, rec) in civilians)
        {
            var own = looks.Create(rec!.StringId, faction, seed, tmpl, new SpawnOptions { RaceOverrides = [new RaceWeight(shek)] });
            var town = Roll(rec.StringId, tmpl, faction, 5, seed);
            Check(town?.Race.StringId == shek && Armour(town) == Armour(own), $"{rec.Name} (civilian): Shek, keeps their own clothes [{Armour(town)}]");
            seed += 7;
        }
        // another faction's soldier and a unique person stay as the engine rolls them
        var other = db.Find("54290-rebirth.mod")!;
        Check(Armour(Roll(other.StringId, null, "204-gamedata.base", 5, 777)) == Armour(looks.Create(other.StringId, "204-gamedata.base", 777, null)), "another faction's samurai is untouched");
        var unique = members.Select(x => x.Record).FirstOrDefault(r => r!.GetBool("unique")) ?? db.Records.Values.FirstOrDefault(r => r.Type == FcsRecordType.Character && r.GetBool("unique"));
        if (unique != null) Check(Roll(unique.StringId, null, faction, 5, 778) is var u && u?.Race.StringId == looks.Create(unique.StringId, faction, 778, null)?.Race.StringId, $"unique {unique.Name} keeps their race");

        // 3. keep race, keep town gear, paladins in the army: town looks are the engine's own; army fighters keep their own race and sex
        Commit(0, 0, 5);
        foreach (var (tmpl, rec) in fighters.Take(6))
        {
            var own = looks.Create(rec!.StringId, faction, seed, tmpl);
            var town = Roll(rec.StringId, tmpl, faction, 5, seed);
            var army = Roll(rec.StringId, null, faction, -1, seed);
            var own0 = looks.Create(rec.StringId, faction, seed, null);
            Check(Armour(town) == Armour(own) && town?.Race.StringId == own?.Race.StringId, $"{rec.Name}: 'as they come' and 'their own' in town = the engine's own look");
            Check(army?.Race.StringId == own0?.Race.StringId && army?.Female == own0?.Female && FromList(army, paladin), $"{rec.Name}: army keeps race {own0?.Race.Name} and sex, wears paladin armour");
            seed += 7;
        }
        // an unfounded power changes no one
        Commit(4, 3, 5, founded: false);
        var f0 = fighters[0];
        Check(Armour(Roll(f0.Record!.StringId, f0.Template, faction, 5, 4242)) == Armour(looks.Create(f0.Record.StringId, faction, 4242, f0.Template)), "an unfounded power changes no one");

        // 4. a real platoon of the faction, made in the world near the player and realised there: Shek in crab armour (a gear no squad of the
        // faction has of its own, so a pass proves the swap)
        Commit(4, 3, 8);
        var crab = db.Find(Template(8))!;
        var army0 = campSquads.Concat(templates.Select(t => t.StringId)).Where(t => !townSet.Contains(t))
            .FirstOrDefault(t => db.Find(t)!.GetReferences("squad").Any(m => db.Find(m.TargetStringId) is { } r && Cls(r) is 1 or 2));
        var player = Enumerable.Range(0, world.Characters.HighWater).Where(i => world.Characters.Next[i].Alive && world.Characters.Cold(i) is { IsPlayer: true })
            .Select(i => world.Characters.Previous[i].Position).FirstOrDefault();
        int home = data.Sites.Select((s, i) => (s, i)).OrderBy(x => Vector2.Distance(new(x.s.Position.X, x.s.Position.Z), new(player.X, player.Z))).First().i;
        int before = world.Characters.HighWater;
        int platoon = army0 == null ? -1 : pop.SpawnPlatoon(world, fIndex, army0, home, new Vector2(player.X, player.Z), 30, 60);
        Check(platoon >= 0, $"a platoon of {db.Find(army0 ?? "")?.Name} made near the player (id {platoon})");
        for (int k = 0; k < 600 && platoon >= 0 && world.Platoons.Find(platoon) is { SquadId: < 0 }; k++) world.RunTick();
        for (int k = 0; k < 30; k++) world.RunTick();
        var made = Enumerable.Range(before, Math.Max(0, world.Characters.HighWater - before))
            .Where(i => world.Characters.Next[i].Alive && world.Characters.Cold(i) is { } c && c.Faction == fIndex).Select(i => world.Characters.Cold(i)!).ToList();
        Console.WriteLine($"platoon   {made.Count} people of the faction made");
        Check(made.Count > 0, "the platoon's people were made");
        foreach (var c in made.Take(8))
        {
            var rec = db.Find(c.RecordId)!;
            bool fighter = Cls(rec) is 1 or 2;
            var worn = c.Inventory!.Items.Where(i => i.Type == FcsRecordType.Armour && i.Section != "main").ToList();
            var allowed = crab.GetReferences("clothing").Select(r => r.TargetStringId).ToHashSet();
            Check(c.Race?.StringId == shek, $"{c.Name} ({rec.Name}): Shek");
            if (fighter) Check(worn.Count > 0 && worn.All(i => allowed.Contains(i.Record)) && worn.Where(i => i.ColourId.Length > 0).All(i => i.ColourId == scheme || Meitou.Data.Gameplay.ItemColours.Of(db, db.Find(i.Record))?.StringId == i.ColourId),
                $"{c.Name}: wears crab raider armour in the faction's colours [{string.Join(",", worn.Select(i => db.Find(i.Record)?.Name))}]");
        }
        world.Dispose();

        Console.WriteLine(fails == 0 ? "PASS      race and gear choices" : $"FAIL      {fails} checks failed");
        return fails == 0 ? 0 : 1;
    }

    static (World World, LoadedSave Loaded) Open(Determinism.Setup setup, ModHost mods, SaveGame save)
    {
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        {
            SynchronousPaths = true, Extensions = mods.Simulation, Population = new PopulationSettings { Background = false },
        }).Systems;
        var settings = new WorldSettings { Seed = 1, Threads = 2, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 };
        var world = new World(settings, setup.Walk, systems);
        s_current = world;
        setup.Data.Relations.Reset();
        var loaded = SaveLoader.Load(world, save, setup.Data, new SaveLoadOptions { Appearances = setup.Data.Appearances });
        mods.RestoreSaveData(world, save.ModData);
        for (int k = 0; k < 3; k++) world.RunTick();   // KUO and My Faction restore on their first ticks
        Console.WriteLine($"world     loaded at day {Math.Floor(world.GameHours / 24)}, {world.Characters.Count} characters");
        return (world, loaded);
    }
}
