using System.Collections;
using System.Reflection;
using Meitou.Modding;

namespace KuoMyFaction;

/// <summary>Adds the player's power to KUO's facts, as one more ordinary nation: a faction, the towns it can hold (<see cref="Targets"/>), the war host,
/// and a (dormant) war with every other power. Runs once, before KUO builds its per-world Chronicle.</summary>
internal static class Injector {
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    public static ModContext Ctx;
    public static Func<string, bool> Known = _ => false;       // does this record exist in the loaded game data?
    public static Action<string> Log = _ => { }, LogErr = _ => { };
    public static object LiveFacts;          // the Facts instance KUO already holds (updated in place)
    public static bool Ready;                // true once the nation is in the facts
    public static string Status = "waiting for the first world to be built (KUO's Living World has not started one yet)";
    /// <summary>The towns that made it into KUO's facts this session (their records are in the game data and KUO knows the town).</summary>
    public static readonly List<TownTarget> Towns = new();
    static bool tried;
    /// <summary>Facts properties KUO sets at load from the player's game, not from the facts file: the copy below keeps the live values.</summary>
    static readonly HashSet<string> LoadTime = new() { "RaceLayerOn", "EconomyFactor", "EconomyNote", "GarrisonScale" };

    static string Str(object o, string p) => (string)Bridge.Get(o, p);
    static string HeldName(TownTarget t, string name) => t.Name + " (held by " + name + ")";

