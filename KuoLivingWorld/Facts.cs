using System.Text.Json;
using System.Text.Json.Serialization;

namespace KuoLivingWorld;

/// <summary>
/// kuo-world.json, written by the overhaul's toolchain (`kuo.py codelayer --write`): which uniques the town tables read, every table's outcomes
/// with the condition each stands for and whose faction it is, the factions' names, and the recovery clocks. The code layer never decides
/// politics of its own: it reads what the data layer decided (architecture rule 7).
/// </summary>
sealed record FactsFile
{
    public string Format { get; init; } = "";
    public string Build { get; init; } = "";
    public Dictionary<string, string> Factions { get; init; } = [];
    public List<LeaderFact> Leaders { get; init; } = [];
    public List<TownFact> Towns { get; init; } = [];
    public List<ClockFact> Recovery { get; init; } = [];
    // (format 3, Phase 10) nations, wars, conquests, the war assaults, the numbers of the code layer and the career.
    public List<NationFact> Nations { get; init; } = [];
    public List<WarFact> Wars { get; init; } = [];
    public List<ConquestFact> Conquests { get; init; } = [];
    public Dictionary<string, string> WarCampaigns { get; init; } = [];
    public WarRules WarRules { get; init; } = new();
    public CareerRules Career { get; init; } = new();
    public Dictionary<string, int> Defence { get; init; } = [];
    // (format 4, war by strength) powers that take no side, and the numbers of the skirmishes.
    public List<NeutralFact> Neutrals { get; init; } = [];
    public SkirmishRules Skirmish { get; init; } = new();
    // (format 5, the player's hand in the war, 1.2.0) the numbers of called assaults, the war chest, alliances, deeds, reinforced towns; the
    // pairs of nations that may ally, the deeds that bring recruits, the reinforced rows of the nations' main towns.
    public InfluenceRules Influence { get; init; } = new();
    public List<AllianceFact> AllianceOptions { get; init; } = [];
    public List<DeedFact> Deeds { get; init; } = [];
    public List<ReinforceFact> Reinforced { get; init; } = [];
    // (Kenshi Races R5) uniques of ours that nothing spawns: dead while the race layer is on, alive while it is off (a table row gated on one holds
    // only with Kenshi Races: the Tidebound's Throne of the Crab).
    public List<RaceMarkerFact> RaceMarkers { get; init; } = [];
    // (3.4.0) the world states that are true while the player serves a nation (ServiceStates)
    public List<ServiceStateFact> ServiceStates { get; init; } = [];
    // (KUO Standalone) the edition these facts are for (the toolchain's edition.facts_block); absent for the normal Kenshi Ultimate Overhaul.
    public EditionFact? Edition { get; init; }
    // (3.8.0, the balance pass, still format 5: optional) the economy the overhaul's amounts were set against, and the rules of the player's own power
    public EconomyRules Economy { get; init; } = new();
    public RealmRules Realm { get; init; } = new();
    // (3.9.0, a Discord question: "If a certain faction is having difficulty defending, why won't they seek aid or alliance from other factions?",
    // still format 5: optional) nations of a common cause that call on each other when a shared enemy presses them, and the numbers of their pacts
    public AidRules Aid { get; init; } = new();
    public List<CauseFact> CommonCauses { get; init; } = [];
    // (3.20.0, optional) the long game (Balance.cs) and the weapon makers made one (Household.cs OldMakers)
    public LongGameFacts? Balance { get; init; }
    public List<FrontFact> Fronts { get; init; } = [];
    public List<SurgeFact> Surges { get; init; } = [];
    /// <summary>(3.25.0) What a town gives whoever storms it.</summary>
    public List<SpoilsFact> Spoils { get; init; } = [];
    public BackerFact? Backer { get; init; }
    public Dictionary<string, string> MergedMakers { get; init; } = [];
    // (3.10.0, a Discord request: musters before an assault and ambushes the player lays; still format 5: optional, absent = off) the normal KUO's
    // war.toml has them, KUO Standalone's does not
    public MusterRules? Muster { get; init; }
    public SortieRules? Sortie { get; init; }
    // (3.11.0, a Discord thread of 2026-12-16: "once you're allies, all they really do is stop charging you taxes", "the major cities feel peaceful";
    // still format 5: optional, absent = the numbers below) what an ally of the player does for them, and the fighting near cities
    public AlliesRules Allies { get; init; } = new();
    public CitiesRules Cities { get; init; } = new();

    internal const string ExpectedFormat = "kuo-world/5";

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    internal static FactsFile Parse(string json) => JsonSerializer.Deserialize<FactsFile>(json, Options) ?? new FactsFile();

