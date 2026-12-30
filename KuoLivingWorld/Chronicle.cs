using System.Numerics;

namespace KuoLivingWorld;

/// <summary>
/// What the chronicle reads from (and does to) the game. The world implements it (<see cref="WorldGame"/>); the offline check gives a fake one,
/// so the political rules are tested without a game.
/// </summary>
interface IPolitics
{
    double GameHours { get; }
    /// <summary>Bumped by every change of a unique's state (the engine's <c>UniqueCharacters.Version</c>).</summary>
    long UniquesVersion { get; }
    /// <summary>A unique's state (0 dead, 1 alive, 2 imprisoned; absent = alive) and whether the player caused it.</summary>
    (byte State, bool Player) Unique(string id);
    /// <summary>Whether the engine has an entry for the unique (absent reads as alive: right after a load the game has not re-seeded its start
    /// prisoners yet, so an absent entry is no evidence of a release).</summary>
    bool Known(string id);
    int SiteCount { get; }
    string SiteRecord(int site);
    /// <summary>The town record now in the site's place (its replacement, else its own record).</summary>
    string SiteCurrent(int site);
    /// <summary>The record the site's next zone load gives (the engine's choice over the current record's <c>override town</c> list); null: it stays.</summary>
    string? SiteNext(int site);
    Vector3 SitePosition(int site);
    /// <summary>A recovery marker unique dies (the time fact turns true) or lives again.</summary>
    void SetMarker(string id, bool dead);
}

enum NewsKind : byte { Note = 0, Death = 1, Capture = 2, Freed = 3, Town = 4, Seen = 5, Recovery = 6, War = 7, Career = 8, Skirmish = 9 }

sealed record NewsItem(int Day, int Hour, NewsKind Kind, string Text, int Site = -1);

/// <summary>One placed town as the map and the panel show it: its holder in the world's politics now (<see cref="Faction"/>, what its next zone
/// load gives) and, when the player has not seen that yet, the holder they last saw.</summary>
sealed record SiteView(int Site, string Name, Vector3 Position, string? Faction, string Condition, string? SeenFaction, string SeenCondition,
    int Since, int? RecoveryDays = null);

sealed record ChronicleViewData(int Day, int Hour, IReadOnlyList<NewsItem> News, IReadOnlyList<SiteView> Sites, int Clocks, int Leaders,
    IReadOnlyList<(string Faction, int Towns)> Powers)
{
    internal static readonly ChronicleViewData Empty = new(0, 0, [], [], 0, 0, []);
}

/// <summary>
/// C1, the world clock and its events (architecture 07 §3). Runs once per game hour from the tick's serial step, never per tick: leader deaths,
/// captures and releases (the registry, read through the engine's unique table, only when its version moved); towns as the player finds them;
/// once per game day the political day: every table's answer to the current leader states (what the world is now, before any zone load shows it),
/// and the recovery clocks (a ruin left for its clock's days is resettled: the clock's marker unique dies, and the data layer's table turns it
/// into the resettled stage on the town's next load). All state is hashed and saved beside the save; nothing random, no world access outside it.
/// </summary>
sealed class Chronicle
{
    internal const int SaveVersion = 1;
    readonly Facts facts;
    readonly Func<Options> options;
    /// <summary>The sites the facts know (site index order).</summary>
    readonly int[] tracked;
    readonly Dictionary<string, int[]> sitesOfTown = new(StringComparer.Ordinal);

    bool started;
    long hour = -1;
    int day = -1;
    long version = -1;
    readonly SortedDictionary<string, (byte State, bool Player)> leaders = new(StringComparer.Ordinal);
    readonly Dictionary<int, string> seen = [];
    // Leaders the game had no entry for at the baseline (a save made without the mod: right after its load the game re-seeds the
    // start prisoners only later). Their first appearance as a prisoner, not by the player, within a day of the baseline is that
    // re-seed, not news (release test 2026-11-10: 9 false "taken prisoner" lines on an imported save).
    readonly HashSet<string> unseenAtBaseline = new(StringComparer.Ordinal);
    long baselineHour = long.MinValue;
    readonly Dictionary<int, string> now = [];
    readonly Dictionary<int, int> since = [];
    readonly List<int> changedToday = [];
    /// <summary>(3.22.0) The sites whose version changed with this political day (read by the war layer in the same step; not saved).</summary>
    internal IReadOnlyList<int> ChangedToday => changedToday;
    readonly SortedDictionary<string, int> clocks = new(StringComparer.Ordinal);       // town record -> the day its ruin was first found
    readonly List<NewsItem> news = [];

