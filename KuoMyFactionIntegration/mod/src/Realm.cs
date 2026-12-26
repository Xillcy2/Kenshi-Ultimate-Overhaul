using System.Runtime.CompilerServices;
using Meitou.Modding;
using Meitou.Simulation;

namespace KuoMyFaction;

/// <summary>(KUO 3.8.0) A request from the My Faction tab that is not a change of the choices: buy peace with a nation ("pay"), hand its towns back
/// ("back"), rule your power again after serving another nation ("return"), or (3.16.0) settle a ruin or stop ("settle", "unsettle"; Nation = the town).</summary>
public sealed record RealmCommand : SimCommand, IPausedCommand {
    public string Verb { get; init; } = "";
    public string Nation { get; init; } = "";
}

/// <summary>(KUO 3.8.0) What the power remembers besides the choices (saved with them; a save made before 3.8.0 reads as all empty).</summary>
internal sealed class RealmState {
    public string Path { get; set; } = "";                     // "rise" or "break" ("" for a power founded before 3.8.0)
    public int FoundedDay { get; set; } = -1;
    public int DoctrineDay { get; set; } = -1;                 // the day the doctrine was last chosen
    public Dictionary<string, int> PeaceUntil { get; set; } = new();   // no war on that nation before this day (after a peace)
    public Dictionary<string, int> AskAfter { get; set; } = new();     // that nation refused peace: no asking again before this day
    public Dictionary<string, int> Warned { get; set; } = new();       // a rising-power warning from that nation, and its day
    public int LastDay { get; set; } = -1;                     // the last day the daily look ran
}

/// <summary>
/// (KUO 3.8.0, the balance pass: development/balance-3.8.0/plan.md in the overhaul's notes) Founding is a real choice now: rise from an outpost of
/// your own and pay a charter, or break away from the nation you serve with the towns you govern for it. A founder gets no purse and no pay; the
/// towns are the income (KUO's Career). Ending a war goes by the war's own rules (peace refused while you hold their towns and they are much the
/// stronger: buy it or hand the towns back), a doctrine is chosen at most once every doctrine_days, and a power that grows near a nation may make
/// it an enemy. The rules and numbers are KUO's (war.toml [realm], read through <see cref="Bridge.Realm"/>).
/// </summary>
internal static class Realm {
    internal static RealmState State = new();
    // the world's seat, purse and payments (replaced by the tests, which run without a world)
    internal static Func<World, bool> HasSeat = HasOutpost;
    internal static Func<long> Purse = () => Bridge.Realm<long>("Money");
    internal static Action<long> Spend = cats => Bridge.Realm("Pay", -cats);

    static int Day => Bridge.Realm<int>("Day");
    static string Name(string nation) => Bridge.Realm<string>("NationName", nation);
    static IReadOnlyList<string> Held => (IReadOnlyList<string>)Bridge.Realm("RealmHeld");

    // ---------------------------------------------------------------- founding

    /// <summary>Whether the player can found by rising: an outpost of their own and the charter.</summary>
    internal static (bool Ok, string Why) CanRise(World world) {
        if (!HasSeat(world)) return (false, "you need an outpost of your own first (build one: your power needs a seat)");
        long charter = Bridge.Realm<long>("Charter"), money = Purse();
        if (money < charter) return (false, $"the charter costs {charter} cats and you have {money}");
        return (true, "");
    }

    /// <summary>Whether the player can found by breaking away from the nation they serve: its rank of Captain or higher (realm break_away_rank).</summary>
    internal static (bool Ok, string Why, string Nation) CanBreakAway() {
        if (!Bridge.Realm<bool>("CareerOn")) return (false, "the career is off (setting), so you serve no nation to break away from", "");
        string served = Bridge.Realm<string>("Served");
        if (served.Length == 0 || served == Ids.NationKey) return (false, "you serve no nation to break away from", "");
        int need = Bridge.Rule<int>("BreakAwayRank");
        if (Bridge.Realm<int>("Rank", served) < need)
            return (false, $"only a {Bridge.Realm<string>("RankNameAt", need)} or higher of {Name(served)} may break away (you are a {Bridge.Realm<string>("RankName", served)})", served);
        return (true, "", served);
    }