    /// <summary>(3.7.0) Each leader with the factions that put a bounty on her, from the game's merged data (so a mod's change to a record counts).
    /// <paramref name="bountyFactions"/>: a record's <c>bounty factions</c>, or null when the game has no such record. <paramref name="outlaws"/>: how
    /// many leaders their own nation wants.</summary>
    internal FactsFile WithWantedBy(Func<string, IReadOnlyList<string>?> bountyFactions, out int outlaws)
    {
        var nationOf = Nations.SelectMany(n => n.Factions.Select(f => (f, n.Key))).GroupBy(p => p.f, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
        outlaws = 0;
        var list = new List<LeaderFact>(Leaders.Count);
        foreach (var l in Leaders)
        {
            var wanted = bountyFactions(l.Id) is { Count: > 0 } b ? b.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() : [];
            if (l.Faction is { } lf && nationOf.TryGetValue(lf, out var own) && wanted.Any(w => nationOf.GetValueOrDefault(w) == own)) outlaws++;
            list.Add(wanted.Count == 0 && l.WantedBy.Count == 0 ? l : l with { WantedBy = wanted });
        }
        return this with { Leaders = list };
    }

    /// <summary>(3.8.0) Every table town's squads counted in the player's own game (<paramref name="count"/>: the placed town record's resident and bar
    /// squads in the merged data, null when the game has no such record), so another mod's bigger or smaller garrisons count in the war. A town the game
    /// lacks keeps the build's number. <paramref name="differ"/>: how many counts are not the build's; <paramref name="example"/>: the largest change.</summary>
    internal FactsFile WithLiveDefence(Func<string, int?> count, out int counted, out int differ, out string example)
    {
        counted = 0;
        differ = 0;
        example = "";
        int most = 0;
        BuiltTotal = LiveTotal = 0;
        var d = new Dictionary<string, int>(Defence.Count, StringComparer.Ordinal);
        foreach (var (town, built) in Defence.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (count(town) is not { } live) { d[town] = built; continue; }
            counted++;
            d[town] = live;
            BuiltTotal += Math.Max(0, built);
            LiveTotal += Math.Max(0, live);
            if (live == built) continue;
            differ++;
            if (Math.Abs(live - built) > most)
            {
                most = Math.Abs(live - built);
                string name = Towns.FirstOrDefault(t => t.Town == town)?.Name ?? town;
                example = $"{name} {built} -> {live}";
            }
        }
        return this with { Defence = d };
    }

    /// <summary>(3.8.0) The squads of the counted towns in the overhaul's build and in the player's game, from the last <see cref="WithLiveDefence"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore] internal static long BuiltTotal { get; private set; }
    [System.Text.Json.Serialization.JsonIgnore] internal static long LiveTotal { get; private set; }

    /// <summary>The garrison scale for those totals (1 when nothing was counted), kept within 0.5 to 3.</summary>
    internal static double ScaleOf(long built, long live) => built <= 0 || live <= 0 ? 1 : Math.Round(Math.Clamp(live / (double)built, 0.5, 3), 2);

    /// <summary>(Kenshi Races R4) The facts without the peoples only the race patch brings (leaders, towns and clocks marked
    /// <c>needs: kenshi.races</c>) when the race layer is off: their heads never spawn and their homes stay ruins, so the chronicle must not
    /// name them. <paramref name="dropped"/>: how many facts were left out.</summary>
    internal FactsFile WithRaceLayer(bool on, out int dropped)
    {
        if (on) { dropped = 0; return this; }
        List<LeaderFact> l = [.. Leaders.Where(x => x.Needs is null)];
        List<TownFact> t = [.. Towns.Where(x => x.Needs is null)];
        List<ClockFact> r = [.. Recovery.Where(x => x.Needs is null)];
        // (Kenshi Races R5) the nations, wars and neutral powers only the race layer brings, and everything that names a nation left out
        List<NationFact> n = [.. Nations.Where(x => x.Needs is null)];
        var keep = new HashSet<string>(n.Select(x => x.Key), StringComparer.Ordinal);
        List<WarFact> w = [.. Wars.Where(x => x.Needs is null && keep.Contains(x.A) && keep.Contains(x.B))];
        List<NeutralFact> u = [.. Neutrals.Where(x => x.Needs is null)];
        List<ConquestFact> c = [.. Conquests.Where(x => keep.Contains(x.Nation))];
        List<AllianceFact> a = [.. AllianceOptions.Where(x => keep.Contains(x.A) && keep.Contains(x.B))];
        List<DeedFact> d = [.. Deeds.Where(x => keep.Contains(x.Nation) && (x.From.Length == 0 || keep.Contains(x.From)))];
        List<ReinforceFact> f = [.. Reinforced.Where(x => keep.Contains(x.Nation))];
        // (3.9.0) a common cause keeps only the nations the game has; one left with fewer than two is no cause
        List<CauseFact> k = [.. CommonCauses.Select(x => x with { Nations = [.. x.Nations.Where(keep.Contains)] }).Where(x => x.Nations.Count >= 2)];
        int causeChanges = CommonCauses.Count - k.Count + k.Count(x => CommonCauses.First(y => y.Key == x.Key).Nations.Count != x.Nations.Count);
        dropped = Leaders.Count - l.Count + Towns.Count - t.Count + Recovery.Count - r.Count + Nations.Count - n.Count + Wars.Count - w.Count
                  + Neutrals.Count - u.Count + Conquests.Count - c.Count + AllianceOptions.Count - a.Count + Deeds.Count - d.Count + Reinforced.Count - f.Count
                  + causeChanges;
        return dropped == 0 ? this : this with { Leaders = l, Towns = t, Recovery = r, Nations = n, Wars = w, Neutrals = u, Conquests = c,
                                                 AllianceOptions = a, Deeds = d, Reinforced = f, CommonCauses = k };
    }
}

/// <summary>(KUO Standalone) An edition of the overhaul other than the normal one: its name and file, the suffix of its record ids, the mods it needs
/// and the ones it cannot run beside (with what to say), and whether saves made with it can need the old-save town repair.</summary>
sealed record EditionFact
{
    public string Name { get; init; } = "";
    public string File { get; init; } = "";
    public string IdSuffix { get; init; } = "";
    public List<string> Required { get; init; } = [];
    public List<ConflictFact> Conflicts { get; init; } = [];
    public bool RepairTowns { get; init; }
}

/// <summary>(KUO Standalone) A mod an edition cannot run beside, and the one sentence the player is told when it is enabled too.</summary>
sealed record ConflictFact
{
    public string File { get; init; } = "";
    public string Say { get; init; } = "";
}

sealed record LeaderFact
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Faction { get; init; }
    public string? Seat { get; init; }
    public string Starts { get; init; } = "alive";
    public string Rank { get; init; } = "leader";
    /// <summary>(Kenshi Races R4) "kenshi.races": a head of a people only the race patch brings.</summary>
    public string? Needs { get; init; }
    /// <summary>(3.7.0) The factions that put a bounty on the leader: her record's <c>bounty factions</c>, read from the game's data at load
    /// (<see cref="FactsFile.WithWantedBy"/>). A leader her own nation wants is an outlaw of it (Tora the Fearless, cast out of the Shek Kingdom):
    /// bringing her down serves that nation, it does not betray it.</summary>
    public List<string> WantedBy { get; init; } = [];
}