    internal int Day => day;
    internal IReadOnlyList<NewsItem> News => news;
    internal IReadOnlyDictionary<string, int> Clocks => clocks;
    volatile ChronicleViewData published = ChronicleViewData.Empty;
    internal ChronicleViewData Published => published;
    internal int Changes { get; private set; }
    internal long Hour => hour;
    internal bool Started => started;

    /// <summary>(Phase 10) A registry leader's state changed (the war layer's career reads deaths and captures by the player): game, leader, old state,
    /// new state, by the player.</summary>
    internal Action<IPolitics, LeaderFact, byte, byte, bool>? LeaderChanged;
    /// <summary>(Phase 10) Runs at the end of every political hour (the war layer's hourly and daily steps), after the chronicle's own.</summary>
    internal Action<IPolitics, bool>? AfterHour;

    internal Chronicle(Facts facts, IReadOnlyList<string> siteRecords, Func<Options> options)
    {
        this.facts = facts;
        this.options = options;
        var list = new List<int>();
        for (int i = 0; i < siteRecords.Count; i++)
        {
            if (!facts.Holdings.ContainsKey(siteRecords[i])) continue;
            list.Add(i);
            recordOfSite[i] = siteRecords[i];
            sitesOfTown[siteRecords[i]] = [.. sitesOfTown.GetValueOrDefault(siteRecords[i], []), i];
        }
        tracked = [.. list];
    }

    internal int TrackedSites => tracked.Length;

    // ---------------------------------------------------------------- the tick

    /// <summary>Called from the system's serial step every tick: nothing happens until a new game hour begins.</summary>
    internal void Step(IPolitics g)
    {
        long h = (long)Math.Floor(g.GameHours);
        if (!started)
        {
            Baseline(g, h);
            return;
        }
        if (h <= hour) return;
        hour = h;
        SyncRaceMarkers(g);
        Hourly(g);
        int d = (int)Math.Floor(h / 24.0);
        bool newDay = d > day;
        if (newDay)
        {
            day = d;
            Daily(g);
        }
        AfterHour?.Invoke(g, newDay);
        Publish(g);
    }

    /// <summary>The first look at a world with no saved chronicle (a new game, or a save made without the mod): everything as it is, no news.</summary>
    void Baseline(IPolitics g, long h)
    {
        started = true;
        hour = h;
        day = (int)Math.Floor(h / 24.0);
        SyncRaceMarkers(g);
        version = g.UniquesVersion;
        baselineHour = h;
        unseenAtBaseline.Clear();
        foreach (var id in facts.LeaderIds)
        {
            leaders[id] = g.Unique(id);
            if (!g.Known(id)) unseenAtBaseline.Add(id);
        }
        foreach (int s in tracked)
        {
            seen[s] = g.SiteCurrent(s);
            now[s] = g.SiteNext(s) ?? seen[s];
            since[s] = day;
        }
        Add(new(day, (int)(h % 24), NewsKind.Note, "The chronicle begins. News of the great houses will be written here as it reaches you."));
        Publish(g);
    }

