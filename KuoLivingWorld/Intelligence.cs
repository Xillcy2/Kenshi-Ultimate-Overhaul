namespace KuoLivingWorld;

sealed partial class Warfare
{
    // Sorted for replay hashes and saves. A change of hands exposes the site permanently.
    readonly SortedDictionary<string, int> reports = new(StringComparer.Ordinal);
    const int Lead = 10, Confirmed = 30;
    static string ReportKey(string observer, string town) => observer + "|" + town;
    internal int Knowledge(string observer, string town)
    {
        if (!facts.TownsByRecord.TryGetValue(town, out var t) || !t.Concealed ||
            observer == OwnNation(town) || reports.ContainsKey(ReportKey("", town))) return Confirmed;
        return reports.GetValueOrDefault(ReportKey(observer, town));
    }

    bool CanTarget(string observer, string holder, TownFact t) =>
        !t.Concealed || holder != OwnNation(t.Town) || Knowledge(observer, t.Town) >= Confirmed;

    void Learn(string observer, string home, string town, int gain, string source)
    {
        int before = Knowledge(observer, town);
        if (before >= Confirmed) return;
        int now = Math.Min(Confirmed, before + gain);
        reports[ReportKey(observer, town)] = now;
        // No settlement name or linked site, even on confirmation. The player's map is separate.
        if (now == Confirmed)
            chronicle.Tell(NewsKind.War, $"{source} have confirmed a route to the stronghold of {NationName(home)} for {NationName(observer)}.");
        else if (before < Lead && now >= Lead)
            chronicle.Tell(NewsKind.War, $"{source} have given {NationName(observer)} a lead on the roads used by {NationName(home)}.");
    }

    void SearchHomes(IWar g, int day, Options o)
    {
        foreach (int site in chronicle.Tracked)
        {
            if (chronicle.Town(site) is not { Concealed: true } t || OwnNation(t.Town) is not { } home) continue;
            if (HolderNation(g, site) != home)
            {
                reports[ReportKey("", t.Town)] = Confirmed;
                continue;
            }
            foreach (var (i, war) in WarsOf(home))
            {
                string n = Other(war, home);
                if (Resting(i) || war.Chance * o.WarIntensity <= 0 || Knowledge(n, t.Town) >= Confirmed ||
                    !HoldsTown(g, n)) continue;
                // Offscreen searches make progress even if there are no public targets or patrol encounters.
                ulong seed = Rng.StableHash(ReportKey(n, t.Town)) ^ ((ulong)(uint)day << 24) ^ 0x1A73u;
                Learn(n, home, t.Town, g.Roll(seed) < .25 ? 2 : 1, "Scouts");
            }
        }
    }

    // A force intercepted on the road or repelled at the walls leaves clues for the defenders.
    void TraceAttack(IWar g, string observer, string attacker)
    {
        foreach (int site in chronicle.Tracked)
            if (chronicle.Town(site) is { Concealed: true } t && OwnNation(t.Town) == attacker && HolderNation(g, site) == attacker)
                Learn(observer, attacker, t.Town, 5, "Reports from the defenders");
    }

    void WriteReports(BinaryWriter w)
    {
        w.Write(reports.Count);
        foreach (var (key, value) in reports) { w.Write(key); w.Write(value); }
    }

    void RememberOrder(string nation, string town)
    {
        if (facts.TownsByRecord.GetValueOrDefault(town)?.Concealed == true)
            reports[ReportKey(nation, town)] = Confirmed;
    }

    void ReadReports(BinaryReader r, int version)
    {
        reports.Clear();
        if (version >= 9)
        {
            int count = r.ReadInt32();
            if (count is < 0 or > 100000) throw new InvalidDataException("Invalid intelligence report count");
            for (int i = 0; i < count; ++i) reports[r.ReadString()] = Math.Clamp(r.ReadInt32(), 0, Confirmed);
        }
        else
        {
            // A campaign already under way in an earlier save knows its destination.
            foreach (var a in assaults) RememberOrder(a.Nation, a.Town);
        }
    }
}