    internal static bool HasOutpost(World world) {
        if (world == null) return false;
        var ps = Bridge.Static(Bridge.PoliticsSystem, "Current"); if (ps == null) return false;
        int player = (int)Bridge.Get(Bridge.Get(ps, "game"), "PlayerFaction");
        return player >= 0 && world.Buildings.Towns.Any(t => t.Owner == player);
    }

    /// <summary>The founding itself, after the name and the path were accepted: the charter paid, or the fiefs taken along and the nation left made an
    /// enemy. <paramref name="enemies"/> is the founding's war list (the nation left is added). The text for the message log.</summary>
    internal static string Found(string path, List<string> enemies, World world) {
        int day = Day;
        State = new RealmState { Path = path, FoundedDay = day, DoctrineDay = day, LastDay = day };
        if (path == "break") {
            var (_, _, nation) = CanBreakAway();
            var towns = ((IEnumerable<string>)Bridge.Realm("BreakAway")).ToList();
            string lead = Bridge.Realm<string>("LeadFaction", nation);
            foreach (var t in towns) Faction.Conquests.Taken.Add(new TakenTown { Town = t, From = lead, Day = day, Hours = world?.GameHours ?? 0 });
            Bridge.Realm("Betray", nation);
            if (!enemies.Contains(nation)) enemies.Add(nation);
            string names = string.Join(", ", towns.Select(t => Targets.Of(t)?.Name ?? t));
            Tell($"You break away from {Name(nation)}" + (towns.Count > 0 ? $", taking {names} with you." : ".") + $" {Name(nation)} count it betrayal and go to war with you.");
            return towns.Count > 0 ? $"you take {towns.Count} {(towns.Count == 1 ? "town" : "towns")} with you; {Name(nation)} are at war with you now" : $"{Name(nation)} are at war with you now";
        }
        long charter = Bridge.Realm<long>("Charter");
        Spend(charter);
        return $"the charter cost {charter} cats";
    }

    // ---------------------------------------------------------------- the doctrine and the wars of a founded power

    /// <summary>Applies a change of the choices to a founded power: a doctrine changed too soon is kept as it was, a war on a nation you made peace with
    /// too recently is not declared, and a war you untick is a request for peace (refused: the war goes on). Messages for the log.</summary>
    internal static List<string> Update(FactionChoices now, FactionChoices next) {
        var notes = new List<string>();
        int day = Day;
        if (next.Doctrine != now.Doctrine) {
            int wait = Bridge.Rule<int>("DoctrineDays");
            if (State.DoctrineDay >= 0 && day - State.DoctrineDay < wait) {
                next.Doctrine = now.Doctrine;
                notes.Add($"Your army keeps its doctrine: it may change again on day {State.DoctrineDay + wait}.");
            } else State.DoctrineDay = day;
        }
        foreach (var n in next.Enemies.Except(now.Enemies).ToList()) {
            if (State.PeaceUntil.TryGetValue(n, out int until) && day < until) {
                next.Enemies.Remove(n);
                notes.Add($"You made peace with {Name(n)}: you may go to war with them again on day {until}.");
            } else { State.PeaceUntil.Remove(n); Tell($"{now.DisplayName} declare war on {Name(n)}."); }
        }
        foreach (var n in now.Enemies.Except(next.Enemies).ToList()) {
            var (ok, why) = AskPeace(n);
            if (ok) { MadePeace(n, why); continue; }
            next.Enemies.Add(n);
            notes.Add($"{Name(n)} refuse peace: {why}." + (TownsFrom(n).Count > 0 ? $" You may buy it ({Bridge.Realm<long>("Reparations", TownsFrom(n).Count)} cats) or hand back their towns (My Faction tab)." : ""));
        }
        return notes;
    }

    /// <summary>The towns your power holds that it took from <paramref name="nation"/> (its newest taking of each town decides).</summary>
    internal static List<string> TownsFrom(string nation) {
        var held = new HashSet<string>(Held);
        return Faction.Conquests.Taken.GroupBy(t => t.Town).Select(g => g.Last())
            .Where(t => held.Contains(t.Town) && Bridge.Realm<string>("NationOfFaction", t.From) == nation).Select(t => t.Town).OrderBy(t => t, StringComparer.Ordinal).ToList();
    }