sealed record TownFact
{
    public bool Concealed { get; init; }
    public string Town { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Faction { get; init; }
    public string? Restored { get; init; }
    public List<RowFact> Rows { get; init; } = [];
    public string? Place { get; init; }
    public string? PlacedCondition { get; init; }
    /// <summary>(Kenshi Races R4) "kenshi.races": a people's home, a ruin without the race patch.</summary>
    public string? Needs { get; init; }
}

sealed record RowFact
{
    public string Record { get; init; } = "";
    public string Name { get; init; } = "";
    public string Condition { get; init; } = "normal";
    public string? Faction { get; init; }
    /// <summary>(KUO Standalone, Task 3.2) A <c>[[claim_town]]</c> row: whose claim, where its people come from and the squads copied for it.
    /// Null on every other row.</summary>
    public ClaimFact? Claim { get; init; }
}

/// <summary>(KUO Standalone) A claim row's <c>claim</c>: the power's key, its people ("keep", "from" or "squads") and {copy: source squad}
/// for every squad copied for the power (the housing check, <c>KuoLivingWorldCheck claims</c>, compares a copy with its source).</summary>
sealed record ClaimFact
{
    public string Power { get; init; } = "";
    public string People { get; init; } = "";
    public Dictionary<string, string> Copies { get; init; } = [];
}

sealed record ClockFact
{
    public string Town { get; init; } = "";
    public string Name { get; init; } = "";
    public string Marker { get; init; } = "";
    public string Fact { get; init; } = "";
    public List<string> Ruined { get; init; } = [];
    public List<string> Resettled { get; init; } = [];
    public int Days { get; init; } = 30;
    public string? Faction { get; init; }
    /// <summary>The leaders of the town's own faction the table reads: settlers come back only while one of them lives free.</summary>
    public List<string> Own { get; init; } = [];
    /// <summary>(Kenshi Races R4) "kenshi.races": a people's home's clock.</summary>
    public string? Needs { get; init; }
}

sealed record NationFact
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Colour { get; init; } = "#c0c0c0";
    public List<string> Factions { get; init; } = [];
    /// <summary>(3.4.0, optional) The faction that leads it, the first the design names: its ranks and standing are what a career gives, and what it
    /// thinks of the player is what the nation thinks of them. <see cref="Factions"/> is sorted by id, which puts the Slave Traders first for the
    /// United Cities: until 3.3.0 their career gave the Slave Traders' ranks and standing.</summary>
    public string Lead { get; init; } = "";
    /// <summary><see cref="Lead"/>; the first of <see cref="Factions"/> when the facts name none (the offline checks' facts).</summary>
    internal string LeadFaction => Lead.Length > 0 ? Lead : Factions.FirstOrDefault() ?? "";
    /// <summary>(format 4) How hard its men fight: strength = men x prowess.</summary>
    public double Prowess { get; init; } = 1;
    /// <summary>(KUO Standalone, Task 5.5, optional) Its last town is never stormed: Meitou raises an army only from a nation's own towns, so a nation
    /// that lost its last one could never march again. Raids and ambushes still strike it.</summary>
    public bool KeepLastTown { get; init; }
    /// <summary>(3.20.0) A small power: no nation storms its own towns in the first days of a game (Balance.cs).</summary>
    public bool Sheltered { get; init; }
    /// <summary>(3.20.0) It only raids (the Reavers, the Hook Raiders): no one can enter its service.</summary>
    public bool RaidsOnly { get; init; }
    /// <summary>(3.20.0) A town of its own counts at least this many squads in the war.</summary>
    public int GarrisonFloor { get; init; }
    /// <summary>(3.20.0) Its partner factions and the share of their towns' men it can send to war.</summary>
    public Dictionary<string, double> Partners { get; init; } = [];
    /// <summary>(format 4) The chronicle's words for its road traffic when it is ambushed.</summary>
    public string Patrol { get; init; } = "patrol";
    public string Caravan { get; init; } = "caravan";
    /// <summary>(Kenshi Races R5) "kenshi.races": a nation only the race layer brings (left out, with its wars, while it is off).</summary>
    public string? Needs { get; init; }
}

/// <summary>(Kenshi Races R5) A race marker: a unique of ours that nothing spawns, dead while the race layer is on.</summary>
sealed record RaceMarkerFact
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Faction { get; init; }
}

/// <summary>(format 4) A power that takes no side: a town it holds now is neutral ground, never attacked, where armies may gather.</summary>
sealed record NeutralFact
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public List<string> Factions { get; init; } = [];
    /// <summary>(Kenshi Races R5) "kenshi.races": a neutral people only the race layer brings.</summary>
    public string? Needs { get; init; }
}

sealed record WarFact
{
    public string A { get; init; } = "";
    public string B { get; init; } = "";
    public double Chance { get; init; } = 0.2;
    /// <summary>(Kenshi Races R5) "kenshi.races": a war only the race layer brings.</summary>
    public string? Needs { get; init; }
    /// <summary>(KUO Standalone, Task 5.3) <c>when_held</c>: the war waits until both nations hold a town, then breaks out once (a nation that rises
    /// with a claim). False when the facts leave it out.</summary>
    public bool WhenHeld { get; init; }
    /// <summary>(3.20.0) A war this version added: saves made before it number the later wars without it.</summary>
    public bool Added { get; init; }
    /// <summary>(3.24.0) <c>when_fallen</c>: the war waits until this leader is dead or jailed, then breaks out once; <see cref="News"/> is what the
    /// chronicle says that day.</summary>
    public string? WhenFallen { get; init; }
    public string? News { get; init; }
    /// <summary>(3.24.0) A war that version added, after every war of the design: saves made before it number the wars after it without it.</summary>
    public bool Later { get; init; }
    /// <summary>The war waits for something (<see cref="WhenHeld"/>, <see cref="WhenFallen"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Waiting => WhenHeld || WhenFallen is { Length: > 0 };
}

/// <summary>A conquest row of a town table: <see cref="Record"/> holds while <see cref="Marker"/> is dead (and no earlier marker of the town is).</summary>
sealed record ConquestFact
{
    public string Town { get; init; } = "";
    public string Name { get; init; } = "";
    public string Nation { get; init; } = "";
    public string? Faction { get; init; }
    public string Marker { get; init; } = "";
    public string Record { get; init; } = "";
    public string Garrison { get; init; } = "";
    public int Order { get; init; }
    public int DefenceSquads { get; init; }
    /// <summary>(KUO Standalone, Task 5.1 Step 4b) A claimant's "held again" row (<c>again</c>): the town a power claims, taken back from an enemy. Its
    /// marker lives again as soon as the claim gives the claimant the town anyway (<see cref="Warfare"/>'s EndHeldAgain); false when the facts leave
    /// it out.</summary>
    public bool Again { get; init; }
    /// <summary>(3.20.0) The row of a ruin the nation settles by itself (Balance.cs LongGame), not one it storms.</summary>
    public bool Settles { get; init; }
}