    public static void Apply(object facts) {
        if (tried) return; tried = true;
        try {
            if (!Known(Ids.Faction)) { Status = "the player faction record is missing from the game data"; Log("KuoMyFaction: " + Status + ". My Faction stays off."); return; }
            var file = Bridge.Get(facts, "File");
            var nations = (IEnumerable)Bridge.Get(file, "Nations");
            if (nations.Cast<object>().Any(n => Str(n, "Key") == Ids.NationKey)) { LiveFacts = facts; Ready = true; Status = "ok"; return; }
            var clone = Bridge.Clone(file);

            // nation
            var nation = Bridge.New(Bridge.NationFact);
            Bridge.Set(nation, "Key", Ids.NationKey); Bridge.Set(nation, "Name", Ids.Unfounded); Bridge.Set(nation, "Colour", Presets.Colours[1].hex);
            Bridge.Set(nation, "Factions", new List<string> { Ids.Faction }); Bridge.Set(nation, "Prowess", 1.0);
            Bridge.Set(nation, "Patrol", "war party"); Bridge.Set(nation, "Caravan", "caravan"); Bridge.Set(nation, "Needs", null);
            Bridge.Set(clone, "Nations", Bridge.ListOf(Bridge.NationFact, nations, nation));

            // a dormant war (chance 0) with every power that exists in this setup; founding switches on the ones the player picks
            var wars = Bridge.ListOf(Bridge.WarFact, (IEnumerable)Bridge.Get(file, "Wars"));
            foreach (var n in nations) { var w = Bridge.New(Bridge.WarFact); Bridge.Set(w, "A", Ids.NationKey); Bridge.Set(w, "B", Str(n, "Key")); Bridge.Set(w, "Chance", 0.0); Bridge.Set(w, "Needs", Str(n, "Needs")); wars.Add(w); }
            Bridge.Set(clone, "Wars", wars);

            // (KUO 3.7.0, a player: "Does founding your own faction still give you room to make alliances with likeminded factions?") KUO's Career
            // tab brokers an alliance only between the pairs its facts list, and none named the player's power. It is paired with every other
            // power; KUO's own rules decide the rest (a common enemy at war now, their leading faction not counting you an enemy, the price).
            var alliances = Bridge.ListOf(Bridge.AllianceFact, (IEnumerable)Bridge.Get(file, "AllianceOptions"));
            foreach (var n in nations) { var al = Bridge.New(Bridge.AllianceFact); Bridge.Set(al, "A", Ids.NationKey); Bridge.Set(al, "B", Str(n, "Key")); alliances.Add(al); }
            Bridge.Set(clone, "AllianceOptions", alliances);

            // the towns it can hold: per town one more row (a version of the town held by us) and one more conquest, after KUO's own
            Towns.Clear();
            var wanted = Targets.All.Where(t => Known(t.Version) && Known(t.Marker)).ToDictionary(t => t.Town);
            foreach (var t in Targets.All.Where(t => !wanted.ContainsKey(t.Town))) Log($"KuoMyFaction: {t.Name} is left out: its records are not in the game data (an older KuoMyFaction.mod?).");
            var towns = Bridge.ListOf(Bridge.TownFact, null);
            foreach (var t in (IEnumerable)Bridge.Get(file, "Towns")) {
                if (wanted.TryGetValue(Str(t, "Town"), out var target)) {
                    var tc = Bridge.Clone(t); var row = Bridge.New(Bridge.RowFact);
                    Bridge.Set(row, "Record", target.Version); Bridge.Set(row, "Name", HeldName(target, Ids.Unfounded)); Bridge.Set(row, "Condition", "occupied"); Bridge.Set(row, "Faction", Ids.Faction);
                    Bridge.Set(tc, "Rows", Bridge.ListOf(Bridge.RowFact, (IEnumerable)Bridge.Get(t, "Rows"), row)); towns.Add(tc); Towns.Add(target);
                } else towns.Add(t);
            }
            var absent = wanted.Values.Where(t => !Towns.Contains(t)).Select(t => t.Name).ToList();   // e.g. towns of KUO's race layer when it is off
            if (absent.Count > 0) Log($"KuoMyFaction: {absent.Count} towns are not in KUO's town facts in this setup and are left out: {string.Join(", ", absent)}.");
            if (Towns.Count == 0) { Status = "none of the towns it can take is in KUO's town facts"; LogErr("KuoMyFaction: " + Status + "; My Faction stays off."); return; }
            Bridge.Set(clone, "Towns", towns);
            var conquests = Bridge.ListOf(Bridge.ConquestFact, (IEnumerable)Bridge.Get(file, "Conquests"));
            foreach (var target in Towns) {
                var cq = Bridge.New(Bridge.ConquestFact);
                Bridge.Set(cq, "Town", target.Town); Bridge.Set(cq, "Name", target.Name); Bridge.Set(cq, "Nation", Ids.NationKey); Bridge.Set(cq, "Faction", Ids.Faction);
                Bridge.Set(cq, "Marker", target.Marker); Bridge.Set(cq, "Record", target.Version); Bridge.Set(cq, "Garrison",
#if KUO_STANDALONE
                    target.Version
#else
                    Ids.Garrison
#endif
                ); Bridge.Set(cq, "Order", target.Order); Bridge.Set(cq, "DefenceSquads", target.DefenceSquads);
                conquests.Add(cq);
            }
            Bridge.Set(clone, "Conquests", conquests);

            var camps = new Dictionary<string, string>((IDictionary<string, string>)Bridge.Get(file, "WarCampaigns")) { [Ids.Faction] = Ids.Campaign };
            Bridge.Set(clone, "WarCampaigns", camps);
            var facs = new Dictionary<string, string>((IDictionary<string, string>)Bridge.Get(file, "Factions")) { [Ids.Faction] = Ids.Unfounded };
            Bridge.Set(clone, "Factions", facs);

            // let KUO derive everything from the extended file, then move the result into the instance it already shares around
            Func<string, bool> known = Known;
            var nf = Bridge.FactsFrom.Invoke(null, new object[] { clone, known });
            var problems = (IEnumerable)Bridge.Get(nf, "Problems");
            foreach (var p in problems.Cast<object>().Select(x => x.ToString()).Where(s => s.Contains("KuoMyFaction") || s.Contains(Ids.NationKey))) LogErr("KuoMyFaction: KUO rejected part of the addition: " + p);
            var props = Bridge.Facts.GetProperties(All).Where(p => p.GetMethod != null && p.SetMethod != null && p.GetIndexParameters().Length == 0 && !LoadTime.Contains(p.Name)).ToList();
            var original = props.ToDictionary(p => p, p => p.GetValue(facts));
            try { foreach (var p in props) p.SetValue(facts, p.GetValue(nf)); }
            catch { foreach (var kv in original) kv.Key.SetValue(facts, kv.Value); throw; }

            // the one static table that was filled from the old facts at start-up
            var wf = Bridge.WarHold.GetField("Campaigns", All); var ids = Bridge.Get(facts, "WarCampaignIds");
            if (wf != null) { if (wf.FieldType.IsInstanceOfType(ids)) wf.SetValue(null, ids); else wf.SetValue(null, new HashSet<string>(((IEnumerable)ids).Cast<string>())); }

            LiveFacts = facts; Ready = true; Status = "ok";
            Names.Taken = TakenNames;
            Log("KuoMyFaction: the player's power is in KUO's facts (nation '" + Ids.NationKey + "', towns " + string.Join(", ", Towns.Select(t => t.Name)) + ", " + ((IList)Bridge.Get(file, "Nations")).Count + " -> " + ((IList)Bridge.Get(Bridge.Get(facts, "File"), "Nations")).Count + " nations).");
        } catch (Exception e) { Ready = false; Status = "could not extend KUO's facts: " + e.Message; LogErr("KuoMyFaction: could not extend KUO's facts, My Faction stays off: " + e); }
    }