    static (bool Ok, string Why) AskPeace(string nation) {
        int day = Day;
        if (State.AskAfter.TryGetValue(nation, out int after) && day < after) return (false, $"they will not hear of it again before day {after}");
        var answer = (ITuple)Bridge.Realm("PeaceAnswer", nation, TownsFrom(nation).Count);
        bool ok = (bool)answer[0]; string why = (string)answer[1];
        if (!ok) State.AskAfter[nation] = day + Bridge.Rule<int>("PeaceAskDays");
        return (ok, why);
    }

    /// <summary>Peace with a nation: out of the war list (the caller applies the choices), and no war on it again for peace_days.</summary>
    static void MadePeace(string nation, string how) {
        int day = Day;
        State.PeaceUntil[nation] = day + Bridge.Rule<int>("PeaceDays");
        State.AskAfter.Remove(nation); State.Warned.Remove(nation);
        Tell($"Peace between {Faction.Committed.DisplayName} and {Name(nation)} ({how}).");
    }

    /// <summary>The tab's "buy peace" and "hand back their towns", and "rule again". Returns the message for the log, null when nothing happened.</summary>
    internal static string Command(RealmCommand c) {
        if (!Faction.Committed.Founded) return null;
        var n = c.Nation ?? "";
        switch (c.Verb) {
            case "return": {
                if (!Bridge.Realm<bool>("CareerOn")) return "The career is off (setting): there is no rule to return to.";
                var ps = Bridge.Static(Bridge.PoliticsSystem, "Current"); if (ps == null) return null;
                Bridge.CareerServe.Invoke(Bridge.Get(ps, "Career"), new[] { Bridge.Get(ps, "game"), Ids.NationKey });
                return Bridge.Realm<string>("Served") == Ids.NationKey ? $"You rule {Faction.Committed.DisplayName} again." : null;
            }
            case "pay": {
                if (!Faction.Committed.Enemies.Contains(n)) return null;
                var towns = TownsFrom(n);
                long price = Bridge.Realm<long>("Reparations", towns.Count), money = Purse();
                if (money < price) return $"Peace with {Name(n)} costs {price} cats; you have {money}.";
                Spend(price);
                Faction.Committed.Enemies.Remove(n); Faction.Draft.Enemies.Remove(n);
                MadePeace(n, $"you paid {price} cats for the {towns.Count} {(towns.Count == 1 ? "town" : "towns")} you took from them");
                return $"Peace with {Name(n)}: {price} cats paid.";
            }
            case "back": {
                if (!Faction.Committed.Enemies.Contains(n)) return null;
                var towns = TownsFrom(n);
                foreach (var t in towns) Bridge.Realm("GiveTown", t, n);
                Faction.Committed.Enemies.Remove(n); Faction.Draft.Enemies.Remove(n);
                MadePeace(n, $"you handed back {string.Join(", ", towns.Select(t => Targets.Of(t)?.Name ?? t))}");
                return $"Peace with {Name(n)}: their towns are theirs again when their areas next load.";
            }
            case "give": {     // (KUO 3.18.0) n = the town: back to its own people, who have no town left
                if (Gifts().FirstOrDefault(x => x.Town == n) is not { } gift) return null;
                string why = Bridge.Realm<string>("GiveHome", n, Faction.Committed.DisplayName);
                if (why.Length > 0) return $"{gift.Name} is not given: {why}.";
                if (Faction.Committed.Enemies.Remove(gift.Nation)) { Faction.Draft.Enemies.Remove(gift.Nation); MadePeace(gift.Nation, $"you gave them back {gift.Name}"); }
                return $"{gift.Name} belongs to {Lower(gift.NationName)} again when its area next loads.";
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- the day: a rising power

    /// <summary>Once a day: the nations near your towns that are not at war with you take notice once your strength reaches realm rising_share of
    /// theirs (a warning), and rising_warn_days later each day roll rising_chance x the war setting to go to war with you (setting "A rising power
    /// makes enemies"). Returns true when a war was declared (the caller applies the choices).</summary>
    internal static bool Daily(World world) {
        int day = Day;
        if (day == State.LastDay) return false;
        State.LastDay = day;
        var c = Faction.Committed;
        if (!c.Founded || !Bridge.Realm<bool>("RisingPowerOn") || !Bridge.Realm<bool>("WarsOn")) return false;
        double share = Bridge.Rule<double>("RisingShare"), chance = Bridge.Rule<double>("RisingChance") * Bridge.Realm<double>("WarIntensity");
        int warn = Bridge.Rule<int>("RisingWarnDays");
        bool declared = false;
        var near = new HashSet<string>();
        foreach (ITuple t in (System.Collections.IEnumerable)Bridge.Realm("RisingNeighbours")) {
            string n = (string)t[0]; double s = (double)t[1];
            near.Add(n);
            if (c.Enemies.Contains(n) || (State.PeaceUntil.TryGetValue(n, out int until) && day < until)) continue;
            if (s < share) { State.Warned.Remove(n); continue; }
            if (!State.Warned.TryGetValue(n, out int warned)) {
                State.Warned[n] = day;
                string msg = $"{Name(n)} watch {c.DisplayName} grow beside their towns (your strength is {s:P0} of theirs): they may go to war with you.";
                Tell(msg); world?.Post(msg);
                continue;
            }
            if (day - warned < warn) continue;
            ulong key = Hash(n) ^ ((ulong)(uint)day << 20) ^ 0x815E9u;
            if (Bridge.Realm<double>("Roll", key) >= chance) continue;
            c.Enemies.Add(n); if (!Faction.Draft.Enemies.Contains(n)) Faction.Draft.Enemies.Add(n);
            State.Warned.Remove(n);
            string war = $"{Name(n)} will not suffer a rising power beside them: they declare war on {c.DisplayName}.";
            Tell(war); world?.Post(war);
            declared = true;
        }
        foreach (var n in State.Warned.Keys.Where(k => !near.Contains(k)).ToList()) State.Warned.Remove(n);
        return declared;
    }

    static ulong Hash(string s) { ulong h = 14695981039346656037UL; foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; } return h; }

    static void Tell(string text) {
        try {
            var ps = Bridge.Static(Bridge.PoliticsSystem, "Current"); if (ps == null || Bridge.ChronicleTell == null) return;
            Bridge.ChronicleTell.Invoke(Bridge.Get(ps, "Chronicle"), new object[] { Enum.Parse(Bridge.NewsKind, "Career"), text, -1 });
        } catch (Exception e) { Injector.LogErr("KuoMyFaction: the Chronicle did not take the news: " + e.Message); }
    }

    // ---------------------------------------------------------------- what the tab shows (built on the simulation's side)

    /// <summary>(KUO 3.18.0) A town of yours whose own nation has no town left and still has a leader.</summary>
    internal sealed record Gift(string Town, string Name, string Nation, string NationName);
    internal static string Lower(string name) => name.StartsWith("The ", StringComparison.Ordinal) ? "the " + name[4..] : name;
    static List<Gift> Gifts() {
        var list = new List<Gift>();
        foreach (ITuple t in (System.Collections.IEnumerable)Bridge.Realm("Givable")) list.Add(new Gift((string)t[0], (string)t[1], (string)t[2], Name((string)t[2])));
        return list;
    }

    /// <summary>One nation the tab may offer to buy peace from, or to hand towns back to.</summary>
    internal sealed record PeaceOffer(string Nation, string Name, int Towns, long Price);

    /// <summary>A copy for the tab: the founding paths, the setting notes, the wars' notes, the peace offers, the rule state.</summary>
    internal sealed record View(string Head, string RiseWhy, bool RiseOk, long Charter, string BreakWhy, bool BreakOk, string BreakFrom, IReadOnlyList<string> Notes,
        IReadOnlyDictionary<string, string> WarNotes, IReadOnlyList<PeaceOffer> Offers, bool Frozen, string ServedName, IReadOnlyList<string> DoctrineTerms, string DoctrineWait) {
        internal IReadOnlyList<Gift> Gifts { get; init; } = Array.Empty<Gift>();     // (KUO 3.18.0)
        public static readonly View Empty = new("", "", false, 0, "", false, "", Array.Empty<string>(), new Dictionary<string, string>(), Array.Empty<PeaceOffer>(), false, "",
            Array.Empty<string>(), "");
    }
    static volatile View view = View.Empty;
    internal static View Shown => view;

    internal static void Publish(World world) {
        if (!Injector.Ready) return;
        var c = Faction.Committed; int day = Day;
        var notes = new List<string>();
        if (!Bridge.Realm<bool>("WarsOn")) notes.Add("The wars are off (setting): your power takes no towns and no one wins them back.");
        if (!Bridge.Realm<bool>("CareerOn")) notes.Add("The career is off (setting): your towns pay no tribute and you call no assaults (Career).");
        if (!Bridge.Realm<bool>("ByStrength")) notes.Add("Strength does not decide the war (setting): the doctrine changes nothing and costs no upkeep.");
        string served = Bridge.Realm<string>("Served");
        bool frozen = c.Founded && Bridge.Realm<bool>("CareerOn") && served != Ids.NationKey;
        string head, riseWhy = "", breakWhy = "", breakFrom = ""; bool riseOk = false, breakOk = false; long charter = Bridge.Realm<long>("Charter");
        if (!c.Founded) {
            (riseOk, riseWhy) = CanRise(world);
            var b = CanBreakAway(); breakOk = b.Ok; breakWhy = b.Why; breakFrom = b.Nation.Length > 0 ? Name(b.Nation) : "";
            head = "Found your own power: rise from an outpost of your own and pay its charter, or break away from the nation you serve with the towns you govern.";
        } else if (frozen) head = served.Length > 0
            ? $"You serve {Name(served)}: {c.DisplayName} takes no towns and pays no tribute while you do."
            : $"You have stepped down: {c.DisplayName} takes no towns and pays no tribute until you rule it again.";
        else head = $"You rule {c.DisplayName} as its {Bridge.Realm<string>("RankName", Ids.NationKey)}: it holds {Bridge.Realm<int>("RealmTowns")} towns (tribute and powers: Career).";
        // (KUO 3.17.0, a player: "does a settled town count towards your faction's strength?") it does; now the tab says so
        if (c.Founded && Bridge.Realm<bool>("ByStrength") && Bridge.Realm<string>("StrengthLine", Ids.NationKey) is { Length: > 0 } line) notes.Add(line);
        var warNotes = new Dictionary<string, string>();
        foreach (var (k, until) in State.PeaceUntil) if (day < until) warNotes[k] = $"peace to day {until}";
        foreach (var (k, after) in State.AskAfter) if (day < after && c.Enemies.Contains(k)) warNotes[k] = $"refused, ask day {after}";
        foreach (var (k, _) in State.Warned) if (!c.Enemies.Contains(k)) warNotes[k] = "watching you";
        // the doctrines' terms (KUO's realm rules) and when the doctrine may change again
        var rules = Bridge.Realm("Rules");
        var upkeep = ((System.Collections.IEnumerable)Bridge.Get(rules, "DoctrineUpkeep")).Cast<double>().ToList();
        var price = ((System.Collections.IEnumerable)Bridge.Get(rules, "DoctrineRecruitPrice")).Cast<long>().ToList();
        double econ = Bridge.Realm<double>("EconomyFactor");
        var terms = Enumerable.Range(0, Presets.Doctrines.Length).Select(i =>
            $"upkeep {(i < upkeep.Count ? upkeep[i] : 0):P0} of tribute, recruits {(long)Math.Round((i < price.Count ? price[i] : 400) * econ)} cats").ToList();
        int wait = Bridge.Rule<int>("DoctrineDays");
        string doctrineWait = c.Founded && State.DoctrineDay >= 0 && day - State.DoctrineDay < wait ? $"may change again on day {State.DoctrineDay + wait}" : "";
        var offers = new List<PeaceOffer>();
        if (c.Founded)
            foreach (var n in c.Enemies.Where(State.AskAfter.ContainsKey).Order(StringComparer.Ordinal)) {
                int towns = TownsFrom(n).Count; if (towns == 0) continue;
                offers.Add(new PeaceOffer(n, Name(n), towns, Bridge.Realm<long>("Reparations", towns)));
            }
        view = new View(head, riseWhy, riseOk, charter, breakWhy, breakOk, breakFrom, notes, warNotes, offers, frozen, served.Length > 0 ? Name(served) : "", terms, doctrineWait) { Gifts = c.Founded ? Gifts() : new List<Gift>() };
    }
}
