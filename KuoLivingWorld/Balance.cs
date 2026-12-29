using System.Numerics;

namespace KuoLivingWorld;

/// <summary>(3.20.0) The long game's numbers (war.toml <c>[balance]</c>); without the block nothing here changes the war.</summary>
sealed record LongGameFacts
{
    public int ShelterDays { get; init; } = 30;
    public int SiegesAtOnce { get; init; }
    public int SettleAfterDays { get; init; } = 20;
    public int SettleEveryDays { get; init; } = 20;
    public double SettleMinRatio { get; init; }
}

/// <summary>(3.20.0) A front two nations can't break through while the other's champion there lives free (Bast: Eyegore and Valtena): the holder's towns
/// within <see cref="Radius"/> of <see cref="Town"/> (0: all of them) are <see cref="Factor"/> times harder for the other nation to take.</summary>
sealed record FrontFact
{
    public List<string> Nations { get; init; } = [];
    public string Name { get; init; } = "";
    public string Town { get; init; } = "";
    public double Radius { get; init; }
    public double Factor { get; init; } = 1;
    public Dictionary<string, string> Guards { get; init; } = [];
}

/// <summary>(3.20.0) A nation that rises in force once an old enemy (<see cref="Fallen"/>) is dead or jailed.</summary>
sealed record SurgeFact
{
    public string Nation { get; init; } = "";
    public string Fallen { get; init; } = "";
    public double Men { get; init; }
    public double Chance { get; init; } = 1;
    public string News { get; init; } = "";
}

/// <summary>(3.20.0) The Traders Guild: while <see cref="Leader"/> lives free the weaker side of every war fights with <see cref="Share"/> more
/// strength, and a player its faction is not hostile to pays <see cref="Discount"/> less for recruits and arms.</summary>
sealed record BackerFact
{
    public string Faction { get; init; } = "";
    public string Leader { get; init; } = "";
    public double Share { get; init; }
    public double Discount { get; init; }
}

/// <summary>
/// (3.20.0, a Discord thread of 2026-12-27: "The United Cities and Holy Nation must go to war or they'll literally eat everyone else", "the minor rebel
/// factions need more protection early into the game", "They get horribly split up ... lose two outposts for every one that they gain", "a mechanic to
/// make it harder for either faction to breakthrough in Bast while Eyegore and Valtena are alive", "make the Shek explode in power if the player kills
/// the Bugmaster", "Longen is a war profiteer") The war's long game. Everything follows from the facts, the day and who lives: nothing is saved but the
/// days towns changed hands, which the war keeps already.
/// </summary>
sealed partial class Warfare
{
    LongGameFacts? B => facts.File.Balance;
    readonly Dictionary<string, bool> surgeSeen = new(StringComparer.Ordinal);      // not saved: only to tell the news once a surge begins

    bool Free(IPolitics g, string unique) => g.Unique(unique).State == 1;

    /// <summary>The squads a town counts for its holder: a town of its own at least <see cref="NationFact.GarrisonFloor"/>, one it took its row's.</summary>
    int SquadsOf(string town, string nation, int fallback = 0)
    {
        int own = facts.File.Defence.GetValueOrDefault(town, fallback);
        if (OwnNation(town) != nation) return ConquestsOf(town).FirstOrDefault(c => c.Nation == nation)?.DefenceSquads ?? own;
        return Math.Max(own, facts.NationsByKey.GetValueOrDefault(nation)?.GarrisonFloor ?? 0);
    }

    /// <summary>The share of a town's men its nation can send to war: a partner's (the Slave Traders, the Traders Guild) keep part of theirs home.</summary>
    double LevyShareOf(string town, string nation) =>
        OwnNation(town) == nation && facts.TownsByRecord.GetValueOrDefault(town)?.Faction is { } f
            && facts.NationsByKey.GetValueOrDefault(nation)?.Partners is { } p && p.TryGetValue(f, out double share) ? Math.Clamp(share, 0, 1) : 1;

    // ---------------------------------------------------------------- the early game

    /// <summary>Whether a town is safe from sieges: a small power's own town in the first days of a game. The player may still call an assault on it,
    /// and its nation may be raided.</summary>
    internal bool Sheltered(string enemy, string town, Options o) =>
        B is not null && o.ShelterDays > 0 && chronicle.Day <= o.ShelterDays && OwnNation(town) == enemy
        && facts.NationsByKey.GetValueOrDefault(enemy)?.Sheltered == true;

