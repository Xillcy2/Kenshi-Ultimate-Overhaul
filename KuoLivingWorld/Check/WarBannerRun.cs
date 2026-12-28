using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>warbanners &lt;order.json&gt; [--share n] (3.21.0): KUO and the banner mod as they ship, in a real new game. Starts one army of every warring
/// faction, walks to its squads, counts who wears a banner and whose; then leaves until they unload, comes back and counts again.</summary>
static class WarBannerRun
{
    static World? s_current;
    internal static int Run(string[] args)
    {
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        int share = Array.IndexOf(args, "--share") is >= 0 and var at0 ? int.Parse(args[at0 + 1]) : 35;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        LoadOrderEntry Entry(JsonElement m) => new(m.GetProperty("name").GetString()!, Path.GetFullPath(m.GetProperty("path").GetString()!));
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(Entry));
        lo.Entries.Add(Entry(order.GetProperty("kuo")));
        ModInfo Info(string p) => new(Path.GetFileNameWithoutExtension(p), p, ModSource.Local);
        ModInfo[] mods = [.. order.GetProperty("mods").EnumerateArray().Append(order.GetProperty("kuo")).Select(m => Path.GetFullPath(m.GetProperty("path").GetString()!))
            .Where(p => File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "meitou.json"))).Select(Info)];
        Console.WriteLine("code mods  " + string.Join(", ", mods.Select(m => m.Name)));
        ModHost? host = null;
        var db = GameDatabase.Load(lo, d => { host = ModHost.Prepare(mods); host.EditData(d, mods.Select(m => m.Name).ToHashSet(StringComparer.Ordinal)); });
        var setup = Determinism.SetupFrom(install, lo, db);
        host!.Start(new ModHostOptions(mods, setup.Db, setup.Data, () => s_current));
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions
        { SynchronousPaths = true, Extensions = host.Simulation, Population = new PopulationSettings { Background = false } }).Systems;
        using var w = new World(new WorldSettings { Seed = 1, Threads = 4, MinPartitionSize = 32, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
        s_current = w;
        var data = setup.Data;
        data.Relations.Reset();
        NewGame.Begin(w, setup.Db);
        for (int i = 0; i < 3; i++) w.RunTick();
        var you = JailRun.Player(w);
        int fails = 0;
        void Line(bool ok, string what) { if (!ok) fails++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); }
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var asm = w.Systems.First(x => x.GetType().FullName == "KuoLivingWorld.PoliticsSystem").GetType().Assembly;
        var optT = asm.GetType("KuoLivingWorld.Options")!;
        var live = optT.GetField("Live", Any)!.GetValue(null)!;
        optT.GetProperty("WarBannerShare")!.SetValue(live, share);
        optT.GetProperty("Wars")!.SetValue(live, false);      // no wars of its own meanwhile
        w.RunTick();
        var of = (IReadOnlyDictionary<string, string>)asm.GetType("KuoLivingWorld.WarBanners")!.GetField("Of", Any)!.GetValue(null)!;
        foreach (var (f, b) in of) if (db.Find(b) is null || db.Find(f) is null) Line(false, $"{f} -> {b}: both in the data");
        var pop = w.Systems.OfType<PopulationSystem>().Single();
        var start = AccessTools.Method(typeof(PopulationSystem), "Start", [typeof(World), typeof(WarManager), typeof(CampaignData), typeof(CampaignTown), typeof(CampaignTown), typeof(double)]);
        var campaigns = (IReadOnlySet<string>)asm.GetType("KuoLivingWorld.WarHold")!.GetField("Campaigns", Any)!.GetValue(null)!;
        void Go(Vector2 to)
        {
            var g = new Vector3(to.X, setup.Walk.GroundHeight(to.X, to.Y), to.Y);
            w.Commands.Enqueue(new DebugTeleport(you, g) { Tick = w.Tick });
            w.Commands.Enqueue(new FocusCommand(g) { Tick = w.Tick });
        }
        (int People, int Banners, string Which) Count(IEnumerable<int> platoons)
        {
            int people = 0; var worn = new List<string>();
            foreach (int id in platoons)
                if (w.Platoons.Find(id) is { State: PlatoonState.Loaded } p && w.Squads.Find(p.SquadId) is { } q)
                    foreach (var m in q.Members)
                        if (w.Characters.TryResolveNext(m, out int s) && w.Characters.Cold(s) is { Inventory: { } bag } who && db.Find(who.RecordId)?.Type == Meitou.Data.Fcs.FcsRecordType.Character)
                        { people++; worn.AddRange(bag.Items.Where(i => i.Section == "banner").Select(i => i.Record)); }
            return (people, worn.Count, string.Join(", ", worn.GroupBy(x => x).Select(x => $"{x.Count()} x {db.Find(x.Key)?.Name}")));
        }
        // --towns A|B: a siege of KUO's own book at the walls of each: the first is loaded before the siege stands there, the others are met during it
        void Towns(string[] names)
        {
            optT.GetProperty("Wars")!.SetValue(live, true);
            var politics = w.Systems.First(x => x.GetType().FullName == "KuoLivingWorld.PoliticsSystem");
            var war = politics.GetType().GetField("War", Any)!.GetValue(politics)!;
            var book = (System.Collections.IList)war.GetType().GetField("assaults", Any)!.GetValue(war)!;
            var asT = asm.GetType("KuoLivingWorld.Assault")!;
            var wb = asm.GetType("KuoLivingWorld.WarBanners")!;
            int turn = 0;
            foreach (var town in names)
            {
                var site = data.Sites.First(s => s.Record.Name == town);
                int holder = data.SiteFactions[site.Index];
                string id = data.Factions[holder].Id, want = of.GetValueOrDefault(id, "");
                List<(Squad Q, CharacterCold Who, bool Armed, bool Banner)> People() =>
                    [.. w.Squads.All.Where(q => q.Town == site.Index && q.TownOwn).SelectMany(q => q.Members.Select(m => (q, m)))
                        .Where(x => w.Characters.TryResolveNext(x.m, out int s) && w.Characters.Cold(s) is { Inventory: not null } c && db.Find(c.RecordId)?.Type == Meitou.Data.Fcs.FcsRecordType.Character)
                        .Select(x => { w.Characters.TryResolveNext(x.m, out int s); var c = w.Characters.Cold(s)!;
                            return (x.q, c, c.Inventory!.Items.Any(i => i.Type is Meitou.Data.Fcs.FcsRecordType.Weapon or Meitou.Data.Fcs.FcsRecordType.Crossbow && i.Section is "hip" or "back"), c.Inventory.Items.Any(i => i.Section == "banner")); })];
                bool Ours((Squad Q, CharacterCold Who, bool Armed, bool Banner) x) => x.Armed && x.Q.Shop is null && x.Q.Faction == holder && x.Who.SlaveState == 0;
                void Visit() { Go(new Vector2(site.Position.X, site.Position.Z)); JailRun.Until(w, 1, () => pop.StatusOf(site.Index) == SiteStatus.Loaded); for (int i = 0; i < 200; i++) w.RunTick(); }
                void Leave() { Go(new Vector2(site.Position.X + 60000, site.Position.Z)); JailRun.Until(w, 1, () => pop.StatusOf(site.Index) == SiteStatus.Unloaded); }
                if (pop.StatusOf(site.Index) != SiteStatus.Unloaded) Leave();
                int before = 0;
                bool first = turn == 0, again = turn == 2; turn++;
                if (again) { Visit(); Leave(); }        // its people are stored, and come back after the siege stands
                if (first) { Visit(); before = People().Count(x => x.Banner); Line(before == 0, $"{town}: no siege, {People().Count} people, {before} banners"); }
                // the besieger: any warring faction hostile to the holder that can raise an army
                CampaignInstance? inst = null; string raised = "", foe = "";
                foreach (var campaign in campaigns.OrderBy(x => x, StringComparer.Ordinal))
                {
                    int f = Enumerable.Range(0, data.Factions.Count).FirstOrDefault(i => data.FactionRecord(i).Campaigns.Any(x => x.Id == campaign), -1);
                    if (f < 0 || f == holder || pop.CampaignOf(campaign) is not { } c) continue;
                    if (start.Invoke(pop, [w, pop.Wars[f], c with { NumForces = 30 }, CampaignTown.OfSite(site.Index), CampaignTown.None, w.GameHours])?.ToString() != "Started") continue;
                    inst = pop.Wars[f].Actives.Last(i => i.CampaignId == campaign); (raised, foe) = (campaign, data.Factions[f].Id); break;
                }
                if (inst is null) { Line(false, $"{town}: no besieger could be raised"); continue; }
                var a = Activator.CreateInstance(asT, true)!;
                void Set(string n, object v) => asT.GetField(n, Any)!.SetValue(a, v);
                Set("Faction", foe); Set("Campaign", raised); Set("Id", inst.Id); Set("Town", site.Record.Id); Set("StartHours", w.GameHours); Set("AtTarget", w.GameHours); Set("Met", true);
                book.Add(a);
                for (int i = 0; i < 150; i++) w.RunTick();
                if (!first) Visit();
                Line(book.Contains(a), $"  the siege stands ({data.Factions[inst.Faction].Name})");
                var seen = People(); var ours = seen.Where(Ours).ToList();
                int banners = seen.Count(x => x.Banner), squads = ours.Select(x => x.Q.Id).Distinct().Count();
                int least = (int)Math.Ceiling(ours.Count * share / 100.0), most = least;
                Line(want == "" ? banners == 0 : ours.Count > 0 && banners >= least && banners <= most, $"{town} ({data.Factions[holder].Name}, {(first ? "loaded before the siege" : again ? "visited before, left, met again during it" : "met during it")}): {seen.Count} people, {ours.Count} armed in {squads} squads, {banners} banners");
                Line(seen.All(x => !x.Banner || Ours(x)) && seen.SelectMany(x => x.Who.Inventory!.Items.Where(i => i.Section == "banner")).All(i => i.Record == want), "  only its own armed people, only its own banner");
                foreach (var g in seen.Where(x => x.Banner).GroupBy(x => db.Find(x.Who.RecordId)?.Name).OrderByDescending(g => g.Count()).Take(8)) Console.WriteLine($"info    {g.Count()} x {g.Key}");
                if (banners > 0)
                {
                    // looted: gone for good, also over a save's block
                    var robbed = seen.Where(x => x.Banner).Take(3).ToList();
                    foreach (var x in robbed) x.Who.Inventory!.Items.RemoveAll(i => i.Section == "banner");
                    var ms = new MemoryStream(); wb.GetMethod("Write", Any)!.Invoke(null, [ms]); wb.GetMethod("Reset", Any)!.Invoke(null, null); ms.Position = 0; wb.GetMethod("Read", Any)!.Invoke(null, [ms]);
                    for (int i = 0; i < 30; i++) w.RunTick();
                    int left = People().Count(x => x.Banner);
                    Line(left == banners - robbed.Count, $"  {robbed.Count} looted, the mark saved and read ({ms.Length} bytes): {left} banners");
                    var bearers = People().Where(x => x.Banner).Select(x => (x.Q.TemplateId, x.Who, HP: x.Who.Medical)).ToList();
                    Leave();
                    bool Has(CharacterCold c) => c.Inventory?.Items.Any(i => i.Section == "banner") == true;
                    HashSet<CharacterCold> InWorld() => [.. Enumerable.Range(0, w.Characters.HighWater).Where(i => w.Characters.Next[i].Alive).Select(i => w.Characters.Cold(i)).OfType<CharacterCold>()];
                    HashSet<CharacterCold> Stored() => [.. w.Platoons.All.Where(p => p.Stored is not null).SelectMany(p => p.Stored!.Members.Select(m => m.Cold))];
                    string Fate(CharacterCold c, HashSet<CharacterCold> iw, HashSet<CharacterCold> st) => (iw.Contains(c) ? "in the world" : st.Contains(c) ? "stored" : "gone from the game") + (Has(c) ? ", banner kept" : ", banner lost") + (c.Medical is { Dead: true } ? ", dead" : "");
                    void Fates(string when) { var (iw, st) = (InWorld(), Stored()); foreach (var g in bearers.GroupBy(b => Fate(b.Who, iw, st))) Console.WriteLine($"info    {when}: {g.Count()} bearers {g.Key} [{string.Join(", ", g.GroupBy(b => db.Find(b.TemplateId)?.Name).OrderByDescending(x => x.Count()).Take(4).Select(x => $"{x.Count()} {x.Key}"))}]"); }
                    Fates("away");
                    Visit();
                    Fates("back");
                    int back = People().Count(x => x.Banner);
                    int armed = People().Count(Ours); var alive = InWorld(); int still = bearers.Count(b => alive.Contains(b.Who));
                    Line(armed > 0 && still > bearers.Count / 2 && bearers.All(b => !alive.Contains(b.Who) || Has(b.Who)) && back >= still, $"  away and back: {back} banners among {armed} armed; all {still} bearers the game kept still have theirs, it replaced {bearers.Count - still}");
                }
                book.Remove(a); inst.Phase = 2;
                for (int i = 0; i < 3; i++) w.RunTick();
            }
        }
        // --only A|B: these factions alone, so the parts can run side by side
        string[] only = Array.IndexOf(args, "--only") is >= 0 and var at1 ? args[at1 + 1].Replace('_', ' ').Split('|') : [];
        int target = data.Sites.First(s => s.Record.Name == "Squin").Index;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var campaign in campaigns.OrderBy(x => x, StringComparer.Ordinal))
        {
            int f = Enumerable.Range(0, data.Factions.Count).FirstOrDefault(i => data.FactionRecord(i).Campaigns.Any(x => x.Id == campaign), -1);
            if (f < 0 || pop.CampaignOf(campaign) is not { } c) { Console.WriteLine($"info  {campaign}: not in this game"); continue; }
            string name = data.Factions[f].Name, id = data.Factions[f].Id;
            if (Array.IndexOf(args, "--towns") >= 0) break;
            if (only.Length > 0 && !only.Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase))) continue;
            var m = pop.Wars[f];
            string r = start.Invoke(pop, [w, m, c with { NumForces = 40 }, CampaignTown.OfSite(target), CampaignTown.None, w.GameHours])?.ToString() ?? "?";
            if (r == "NoHome")
            {   // no town of its own in a new game: raised from Squin instead, against Admag
                int other = data.Sites.First(s => s.Record.Name == "Admag").Index;
                r = start.Invoke(pop, [w, m, c with { NumForces = 40 }, CampaignTown.OfSite(other), CampaignTown.OfSite(target), w.GameHours])?.ToString() ?? "?";
            }
            foreach (int fewer in new[] { 10, 3, 1 })
                if (r == "Weak")
                {
                    int other = data.Sites.First(s => s.Record.Name == "Admag").Index;
                    r = start.Invoke(pop, [w, m, c with { NumForces = fewer }, CampaignTown.OfSite(other), CampaignTown.OfSite(target), w.GameHours])?.ToString() ?? "?";
                }
            var inst = m.Actives.LastOrDefault(i => i.CampaignId == campaign);
            if (r != "Started" || inst is null) { Console.WriteLine($"info  {name}: no army raised here ({r})"); continue; }
            var ids = inst.Platoons.ToList();
            Go(w.Platoons.Find(ids[0])!.Position);
            JailRun.Until(w, 0.5, () => ids.All(i => w.Platoons.Find(i) is null or { State: PlatoonState.Loaded }));
            for (int i = 0; i < 6; i++) w.RunTick();      // a squad made this tick is readable from the next
            var one = Count(ids);
            if (one.People == 0)
                foreach (int i in ids.Take(2))
                { var p = w.Platoons.Find(i)!; var q = w.Squads.Find(p.SquadId); Console.WriteLine($"info  platoon {i} {p.State} squad {p.SquadId} members {q?.Members.Count} resolved {q?.Members.Count(m => w.Characters.TryResolveNext(m, out _))} cold {q?.Members.Count(m => w.Characters.Cold(m.Slot) is not null)} bags {q?.Members.Count(m => w.Characters.Cold(m.Slot)?.Inventory is not null)}"); }
            int loaded = ids.Count(i => w.Platoons.Find(i) is { State: PlatoonState.Loaded });
            // whoever has none although everyone should: animals and slaves only
            if (share == 100)
                foreach (var g in ids.Select(i => w.Squads.Find(w.Platoons.Find(i)?.SquadId ?? -1)).Where(q => q is not null).SelectMany(q => q!.Members)
                    .Select(x => w.Characters.Cold(x.Slot)).Where(x => x is not null && x.Inventory?.Items.Any(i => i.Section == "banner") != true)
                    .GroupBy(x => $"{db.Find(x!.RecordId)?.Type} {db.Find(x.RecordId)?.Name}, race {x.Race?.Name}, slave state {x.SlaveState}"))
                    Console.WriteLine($"info    without: {g.Count()} x {g.Key}");
            if (share > 0 && one.Banners <= loaded && of.ContainsKey(id))
            {
                Console.WriteLine($"info    failed flag {asm.GetType("KuoLivingWorld.WarBanners")!.GetField("s_failed", Any)!.GetValue(null)}, share now {optT.GetProperty("WarBannerShare")!.GetValue(optT.GetProperty("Snapshot", Any)?.GetValue(null) ?? optT.GetField("Snapshot", Any)!.GetValue(null))}, hour {w.GameHours:0.0}, phase {inst.Phase}");
                foreach (int i in ids) { var p = w.Platoons.Find(i)!; var q = w.Squads.Find(p.SquadId); Console.WriteLine($"info    platoon {i} campaign {p.Campaign?.CampaignId ?? "none"} town {q?.Town} own {q?.TownOwn} restored {q?.Restored} origin {p.Origin} key {p.Key} squad faction {(q is null ? "-" : data.Factions[q.Faction].Name)} members {q?.Members.Count}"); }
            }
            string want = of.GetValueOrDefault(id, "");
            bool own = id == "9001001-KuoMyFaction.mod";
            int least = share == 0 ? 0 : (int)Math.Ceiling(one.People * share / 100.0 * 0.9), most = share == 0 ? loaded : (int)Math.Ceiling(one.People * share / 100.0) + loaded;
            bool none = want == "" && !own;
            Line(one.People > 0 && (none ? one.Banners == 0 : one.Banners >= least && one.Banners <= most), $"{name}: {one.People} people in {loaded} of {ids.Count} squads, {one.Banners} banners ({one.Which})");
            if (!none && one.Banners > 0)
            {
                var spot = w.Platoons.Find(ids[0])?.Position ?? default;
                Go(spot + new Vector2(60000, 0));
                JailRun.Until(w, 0.5, () => ids.All(i => w.Platoons.Find(i) is null or { State: PlatoonState.Unloaded }));
                int gone = ids.Count(i => w.Platoons.Find(i) is { State: PlatoonState.Unloaded });
                Go(w.Platoons.Find(ids[0])?.Position ?? spot);
                JailRun.Until(w, 0.5, () => ids.All(i => w.Platoons.Find(i) is null or { State: PlatoonState.Loaded }));
                for (int i = 0; i < 6; i++) w.RunTick();
                var two = Count(ids);
                Line(gone > 0 && two.Banners == one.Banners, $"  away ({gone} squads unloaded) and back: {two.People} people, {two.Banners} banners");
            }
            inst.Phase = 2;
        }
        if (Array.IndexOf(args, "--towns") is >= 0 and var at2) Towns(args[at2 + 1].Replace('_', ' ').Split('|'));
        Console.WriteLine($"info  {clock.Elapsed.TotalSeconds:0} s");
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  warbanners share {share}: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