    /// <summary>Writes the committed choices into the live facts (name, colour, prowess, patrol, caravan, which wars are on) and into the game's own faction list.</summary>
    public static void ApplyChoices(FactionChoices c) {
        if (!Ready) return;
        var file = Bridge.Get(LiveFacts, "File");
        var name = c.Founded && c.NameOk ? c.DisplayName : Ids.Unfounded;
        foreach (var n in (IEnumerable)Bridge.Get(file, "Nations")) if (Str(n, "Key") == Ids.NationKey) {
            Bridge.Set(n, "Name", name); Bridge.Set(n, "Colour", Presets.Colours[c.Colour].hex); Bridge.Set(n, "Prowess", Presets.Doctrines[c.Doctrine].prowess);
            Bridge.Set(n, "Patrol", c.ShortName + " " + Presets.PatrolStyles[c.Patrol]); Bridge.Set(n, "Caravan", c.ShortName + " " + Presets.CaravanStyles[c.Caravan]);
        }
        foreach (var w in (IEnumerable)Bridge.Get(file, "Wars")) if (Str(w, "A") == Ids.NationKey)
            Bridge.Set(w, "Chance", c.Founded && c.Enemies.Contains(Str(w, "B")) ? Presets.WarChance : 0.0);
        foreach (var t in (IEnumerable)Bridge.Get(file, "Towns")) {
            var target = Targets.Of(Str(t, "Town")); if (target == null) continue;
            foreach (var r in (IEnumerable)Bridge.Get(t, "Rows")) if (Str(r, "Record") == target.Version) Bridge.Set(r, "Name", HeldName(target, name));
        }
        ((IDictionary<string, string>)Bridge.Get(file, "Factions"))[Ids.Faction] = name;
        GameFactionName(c.Founded ? name : null);
        Loadouts.Set(c);
        try { FactionColours.Apply(c, Ctx?.Data, Ctx?.Population?.Db); } catch (Exception e) { LogErr("KuoMyFaction: could not write the faction's colours: " + e.Message); }
    }

    static string originalName;
    /// <summary>The faction's name in the game's own lists (faction window, relations, character panels): Meitou reads <c>PopulationData.Factions[i].Name</c>
    /// whenever it draws one. Null puts back the name from the data (an unfounded power, or a new game after a founded one).</summary>
    static void GameFactionName(string name) {
        try {
            var pop = Ctx?.Population; if (pop == null) return;
            int i = pop.Relations.IndexOf(Ids.Faction); if (i < 0 || i >= pop.Factions.Count) return;
            var f = pop.Factions[i]; originalName ??= f.Name;
            var want = name ?? originalName; if (f.Name == want) return;
            typeof(Meitou.Data.Gameplay.FactionData).GetProperty("Name").SetValue(f, want);
        } catch (Exception e) { LogErr("KuoMyFaction: could not rename the faction in the game's faction list: " + e.Message); }
    }

    /// <summary>Names a custom name may not repeat: KUO's other powers, its neutral grounds and every faction name in its tables.</summary>
    static IEnumerable<string> TakenNames() {
        if (!Ready) yield break;
        var file = Bridge.Get(LiveFacts, "File");
        foreach (var (_, name) in OtherPowers()) yield return name;
        if (Bridge.Get(file, "Neutrals") is IEnumerable neutrals) foreach (var n in neutrals) yield return Str(n, "Name");
        if (Bridge.Get(file, "Factions") is IDictionary<string, string> facs) foreach (var kv in facs) if (kv.Key != Ids.Faction) yield return kv.Value;
    }

    public static IEnumerable<(string key, string name)> OtherPowers() {
        if (!Ready) yield break;
        foreach (var n in (IEnumerable)Bridge.Get(Bridge.Get(LiveFacts, "File"), "Nations")) if (Str(n, "Key") != Ids.NationKey) yield return (Str(n, "Key"), Str(n, "Name"));
    }
}