    /// <summary>Whether as many sieges as the rules allow stand against a nation already (those the player called and a common cause's strikes are not
    /// counted): its other enemies wait, or raid.</summary>
    bool Beset(string enemy, string by) =>
        B is { SiegesAtOnce: > 0 and var most } && assaults.Count(a => a.Kind == OpKind.Siege && a.Enemy == enemy && a.Nation != by && !a.Called && a.Answers.Length == 0) >= most;

    // ---------------------------------------------------------------- Bast

    /// <summary>How much harder a town is for <paramref name="attacker"/> to take: on a front of the two whose champion of the holder lives free.</summary>
    internal double FrontFactor(IWar g, int site, string holder, string? attacker)
    {
        double f = 1;
        foreach (var x in facts.File.Fronts)
        {
            if (attacker is null || attacker == holder || !x.Nations.Contains(attacker) || !x.Guards.TryGetValue(holder, out var guard) || !Free(g, guard)) continue;
            if (x.Radius <= 0) { f = Math.Max(f, x.Factor); continue; }
            int centre = chronicle.SiteOf(x.Town);
            if (centre < 0 || Vector2.DistanceSquared(XZ(g.SitePosition(centre)), XZ(g.SitePosition(site))) > x.Radius * x.Radius) continue;
            f = Math.Max(f, x.Factor);
        }
        return f;
    }

    // ---------------------------------------------------------------- a nation let loose

    SurgeFact? SurgeOf(IPolitics g, string nation) => facts.File.Surges.FirstOrDefault(s => s.Nation == nation && g.Known(s.Fallen) && !Free(g, s.Fallen));

    double SurgeMen(IPolitics g, string nation) => 1 + Math.Max(0, SurgeOf(g, nation)?.Men ?? 0);
    double SurgeChance(IPolitics g, string nation) => Math.Max(0, SurgeOf(g, nation)?.Chance ?? 1);

    // ---------------------------------------------------------------- the Traders Guild

    bool Backing(IPolitics g) => facts.File.Backer is { } b && g.Known(b.Leader) && Free(g, b.Leader);

    /// <summary>The strength the Guild's goods add to the weaker side of a war (1: none).</summary>
    internal double BackerFactor(IPolitics g, string nation, string enemy, Options o) =>
        nation != enemy && Backing(g) && Strength(g, nation, o) < Strength(g, enemy, o) ? 1 + Math.Max(0, facts.File.Backer!.Share) : 1;

    /// <summary>What the player pays of the war chest's prices: less while the Guild's master lives and his Guild is not hostile to them.</summary>
    internal double ChestShare(IPolitics g) =>
        facts.File.Backer is { Discount: > 0 } b && Backing(g) && (g is not IWar w || w.PlayerRelation(b.Faction) > -30) ? 1 - Math.Clamp(b.Discount, 0, 0.9) : 1;

    // ---------------------------------------------------------------- every political day

    /// <summary>The news of a surge, once it begins; then a ruin of its own a nation settles (a conquest row that <c>settles</c>).</summary>
    void LongGame(IWar g, int day, Options o)
    {
        foreach (var s in facts.File.Surges)
        {
            bool on = SurgeOf(g, s.Nation) is not null;
            if (surgeSeen.TryGetValue(s.Nation, out bool before) && on && !before && s.News.Length > 0) chronicle.Tell(NewsKind.War, s.News);
            surgeSeen[s.Nation] = on;
        }
        if (B is not { } b || !o.NationsSettle) return;
        foreach (var row in facts.File.Conquests.Where(c => c.Settles).GroupBy(c => c.Nation).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            string nation = row.Key;
            bool surge = SurgeOf(g, nation) is not null;
            int last = row.Max(c => takenOn.GetValueOrDefault(c.Town, int.MinValue));
            if (!surge && day < b.SettleAfterDays || last > int.MinValue && day - last < (surge ? 5 : b.SettleEveryDays)) continue;
            if (!HoldsTown(g, nation) || !Led(g, nation)) continue;
            foreach (var c in row.OrderBy(c => c.Town, StringComparer.Ordinal))
            {
                int site = chronicle.SiteOf(c.Town);
                if (site < 0 || chronicle.Town(site) is not { } t || g.Unique(c.Marker).State == 0) continue;
                if (HolderNation(g, site) is not null || chronicle.HoldingNow(g, site).Condition != "ruined" || g.PlayerAt(site) || g.SiteLoaded(site)) continue;
                g.SetMarker(c.Marker, dead: true);
                if (HolderNation(g, site) != nation) { g.SetMarker(c.Marker, dead: false); continue; }
                takenOn[c.Town] = day;
                ledger.Add((day, c.Town, "", nation, false));
                chronicle.Tell(NewsKind.War, $"{NationName(nation)} return to {t.Name}: its ruins are theirs again, and warriors hold them.", site);
                break;
            }
        }
    }