sealed record WarRules
{
    public double AssaultChancePerDay { get; init; } = 0.2;
    public int CooldownDays { get; init; } = 3;
    public double SiegeHours { get; init; } = 3;
    public double LoadedGiveUpHours { get; init; } = 8;
    public int TruceAfterDefeats { get; init; } = 3;
    public int TruceDays { get; init; } = 20;
    /// <summary>(3.7.0) How much a raid beaten off counts towards <see cref="TruceAfterDefeats"/> (a siege thrown back counts 1).</summary>
    public double TruceRaidWeight { get; init; } = 0.5;
    /// <summary>(3.7.0) A nation asks for a truce only when it is losing the war: weaker than its enemy (strength ratio below 1), or war-weary
    /// (its recent losses at least this share of its men). Otherwise it pulls back to regroup.</summary>
    public double TruceWeariness { get; init; } = 0.3;
    /// <summary>(3.7.0) The nation asked refuses a truce when it is at least this many times as strong as the asker and not war-weary itself.</summary>
    public double TruceRefuseRatio { get; init; } = 1.5;
    /// <summary>(3.7.0) Days before a nation refused a truce may ask the same enemy again.</summary>
    public int TruceAskDays { get; init; } = 10;
    /// <summary>(3.7.0) Days a nation that pulls back to regroup sends no attack against that enemy.</summary>
    public int RegroupDays { get; init; } = 4;
    /// <summary>(3.7.0) Its next siege of that enemy marches with this many times its usual army.</summary>
    public double RegroupArmy { get; init; } = 1.5;
    public double DefencePerSquad { get; init; } = 4;
    public double DefenceWalls { get; init; } = 1.5;
    public double GarrisonShock { get; init; } = 0.5;
    public int ConquestCooldownDays { get; init; } = 8;
}

/// <summary>(format 4) The design's [skirmish] numbers (development/war-by-strength-design.md in the overhaul's notes).</summary>
sealed record SkirmishRules
{
    public bool ByStrength { get; init; } = true;
    public double LevyShare { get; init; } = 0.06;
    public int ArmyMin { get; init; } = 12;
    public int ArmyMax { get; init; } = 80;
    public double OffensiveRatio { get; init; } = 0.6;
    public double RaidingRatio { get; init; } = 0.25;
    public double SiegeMinOdds { get; init; } = 0.4;
    public double EasySiegeOdds { get; init; } = 0.75;
    public double RaidMinOdds { get; init; } = 0.35;
    public double RaidShare { get; init; } = 0.5;
    public int RaidMin { get; init; } = 8;
    public int RaidMax { get; init; } = 24;
    public double RaidDefence { get; init; } = 0.6;
    public double RaidHours { get; init; } = 1.5;
    public double RaidShock { get; init; } = 0.7;
    public int RaidDays { get; init; } = 5;
    public double Reach { get; init; } = 45000;
    public List<double> AmbushChance { get; init; } = [0.25, 0.45, 0.6];
    public List<int> AmbushBand { get; init; } = [4, 12];
    public double AmbushEdge { get; init; } = 1.5;
    public List<int> PatrolMen { get; init; } = [5, 10];
    public List<int> CaravanMen { get; init; } = [3, 8];
    public double CaravanShare { get; init; } = 0.4;
    public double PressureCut { get; init; } = 0.1;
    public int PressureMax { get; init; } = 3;
    public int PressureDays { get; init; } = 3;
    public double AttritionRecovery { get; init; } = 0.1;
    public double AttritionCap { get; init; } = 0.5;
    public double InterceptChance { get; init; } = 0.35;
    public double InterceptAfterHours { get; init; } = 0.5;
    public double StagingRange { get; init; } = 45000;

    internal double AmbushChanceOf(int posture) => AmbushChance.Count > posture ? AmbushChance[posture] : 0;
    internal (int Lo, int Hi) Range(List<int> v, int lo, int hi) => v.Count == 2 ? (Math.Min(v[0], v[1]), Math.Max(v[0], v[1])) : (lo, hi);
}

/// <summary>(format 5) The design's [influence] numbers: what the player can do to the war (development/players-hand-in-war-handoff.md in the
/// overhaul's notes).</summary>
sealed record InfluenceRules
{
    public int CallRank { get; init; } = 2;
    public int CallCooldownDays { get; init; } = 7;
    public int MeritCalled { get; init; } = 60;
    public long RecruitPrice { get; init; } = 400;
    public int RecruitStep { get; init; } = 10;
    public double RecruitCap { get; init; } = 0.5;
    /// <summary>(3.23.0, Friends.cs) A power the player does not serve takes at least this many recruits; days between requests to stand with one;
    /// what a won battle beside it adds to its relation; a small power has less than this share of the strongest nation's strength. Not in the design
    /// files: these are the numbers. (120 men: Standalone's Flotsam Ninjas, strength 17, reach the 143 that storms weak towns; 100 left them at 139.)</summary>
    public double FriendCapMin { get; init; } = 120;
    public double FriendSmall { get; init; } = 0.34;
    /// <summary>(3.23.0) Nations no one asks the player to stand with: the Reavers keep slaves, and the game holds them hostile to none of those who
    /// would ask. The player may still pay for their recruits.</summary>
    public List<string> FriendNever { get; init; } = ["reavers"];
    public int FriendAskDays { get; init; } = 4;
    public float FriendRelation { get; init; } = 3;
    public double RecruitDecay { get; init; } = 0.03;
    public long ArmsPrice { get; init; } = 20000;
    public double ArmsBonus { get; init; } = 0.15;
    public int ArmsDays { get; init; } = 30;
    public int AllianceRank { get; init; } = 4;
    public long AlliancePrice { get; init; } = 10000;
    public int AllianceDays { get; init; } = 60;
    public double AllyShare { get; init; } = 0.15;
    public int RecruitsForCapture { get; init; } = 10;
    public int MenPerFreed { get; init; } = 2;
    public double ReinforceAt { get; init; } = 0.25;
    public int FocusDays { get; init; } = 10;
    // (1.3.0, the player's fight in the war; a facts file without them: these defaults)
    /// <summary>Men of a nation at war a soldier the player kills counts in its losses, and one the player knocks down (he comes back).</summary>
    public double PlayerKillMen { get; init; } = 1.0;
    public double PlayerKnockoutMen { get; init; } = 0.5;
    /// <summary>At most this many men a political day of one nation's losses come from the player's blows.</summary>
    public double PlayerLossCap { get; init; } = 20;
}

/// <summary>(format 5) Two nations that may ally against a common enemy, when the player brokers it.</summary>
sealed record AllianceFact
{
    public string A { get; init; } = "";
    public string B { get; init; } = "";
}