    void Hourly(IPolitics g)
    {
        if (g.UniquesVersion != version)
        {
            version = g.UniquesVersion;
            foreach (var id in facts.LeaderIds)
            {
                var cur = g.Unique(id);
                if (!g.Known(id) && leaders.TryGetValue(id, out var before) && before.State != 1) continue;   // not evidence (see Known)
                if (unseenAtBaseline.Count > 0 && hour - baselineHour <= 24 && g.Known(id) && unseenAtBaseline.Remove(id)
                    && cur.State == 2 && !cur.Player)
                {
                    leaders[id] = cur;      // the re-seeded start prisoner of a save made without the mod: no news
                    continue;
                }
                (byte State, bool Player) old = leaders.TryGetValue(id, out var was) ? was : ((byte)1, false);
                if (cur.State == old.State) { leaders[id] = cur; continue; }
                leaders[id] = cur;
                if (facts.Leaders.TryGetValue(id, out var l))
                {
                    Report(LeaderNews(l, old.State, cur));
                    LeaderChanged?.Invoke(g, l, old.State, cur.State, cur.Player);
                }
            }
        }
        foreach (int s in tracked)
        {
            string cur = g.SiteCurrent(s);
            if (seen.GetValueOrDefault(s) == cur) continue;
            seen[s] = cur;
            var town = TownOf(s);
            if (town is null) continue;
            var h = HoldingOf(town, cur);
            Add(new(day, (int)(hour % 24), NewsKind.Seen, $"You find {town.Name} as it is now: {Describe(h)}.", s));
        }
    }

    /// <summary>(Kenshi Races R5) Each race marker dead while the race layer is on, alive while it is off (every game hour, and at the first look):
    /// a table row gated on one (the Tidebound's Throne of the Crab) holds only with Kenshi Races, and a save played with it and loaded without
    /// gives the town back to its other rows at the next zone load.</summary>
    internal void SyncRaceMarkers(IPolitics g)
    {
        foreach (var m in facts.File.RaceMarkers)
            if ((g.Unique(m.Id).State == 0) != facts.RaceLayerOn) g.SetMarker(m.Id, facts.RaceLayerOn);
    }

    /// <summary>The political day: recovery clocks first (they change what the tables answer), then every table's answer.</summary>
    void Daily(IPolitics g)
    {
        var o = options();
        foreach (var (town, clock) in facts.Clocks.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            if (!sitesOfTown.TryGetValue(town, out var sites)) continue;
            string state = Next(g, sites[0]);
            bool ruined = clock.Ruined.Contains(state, StringComparer.Ordinal);
            bool dead = g.Unique(clock.Marker).State == 0;
            // Settlers come back only while one of the town's own leaders the table reads lives free (the table's own rule).
            bool someone = clock.Own.Count == 0 || clock.Own.Any(l => g.Unique(l).State == 1);
            if (ruined)
            {
                if (dead || !o.Recovery) continue;          // the clock has run (no one to come back yet), or recovery is off
                if (!someone) { clocks.Remove(town); continue; }
                if (!clocks.ContainsKey(town))
                {
                    clocks[town] = day;
                    int wait = o.DaysFor(clock.Days);
                    Add(new(day, (int)(hour % 24), NewsKind.Recovery,
                        $"{clock.Name} lies empty. If nothing changes, settlers of {facts.FactionName(clock.Faction)} will return in about {wait} day{(wait == 1 ? "" : "s")}.", sites[0]));
                }
                else if (day - clocks[town] >= o.DaysFor(clock.Days))
                {
                    g.SetMarker(clock.Marker, dead: true);
                }
            }
            else if (clock.Resettled.Contains(state, StringComparer.Ordinal))
            {
                clocks.Remove(town);
            }
            else
            {
                // The ruin no longer holds (its leaders' states changed): the clock is reset and its marker lives again, so a later ruin waits anew.
                clocks.Remove(town);
                if (dead) g.SetMarker(clock.Marker, dead: false);
            }
        }
        changedToday.Clear();
        foreach (int s in tracked)
        {
            string next = Next(g, s);
            if (now.GetValueOrDefault(s) == next) continue;
            changedToday.Add(s);
            string before = now.GetValueOrDefault(s, "");
            now[s] = next;
            if (TownOf(s) is not { } town) continue;
            var was = HoldingOf(town, before);
            var h = HoldingOf(town, next);
            // (1.2.0) a reinforced town and back, by the same people: no change of hands (the war layer's news told it when it was decided)
            if (h.Faction == was.Faction && (h.Condition == "reinforced" || was.Condition == "reinforced")
                && h.Condition is "reinforced" or "normal" or "restored" && was.Condition is "reinforced" or "normal" or "restored") continue;
            since[s] = day;
            string news = TownNews(town, h);
            if (before.Length > 0 && was.Faction is { Length: > 0 } oldFaction && oldFaction != h.Faction && was.Condition != "ruined")
                news += $" Previously held by {facts.FactionName(oldFaction)}." + (facts.ConquestsOfTown.GetValueOrDefault(town.Town, []).Any(c => c.Record == next) || h.Condition is "ruined" or "restored" or "resettled" ? ""
                    : " No one stormed it: with its leaders dead or jailed, others moved in.");
            Report(new(day, (int)(hour % 24), NewsKind.Town, news, s));
        }
    }