    /// <summary>What the Wars page says about all this.</summary>
    void LongGameLines(IPolitics g, Options o, List<string> list)
    {
        if (B is not null && o.ShelterDays > 0 && chronicle.Day <= o.ShelterDays && facts.File.Nations.Any(n => n.Sheltered))
            list.Add($"Until day {o.ShelterDays} no army storms the towns of {string.Join(", ", facts.File.Nations.Where(n => n.Sheltered).Select(n => Lower(n.Name)))}");
        foreach (var x in facts.File.Fronts)
        {
            var held = x.Guards.Where(k => g.Known(k.Value) && Free(g, k.Value)).Select(k => Lower(NationName(k.Key))).ToList();
            if (held.Count > 0) list.Add($"{x.Name}: neither side breaks through easily. The lines hold for {string.Join(" and ", held)} while their champion there lives free");
        }
        foreach (var s in facts.File.Surges) if (SurgeOf(g, s.Nation) is not null) list.Add($"{NationName(s.Nation)} march to war with all their strength");
        if (Backing(g)) list.Add("Longen sells to every side: the weaker side of each war fights with "
            + $"{facts.File.Backer!.Share * 100:0}% more strength while he lives free" + (ChestShare(g) < 1 ? $", and recruits and arms cost you {facts.File.Backer.Discount * 100:0}% less" : ""));
    }

    // ---------------------------------------------------------------- the size of an army in the world

    /// <summary>("150+ NPCs at Ark was kind of a nightmare on my machine") The share of an army's soldiers that are really made when the player limits
    /// them; the war counts each for as many men as he stands for, so an unseen siege is decided as before.</summary>
    internal static double HostShare(IWar g, Options o, int forces)
    {
        if (o.MostSoldiers <= 0) return 1;
        double made = ArmyMen(forces) * EngineUnit(g, o) * PlanScale(g, o);
        return Math.Clamp(o.MostSoldiers / Math.Max(1, made), 0.05, 1);
    }

    static double WarMen(IWar g, Options o, int engineMen, Assault a) => WarMen(g, o, engineMen) / HostShare(g, o, a.Forces);

    // ---------------------------------------------------------------- saves made before the new wars

    /// <summary>The saved wars are named by their place in the facts' list, and the wars 3.20.0 added stand before those of the player's own power: a
    /// save made before it has every later index moved on.</summary>
    void MoveOldWars(Func<WarFact, bool> isNew)
    {
        int added = facts.File.Wars.Count(isNew), first = facts.File.Wars.FindIndex(w => isNew(w));
        if (added == 0) return;
        int To(int i) => i >= first ? i + added : i;
        string Key(string k) => k.IndexOf('|') is > 0 and var at && int.TryParse(k[..at], out int i) ? $"{To(i)}{k[at..]}" : k;
        void Ints(SortedDictionary<int, int> d) { var old = d.ToList(); d.Clear(); foreach (var (k, v) in old) d[To(k)] = v; }
        void Keys(SortedDictionary<string, int> d) { var old = d.ToList(); d.Clear(); foreach (var (k, v) in old) d[Key(k)] = v; }
        Ints(truceUntil); Keys(lostInRow); Keys(regroupUntil); Keys(askedOn);
        var again = regrouped.Select(Key).ToList(); regrouped.Clear(); regrouped.UnionWith(again);
    }

    internal void SetTruceForCheck(int war, int until) => truceUntil[war] = until;
    internal int TruceUntilForCheck(int war) => truceUntil.GetValueOrDefault(war);
}