/// <summary>(3.9.0, still format 5: optional) The design's [aid] numbers: when nations of a common cause call on each other, and what their pact
/// does. A nation is pressed by an enemy when that enemy lays siege to a town it holds, or took one of its towns in the last <see cref="PressedDays"/>
/// days; it then calls on the others of its cause at war with that enemy. A pact lasts <see cref="PactDays"/> days (pressed again: longer); each member
/// counts <see cref="Share"/> of the other's strength against the common enemy, and when the enemy besieges one member (or one member marches on the
/// enemy), the others strike the enemy's town nearest to them (a siege at their posture's odds, else a raid at <see cref="StrikeOdds"/>). An enemy
/// struck on a second front (a member's operation under way against it, or ended in the last <see cref="DrawnHours"/> hours) fights an unseen
/// siege or raid against another member with <see cref="DrawnShare"/> of its strength drawn off.</summary>
sealed record AidRules
{
    public int PressedDays { get; init; } = 10;
    public int PactDays { get; init; } = 30;
    public double Share { get; init; } = 0.15;
    public double DrawnShare { get; init; } = 0.25;
    public double DrawnHours { get; init; } = 12;
    public double StrikeOdds { get; init; } = 0.3;
}

/// <summary>(3.11.0, still format 5: optional) The design's [allies] numbers: what a faction allied with the player does for them. A faction is the
/// player's ally while its relation to the player is at least <see cref="Relation"/> (the game's own ally threshold). Relief: when a nation's siege
/// or raid comes to a town of the player's own power, or to the town the player's people stand in, up to <see cref="Columns"/> allied nations
/// (nearest first) that are at war with or hostile to the attacker, friendly enough to the town's holder, with a town of their own within
/// <see cref="Reach"/> and nothing else under way, send a relief column (<see cref="ArmyShare"/> of their army), each with the chance of its
/// relation / 100 (half at the threshold, sure at 100). Seen, the column fights; unseen, its men standing add to the town's defence. Trade: a shop
/// whose people are the player's ally sells to the player for <see cref="BuyDiscount"/> less at the threshold, up to <see cref="BuyDiscountMax"/>
/// at relation 100, and pays <see cref="SellBonus"/> up to <see cref="SellBonusMax"/> more.</summary>
sealed record AlliesRules
{
    public double Relation { get; init; } = 50;
    public double Reach { get; init; } = 60000;
    public int Columns { get; init; } = 1;
    public double ArmyShare { get; init; } = 0.5;
    public double BuyDiscount { get; init; } = 0.1;
    public double BuyDiscountMax { get; init; } = 0.2;
    public double SellBonus { get; init; } = 0.1;
    public double SellBonusMax { get; init; } = 0.2;
}

/// <summary>(3.11.0, still format 5: optional) The design's [cities] numbers: fighting near the cities. A raid on a city or capital falls on its
/// outskirts (farms, gates, the roads in): it meets <see cref="OutskirtsDefence"/> of the town's garrison without the walls, where a raid on another
/// town meets the skirmish rules' raid_defence of it with them; and raiders pick a city as if it were <see cref="Pull"/> times nearer. Once a day,
/// a city the player's people stand in draws, with the chance <see cref="PlayerChance"/> (times "How often skirmishes happen"), a raid of the
/// nearest nation at war with its holder that has nothing under way, its town within reach, at odds of at least <see cref="PlayerMinOdds"/>.</summary>
sealed record CitiesRules
{
    public double OutskirtsDefence { get; init; } = 0.35;
    public double Pull { get; init; } = 1.5;
    public double PlayerChance { get; init; } = 0.35;
    public double PlayerMinOdds { get; init; } = 0.15;
}

/// <summary>(3.9.0) Nations of a common cause (the design's [[common_cause]]): they call on each other for aid against a shared enemy.</summary>
sealed record CauseFact
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public List<string> Nations { get; init; } = [];
}

/// <summary>
/// (3.10.0, still format 5: optional; absent: no musters) The design's [muster] numbers (a Discord request, 2026-12-08: "staging areas for raids,
/// sieges etc. So you get a message that you have to meet at point X for an assault ... Then the army leaves from there at a previously determined
/// time. Possibly with consequences for not showing up with sufficient manpower for a number of times."). Before the nation the player serves marches
/// (a siege, or a raid when <see cref="Raids"/>), and the player's nearest person could reach its muster town in time, it summons them: the army
/// leaves the muster town <see cref="SpareHours"/> plus the walk there at <see cref="KmPerHour"/> after the summons, at least
/// <see cref="LeadMinHours"/> and at most <see cref="LeadMaxHours"/> (a player further away is not summoned: the army marches at once, as before).
/// The player must be there with <see cref="Men"/>[their rank] of their people standing (a raid: <see cref="RaidMenShare"/> of it, at least one),
/// within <see cref="RadiusShare"/> of the town's radius. Answered: <see cref="MeritAnswered"/>; too few: <see cref="MeritShort"/>; nobody:
/// <see cref="MeritMissed"/>. The musters failed since the last one answered (forgotten after <see cref="ForgetDays"/> days) bring a reprimand at
/// <see cref="ReprimandAfter"/> (<see cref="MeritReprimand"/>, and the nation thinks <see cref="RelationReprimand"/> less of the player) and a
/// dismissal from its service at <see cref="DismissAfter"/> (0: never).
/// </summary>
sealed record MusterRules
{
    public double LeadMinHours { get; init; } = 6;
    public double LeadMaxHours { get; init; } = 24;
    public double SpareHours { get; init; } = 3;
    public double KmPerHour { get; init; } = 0.6;
    public List<int> Men { get; init; } = [1, 1, 2, 3, 5, 8];
    public bool Raids { get; init; } = true;
    public double RaidMenShare { get; init; } = 0.5;
    public double RadiusShare { get; init; } = 1.5;
    public int MeritAnswered { get; init; } = 5;
    public int MeritShort { get; init; } = -5;
    public int MeritMissed { get; init; } = -10;
    public int ReprimandAfter { get; init; } = 3;
    public int MeritReprimand { get; init; } = -30;
    public double RelationReprimand { get; init; } = 5;
    public int DismissAfter { get; init; } = 5;
    public int ForgetDays { get; init; } = 30;

    /// <summary>The people a muster asks of a player of this rank (a raid: its share, at least one).</summary>
    internal int NeedFor(int rank, bool raid)
    {
        int need = Men.Count == 0 ? 1 : Math.Max(1, Men[Math.Clamp(rank, 0, Men.Count - 1)]);
        return raid ? Math.Max(1, (int)Math.Ceiling(need * Math.Clamp(RaidMenShare, 0, 1))) : need;
    }
}