    string Next(IPolitics g, int site) => g.SiteNext(site) ?? g.SiteCurrent(site);

    TownFact? TownOf(int site) => facts.TownsByRecord.GetValueOrDefault(SiteRecordOf(site));

    // ---------------------------------------------------------------- (Phase 10) what the war layer reads and writes

    /// <summary>The sites the facts know, in site order.</summary>
    internal IReadOnlyList<int> Tracked => tracked;

    /// <summary>A tracked site's table town (its placed record), or null.</summary>
    internal TownFact? Town(int site) => TownOf(site);

    /// <summary>The site of a placed town record (first placement), or -1.</summary>
    internal int SiteOf(string town) => sitesOfTown.TryGetValue(town, out var s) ? s[0] : -1;

    /// <summary>Who holds a site in the world's politics now (what its next zone load gives): computed now, not the day's cached answer.</summary>
    internal Holding HoldingNow(IPolitics g, int site) => TownOf(site) is { } t ? HoldingOf(t, Next(g, site)) : new(null, "normal");

    /// <summary>(3.22.0) Who would hold the site as the given record (null: as the one in place).</summary>
    internal Holding HoldingAs(IPolitics g, int site, string? record) => TownOf(site) is { } t ? HoldingOf(t, record ?? g.SiteCurrent(site)) : new(null, "normal");

    /// <summary>The holding the political day last recorded for a site.</summary>
    internal Holding HoldingToday(int site) => TownOf(site) is { } t ? HoldingOf(t, now.GetValueOrDefault(site, t.Town)) : new(null, "normal");

    /// <summary>Writes a news item from the war layer (logged and, by the setting, posted as a game message).</summary>
    internal void Tell(NewsKind kind, string text, int site = -1) => Report(new(day, (int)(hour % 24), kind, text, site));

    readonly Dictionary<int, string> recordOfSite = [];
    string SiteRecordOf(int site) => recordOfSite.GetValueOrDefault(site, "");

    /// <summary>(Task 2.7b) A tracked site's key in a save: its record id, and for a second or later site placed from the same record (the base
    /// game places 40631-Newwworld.mod on 8 sites) "|k/n", its order among the n tracked sites of that record. The first site's key is the
    /// record alone, as it always was, so a save of sites that share no record is as before. "" for no site.</summary>
    string SiteKey(int site)
    {
        string rec = SiteRecordOf(site);
        if (rec.Length == 0 || !sitesOfTown.TryGetValue(rec, out var sites)) return rec;
        int k = Array.IndexOf(sites, site);
        return k <= 0 ? rec : $"{rec}|{k}/{sites.Length}";
    }

    /// <summary>The site a save's key names, or -1: a record alone is its first site (also every site of an older save, whose other sites of
    /// one record then start from the game's state); "|k/n" is the k-th only while the record still has n tracked sites (another mod may have
    /// moved them: then the site is dropped rather than given another's state).</summary>
    int SiteOfKey(string key)
    {
        if (sitesOfTown.TryGetValue(key, out var first)) return first[0];
        int bar = key.LastIndexOf('|'), slash = key.LastIndexOf('/');
        if (bar <= 0 || slash < bar) return -1;
        if (!sitesOfTown.TryGetValue(key[..bar], out var sites)) return -1;
        if (!int.TryParse(key.AsSpan(bar + 1, slash - bar - 1), System.Globalization.NumberStyles.None, null, out int k)
            || !int.TryParse(key.AsSpan(slash + 1), System.Globalization.NumberStyles.None, null, out int n)) return -1;
        return n == sites.Length && k >= 1 && k < n ? sites[k] : -1;
    }