/// <summary>
/// (3.10.0, still format 5: optional; absent: no ambushes the player lays) The design's [sortie] numbers (the same Discord thread: "Would it be possible
/// to do this with ambushes at all? So you follow a certain path into and out of an enemy area looking for opportunities. With a start and end-timer
/// possibly. If you find and attack a patrol or caravan the timer stops within 1/2/3 ingame hours and scores get tallied?"). From <see cref="Rank"/>,
/// the player who serves a nation may lie in wait on the roads near a town of a nation at war with it (the <see cref="Towns"/> nearest to them):
/// their people must reach the roads (within <see cref="Area"/> game units of the town's centre) within <see cref="ReachHours"/>, then wait there
/// up to <see cref="HuntHours"/>. The first blow that knocks down or kills someone of a patrol or a caravan (a roaming squad) of a nation at war with
/// the one they serve springs the ambush; the setting "Ambush fight hours" (1 to 3) later it is scored: <see cref="KillPoints"/> for each killed,
/// <see cref="DownPoints"/> for each knocked out, <see cref="CaravanPoints"/> when a caravan was struck; merit is <see cref="MeritPerPoint"/> a point,
/// at most <see cref="MeritMax"/>, and the town's roads count <see cref="Pressure"/> ambushes more (its garrison is worn down as by the nations' own
/// ambushes). <see cref="CooldownHours"/> after one ends the next may be laid.
/// </summary>
sealed record SortieRules
{
    public int Rank { get; init; }
    public int Towns { get; init; } = 8;
    public double Area { get; init; } = 15000;
    public double ReachHours { get; init; } = 24;
    public double HuntHours { get; init; } = 12;
    public double KillPoints { get; init; } = 1;
    public double DownPoints { get; init; } = 0.5;
    public double CaravanPoints { get; init; } = 3;
    public double MeritPerPoint { get; init; } = 2;
    public int MeritMax { get; init; } = 30;
    public int Pressure { get; init; } = 1;
    public double CooldownHours { get; init; } = 12;
}

/// <summary>(format 5) A deed that brings a nation recruits: <c>freed_slaves</c> (slaves and former slaves the player's squad brings to one of its
/// towns) or <c>freed_captives</c> (people seen held captive in a town of <see cref="From"/>, brought to one of its towns); people of
/// <see cref="Factions"/> (the slave factions) count too.</summary>
sealed record DeedFact
{
    public string Nation { get; init; } = "";
    public string Kind { get; init; } = "";
    public string From { get; init; } = "";
    public List<string> Factions { get; init; } = [];
    /// <summary>Factions whose towns are prisons of <see cref="From"/> too (Rebirth, the Holy Nation's slave camp, is its own faction).</summary>
    public List<string> Prisons { get; init; } = [];
}

/// <summary>(3.25.0) A town full of captives (Rebirth): <see cref="Men"/> recruits for the nation that takes it from its own people, with the news; a
/// nation of <see cref="Slavers"/> puts them in its army as slaves (<see cref="SlaverNews"/>). {0} is the nation.</summary>
sealed record SpoilsFact
{
    public string Town { get; init; } = "";
    public double Men { get; init; }
    public string News { get; init; } = "";
    public List<string> Slavers { get; init; } = [];
    public string SlaverNews { get; init; } = "";
}

/// <summary>(format 5) A nation's main town with a reinforced row: <see cref="Record"/> (the town as placed, with <see cref="Squads"/> more
/// squads of the nation's army at its gates) holds while <see cref="Marker"/> is dead and the town is otherwise as placed.</summary>
sealed record ReinforceFact
{
    public string Town { get; init; } = "";
    public string Name { get; init; } = "";
    public string Nation { get; init; } = "";
    public string? Faction { get; init; }
    public string Marker { get; init; } = "";
    public string Record { get; init; } = "";
    public int Squads { get; init; }
}

/// <summary>(3.4.0) The WORLD_EVENT_STATE that is true while the player serves a nation.</summary>
sealed record ServiceStateFact
{
    public string Nation { get; init; } = "";
    public string State { get; init; } = "";
}

/// <summary>(3.8.0) The economy the overhaul's cat amounts were set against: the GLOBAL CONSTANTS price block of KUO's own build (kuo.py codelayer,
/// economy.Prices), compared at load with the player's game (<see cref="Economy"/>). Empty: no comparison (factor 1).</summary>
sealed record EconomyRules
{
    public Dictionary<string, double> Reference { get; init; } = [];
    /// <summary>The share of the soldier kit's sell value that is its weapons (the rest is armour), in the overhaul's build.</summary>
    public double WeaponShare { get; init; } = 0.5;
    public double Min { get; init; } = 0.25;
    public double Max { get; init; } = 4;
}

/// <summary>(3.8.0, the balance pass: development/balance-3.8.0/plan.md in the overhaul's notes) The rules of the player's own power (the nation
/// <c>my-faction</c>, made by the My Faction part of KuoCode): what founding costs, what its towns pay, what its doctrine costs, how its wars end.</summary>
sealed record RealmRules
{
    /// <summary>Founding by rising: an outpost of the player's own and this many cats (times the economy factor).</summary>
    public long Charter { get; init; } = 20000;
    /// <summary>Breaking away: a rank index (3 = Captain) in the nation served; the fiefs come along and that nation goes to war with the new power.</summary>
    public int BreakAwayRank { get; init; } = 3;
    public float BreakAwayRelation { get; init; } = -40;
    /// <summary>A town of the player's power pays this share of a fief's tribute (career tribute_per_squad per squad every tribute_days).</summary>
    public double TributeShare { get; init; } = 0.75;
    /// <summary>The towns the power must hold for each career rank index (its powers: call_rank, alliance_rank, ...); the highest met counts.</summary>
    public List<int> RankTowns { get; init; } = [0, 1, 1, 2, 3, 5];
    /// <summary>The power's title at each rank index (its career rank names are a soldier's).</summary>
    public List<string> Titles { get; init; } = ["Founder", "Founder", "Lord", "Baron", "Count", "Sovereign"];
    /// <summary>Towns held before the power may pay for recruits and arms.</summary>
    public int ChestTowns { get; init; } = 2;
    /// <summary>The doctrines My Faction offers (their prowess), with the share of the towns' tribute each costs in upkeep and its price of a recruit.</summary>
    public List<double> DoctrineProwess { get; init; } = [0.8, 1.0, 1.2, 1.4];
    public List<double> DoctrineUpkeep { get; init; } = [0, 0.10, 0.25, 0.40];
    public List<long> DoctrineRecruitPrice { get; init; } = [200, 400, 600, 800];
    public int DoctrineDays { get; init; } = 30;
    /// <summary>Peace while the power holds towns taken from that nation: its consent (the truce rule), or this many cats a town, or the towns back.</summary>
    public long ReparationPerTown { get; init; } = 5000;
    public int PeaceDays { get; init; } = 20;
    public int PeaceAskDays { get; init; } = 10;
    /// <summary>An alliance partner wants the power's strength to be at least this share of its own.</summary>
    public double AllianceShare { get; init; } = 0.15;
    /// <summary>A rising power: a nation within rising_range of one of its towns, at peace with it, takes notice once the power's strength reaches
    /// rising_share of its own; after rising_warn_days, rising_chance a day (times the war setting) that it goes to war.</summary>
    public double RisingShare { get; init; } = 0.25;
    public double RisingChance { get; init; } = 0.05;
    public double RisingRange { get; init; } = 45000;
    public int RisingWarnDays { get; init; } = 3;
    /// <summary>Holding a town in a siege: one of the player's people inside for every hold_squads of its squads, at most hold_max.</summary>
    public int HoldSquads { get; init; } = 3;
    public int HoldMax { get; init; } = 12;
    /// <summary>(setting, off) Serving makes enemies: relation lost with each nation at war with the one served, per rank gained.</summary>
    public float EnemyRelationPerRank { get; init; } = 3;