    Holding HoldingOf(TownFact town, string record) => facts.HoldingOf(town, record);

    // ---------------------------------------------------------------- words

    string Describe(Holding h) => h.Condition switch
    {
        "ruined" => "in ruins",
        "occupied" => $"held by {facts.FactionName(h.Faction)}",
        "rebuilt" => $"rebuilt by {facts.FactionName(h.Faction)}",
        "resettled" => $"resettled by {facts.FactionName(h.Faction)}",
        "interim" => $"held for now by {facts.FactionName(h.Faction)}",
        "reinforced" => $"held by {facts.FactionName(h.Faction)}, with more soldiers at its gates",
        _ => $"held by {facts.FactionName(h.Faction)}",
    };

    string TownNews(TownFact town, Holding h)
    {
        string f = facts.FactionName(h.Faction);
        return h.Condition switch
        {
            "ruined" => $"Word reaches you: {town.Name} has fallen and lies in ruins.",
            "occupied" => $"Word reaches you: {town.Name} has fallen to {f}.",
            "rebuilt" => $"Word reaches you: {f} have rebuilt {town.Name}.",
            "resettled" => $"Settlers of {f} have returned to {town.Name}. The town lives again.",
            "interim" => $"Word reaches you: {town.Name} is held by {f} for now.",
            "restored" => $"Word reaches you: {town.Name} is back in the hands of {f}.",
            "reinforced" => $"Word reaches you: {f} hold {town.Name}, with more soldiers at its gates.",
            _ => $"Word reaches you: {town.Name} now belongs to {f}.",
        };
    }

    NewsItem LeaderNews(LeaderFact l, byte was, (byte State, bool Player) now)
    {
        string who = l.Faction is null ? l.Name : $"{l.Name} of {facts.FactionName(l.Faction)}";
        string by = now.Player ? " by your hand" : "";
        var (kind, text) = now.State switch
        {
            0 => (NewsKind.Death, $"{who} is dead{(now.Player ? ", killed by your people" : "")}."),
            2 => (NewsKind.Capture, $"{who} has been taken prisoner{by}."),
            _ => (NewsKind.Freed, was == 2 ? $"{who} is free again." : $"{who} is alive."),
        };
        return new(day, (int)(hour % 24), kind, text);
    }

    void Report(NewsItem item)
    {
        Add(item);
        KuoLivingWorldMod.Context?.Log($"Chronicle: {item.Text}");
    }

    void Add(NewsItem item)
    {
        news.Add(item);
        int keep = Math.Max(20, options().NewsKept);
        if (news.Count > keep) news.RemoveRange(0, news.Count - keep);
        Changes++;
    }

    // ---------------------------------------------------------------- view

    void Publish(IPolitics g)
    {
        var sites = new List<SiteView>(tracked.Length);
        var powers = new Dictionary<string, int>(StringComparer.Ordinal);
        var o = options();
        foreach (int s in tracked)
        {
            if (TownOf(s) is not { } town) continue;
            var h = HoldingOf(town, now.GetValueOrDefault(s, ""));
            var sh = HoldingOf(town, seen.GetValueOrDefault(s, ""));
            bool differs = now.GetValueOrDefault(s) != seen.GetValueOrDefault(s);
            int? recoveryDays = null;
            if (o.Recovery && h.Condition == "ruined" && SiteOf(town.Town) == s &&
                clocks.TryGetValue(town.Town, out int started) &&
                facts.Clocks.TryGetValue(town.Town, out var clock) &&
                clock.Ruined.Contains(Next(g, s), StringComparer.Ordinal) &&
                g.Unique(clock.Marker).State != 0 &&
                (clock.Own.Count == 0 || clock.Own.Any(l => g.Unique(l).State == 1)))
                recoveryDays = Math.Max(0, started + o.DaysFor(clock.Days) - day);
            sites.Add(new(s, town.Name, g.SitePosition(s), h.Faction, h.Condition, differs ? sh.Faction : h.Faction, differs ? sh.Condition : h.Condition,
                since.GetValueOrDefault(s), recoveryDays));
            if (h.Condition != "ruined" && h.Faction is { } f) powers[f] = powers.GetValueOrDefault(f) + 1;
        }
        published = new(day, (int)(hour % 24), [.. news], sites, clocks.Count, leaders.Count,
            [.. powers.Select(p => (facts.FactionName(p.Key), p.Value)).OrderByDescending(p => p.Value).ThenBy(p => p.Item1, StringComparer.Ordinal)]);
    }

    /// <summary>The view right after a load (Read runs before the first tick: positions come with the next publish).</summary>
    internal void PublishNow(IPolitics g) => Publish(g);

    // ---------------------------------------------------------------- hash, save

    internal void Hash(ref StateHasher h)
    {
        h.Add(started);
        h.Add(hour);
        h.Add(day);
        h.Add(news.Count);
        foreach (var (id, s) in leaders) { h.Add(Rng.StableHash(id)); h.Add((int)s.State); h.Add(s.Player); }
        foreach (int s in tracked)
        {
            h.Add(Rng.StableHash(seen.GetValueOrDefault(s, "")));
            h.Add(Rng.StableHash(now.GetValueOrDefault(s, "")));
            h.Add(since.GetValueOrDefault(s));
        }
        foreach (var (town, start) in clocks) { h.Add(Rng.StableHash(town)); h.Add(start); }
    }

    internal void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(SaveVersion);
        w.Write(started);
        w.Write(hour);
        w.Write(day);
        w.Write(leaders.Count);
        foreach (var (id, s) in leaders) { w.Write(id); w.Write(s.State); w.Write(s.Player); }
        // Sites by their record id (site indices can move when another mod adds towns), and their order among the sites of one record (SiteKey).
        var bySite = tracked.Select(s => (Record: SiteKey(s), Index: s)).Where(x => x.Record.Length > 0).ToList();
        w.Write(bySite.Count);
        foreach (var (rec, s) in bySite)
        {
            w.Write(rec);
            w.Write(seen.GetValueOrDefault(s, ""));
            w.Write(now.GetValueOrDefault(s, ""));
            w.Write(since.GetValueOrDefault(s));
        }
        w.Write(clocks.Count);
        foreach (var (town, start) in clocks) { w.Write(town); w.Write(start); }
        w.Write(news.Count);
        foreach (var n in news) { w.Write(n.Day); w.Write(n.Hour); w.Write((byte)n.Kind); w.Write(n.Text); w.Write(n.Site >= 0 ? SiteKey(n.Site) : ""); }
    }

    /// <summary>(3.25.0) Every leader's last known state (0 dead, 1 alive, 2 in a jail) and whether it was the player's doing.</summary>
    internal IReadOnlyDictionary<string, (byte State, bool Player)> Leaders => leaders;

    /// <summary>A saved chronicle. An unknown version starts afresh (logged) rather than reading garbage; sites match by their key (SiteOfKey).</summary>
    internal string? Read(Stream stream)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int v = r.ReadInt32();
        if (v != SaveVersion) return $"saved chronicle version {v} is not {SaveVersion}: starting afresh";
        started = r.ReadBoolean();
        hour = r.ReadInt64();
        day = r.ReadInt32();
        leaders.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) leaders[r.ReadString()] = (r.ReadByte(), r.ReadBoolean());
        seen.Clear(); now.Clear(); since.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string rec = r.ReadString(), s0 = r.ReadString(), n0 = r.ReadString();
            int si = r.ReadInt32();
            int s = SiteOfKey(rec);
            if (s < 0) continue;
            seen[s] = s0; now[s] = n0; since[s] = si;
        }
        clocks.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) clocks[r.ReadString()] = r.ReadInt32();
        news.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            int d = r.ReadInt32(), h = r.ReadInt32();
            var k = (NewsKind)r.ReadByte();
            string text = r.ReadString(), site = r.ReadString();
            news.Add(new(d, h, k, text, site.Length > 0 ? SiteOfKey(site) : -1));
        }
        version = -1;   // compare the leaders again at the first hour
        return null;
    }
}