    internal int RankFor(int towns)
    {
        int rank = 0;
        for (int i = 0; i < RankTowns.Count; i++) if (towns >= RankTowns[i]) rank = i;
        return rank;
    }

    internal int TownsFor(int rank) => rank >= 0 && rank < RankTowns.Count ? RankTowns[rank] : int.MaxValue;

    internal string TitleAt(int rank) => Titles.Count == 0 ? "Ruler" : Titles[Math.Clamp(rank, 0, Titles.Count - 1)];

    /// <summary>The doctrine nearest a prowess (My Faction writes the chosen doctrine's prowess into the nation).</summary>
    internal int DoctrineOf(double prowess)
    {
        int best = 0;
        for (int i = 1; i < DoctrineProwess.Count; i++)
            if (Math.Abs(DoctrineProwess[i] - prowess) < Math.Abs(DoctrineProwess[best] - prowess)) best = i;
        return best;
    }

    internal double UpkeepOf(double prowess) => DoctrineUpkeep.Count == 0 ? 0 : DoctrineUpkeep[Math.Clamp(DoctrineOf(prowess), 0, DoctrineUpkeep.Count - 1)];

    internal long RecruitPriceOf(double prowess, long fallback) =>
        DoctrineRecruitPrice.Count == 0 ? fallback : DoctrineRecruitPrice[Math.Clamp(DoctrineOf(prowess), 0, DoctrineRecruitPrice.Count - 1)];
}

sealed record CareerRules
{
    public List<JsonElement> Ranks { get; init; } = [];
    public List<long> Purse { get; init; } = [];
    public List<long> Stipend { get; init; } = [];
    public int StipendDays { get; init; } = 7;
    public int MeritKill { get; init; } = 25;
    public int MeritCapture { get; init; } = 35;
    public int MeritAssaultWon { get; init; } = 40;
    public int MeritAssaultLost { get; init; } = 10;
    public int MeritDefence { get; init; } = 30;
    public int MeritBetrayal { get; init; } = -60;
    public int MeritRaid { get; init; } = 15;
    /// <summary>(1.3.0) Breaking an enemy march on the road while serving the nation it marched on (a facts file without it: 30).</summary>
    public int MeritIntercept { get; init; } = 30;
    /// <summary>(3.2.0) Soldiers of a nation at war with the one served: 1 merit for every this many men of its strength the player's blows cost it in
    /// a day (influence player_kill_men, player_knockout_men), at most <see cref="MeritSoldiersDay"/> a day from each nation. 0 = none.</summary>
    public int MenPerMerit { get; init; } = 2;
    public int MeritSoldiersDay { get; init; } = 5;
    public int FiefRank { get; init; } = 3;

    /// <summary>The merit a day's fight against one nation is worth, from the men of it the player's blows booked that day.</summary>
    internal int SoldierMerit(double men) => MenPerMerit <= 0 ? 0 : Math.Clamp((int)Math.Floor(men / MenPerMerit), 0, Math.Max(0, MeritSoldiersDay));
    public List<int> FiefsPerRank { get; init; } = [];
    public int TributeDays { get; init; } = 7;
    public long TributePerSquad { get; init; } = 120;
    public float RelationPerRank { get; init; } = 5;

    /// <summary>The ranks as (name, merit needed), lowest first; a facts file without them gets one rank, "Friend", at 0.</summary>
    internal IReadOnlyList<(string Name, int Merit)> RankList()
    {
        var list = new List<(string, int)>();
        foreach (var r in Ranks)
            if (r.ValueKind == JsonValueKind.Array && r.GetArrayLength() == 2) list.Add((r[0].GetString() ?? "?", r[1].GetInt32()));
        return list.Count > 0 ? list : [("Friend", 0)];
    }
}

/// <summary>What a town record stands for in its table: whose it is and in which condition.</summary>
readonly record struct Holding(string? Faction, string Condition);

/// <summary>The facts, indexed for the tick. Immutable after <see cref="From"/>; shared by every world of the session.</summary>
sealed class Facts
{
    internal required FactsFile File { get; init; }
    /// <summary>(Kenshi Races R5) Whether the race layer is on: the chronicle keeps the race markers dead while it is, alive while it is not.</summary>
    internal bool RaceLayerOn { get; set; }
    /// <summary>(3.8.0) The economy factor worked out at load (<see cref="Economy"/>) and its account; 1 in the checks unless they set it.</summary>
    internal double EconomyFactor { get; set; } = 1;
    internal string EconomyNote { get; set; } = "amounts as designed";
    /// <summary>(3.8.0) How many squads the towns hold in the player's game against the overhaul's build (all counted towns together, kept within 0.5
    /// to 3): an army's size limits (skirmish army_min, army_max) follow it, so wars keep their pace where other mods make towns bigger.</summary>
    internal double GarrisonScale { get; set; } = 1;
    internal IReadOnlyDictionary<string, LeaderFact> Leaders { get; private init; } = new Dictionary<string, LeaderFact>();
    /// <summary>The leaders' record ids, sorted (the tick walks them in this order).</summary>
    internal string[] LeaderIds { get; private init; } = [];
    internal IReadOnlyDictionary<string, TownFact> TownsByRecord { get; private init; } = new Dictionary<string, TownFact>();
    /// <summary>town record id -> (record of that table -> holding); the placed record and the restored copy hold for the town's own faction.</summary>
    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, Holding>> Holdings { get; private init; } = new Dictionary<string, IReadOnlyDictionary<string, Holding>>();
    internal IReadOnlyDictionary<string, ClockFact> Clocks { get; private init; } = new Dictionary<string, ClockFact>();
    /// <summary>(Phase 10) faction id -> nation; nation key -> nation; town record -> its conquest rows in marker order.</summary>
    internal IReadOnlyDictionary<string, NationFact> NationOfFaction { get; private init; } = new Dictionary<string, NationFact>();
    internal IReadOnlyDictionary<string, NationFact> NationsByKey { get; private init; } = new Dictionary<string, NationFact>();
    internal IReadOnlyDictionary<string, IReadOnlyList<ConquestFact>> ConquestsOfTown { get; private init; } = new Dictionary<string, IReadOnlyList<ConquestFact>>();
    internal IReadOnlySet<string> WarCampaignIds { get; private init; } = new HashSet<string>();
    /// <summary>(format 4) faction id -> the neutral power it belongs to.</summary>
    internal IReadOnlyDictionary<string, NeutralFact> NeutralOfFaction { get; private init; } = new Dictionary<string, NeutralFact>();

    /// <summary>(format 5) town record -> its reinforced row.</summary>
    internal IReadOnlyDictionary<string, ReinforceFact> ReinforcedOfTown { get; private init; } = new Dictionary<string, ReinforceFact>();

    internal NeutralFact? NeutralOf(string? faction) => faction is not null && NeutralOfFaction.TryGetValue(faction, out var n) ? n : null;

    internal NationFact? NationOf(string? faction) => faction is not null && NationOfFaction.TryGetValue(faction, out var n) ? n : null;

    /// <summary>(3.7.0) The nations that want the leader (a faction of theirs put a bounty on her), by key.</summary>
    internal IReadOnlyList<NationFact> NationsWanting(LeaderFact l) =>
        [.. l.WantedBy.Select(NationOf).OfType<NationFact>().DistinctBy(n => n.Key).OrderBy(n => n.Key, StringComparer.Ordinal)];

    /// <summary>(3.7.0) Whether her own nation wants the leader: an outlaw of it, whom bringing down serves it.</summary>
    internal bool OutlawOfOwnNation(LeaderFact l) => NationOf(l.Faction) is { } own && NationsWanting(l).Any(n => n.Key == own.Key);
    /// <summary>Problems found reading (shown on the F10 row and logged once).</summary>
    internal List<string> Problems { get; } = [];

    internal string FactionName(string? id) => id is not null && File.Factions.TryGetValue(id, out var n) ? n : id is null ? "no one" : TownKeep.NameOf(id) ?? id;

    /// <summary>Who holds the town with <paramref name="record"/> in place. (3.15.0) A version another mod gave it is held by the people that version names:
    /// before, it was told (and besieged) as if the town's first people still held it.</summary>
    internal Holding HoldingOf(TownFact town, string record) =>
        Holdings.TryGetValue(town.Town, out var map) && map.TryGetValue(record, out var h) ? h : new(TownKeep.HolderOf(record) ?? town.Faction, "normal");

    internal static Facts From(FactsFile f, Func<string, bool>? exists = null)
    {
        var holdings = new Dictionary<string, IReadOnlyDictionary<string, Holding>>(StringComparer.Ordinal);
        foreach (var t in f.Towns)
        {
            var map = new Dictionary<string, Holding>(StringComparer.Ordinal)
            {
                [t.Town] = new(t.Faction, t.PlacedCondition ?? "normal"),
            };
            if (t.Restored is { Length: > 0 } r) map[r] = new(t.Faction, t.PlacedCondition ?? "restored");
            foreach (var row in t.Rows) map[row.Record] = new(row.Faction, row.Condition);
            holdings[t.Town] = map;
        }
        var facts = new Facts
        {
            File = f,
            Leaders = f.Leaders.ToDictionary(l => l.Id, StringComparer.Ordinal),
            LeaderIds = [.. f.Leaders.Select(l => l.Id).Distinct().Order(StringComparer.Ordinal)],
            TownsByRecord = f.Towns.ToDictionary(t => t.Town, StringComparer.Ordinal),
            Holdings = holdings,
            Clocks = f.Recovery.ToDictionary(c => c.Town, StringComparer.Ordinal),
            NationOfFaction = f.Nations.SelectMany(n => n.Factions.Select(x => (x, n))).GroupBy(p => p.x, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().n, StringComparer.Ordinal),
            NationsByKey = f.Nations.ToDictionary(n => n.Key, StringComparer.Ordinal),
            ConquestsOfTown = f.Conquests.GroupBy(c => c.Town, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<ConquestFact>)[.. g.OrderBy(c => c.Order)], StringComparer.Ordinal),
            WarCampaignIds = new HashSet<string>(f.WarCampaigns.Values, StringComparer.Ordinal),
            NeutralOfFaction = f.Neutrals.SelectMany(n => n.Factions.Select(x => (x, n))).GroupBy(p => p.x, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().n, StringComparer.Ordinal),
            ReinforcedOfTown = f.Reinforced.GroupBy(r => r.Town, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal),
        };
        if (f.Format != FactsFile.ExpectedFormat) facts.Problems.Add($"kuo-world.json is format '{f.Format}', this build reads '{FactsFile.ExpectedFormat}'");
        if (exists is not null)
        {
            int towns = f.Towns.Count(t => !exists(t.Town)), leaders = f.Leaders.Count(l => !exists(l.Id)), clocks = f.Recovery.Count(c => !exists(c.Marker));
            if (towns > 0) facts.Problems.Add($"{towns} of {f.Towns.Count} towns of the facts are not in the game's data");
            if (leaders > 0) facts.Problems.Add($"{leaders} of {f.Leaders.Count} leaders are not in the game's data");
            if (clocks > 0) facts.Problems.Add($"{clocks} of {f.Recovery.Count} recovery clocks have no marker in the game's data");
            int conq = f.Conquests.Count(c => !exists(c.Marker) || !exists(c.Record)), camps = f.WarCampaigns.Values.Count(c => !exists(c));
            if (conq > 0) facts.Problems.Add($"{conq} of {f.Conquests.Count} conquests have no marker or row in the game's data");
            if (camps > 0) facts.Problems.Add($"{camps} of {f.WarCampaigns.Count} war assaults are not in the game's data");
            int reinf = f.Reinforced.Count(r => !exists(r.Marker) || !exists(r.Record));
            if (reinf > 0) facts.Problems.Add($"{reinf} of {f.Reinforced.Count} reinforced towns have no marker or row in the game's data");
        }
        return facts;
    }
}
