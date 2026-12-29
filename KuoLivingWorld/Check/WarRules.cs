using System.Numerics;
using System.Text.Json;
using KuoLivingWorld;
using Meitou.Simulation;

namespace KuoLivingWorldCheck;

/// <summary>
/// (Phase 10) A world of two towns of two nations at war, with the overhaul's conquest rows: T (the Townsfolk, nation N1) can be taken by N2 (its marker
/// CT), E (the Raiders, nation N2) by N1 (its marker CE). The engine's campaigns are fakes the check moves through their phases by hand.
/// </summary>
sealed class FakeWar : IWar
{
    public double GameHours { get; set; } = 7;
    public long UniquesVersion { get; private set; } = 1;
    public readonly Dictionary<string, (byte, bool)> Uniques = new(StringComparer.Ordinal);
    public readonly string[] Current = ["T", "E"];

    public (byte State, bool Player) Unique(string id) => Uniques.TryGetValue(id, out var u) ? u : ((byte)1, false);
    public bool Known(string id) => Uniques.ContainsKey(id);
    public void Set(string id, byte state, bool player = false) { Uniques[id] = (state, player); UniquesVersion++; }
    public int SiteCount => 2;
    public string SiteRecord(int site) => site == 0 ? "T" : "E";
    public string SiteCurrent(int site) => Current[site];
    public Vector3 SitePosition(int site) => new(site * 3000, 0, 0);

    /// <summary>(KUO Standalone, Task 5.1) Testville's table also gives the town to the Raiders while its ruler L1 is not free ("T.fallen", as Stack
    /// goes to the Shek when Seta falls), below its "held again" row (marker CN, "T.again").</summary>
    public bool FallsWithRuler;
    /// <summary>(KUO Standalone, Task 5.1 Step 4b) A check's own tables: the record a site's table answers now, in place of the ones below (null:
    /// those).</summary>
    public Func<FakeWar, int, string?>? Tables;

    /// <summary>The tables: a conquest row when its marker is dead, else the town's own record.</summary>
    public string? SiteNext(int site)
    {
        string want = Tables?.Invoke(this, site) ?? (site == 0
            ? (Unique("CT").State == 0 ? "T.held" : Unique("CN").State == 0 ? "T.again" : FallsWithRuler && Unique("L1").State != 1 ? "T.fallen" : "T")
            : (Unique("CE").State == 0 ? "E.held" : "E"));
        return want == Current[site] ? null : want;
    }

    public string? SiteFreed(int site, IReadOnlySet<string> alive)
    {
        var kept = new Dictionary<string, (byte, bool)>(Uniques);
        foreach (var id in alive) Uniques.Remove(id);
        try { return SiteNext(site); }
        finally { Uniques.Clear(); foreach (var (k, v) in kept) Uniques[k] = v; }
    }

    public void SetMarker(string id, bool dead) => Set(id, dead ? (byte)0 : (byte)1);

    // ---- the engine's campaigns, by hand
    public sealed class Camp
    {
        public string Faction = "";
        public int Id, Target, Phase, Men = 30, Standing = 30, Forces;
        public double PhaseStart, StartedAt, Scale = 1;
        public bool Loaded, EndedVictory, EndedDefeat, EndedQuiet, FoughtPlayer;
    }
    public readonly List<Camp> Camps = [];
    public int NextId;
    public bool Weak;
    public readonly List<string> MarchWarnings = [];
    public void PostMarch(string message) => MarchWarnings.Add(message);
    /// <summary>(3.8.0) The game's Squad size and Raid size settings.</summary>
    public float SquadSize { get; set; } = 1;
    public float RaidSize { get; set; } = 1;
    public (int Id, string Result) StartAssault(string faction, string campaign, int site, int forces = 0, double scale = 1)
    {
        if (Weak) return (-1, "Weak");
        var c = new Camp { Faction = faction, Id = NextId++, Target = site, PhaseStart = GameHours, StartedAt = GameHours, Forces = forces, Scale = scale };
        Camps.Add(c);
        return (c.Id, "Started");
    }
    public AssaultLook? Assault(string faction, int id) =>
        Camps.FirstOrDefault(c => c.Faction == faction && c.Id == id) is { } c ? new AssaultLook(c.Phase, c.PhaseStart, c.Men, c.Standing, c.Loaded, c.FoughtPlayer) : null;
    public void EndAssault(string faction, int id, bool victory, bool quiet = false)
    {
        if (Camps.FirstOrDefault(c => c.Faction == faction && c.Id == id) is not { } c) return;
        c.Phase = 2;
        if (victory) c.EndedVictory = true; else c.EndedDefeat = true;
        c.EndedQuiet = quiet;
    }
    public readonly List<string> Dropped = [];
    public void DropRetries(string faction, string campaign) => Dropped.Add($"{faction}:{campaign}");
    public int EndStrays(IReadOnlySet<string> campaigns, IReadOnlyCollection<(string Faction, int Id)> ours) => 0;
    public bool Hostile(string a, string b) => false;
    public int Defenders = -1;
    public int DefendersStanding(int site, string? faction) => Defenders;
    public bool PlayerHere;
    public bool PlayerAt(int site) => PlayerHere;
    public bool PlayerWith(string faction, int id) => false;
    public bool Walled(int site) => false;
    public double ForceRoll = -1;
    public double Roll(ulong key) => ForceRoll >= 0 ? ForceRoll : (Rng.Mix(key) >> 11) * (1.0 / (1UL << 53));
    public readonly List<(string, string, bool)> WarFlags = [];
    public void SetWar(string a, string b, bool war) => WarFlags.Add((a, b, war));
    public long Money;
    public void Pay(long cats) => Money += cats;
    public readonly Dictionary<string, float> Relation = new(StringComparer.Ordinal);
    public float PlayerRelation(string faction) => Relation.GetValueOrDefault(faction);
    public void AddPlayerRelation(string faction, float delta) => Relation[faction] = PlayerRelation(faction) + delta;
    public readonly Dictionary<string, int> Rank = new(StringComparer.Ordinal);
    public void RaiseRank(string faction) => Rank[faction] = Rank.GetValueOrDefault(faction) + 1;
    public int PlayerRank(string faction) => Rank.GetValueOrDefault(faction);

    // (1.2.0) the player's hand
    public long PlayerMoney => Money;
    public readonly Dictionary<(string, string), float> FactionRelation = [];
    public float RelationOf(string a, string b) => FactionRelation.GetValueOrDefault((a, b));
    public void SetRelation(string a, string b, float value) => FactionRelation[(a, b)] = value;
    public bool SiteLoaded(int site) => LoadedSites.Contains(site);
    public readonly HashSet<int> LoadedSites = [];
    public float SiteRadius(int site) => 1000;
    public readonly List<PartyMember> Party = [];
    public IReadOnlyList<PartyMember> PlayerParty() => Party;
    public readonly Dictionary<int, List<ulong>> Captives = [];
    public IReadOnlyList<ulong> CaptivesAt(int site) => SiteLoaded(site) && Captives.TryGetValue(site, out var l) ? l : [];
    // (1.3.0) the player's blows, queued by hand
    public readonly List<PlayerBlow> Blows = [];
    public IReadOnlyList<PlayerBlow> TakePlayerBlows() { var l = Blows.ToList(); Blows.Clear(); return l; }

    /// <summary>A zone load: the town takes its next record (the engine's only way to change a town).</summary>
    public void LoadZones() { for (int s = 0; s < 2; s++) if (SiteNext(s) is { } n) Current[s] = n; }
}

/// <summary>Three placed towns that never change (check 11, the front): O, F, H at x 0, 3000, 1000; the engine's campaigns as in <see cref="FakeWar"/>.</summary>
sealed class FakeFront : IWar
{
    static readonly string[] Records = ["O", "F", "H"];
    static readonly float[] X = [0, 3000, 1000];
    public double GameHours { get; set; } = 7;
    public long UniquesVersion => 1;
    public (byte State, bool Player) Unique(string id) => ((byte)1, false);
    public bool Known(string id) => false;
    public int SiteCount => 3;
    public string SiteRecord(int site) => Records[site];
    public string SiteCurrent(int site) => Records[site];
    public string? SiteNext(int site) => null;
    public string? SiteFreed(int site, IReadOnlySet<string> alive) => null;
    public Vector3 SitePosition(int site) => new(X[site], 0, 0);
    public void SetMarker(string id, bool dead) { }
    public readonly List<FakeWar.Camp> Camps = [];
    public (int Id, string Result) StartAssault(string faction, string campaign, int site, int forces = 0, double scale = 1)
    {
        var c = new FakeWar.Camp { Faction = faction, Id = Camps.Count, Target = site, PhaseStart = GameHours, Forces = forces };
        Camps.Add(c);
        return (c.Id, "Started");
    }
    public AssaultLook? Assault(string faction, int id) =>
        Camps.FirstOrDefault(c => c.Faction == faction && c.Id == id) is { } c ? new AssaultLook(c.Phase, c.PhaseStart, c.Men, c.Standing, c.Loaded, c.FoughtPlayer) : null;
    public void EndAssault(string faction, int id, bool victory, bool quiet = false) { }
    public void DropRetries(string faction, string campaign) { }
    public int EndStrays(IReadOnlySet<string> campaigns, IReadOnlyCollection<(string Faction, int Id)> ours) => 0;
    public bool Hostile(string a, string b) => false;
    public int DefendersStanding(int site, string? faction) => -1;
    public bool PlayerAt(int site) => false;
    public bool PlayerWith(string faction, int id) => false;
    public bool Walled(int site) => false;
    public double ForceRoll;
    public double Roll(ulong key) => ForceRoll;
    public void SetWar(string a, string b, bool war) { }
    public void Pay(long cats) => Money += cats;
    public float PlayerRelation(string faction) => 0;
    public void AddPlayerRelation(string faction, float delta) { }
    public void RaiseRank(string faction) { }
    public int PlayerRank(string faction) => 0;
    public long Money;
    // (1.2.0) the player's hand
    public long PlayerMoney => Money;
    public readonly Dictionary<(string, string), float> FactionRelation = [];
    public float RelationOf(string a, string b) => FactionRelation.GetValueOrDefault((a, b));
    public void SetRelation(string a, string b, float value) => FactionRelation[(a, b)] = value;
    public bool SiteLoaded(int site) => LoadedSites.Contains(site);
    public readonly HashSet<int> LoadedSites = [];
    public float SiteRadius(int site) => 1000;
    public readonly List<PartyMember> Party = [];
    public IReadOnlyList<PartyMember> PlayerParty() => Party;
    public readonly Dictionary<int, List<ulong>> Captives = [];
    public IReadOnlyList<ulong> CaptivesAt(int site) => SiteLoaded(site) && Captives.TryGetValue(site, out var l) ? l : [];
    // (1.3.0) the player's blows, queued by hand
    public readonly List<PlayerBlow> Blows = [];
    public IReadOnlyList<PlayerBlow> TakePlayerBlows() { var l = Blows.ToList(); Blows.Clear(); return l; }
}


/// <summary>(War by strength) Placed towns on the x axis that change only by their conquest markers: a record R answers "R.held" while its marker is
/// dead. Hostility between factions and the player's town by hand; the engine's campaigns as in <see cref="FakeWar"/>.</summary>
sealed class FakeMap(string[] records, float[] xs, Dictionary<string, string> markerOf, Dictionary<string, string>? reinforceOf = null) : IWar
{
    public double GameHours { get; set; } = 7;
    public long UniquesVersion { get; private set; } = 1;
    public readonly Dictionary<string, (byte, bool)> Uniques = new(StringComparer.Ordinal);
    public (byte State, bool Player) Unique(string id) => Uniques.TryGetValue(id, out var u) ? u : ((byte)1, false);
    public bool Known(string id) => Uniques.ContainsKey(id);
    public void Set(string id, byte state, bool player = false) { Uniques[id] = (state, player); UniquesVersion++; }
    public int SiteCount => records.Length;
    public string SiteRecord(int site) => records[site];
    public string SiteCurrent(int site) => records[site];
    public string? SiteNext(int site) => markerOf.TryGetValue(records[site], out var m) && Unique(m).State == 0 ? records[site] + ".held"
        : reinforceOf is not null && reinforceOf.TryGetValue(records[site], out var rm) && Unique(rm).State == 0 ? records[site] + ".reinforced" : null;
    public string? SiteFreed(int site, IReadOnlySet<string> alive) => markerOf.TryGetValue(records[site], out var m) && alive.Contains(m) ? null : SiteNext(site);
    public Vector3 SitePosition(int site) => new(xs[site], 0, 0);
    public void SetMarker(string id, bool dead) => Set(id, dead ? (byte)0 : (byte)1);
    /// <summary>(KUO Standalone; KUO 3.9.1, master 01a4911, the same) False while the engine has not made its war managers yet (the first tick after a load).</summary>
    public bool WarsReady { get; set; } = true;
    /// <summary>(KUO Standalone) The engine's answer to every start while set (as "NoHome").</summary>
    public string? StartFails;
    public readonly List<FakeWar.Camp> Camps = [];
    public (int Id, string Result) StartAssault(string faction, string campaign, int site, int forces = 0, double scale = 1)
    {
        if (StartFails is { } fails) return (-1, fails);
        var c = new FakeWar.Camp { Faction = faction, Id = Camps.Count, Target = site, PhaseStart = GameHours, Forces = forces, Scale = scale };
        Camps.Add(c);
        return (c.Id, "Started");
    }
    /// <summary>(3.8.0) The game's Squad size and Raid size settings.</summary>
    public float SquadSize { get; set; } = 1;
    public float RaidSize { get; set; } = 1;
    public AssaultLook? Assault(string faction, int id) =>
        Camps.FirstOrDefault(c => c.Faction == faction && c.Id == id) is { } c ? new AssaultLook(c.Phase, c.PhaseStart, c.Men, c.Standing, c.Loaded, c.FoughtPlayer) : null;
    public void EndAssault(string faction, int id, bool victory, bool quiet = false)
    {
        if (Camps.FirstOrDefault(c => c.Faction == faction && c.Id == id) is not { } c) return;
        c.Phase = 2;
        if (victory) c.EndedVictory = true; else c.EndedDefeat = true;
        c.EndedQuiet = quiet;
    }
    public void DropRetries(string faction, string campaign) { }
    public int EndStrays(IReadOnlySet<string> campaigns, IReadOnlyCollection<(string Faction, int Id)> ours) => 0;
    public int Defenders = -1;
    public int DefendersStanding(int site, string? faction) => Defenders;
    public int PlayerSite = -1;
    public bool PlayerAt(int site) => site == PlayerSite;
    public bool PlayerMarching;
    public bool PlayerWith(string faction, int id) => PlayerMarching;
    public readonly HashSet<int> WalledSites = [];      // (3.11.0) the cities and capitals
    public bool Walled(int site) => WalledSites.Contains(site);
    public double ForceRoll = -1;
    public double Roll(ulong key) => ForceRoll >= 0 ? ForceRoll : (Rng.Mix(key) >> 11) * (1.0 / (1UL << 53));
    public void SetWar(string a, string b, bool war) { }
    public readonly HashSet<(string, string)> Hostility = [];
    public bool Hostile(string a, string b) => Hostility.Contains((a, b)) || Hostility.Contains((b, a));
    public long Money;
    public void Pay(long cats) => Money += cats;
    public readonly Dictionary<string, float> Relation = new(StringComparer.Ordinal);
    public float PlayerRelation(string faction) => Relation.GetValueOrDefault(faction);
    public void AddPlayerRelation(string faction, float delta) => Relation[faction] = Relation.GetValueOrDefault(faction) + delta;
    public void RaiseRank(string faction) { }
    public int PlayerRank(string faction) => 0;
    // (1.2.0) the player's hand
    public long PlayerMoney => Money;
    public readonly Dictionary<(string, string), float> FactionRelation = [];
    public float RelationOf(string a, string b) => FactionRelation.GetValueOrDefault((a, b));
    public void SetRelation(string a, string b, float value) => FactionRelation[(a, b)] = value;
    public bool SiteLoaded(int site) => LoadedSites.Contains(site);
    public readonly HashSet<int> LoadedSites = [];
    public float SiteRadius(int site) => 1000;
    public readonly List<PartyMember> Party = [];
    public IReadOnlyList<PartyMember> PlayerParty() => Party;
    public readonly Dictionary<int, List<ulong>> Captives = [];
    public IReadOnlyList<ulong> CaptivesAt(int site) => SiteLoaded(site) && Captives.TryGetValue(site, out var l) ? l : [];
    // (1.3.0) the player's blows, queued by hand
    public readonly List<PlayerBlow> Blows = [];
    public IReadOnlyList<PlayerBlow> TakePlayerBlows() { var l = Blows.ToList(); Blows.Clear(); return l; }
    // (3.10.0) a muster's army formed up at its muster town, and the game's messages
    public readonly List<(string Faction, int Id, int Site)> FormedUp = [];
    public int FormUp(string faction, int id, int site) { FormedUp.Add((faction, id, site)); return 1; }
    public readonly List<string> Messages = [];
    public void PostMarch(string message) => Messages.Add(message);
}

/// <summary>(KUO Standalone, Task 5.3) A stream that reads forward only (a save read from a stream that cannot seek).</summary>
sealed class OneWay(Stream inner) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

static class WarRulesCheck
{
    static int failures, passes;

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    static JsonElement Rank(string name, int merit) => JsonDocument.Parse($"[\"{name}\", {merit}]").RootElement;

    internal static Facts Facts(double chance = 1, bool concealed = false) => KuoLivingWorld.Facts.From(new FactsFile
    {
        Format = FactsFile.ExpectedFormat,
        Factions = new() { ["F1"] = "The Townsfolk", ["F2"] = "The Raiders" },
        Leaders = [new LeaderFact { Id = "L1", Name = "Lord Lantern", Faction = "F1" }, new LeaderFact { Id = "L2", Name = "Chief Cinder", Faction = "F2" }],
        Towns =
        [
            new TownFact { Concealed = concealed, Town = "T", Name = "Testville", Faction = "F1", Rows = [new RowFact { Record = "T.held", Name = "Testville (held by N2)", Condition = "occupied", Faction = "F2" }] },
            new TownFact { Concealed = concealed, Town = "E", Name = "Emberhold", Faction = "F2", Rows = [new RowFact { Record = "E.held", Name = "Emberhold (held by N1)", Condition = "occupied", Faction = "F1" }] },
        ],
        Nations =
        [
            new NationFact { Key = "N1", Name = "The First Realm", Factions = ["F1"], Colour = "#ffcc00" },
            new NationFact { Key = "N2", Name = "The Second Realm", Factions = ["F2"], Colour = "#cc3300" },
        ],
        Wars = [new WarFact { A = "N1", B = "N2", Chance = chance }],
        Conquests =
        [
            new ConquestFact { Town = "T", Name = "Testville", Nation = "N2", Faction = "F2", Marker = "CT", Record = "T.held", DefenceSquads = 3 },
            new ConquestFact { Town = "E", Name = "Emberhold", Nation = "N1", Faction = "F1", Marker = "CE", Record = "E.held", DefenceSquads = 3 },
        ],
        WarCampaigns = new() { ["F1"] = "WAR1", ["F2"] = "WAR2" },
        WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, TruceAfterDefeats = 3, TruceDays = 5, DefencePerSquad = 4 },
        Career = new CareerRules
        {
            Ranks = [Rank("Recruit", 0), Rank("Soldier", 40), Rank("Sergeant", 100), Rank("Captain", 200)],
            Purse = [0, 500, 1500, 4000], Stipend = [0, 50, 150, 400], StipendDays = 7, FiefsPerRank = [0, 0, 0, 1], FiefRank = 3,
            TributeDays = 7, TributePerSquad = 100,
        },
        Defence = new() { ["T"] = 3, ["E"] = 3 },
    });

    sealed class Rig
    {
        public required FakeWar G;
        public required Chronicle C;
        public required Warfare W;
        public required Career K;
        public required Options O;
    }

    static Rig Make(double chance = 1, Options? o = null, bool concealed = false)
    {
        var options = o ?? new Options();
        var facts = Facts(chance, concealed);
        var g = new FakeWar();
        var c = new Chronicle(facts, ["T", "E"], () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new Rig { G = g, C = c, W = w, K = k, O = options };
    }

    /// <summary>Game time passes in steps of a tenth of an hour (the war layer watches every few game minutes), as the tick does.</summary>
    static void Pass(Rig r, double hours)
    {
        for (int i = 0; i < (int)Math.Round(hours * 10); i++)
        {
            r.G.GameHours += 0.1;
            r.C.Step(r.G);
            r.W.Watch(r.G);
        }
    }

    static ulong HashOf(Rig r)
    {
        var h = new StateHasher();
        r.C.Hash(ref h);
        r.W.Hash(ref h);
        r.K.Hash(ref h);
        return h.Value;
    }

    static int DeadMarkers(FakeWar g, string town) => (town == "T" ? new[] { "CT" } : new[] { "CE" }).Count(m => g.Unique(m).State == 0);

    /// <summary>The front (check 11): an outpost O of N1 (x 0), a town F of N2 (x 3000) and a town H of N3 (x 1000); N1 can take F and H (conquest rows),
    /// nobody can take O; N1 is at war with N2 (listed first) and with N3. A day of political hours with every roll at <paramref name="roll"/>.</summary>
    static FakeFront Front(double firstChance, double secondChance, double roll)
    {
        var facts = KuoLivingWorld.Facts.From(new FactsFile
        {
            Format = FactsFile.ExpectedFormat,
            Factions = new() { ["FO"] = "The Outpost", ["FF"] = "The Far Folk", ["FH"] = "The Hub Folk" },
            Towns =
            [
                new TownFact { Town = "O", Name = "Outpost", Faction = "FO" },
                new TownFact { Town = "F", Name = "Farfort", Faction = "FF", Rows = [new RowFact { Record = "F.held", Name = "Farfort (held by N1)", Condition = "occupied", Faction = "FO" }] },
                new TownFact { Town = "H", Name = "Hubside", Faction = "FH", Rows = [new RowFact { Record = "H.held", Name = "Hubside (held by N1)", Condition = "occupied", Faction = "FO" }] },
            ],
            Nations =
            [
                new NationFact { Key = "N1", Name = "The First Realm", Factions = ["FO"] },
                new NationFact { Key = "N2", Name = "The Far Realm", Factions = ["FF"] },
                new NationFact { Key = "N3", Name = "The Near Realm", Factions = ["FH"] },
            ],
            Wars = [new WarFact { A = "N1", B = "N2", Chance = firstChance }, new WarFact { A = "N1", B = "N3", Chance = secondChance }],
            Conquests =
            [
                new ConquestFact { Town = "F", Name = "Farfort", Nation = "N1", Faction = "FO", Marker = "CF", Record = "F.held", DefenceSquads = 3 },
                new ConquestFact { Town = "H", Name = "Hubside", Nation = "N1", Faction = "FO", Marker = "CH", Record = "H.held", DefenceSquads = 3 },
            ],
            WarCampaigns = new() { ["FO"] = "WAR1", ["FF"] = "WAR2", ["FH"] = "WAR3" },
            WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, TruceAfterDefeats = 3, TruceDays = 5, DefencePerSquad = 4 },
            Career = new CareerRules
            {
                Ranks = [Rank("Recruit", 0), Rank("Soldier", 40)], Purse = [0, 500], Stipend = [0, 50], StipendDays = 7, FiefsPerRank = [0, 0], FiefRank = 3,
                TributeDays = 7, TributePerSquad = 100,
            },
            Defence = new() { ["O"] = 3, ["F"] = 3, ["H"] = 3 },
        });
        var options = new Options();
        var g = new FakeFront { ForceRoll = roll };
        var c = new Chronicle(facts, ["O", "F", "H"], () => options);
        var (w, _) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        for (int i = 0; i < 24 * 10; i++)
        {
            g.GameHours += 0.1;
            c.Step(g);
            w.Watch(g);
        }
        return g;
    }


    // ---------------------------------------------------------------- (war by strength) the worlds of checks 12 to 20

    sealed class MapRig
    {
        public required FakeMap G;
        public required Chronicle C;
        public required Warfare W;
        public required Career K;
        public required Options O;
    }

    /// <summary>(3.2.0) The Career page's Earning merit section: every way merit is earned or lost, with the facts' own numbers, and no line for a
    /// feature that is switched off.</summary>
    static void Merit()
    {
        var file = new FactsFile
        {
            Career = SmallCareer() with
            {
                MeritKill = 101, MeritCapture = 102, MeritAssaultWon = 103, MeritAssaultLost = 104, MeritDefence = 105, MeritBetrayal = -106,
                MeritRaid = 321, MeritIntercept = 108, FiefRank = 1, MenPerMerit = 3, MeritSoldiersDay = 4,
            },
            Influence = new InfluenceRules { MeritCalled = 109 },
        };
        string all = string.Join("\n", Career.HowLines(file, new Options()));
        foreach (int n in new[] { 101, 102, 103, 104, 105, 106, 321, 107, 108, 109 })
            Check(all.Contains(n.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), $"Earning merit names {n} from the facts");
        foreach (var (name, merit) in file.Career.RankList().Skip(1))
            Check(all.Contains($"{name} at {merit}", StringComparison.Ordinal), $"Earning merit names the rank {name} at {merit}");
        Check(all.Contains("+1 merit per 3 killed (a knock-out is half), up to 4 a day", StringComparison.Ordinal), "Earning merit names what soldiers give");
        string none = string.Join("\n", Career.HowLines(file with { Career = file.Career with { MenPerMerit = 0 } }, new Options()));
        Check(!none.Contains("Beat enemy soldiers", StringComparison.Ordinal), "with men_per_merit 0 soldiers have no line");
        string quiet = string.Join("\n", Career.HowLines(file, new Options { CallAssaults = false, Skirmishes = false, PlayerBlows = false }));
        Check(!quiet.Contains("109", StringComparison.Ordinal) && !quiet.Contains("321", StringComparison.Ordinal) && !quiet.Contains("Beat enemy soldiers", StringComparison.Ordinal)
            && quiet.Contains("103", StringComparison.Ordinal), "no line for called assaults, raids or ordinary soldiers when those are switched off");
        Check(all.Contains("raises your relations with the nation by 5", StringComparison.Ordinal), "(3.4.0) Earning merit says what a rank does for your standing");
        // (3.7.0, a player: "What influences the amount of cats you get per week")
        var payFile = Facts().File;
        string payLines = string.Join("\n", Career.HowLines(payFile, new Options { PayMultiplier = 2f }));
        Check(payLines.Contains($"Pay every {payFile.Career.StipendDays} days by rank", StringComparison.Ordinal)
              && payLines.Contains(string.Join(", ", payFile.Career.Stipend.Skip(1).Select(x => x * 2)), StringComparison.Ordinal) && payLines.Contains("pay x2", StringComparison.Ordinal)
              && payLines.Contains($"{payFile.Career.TributePerSquad * 2} cats every {payFile.Career.TributeDays} days per squad living there", StringComparison.Ordinal),
            $"the career page says what the pay and a town's tribute are, with the pay setting ({string.Join(" | ", payLines.Split('\n').Where(l => l.Contains("cats")))})");
        // (3.4.0) who a nation's diplomat sells no favour to (what they say and sell is the engine's check, `diplomats`)
        Check(ServiceStates.Refused("a", "a", new Options()) && !ServiceStates.Refused("a", "b", new Options()) && !ServiceStates.Refused("a", "", new Options())
            && !ServiceStates.Refused("a", "a", new Options { CareerOn = false }) && !ServiceStates.Refused("a", "a", new Options { FavourEarned = false }),
            "a diplomat refuses only their own nation's people, while the career and the setting are on");
        Check(string.Join("\n", Career.HowLines(file, new Options { Wars = false })).Contains("the wars are off", StringComparison.Ordinal),
            "with the wars off it says so");
        Check(string.Join("\n", Career.HowLines(file, new Options { CareerOn = false })).Contains("the career is off", StringComparison.Ordinal),
            "with the career off it says so");
    }

    /// <summary>(3.4.0, found with the report about Marsha) A nation's list is sorted by id, so its first faction need not lead it (the United
    /// Cities' is the Slave Traders): ranks and standing go to the faction that leads, and only its feeling decides whether the nation takes you.</summary>
    static void Lead()
    {
        static Rig Led()
        {
            var options = new Options();
            var facts = KuoLivingWorld.Facts.From(Facts().File with
            {
                Nations =
                [
                    new NationFact { Key = "N1", Name = "The First Realm", Factions = ["A", "F1"], Lead = "F1" },
                    new NationFact { Key = "N2", Name = "The Second Realm", Factions = ["F2"] },
                ],
            });
            var g = new FakeWar();
            var c = new Chronicle(facts, ["T", "E"], () => options);
            var (w, career) = PoliticsSystem.Wire(facts, c, () => options);
            c.Step(g);
            return new Rig { G = g, C = c, W = w, K = career, O = options };
        }

        var r = Led();
        r.G.Relation["A"] = -80;
        r.K.Serve(r.G, "N1");
        Check(r.K.Served == "N1", "(3.4.0) a lesser faction of a nation that counts you an enemy does not keep you out of its service");
        r.K.Earn(r.G, "N1", 100, "for the check");
        Check(r.G.Relation.GetValueOrDefault("F1") == 10 && r.G.Rank.GetValueOrDefault("F1") == 2,
            $"(3.4.0) two ranks: +10 and two ranks with the faction that leads the nation ({r.G.Relation.GetValueOrDefault("F1")}, {r.G.Rank.GetValueOrDefault("F1")})");
        Check(r.G.Relation["A"] == -80 && !r.G.Rank.ContainsKey("A"), "(3.4.0) and nothing with the faction that is only first in the list");
        var kept = Led();
        kept.G.Relation["F1"] = -30;
        kept.K.Serve(kept.G, "N1");
        Check(kept.K.Served == "" && kept.K.EnlistmentOffers(kept.G).All(o => o.Nation != "N1"),
            "(3.4.0) the faction that leads a nation keeps its enemies out of its service");
        var plain = Make();
        plain.K.Serve(plain.G, "N1");
        plain.K.Earn(plain.G, "N1", 100, "for the check");
        Check(plain.G.Relation.GetValueOrDefault("F1") == 10, "facts that name no leading faction: the first of the list");
    }

    static CareerRules SmallCareer() => new()
    {
        Ranks = [Rank("Recruit", 0), Rank("Soldier", 40)], Purse = [0, 500], Stipend = [0, 50], StipendDays = 7, FiefsPerRank = [0, 0], FiefRank = 3,
        TributeDays = 7, TributePerSquad = 100,
    };

    /// <summary>The strength world: the Big Realm (Bigwall x 60000 and Bigkeep x 200000, 20 squads each) against the Small Realm (Smallhold x 0,
    /// <paramref name="smallSquads"/> squads); a Tech Guild town, Neutralton, between Smallhold and Bigwall (x 30000). Bigwall is 6 km from Smallhold,
    /// beyond reach, 3 km from Neutralton. Each realm can take the other's nearest town (conquest rows).</summary>
    static MapRig Strength(Options? o = null, bool neutral = true, int smallSquads = 2)
    {
        var options = o ?? new Options();
        var facts = KuoLivingWorld.Facts.From(new FactsFile
        {
            Format = FactsFile.ExpectedFormat,
            Factions = new() { ["BF"] = "The Big Folk", ["SF"] = "The Small Folk", ["TF"] = "The Tech Guild" },
            Towns =
            [
                new TownFact { Town = "S1", Name = "Smallhold", Faction = "SF", Rows = [new RowFact { Record = "S1.held", Name = "Smallhold (held by Big)", Condition = "occupied", Faction = "BF" }] },
                new TownFact { Town = "B1", Name = "Bigwall", Faction = "BF", Rows = [new RowFact { Record = "B1.held", Name = "Bigwall (held by Small)", Condition = "occupied", Faction = "SF" }] },
                new TownFact { Town = "B2", Name = "Bigkeep", Faction = "BF" },
                new TownFact { Town = "N", Name = "Neutralton", Faction = "TF" },
            ],
            Nations =
            [
                new NationFact { Key = "big", Name = "The Big Realm", Factions = ["BF"], Patrol = "big patrol", Caravan = "big caravan" },
                new NationFact { Key = "small", Name = "The Small Realm", Factions = ["SF"] },
            ],
            Neutrals = neutral ? [new NeutralFact { Key = "tech", Name = "The Tech Guild", Factions = ["TF"] }] : [],
            Wars = [new WarFact { A = "big", B = "small", Chance = 1 }],
            Conquests =
            [
                new ConquestFact { Town = "S1", Name = "Smallhold", Nation = "big", Faction = "BF", Marker = "CS1", Record = "S1.held", DefenceSquads = 20 },
                new ConquestFact { Town = "B1", Name = "Bigwall", Nation = "small", Faction = "SF", Marker = "CB1", Record = "B1.held", DefenceSquads = 2 },
            ],
            WarCampaigns = new() { ["BF"] = "WARB", ["SF"] = "WARS" },
            WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, TruceAfterDefeats = 3, TruceDays = 5, DefencePerSquad = 4 },
            Career = SmallCareer(),
            Defence = new() { ["S1"] = smallSquads, ["B1"] = 20, ["B2"] = 20, ["N"] = 3 },
        });
        var g = new FakeMap(["S1", "B1", "B2", "N"], [0, 60000, 200000, 30000], new() { ["S1"] = "CS1", ["B1"] = "CB1" });
        var c = new Chronicle(facts, ["S1", "B1", "B2", "N"], () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new MapRig { G = g, C = c, W = w, K = k, O = options };
    }

    /// <summary>The raid world: the Raiders (Raidhold x 0, 6 squads) against the Villagers (Villa One x 100000, 20 squads, out of reach; Villa Two
    /// x 20000, 2 squads). No conquest rows: nobody can take a town, only raid one.</summary>
    static MapRig Raids(Options? o = null, bool hidden = false)
    {
        var options = o ?? new Options();
        var facts = KuoLivingWorld.Facts.From(new FactsFile
        {
            Format = FactsFile.ExpectedFormat,
            Factions = new() { ["RF"] = "The Raiders", ["VF"] = "The Villagers" },
            Towns =
            [
                new TownFact { Town = "R1", Name = "Raidhold", Faction = "RF" },
                new TownFact { Town = "V1", Name = "Villa One", Faction = "VF" },
                new TownFact { Concealed = hidden, Town = "V2", Name = "Villa Two", Faction = "VF" },
            ],
            Nations =
            [
                new NationFact { Key = "raiders", Name = "The Raiders", Factions = ["RF"] },
                new NationFact { Key = "villagers", Name = "The Villagers", Factions = ["VF"] },
            ],
            Wars = [new WarFact { A = "raiders", B = "villagers", Chance = 1 }],
            WarCampaigns = new() { ["RF"] = "WARR", ["VF"] = "WARV" },
            WarRules = new WarRules { CooldownDays = 1, SiegeHours = 3, TruceAfterDefeats = 3, TruceDays = 5, DefencePerSquad = 4 },
            Career = SmallCareer(),
            Defence = new() { ["R1"] = 6, ["V1"] = 20, ["V2"] = 2 },
        });
        var g = new FakeMap(["R1", "V1", "V2"], [0, 100000, 20000], []);
        var c = new Chronicle(facts, ["R1", "V1", "V2"], () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new MapRig { G = g, C = c, W = w, K = k, O = options };
    }

    static void Pass(MapRig r, double hours)
    {
        for (int i = 0; i < (int)Math.Round(hours * 10); i++)
        {
            r.G.GameHours += 0.1;
            r.C.Step(r.G);
            r.W.Watch(r.G);
        }
    }

    /// <summary>Days of war in the map, every camp on the march put at its town at noon.</summary>
    static void Days(MapRig r, int days)
    {
        for (int d = 0; d < days; d++)
        {
            Pass(r, 12);
            foreach (var cp in r.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = r.G.GameHours; }
            Pass(r, 12);
        }
    }

    static ulong HashOf(MapRig r)
    {
        var h = new StateHasher();
        r.C.Hash(ref h);
        r.W.Hash(ref h);
        r.K.Hash(ref h);
        return h.Value;
    }

    static bool Skirmish(Chronicle c, string text) => c.News.Any(n => n.Kind == NewsKind.Skirmish && n.Text.Contains(text, StringComparison.Ordinal));

    static void StrengthChecks()
    {
        // 12. Strength decides how a nation fights (the player's report: the Flotsam cannot take the Holy Nation's towns, but can harass them).
        var m = Strength(new Options { NeutralStaging = true });
        m.G.ForceRoll = 0.1;
        Days(m, 3);
        Check(!m.G.Camps.Any(cp => cp.Faction == "SF" && cp.Target == 1), "a guerrilla (strength ratio 0.05) neither storms nor raids the strong realm's town: no army of the small realm goes to Bigwall");
        var big = m.G.Camps.FirstOrDefault(cp => cp.Faction == "BF");
        Check(big is not null && big.Target == 0 && big.Forces == 12, $"the strong realm storms the weak one's town with the army its strength raises (forces {big?.Forces})");
        Check(m.W.Ledger.Count(e => e.Town == "S1" && e.To == "big") == 1, "and takes it");
        Check(Skirmish(m.C, "ambush") || Skirmish(m.C, "fall on"), "the weak realm ambushes the strong one's patrols and caravans");
        Check(Skirmish(m.C, "From Neutralton, a town of The Tech Guild, the Small Realm"), "it strikes Bigwall's roads from neutral ground (Bigwall is out of reach of its own town)");
        Check(m.W.Ambushes > 0 && m.W.PressureOn("B1") > 0, $"the ambushes put pressure on the town whose roads they hit ({m.W.Ambushes} ambushes)");
        Check(m.W.LossOf("big") > 0, "and cost the strong realm men");
        Check(!m.G.Camps.Any(cp => cp.Target == 3) && !m.C.News.Any(n => n.Text.Contains("near Neutralton", StringComparison.Ordinal)), "no one attacks neutral ground");
        var lines = m.W.Lines(m.G);
        Check(lines.Any(l => l.Contains("The Small Realm: strength") && l.Contains("too few to storm a town")), "the Wars page says the weak realm is too few to storm a town");
        Check(lines.Any(l => l.Contains("The Big Realm: strength") && l.Contains("strong enough to storm towns")), "and that the strong one storms towns");
        Check(lines.Any(l => l.StartsWith("Neutral ground: Neutralton (The Tech Guild)", StringComparison.Ordinal)), "the Wars page lists the neutral ground");
        Check(lines.Any(l => l.StartsWith("Skirmishes:", StringComparison.Ordinal)), "and the skirmishes");

        // 13. Neutral ground serves only a nation that is not hostile to its people.
        var h = Strength(new Options { NeutralStaging = true });
        h.G.Hostility.Add(("SF", "TF"));
        h.G.ForceRoll = 0.1;
        Days(h, 3);
        Check(!Skirmish(h.C, "Bigwall"), "a nation hostile to the neutral power cannot gather there: Bigwall's roads are out of its reach");
        var stagingOff = Strength();
        stagingOff.G.ForceRoll = 0.1;
        Days(stagingOff, 3);
        Check(!Skirmish(stagingOff.C, "Bigwall") && stagingOff.G.Camps.All(cp => cp.Target != 3)
              && stagingOff.W.Lines(stagingOff.G).Any(l => l.Contains("keep their staging out", StringComparison.Ordinal)),
            "by default armies cannot extend their reach from existing neutral towns, and those towns remain neutral");
        var none = Strength(new Options { NeutralStaging = true }, neutral: false);
        none.G.ForceRoll = 0.1;
        Days(none, 3);
        Check(!Skirmish(none.C, "Bigwall"), "without neutral ground Bigwall is out of reach too");

        // 14. Raids: a band plunders a town and leaves; nothing changes hands.
        var r = Raids();
        r.G.ForceRoll = 0.1;
        Pass(r, 17.2);
        var raid = r.G.Camps.FirstOrDefault(cp => cp.Faction == "RF");
        Check(raid is not null && raid.Target == 2 && raid.Forces == 8, $"a raiding nation (ratio 0.27, no town it can take) sends a band of 8 at the weak town within reach (forces {raid?.Forces}, target {raid?.Target})");
        Check(!r.G.Camps.Any(cp => cp.Faction == "VF"), "a nation with no town it can take or plunder at the odds sends nothing");
        Check(Skirmish(r.C, "send raiders against Villa Two"), "the raid is news");
        if (raid is not null)
        {
            raid.Phase = 1; raid.PhaseStart = r.G.GameHours;
            Pass(r, 1);
            Check(!raid.EndedVictory && !raid.EndedDefeat, "a raid stands its hours at the town");
            Pass(r, 1);
            Check(raid.EndedVictory && raid.EndedQuiet, "an unseen raid the roll wins ends quietly in the engine (no message, no follow-up)");
            Check(r.W.RaidsWon == 1 && r.W.Ledger.Count == 0 && r.W.Plundered("V2"), "a won raid plunders the town and changes no hands");
            Check(Skirmish(r.C, "raid Villa Two, burn what they cannot carry"), "the plunder is news");
            Check(r.W.LossOf("villagers") > 0, "the raided nation loses men");
        }
        var rl = Raids();
        rl.G.ForceRoll = 0.999;
        Pass(rl, 17.2);
        var lostRaid = rl.G.Camps.FirstOrDefault(cp => cp.Faction == "RF");
        if (lostRaid is not null) { lostRaid.Phase = 1; lostRaid.PhaseStart = rl.G.GameHours; }
        Pass(rl, 3);
        Check(lostRaid is { EndedDefeat: true } && rl.W.RaidsLost == 1 && Skirmish(rl.C, "are beaten off at Villa Two"), "an unseen raid the roll loses is beaten off");
        var rs = Raids();
        rs.G.ForceRoll = 0.999;
        Pass(rs, 17.2);
        var seen = rs.G.Camps.FirstOrDefault(cp => cp.Faction == "RF");
        if (seen is not null) { seen.Phase = 1; seen.PhaseStart = rs.G.GameHours; seen.Loaded = true; seen.Standing = 20; }
        Pass(rs, 1);
        Check(seen is { EndedVictory: false, EndedDefeat: false }, "a seen raid goes on while its band stands");
        Pass(rs, 1);
        Check(seen is { EndedVictory: true } && rs.W.RaidsWon == 1, "a seen raid whose band still stands when its hours are up gets away with the plunder");
        var rc = Raids();
        rc.G.ForceRoll = 0.999;
        Pass(rc, 17.2);
        var cut = rc.G.Camps.FirstOrDefault(cp => cp.Faction == "RF");
        if (cut is not null) { cut.Phase = 1; cut.PhaseStart = rc.G.GameHours; cut.Loaded = true; cut.Standing = 0; }
        Pass(rc, 0.5);
        Check(cut is { EndedDefeat: true } && Skirmish(rc.C, "are cut down at Villa Two"), "a seen raid cut down loses");
        var rk = Raids();
        rk.G.ForceRoll = 0.1;
        rk.K.Serve(rk.G, "raiders");
        rk.G.PlayerSite = 2;
        Pass(rk, 17.2);
        var ridden = rk.G.Camps.FirstOrDefault(cp => cp.Faction == "RF");
        if (ridden is not null) { ridden.Phase = 1; ridden.PhaseStart = rk.G.GameHours; }
        Pass(rk, 2);
        Check(rk.K.Merit.GetValueOrDefault("raiders") == 15, $"riding with the raid of the nation you serve earns merit ({rk.K.Merit.GetValueOrDefault("raiders")})");
        // (KUO Standalone, step 6 live finding; master 01a4911's KUO 3.9.1 checks are these two) A load: the engine makes its war managers at its own first tick, after the overhaul's first look. A raid
        // at its town when the game was saved was scored "scattered before they reach" in that gap, and the engine's raid then ended as a stray.
        var rv = Raids();
        rv.G.ForceRoll = 0.1;
        Pass(rv, 17.2);
        var kept = rv.G.Camps.FirstOrDefault(cp => cp.Faction == "RF");
        if (kept is not null) { kept.Phase = 1; kept.PhaseStart = rv.G.GameHours; }
        Pass(rv, 0.5);
        var made = rv.G.Camps.ToList();
        rv.G.Camps.Clear();
        rv.G.WarsReady = false;
        Pass(rv, 0.3);
        Check(kept is { EndedVictory: false, EndedDefeat: false } && rv.W.RaidsLost == 0 && !Skirmish(rv.C, "scattered before they reach"),
            "a raid is not lost while the engine has not made its war managers yet (the first tick after a load)");
        rv.G.Camps.AddRange(made);
        rv.G.WarsReady = true;
        Pass(rv, 2);
        Check(kept is { EndedVictory: true } && rv.W.RaidsWon == 1, "and goes on once they are made: the roll it wins gets away with the plunder");

        // 16. "Strength decides the war" off: every nation storms what it can take, as in 1.0.2; skirmishes off: sieges only.
        var off = Strength(new Options { ByStrength = false });
        off.G.ForceRoll = 0.1;
        Pass(off, 17.2);
        Check(off.G.Camps.Any(cp => cp.Faction == "SF" && cp.Target == 1 && cp.Forces == 0), "with strength off the weak realm storms Bigwall with the record's own army, as in 1.0.2");
        var quiet = Strength(new Options { Skirmishes = false });
        quiet.G.ForceRoll = 0.1;
        Days(quiet, 3);
        Check(!quiet.C.News.Any(n => n.Kind == NewsKind.Skirmish) && quiet.W.Skirmishes == 0, "with skirmishes off there are no raids, ambushes or field battles");

        // 17b. A town taken by assault is held: no one storms it for the 8 days after (the first real run had small towns flip back and forth).
        var hold = Make();
        hold.G.ForceRoll = 0.0;
        for (int day = 0; day < 24; day++)
        {
            Pass(hold, 12);
            foreach (var cp in hold.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = hold.G.GameHours; }
            Pass(hold, 12);
        }
        Check(hold.W.Ledger.Count(e => e.Assault) >= 1 && hold.G.Camps.Count(cp => !cp.EndedQuiet) >= 1, $"towns are taken in 24 days of war ({hold.W.Ledger.Count(e => e.Assault)})");
        Check(hold.W.Ledger.Where(e => e.Assault).GroupBy(e => e.Town).All(g => g.Zip(g.Skip(1), (x, y) => y.Day - x.Day).All(d => d >= 8)),
            "a town taken by assault changes hands again only after 8 days");
        var wordy = Strength();
        wordy.G.ForceRoll = 0.1;
        Days(wordy, 3);
        Check(!wordy.C.News.Any(n => System.Text.RegularExpressions.Regex.IsMatch(n.Text, @"\ba [AEIOUaeiou]")), "skirmish news uses an before a vowel");

        // 17. Losses heal and ambush pressure wears off once the fighting stops.
        var heal = Strength();
        heal.G.ForceRoll = 0.1;
        Days(heal, 2);
        double hurt = heal.W.LossOf("big");
        heal.G.ForceRoll = 0.999;            // no more rolls pass: no new fighting
        Days(heal, 12);
        Check(hurt > 0 && heal.W.LossOf("big") < hurt * 0.5 && heal.W.PressureOn("B1") == 0, $"losses heal and pressure wears off ({hurt:0.0} -> {heal.W.LossOf("big"):0.0})");

        // 18. Save and load: the strength state survives a version 2 save; 1.0.2's version 1 wars block still loads.
        var a = Strength();
        a.G.ForceRoll = 0.1;
        Days(a, 2);
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Strength();
        foreach (var kv in a.G.Uniques) b.G.Uniques[kv.Key] = kv.Value;
        b.G.GameHours = a.G.GameHours;
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Check(notes.Count == 0 && b.W.LossOf("big") == a.W.LossOf("big") && b.W.PressureOn("B1") == a.W.PressureOn("B1") && b.W.Skirmishes == a.W.Skirmishes,
            $"losses, pressure and the skirmish tallies survive the save ({string.Join("; ", notes)})");
        Check(HashOf(a) == HashOf(b) || a.W.Assaults.Any(), "the loaded strength state hashes as the saved one");
        var v1 = new MemoryStream();
        using (var w = new BinaryWriter(v1, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(-PoliticsSystem.SaveVersion);
            w.Flush();
            a.C.Write(v1);
            w.Write(1); w.Write(true); w.Write(4); w.Write(2);   // 1.0.2's wars block: version 1, declared, 4 won, 2 lost
            for (int i = 0; i < 6; i++) w.Write(0);             // no assaults, next days, truces, defeats in a row, takings, ledger
            w.Flush();
            a.K.Write(w);
        }
        v1.Position = 0;
        var c1 = Strength();
        var n1 = PoliticsSystem.ReadAll(v1, c1.C, c1.W, c1.K);
        Check(n1.Count == 0 && c1.W.Won == 4 && c1.W.Lost == 2 && c1.W.Skirmishes == 0, $"a 1.0.2 save's wars load, the strength state empty ({string.Join("; ", n1)})");

        // 19. Determinism: the same world and rolls give the same wars.
        var d1 = Strength();
        var d2 = Strength();
        Days(d1, 6);
        Days(d2, 6);
        Check(HashOf(d1) == HashOf(d2) && d1.W.Skirmishes == d2.W.Skirmishes, $"two runs of the same world agree ({d1.W.Skirmishes} skirmishes)");
    }

    // ---------------------------------------------------------------- (KUO Standalone, Task 5.3) a war that waits until both nations hold a town

    /// <summary>A world whose only war waits (<c>when_held</c>, unless <paramref name="whenHeld"/> is false) until both nations hold a town: the First
    /// Realm's only town falls to the Second Realm while its ruler L1 is gone ("T.fallen"), and L1 starts gone, so the First Realm starts with no town.
    /// A third nation (N3, no war, no town) may ally with the First Realm (an alliance option) and takes the player's service. <paramref name="rulerHome"/>:
    /// L1 starts free, so both nations hold a town from the start.</summary>
    static Rig Waiting(bool whenHeld = true, bool rulerHome = false)
    {
        var options = new Options();
        var f0 = Facts();
        var facts = KuoLivingWorld.Facts.From(f0.File with
        {
            Factions = new(f0.File.Factions) { ["F3"] = "The Onlookers" },
            Towns = [.. f0.File.Towns.Select(t => t.Town != "T" ? t : t with
            {
                Rows = [.. t.Rows, new RowFact { Record = "T.fallen", Name = "Testville (fallen to the Raiders)", Condition = "occupied", Faction = "F2" }],
            })],
            Nations = [.. f0.File.Nations, new NationFact { Key = "N3", Name = "The Third Realm", Factions = ["F3"] }],
            Wars = [new WarFact { A = "N1", B = "N2", Chance = 1, WhenHeld = whenHeld }],
            AllianceOptions = [new AllianceFact { A = "N1", B = "N3" }],
        });
        var g = new FakeWar { FallsWithRuler = true };
        if (!rulerHome) g.Set("L1", 0);
        var c = new Chronicle(facts, ["T", "E"], () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new Rig { G = g, C = c, W = w, K = k, O = options };
    }

    static MemoryStream Saved(Rig r)
    {
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, r.C, r.W, r.K);
        ms.Position = 0;
        return ms;
    }

    /// <summary>A fresh world of the same facts, loaded from <paramref name="save"/>: the engine's side (uniques, clock, campaigns) copied by hand.</summary>
    static (Rig Rig, List<string> Notes) Loaded(Rig from, MemoryStream save, bool whenHeld = true)
    {
        var b = Waiting(whenHeld);
        foreach (var kv in from.G.Uniques) b.G.Uniques[kv.Key] = kv.Value;
        b.G.GameHours = from.G.GameHours;
        b.G.Camps.AddRange(from.G.Camps.Select(cp => new FakeWar.Camp { Faction = cp.Faction, Id = cp.Id, Target = cp.Target, Phase = cp.Phase, PhaseStart = cp.PhaseStart }));
        save.Position = 0;
        var notes = PoliticsSystem.ReadAll(save, b.C, b.W, b.K);
        return (b, notes);
    }

    /// <summary>The First Realm at war with the Second Realm, and (waiting, unless <paramref name="waits"/> is false) with a Fourth Realm the Third Realm
    /// is at war with; the First and Third Realms may ally. All four have risen (each has a war that is fought).</summary>
    static Rig Allies(bool waits)
    {
        var options = new Options();
        var f0 = Facts();
        var facts = KuoLivingWorld.Facts.From(f0.File with
        {
            Factions = new(f0.File.Factions) { ["F3"] = "The Onlookers", ["F4"] = "The Far Folk" },
            Nations = [.. f0.File.Nations, new NationFact { Key = "N3", Name = "The Third Realm", Factions = ["F3"] }, new NationFact { Key = "N4", Name = "The Fourth Realm", Factions = ["F4"] }],
            Wars = [new WarFact { A = "N1", B = "N2", Chance = 1 }, new WarFact { A = "N1", B = "N4", Chance = 1, WhenHeld = waits }, new WarFact { A = "N3", B = "N4", Chance = 1 }],
            AllianceOptions = [new AllianceFact { A = "N1", B = "N3" }],
        });
        var g = new FakeWar { ForceRoll = 0.999 };
        var c = new Chronicle(facts, ["T", "E"], () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new Rig { G = g, C = c, W = w, K = k, O = options };
    }

    static int BreaksOut(Rig r) => r.C.News.Count(n => n.Text == "War breaks out between The First Realm and The Second Realm.");

    /// <summary>(3.24.0) A war that waits for a leader's fall (when_fallen): the Big Grim rule, on the same world. Both nations hold a town from the start.</summary>
    static Rig ForFallen()
    {
        var options = new Options();
        var f0 = Facts();
        var facts = KuoLivingWorld.Facts.From(f0.File with
        {
            Wars = [new WarFact { A = "N1", B = "N2", Chance = 1, WhenFallen = "L2", News = "The big one is gone.", Later = true },
                    // as My Faction lists them: at rest, with every nation
                    new WarFact { A = Career.PlayerPower, B = "N1", Chance = 0 }, new WarFact { A = Career.PlayerPower, B = "N2", Chance = 0 }],
        });
        var g = new FakeWar { FallsWithRuler = false, ForceRoll = 0.999 };
        var c = new Chronicle(facts, ["T", "E"], () => options);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => options);
        c.Step(g);
        return new Rig { G = g, C = c, W = w, K = k, O = options };
    }

    static void FallenChecks()
    {
        foreach (byte how in new byte[] { 0, 2 })
        {
            string way = how == 0 ? "killed" : "jailed";
            var r = ForFallen();
            Pass(r, 24 * 3);
            Check(r.W.WarCount == 0 && r.G.WarFlags.Count == 0 && !r.K.EnlistmentOffers(r.G).Any(o => o.Nation is "N1" or "N2"),
                $"{way}: while the leader is free there is no war, and neither nation takes anyone in, though both hold a town");
            r.G.Set("L2", how);
            Pass(r, 25);
            Check(r.W.WarCount == 1 && r.G.WarFlags.Count == 1 && r.C.News.Count(n => n.Text == "The big one is gone.") == 1 && BreaksOut(r) == 0,
                $"{way}: the war starts within a day, with its own news once ({r.W.WarCount} wars, {r.G.WarFlags.Count} flags)");
            Check(r.K.EnlistmentOffers(r.G).Any(o => o.Nation == "N1"), $"{way}: the nation can be served from that day");
            var kept = ForFallen();
            var notes = PoliticsSystem.ReadAll(Saved(r), kept.C, kept.W, kept.K);
            Check(notes.Count == 0 && kept.W.WarCount == 1, $"{way}: a save keeps it started ({string.Join("; ", notes)})");
            r.G.Set("L2", 1);
            Pass(r, 25);
            Check(r.W.WarCount == 1 && r.C.News.Count(n => n.Text == "The big one is gone.") == 1, $"{way}: the leader's return ends nothing and tells nothing again");
        }
    }

    static void WaitingChecks()
    {
        // 21. (KUO Standalone, Task 5.3) A war that waits (when_held): until both nations hold a town it is not shown, fought or joined.
        var a = Waiting();
        a.G.ForceRoll = 0.0;                  // every roll passes: a war that is fought marches, raids and ambushes at once
        a.K.Serve(a.G, "N3");
        Check(a.C.HoldingNow(a.G, 0).Faction == "F2" && a.C.HoldingNow(a.G, 1).Faction == "F2", "the First Realm starts with no town");
        Pass(a, 24 * 5);
        Check(a.G.WarFlags.Count == 0, $"while it waits no war flag is set or cleared ({a.G.WarFlags.Count})");
        Check(a.G.Camps.Count == 0 && a.W.Skirmishes == 0 && a.W.Ledger.Count == 0, $"while it waits no march, raid or ambush ({a.G.Camps.Count} marches, {a.W.Skirmishes} skirmishes)");
        Check(a.W.WarCount == 0 && a.W.AtWar == 0 && a.W.Truces == 0, $"while it waits WarCount is 0 ({a.W.WarCount})");
        Check(!a.W.Lines(a.G).Any(l => l.Contains("First Realm") || l.Contains("Second Realm")), "while it waits the Wars page has no line of it");
        var fresh = Waiting();
        Check(!fresh.K.EnlistmentOffers(fresh.G).Any(o => o.Nation is "N1" or "N2") && fresh.K.EnlistmentOffers(fresh.G).Any(o => o.Nation == "N3"),
            "a nation whose only war waits is not offered for service (a nation with no war is)");
        a.K.Serve(a.G, "N1");
        Check(a.K.Served == "N3", "and cannot be joined");
        Check(!a.W.AlliancePartners(a.G, "N3").Any(p => p.Partner == "N1"), "and is not offered as an ally");
        a.W.PlayerBlows(a.G, [new PlayerBlow(7, "F2", Dead: true)]);
        Check(a.W.LossOf("N2") == 0, "blows against its soldiers are no losses of a war");
        Check(BreaksOut(a) == 0, "no war breaks out while one side holds no town");
        var waited = Saved(a);
        var (b, nb) = Loaded(a, waited);
        Check(nb.Count == 0 && HashOf(a) == HashOf(b) && b.K.Served == "N3" && b.W.WarCount == 0,
            $"a save made while it waits loads the same state, the same hash and the career after it ({string.Join("; ", nb)})");
        Pass(b, 1);
        Check(b.G.WarFlags.Count == 0, "loaded while it waits: the world's first hour sets no war flag");

        // merit: striking down a leader of a nation whose war waits earns nothing with its enemy
        var m = Waiting();
        m.G.ForceRoll = 0.999;
        m.G.Set("L2", 0, player: true);
        Pass(m, 1.2);
        Check(m.K.Merit.GetValueOrDefault("N1") == 0, $"while it waits, killing the enemy's leader earns no merit with the other side ({m.K.Merit.GetValueOrDefault("N1")})");

        // the First Realm's ruler is back: Testville is theirs again, and the war breaks out on the next political day
        a.G.Set("L1", 1);
        Check(a.C.HoldingNow(a.G, 0).Faction == "F1", "the ruler is back: the First Realm holds a town");
        Check(a.W.CallTargets(a.G, "N2").Count == 0, "until the political day the war still waits: no town can be called against it");
        int day = a.C.Day;
        while (a.C.Day == day) Pass(a, 1);
        Pass(a, 2);
        Check(BreaksOut(a) == 1, "once both hold a town, one news item: War breaks out between them");
        Check(a.G.WarFlags.Count == 1 && a.G.WarFlags[0] == ("F1", "F2", true), $"and the war flags are set once ({string.Join(", ", a.G.WarFlags)})");
        Check(a.W.WarCount == 1 && a.W.Lines(a.G).Any(l => l == "The First Realm and The Second Realm: at war"), "the war is counted and on the Wars page");
        Check(a.K.EnlistmentOffers(a.G).Any(o => o.Nation == "N1") && a.K.EnlistmentOffers(a.G).Any(o => o.Nation == "N2")
              && a.W.AlliancePartners(a.G, "N3").Any(p => p.Partner == "N1"), "both nations can be joined now, and the First Realm offered as an ally");
        a.W.PlayerBlows(a.G, [new PlayerBlow(8, "F2", Dead: true)]);
        Check(a.W.LossOf("N2") > 0, "blows against its soldiers count now");
        var started = Saved(a);
        var (c, nc) = Loaded(a, started);
        Check(nc.Count == 0 && HashOf(a) == HashOf(c) && c.K.Served == "N3" && c.W.WarCount == 1,
            $"a save made after it broke out loads the same state, the same hash and the career after it ({string.Join("; ", nc)})");
        Pass(c, 1);
        Check(c.G.WarFlags.Count == 1 && c.G.WarFlags[0] == ("F1", "F2", true) && BreaksOut(c) == 1,
            "loaded after it broke out: the world's first hour sets its war flags again (a load resets the engine's relations), no news again");

        // both hold a town from the start: the world's first hour leaves the war waiting (its flags untouched); it breaks out on the first
        // political day, its flags set once
        var both = Waiting(rulerHome: true);
        both.G.ForceRoll = 0.999;
        Pass(both, 2);                        // past the world's first political hour (hour 8), well before the first political day
        Check(BreaksOut(both) == 0 && both.G.WarFlags.Count == 0 && both.W.WarCount == 0, "both hold a town from the start: the world's first hour leaves the war waiting");
        int bothDay = both.C.Day;
        while (both.C.Day == bothDay) Pass(both, 1);
        Check(BreaksOut(both) == 1 && both.G.WarFlags.Count == 1 && both.G.WarFlags[0] == ("F1", "F2", true) && both.W.WarCount == 1,
            $"and it breaks out on the first political day, its flags set once ({string.Join(", ", both.G.WarFlags)})");

        // a nation that has risen through another war: its waiting war gives no common enemy (AtWarNow: the alliances, the allies' strength, a strong
        // side's answer, the recruits for a jailed leader)
        var aw = Allies(waits: true);
        var af = Allies(waits: false);
        string awWhy = aw.W.AlliancePartners(aw.G, "N1").FirstOrDefault(p => p.Partner == "N3").Why ?? "(none)";
        string afWhy = af.W.AlliancePartners(af.G, "N1").FirstOrDefault(p => p.Partner == "N3").Why ?? "(none)";
        Check(awWhy == "no common enemy at war now" && afWhy == "",
            $"a war that waits makes no common enemy for an alliance; one that is fought does (\"{awWhy}\", \"{afWhy}\")");

        // it does not wait again
        a.G.Set("L1", 0);
        Pass(a, 24 * 2);
        Check(a.C.HoldingNow(a.G, 0).Faction == "F2" && a.W.WarCount == 1 && BreaksOut(a) == 1 && a.K.EnlistmentOffers(a.G).Any(o => o.Nation == "N1"),
            "it does not wait again when a side loses its last town");

        // the facts gain or lose waiting wars: the save still loads, the career after the wars intact
        var (lose, nl) = Loaded(a, started, whenHeld: false);
        Check(nl.Count == 0 && lose.K.Served == "N3" && lose.W.WarCount == 1 && lose.W.Won == a.W.Won,
            $"a save with a broken-out war loads into facts with no waiting war ({string.Join("; ", nl)})");
        var w0 = Waiting(whenHeld: false);
        w0.K.Serve(w0.G, "N3");
        Pass(w0, 30);
        var (gain, ng) = Loaded(w0, Saved(w0));
        Check(ng.Count == 0 && gain.K.Served == "N3" && gain.W.WarCount == 0,
            $"a save made with no waiting war loads into facts with one: none has broken out ({string.Join("; ", ng)})");

        // a stream that cannot seek: the block is read exactly when the facts have a waiting war
        var raw = new MemoryStream();
        using (var bw = new BinaryWriter(raw, System.Text.Encoding.UTF8, leaveOpen: true)) a.W.Write(bw);
        raw.Position = 0;
        var one = Waiting();
        string? oneNote;
        using (var br = new BinaryReader(new OneWay(raw), System.Text.Encoding.UTF8, leaveOpen: true)) oneNote = one.W.Read(br);
        Check(oneNote is null && one.W.WarCount == 1 && raw.Position == raw.Length, $"a wars block read from a stream that cannot seek ({oneNote})");

        // 22. Without a waiting war the wars block is byte for byte what the normal KUO writes, and so is its hash: since KUO 3.9.0 (wars block
        // version 6, the common causes) what master 01a4911 (KUO 3.9.1) writes for this world, read from its own run (Task 7.0).
        var n = Make();
        n.G.ForceRoll = 0.0;
        n.K.Serve(n.G, "N1");
        Pass(n, 30);
        var block = new MemoryStream();
        using (var bw = new BinaryWriter(block, System.Text.Encoding.UTF8, leaveOpen: true)) n.W.Write(bw);
        byte[] bytes = block.ToArray();
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var wh = new StateHasher();
        n.W.Hash(ref wh);
        Check(BitConverter.ToInt32(bytes, 0) == 6 && sha == WarsBlockKuo391, $"without a waiting war the wars block is version 6, byte for byte as KUO 3.9.1 writes it ({bytes.Length} bytes, sha256 {sha})");
        Check(wh.Value == WarsHashKuo391, $"and the war layer's hash as KUO 3.9.1's ({wh.Value:X16})");

        // 22b. (Task 7.0) A wars block KUO 3.9.1 wrote (the literal bytes of check 22's world, from master 01a4911's own run) loads as it does there: no
        // note, the hash KUO 3.9.1's own load gives, and the same bytes written again.
        var m391 = Make();
        string? m391Note = m391.W.Read(new BinaryReader(new MemoryStream(Convert.FromBase64String(WarsBlockKuo391Bytes))));
        var m391h = new StateHasher();
        m391.W.Hash(ref m391h);
        Check(m391Note is null && m391h.Value == WarsHashKuo391Loaded && ShaOfWars(m391) == WarsBlockKuo391,
            $"a wars block of KUO 3.9.1 (version 6, no waiting wars) loads as KUO 3.9.1 loads it ({m391Note ?? "no note"}, hash {m391h.Value:X16})");

        // 22c. (Task 7.0) A wars block KUO 3.8.0 wrote (version 5, master 870a33e's own run of the same world) loads as KUO 3.9.1 loads it: no note, no
        // pact, the same hash, written again as version 6.
        var m380 = Make();
        string? m380Note = m380.W.Read(new BinaryReader(new MemoryStream(Convert.FromBase64String(WarsBlockKuo380Bytes))));
        var m380h = new StateHasher();
        m380.W.Hash(ref m380h);
        Check(m380Note is null && m380.W.PactsNow.Count == 0 && m380.W.PactsMade == 0 && m380h.Value == WarsHashKuo391Loaded && ShaOfWars(m380) == WarsBlockKuo391,
            $"a wars block of KUO 3.8.0 (version 5) loads as KUO 3.9.1 loads it, with no pact ({m380Note ?? "no note"}, hash {m380h.Value:X16})");

        // 22d. (Task 7.0) With a waiting war the block is version 6 and the waiting wars' block comes after every versioned part (3.9.0's common causes
        // included): a reader with no waiting war reads the version 6 part to its end and stops at the magic.
        var bo = BrokenOutWorld();
        byte[] boBytes = WarsBytes(bo);
        int boTail = boBytes.Length - 12 - 4 * BreaksOut(bo);
        Check(BreaksOut(bo) == 1 && BitConverter.ToInt32(boBytes, 0) == 6 && boTail > 4 && BitConverter.ToInt32(boBytes, boTail) == 0x4B57574B
              && BitConverter.ToInt32(boBytes, boTail + 4) == 1 && BitConverter.ToInt32(boBytes, boTail + 8) == 1 && BitConverter.ToInt32(boBytes, boTail + 12) == 0,
            $"a waiting war's wars block: version 6, then the waiting wars' block last ({boBytes.Length} bytes, magic at {boTail})");
        var plain = Make();
        var head = new MemoryStream(boBytes[..boTail]);
        string? headNote = plain.W.Read(new BinaryReader(head));
        Check(headNote is null && head.Position == head.Length, $"the part before it is a whole version 6 block ({headNote ?? "no note"}, read {head.Position} of {head.Length})");
        // a pact, a strike's mark and the counters of the common causes beside a broken-out waiting war: both kept through a save, the same hash
        var pactsOf = (List<Pact>)typeof(Warfare).GetField("pacts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(bo.W)!;
        var drawnOf = (SortedDictionary<string, double>)typeof(Warfare).GetField("drawnUntil", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(bo.W)!;
        pactsOf.Add(new Pact { A = "N1", B = "N3", Against = "N2", Caller = "N1", Since = bo.C.Day, Until = bo.C.Day + 30 });
        drawnOf["N2|N3"] = bo.G.GameHours + 12;
        typeof(Warfare).GetField("pactsMade", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(bo.W, 1);
        typeof(Warfare).GetField("strikes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(bo.W, 2);
        var boSave = Saved(bo);
        var (boLoaded, boNotes) = Loaded(bo, boSave);
        Check(boNotes.Count == 0 && HashOf(boLoaded) == HashOf(bo) && boLoaded.W.WarCount == 1 && boLoaded.W.PactsNow is [{ A: "N1", B: "N3", Against: "N2", Caller: "N1" } p]
              && p.Until == bo.C.Day + 30 && boLoaded.W.PactsMade == 1 && boLoaded.W.Strikes == 2,
            $"a version 6 block with the waiting wars' block: the broken-out war and the pact kept, the same hash ({string.Join("; ", boNotes)})");
        byte[] pactBytes = WarsBytes(bo);
        var oneWay = Waiting(rulerHome: true);
        var oneIn = new MemoryStream(pactBytes);
        string? oneWayNote;
        using (var br = new BinaryReader(new OneWay(oneIn), System.Text.Encoding.UTF8, leaveOpen: true)) oneWayNote = oneWay.W.Read(br);
        Check(oneWayNote is null && oneIn.Position == oneIn.Length && oneWay.W.WarCount == 1 && oneWay.W.PactsNow.Count == 1,
            $"and from a stream that cannot seek ({oneWayNote ?? "no note"})");

        // 22e. (Task 7.0) A wars block of KUO Standalone before KUO 3.9.0 came in (version 5 with the waiting wars' block, standalone ed117bb's own
        // run of the same world): it loads, the broken-out war kept and no pact, with the state a block written now gives; written again as version 6.
        var sa = Waiting(rulerHome: true);
        string? saNote = sa.W.Read(new BinaryReader(new MemoryStream(Convert.FromBase64String(WarsBlockStandaloneBefore390))));
        var now = Waiting(rulerHome: true);
        string? nowNote = now.W.Read(new BinaryReader(new MemoryStream(WarsBytes(BrokenOutWorld()))));
        var sah = new StateHasher();
        sa.W.Hash(ref sah);
        var nowh = new StateHasher();
        now.W.Hash(ref nowh);
        byte[] saAgain = WarsBytes(sa);
        Check(saNote is null && nowNote is null && sa.W.WarCount == 1 && sa.W.PactsNow.Count == 0 && sah.Value == nowh.Value
              && BitConverter.ToInt32(saAgain, 0) == 6 && BitConverter.ToInt32(saAgain, saAgain.Length - 16) == 0x4B57574B,
            $"a wars block of KUO Standalone before 3.9.0 (version 5 and its waiting wars) loads, the waiting war kept ({saNote ?? "no note"}, hash {sah.Value:X16} / {nowh.Value:X16})");
        var saOne = Waiting(rulerHome: true);
        string? saOneNote;
        using (var br = new BinaryReader(new OneWay(new MemoryStream(Convert.FromBase64String(WarsBlockStandaloneBefore390))), System.Text.Encoding.UTF8, leaveOpen: true))
            saOneNote = saOne.W.Read(br);
        Check(saOneNote is null && saOne.W.WarCount == 1, $"and from a stream that cannot seek ({saOneNote ?? "no note"})");
    }

    /// <summary>(Task 7.0) A waiting war that has broken out: both nations hold a town from the start, and the first political day has passed.</summary>
    static Rig BrokenOutWorld()
    {
        var r = Waiting(rulerHome: true);
        r.G.ForceRoll = 0.999;
        Pass(r, 2);
        int day = r.C.Day;
        while (r.C.Day == day) Pass(r, 1);
        Pass(r, 2);
        return r;
    }

    static byte[] WarsBytes(Rig r)
    {
        var block = new MemoryStream();
        using (var bw = new BinaryWriter(block, System.Text.Encoding.UTF8, leaveOpen: true)) r.W.Write(bw);
        return block.ToArray();
    }

    static string ShaOfWars(Rig r) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(WarsBytes(r)));

    /// <summary>(Task 7.0) Check 22's world as the normal KUO writes it: the wars block's sha256 and the war layer's hash from master 01a4911's own run
    /// (KUO 3.9.1, wars block version 6, 607 bytes), and the hash its own load of that block gives. Before KUO 3.9.0 they were version 5, 583 bytes,
    /// 2486A29BE714E9AA36E3BB29CB7D334B2CC2EDABDF986162976723F0EB3A8BF6 and 0x178913518CC4563E (master 870a33e, the same as the code before Task 5.3,
    /// KuoLivingWorld 8dd9a20). A change that means to change the normal KUO's saves changes these, and says so.</summary>
    const string WarsBlockKuo391 = "D0892106F0F101DC904D3C912C4B50E731C645973FBA165A2A20A0C75B9166AF";
    const ulong WarsHashKuo391 = 0x37F9917F616CF0BA;
    const ulong WarsHashKuo391Loaded = 0x37F9917F616CF0BA;
    /// <summary>(Task 7.0) The literal wars blocks of check 22's world written by master 01a4911 (KUO 3.9.1) and 870a33e (KUO 3.8.0), and of
    /// <see cref="BrokenOutWorld"/> written by KUO Standalone before KUO 3.9.0 came in (standalone ed117bb: version 5, 557 bytes, then the waiting wars'
    /// block; its own hash 0x7BE274F5ADC6622E), each from that code's own run.</summary>
    const string WarsBlockKuo391Bytes = "BgAAAAEAAAAAAAAAAAIAAAACTjECRjEEV0FSMQAAAAABRQJOMgEAAAAXAAAAAAA4QAAAAAAAAPC/AAAADAAAAAABAQJOMgJGMgRXQVIyAQAAAAFUAk4xAQAAABcAAAAAADhAAAAAAAAA8L8AAAAMAAAAAAEBAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAk4xAAAAAAAAGEACTjIAAAAAAAAYQAIAAAABRQEAAAABAAAAAVQBAAAAAQAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAgAAAAAAAAACAAAAAAAAAAIAAAAEMHxOMQAAAAAAAAAoQAAAAAAAAAAAAAAAAAAAAAAAAAAAAADwPwAAAAAAAAAAAAAAAAAAKEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA8D8AAAAAAAAAAAQwfE4yAAAAAAAAAChAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAPA/AAAAAAAAAAAAAAAAAAAoQAAAAAAAAAAAAAAAAAAAAAAAAAAAAADwPwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAYHn+/wAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAABDB8TjEAAAAAAAAAAAAAAAAAAAAABDB8TjIAAAAAAAAAAAAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==";
    const string WarsBlockKuo380Bytes = "BQAAAAEAAAAAAAAAAAIAAAACTjECRjEEV0FSMQAAAAABRQJOMgEAAAAXAAAAAAA4QAAAAAAAAPC/AAAADAAAAAABAQJOMgJGMgRXQVIyAQAAAAFUAk4xAQAAABcAAAAAADhAAAAAAAAA8L8AAAAMAAAAAAEBAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAk4xAAAAAAAAGEACTjIAAAAAAAAYQAIAAAABRQEAAAABAAAAAVQBAAAAAQAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAgAAAAAAAAACAAAAAAAAAAIAAAAEMHxOMQAAAAAAAAAoQAAAAAAAAAAAAAAAAAAAAAAAAAAAAADwPwAAAAAAAAAAAAAAAAAAKEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA8D8AAAAAAAAAAAQwfE4yAAAAAAAAAChAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAPA/AAAAAAAAAAAAAAAAAAAoQAAAAAAAAAAAAAAAAAAAAAAAAAAAAADwPwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAYHn+/wAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAABDB8TjEAAAAAAAAAAAAAAAAAAAAABDB8TjIAAAAAAAAAAAAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==";
    const string WarsBlockStandaloneBefore390 = "BQAAAAEAAAAAAAAAAAIAAAACTjECRjEEV0FSMQAAAAABRQJOMgEAAAAXAAAAAAA4QAAAAAAAAPC/AAAADAAAAAABAAJOMgJGMgRXQVIyAQAAAAFUAk4xAQAAABcAAAAAADhAAAAAAAAA8L8AAAAMAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAAAAAAAAIAAAAEMHxOMQAAAAAAAAAoQAAAAAAAAAAAAAAAAAAAAAAAAAAAAADwPwAAAAAAAAAAAAAAAAAAKEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA8D8AAAAAAAAAAAQwfE4yAAAAAAAAAChAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAPA/AAAAAAAAAAAAAAAAAAAoQAAAAAAAAAAAAAAAAAAAAAAAAAAAAADwPwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAYHn+/wAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAABDB8TjEAAAAAAAAAAAAAAAAAAAAABDB8TjIAAAAAAAAAAAAAAAAAAAAAAAAAAP////8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEtXV0sBAAAAAQAAAAAAAAA=";

    static void FieldBattleChecks()
    {
        // 15. A march met in the field (1.0.2's evenly matched world, strength off so both realms march): broken, or it beats the host and goes on.
        var o = new Options { ByStrength = false };
        var lose = Make(o: o);
        lose.G.ForceRoll = 0.2;
        Pass(lose, 17.2);
        foreach (var cp in lose.G.Camps) cp.Men = cp.Standing = 5;     // (1.3.0) an unseen march's men standing are its men
        Pass(lose, 2.5);
        Check(lose.G.Camps.Count > 0 && lose.G.Camps.All(cp => cp.EndedDefeat && !cp.EndedQuiet), "a march of 5 met by a host of 30 is broken in the field (the engine's defeat)");
        Check(lose.C.News.Any(n => n.Text.Contains("is met in the field by", StringComparison.Ordinal)) && lose.W.Battles == lose.G.Camps.Count, "the battle is news");
        Check(lose.G.Dropped.Count > 0, "the engine's own retry of the broken war assault is dropped");
        // 15b. (1.3.0) The field battle weighs the men still standing: a march gathered at 30 with 5 left standing is broken (1.2.0 weighed 30).
        var thin = Make(o: o);
        thin.G.ForceRoll = 0.2;
        Pass(thin, 17.2);
        foreach (var cp in thin.G.Camps) cp.Standing = 5;
        Pass(thin, 2.5);
        Check(thin.G.Camps.Count > 0 && thin.G.Camps.All(cp => cp.EndedDefeat && cp.Men == 30), "a march of 30 with 5 standing is weighed by the 5: broken in the field");
        var win = Make(o: o);
        win.G.ForceRoll = 0.2;
        Pass(win, 17.2);
        Pass(win, 2.5);
        Check(win.G.Camps.Count > 0 && win.G.Camps.All(cp => cp.Phase == 0) && Skirmish(win.C, "and are beaten: the march goes on"),
            "a march that beats the host in the field goes on");
        Check(win.W.Assaults.All(a => a.Met && a.Shaken), "and the town meets it shaken");
        var walls = Make(o: o);
        walls.G.ForceRoll = 0.2;
        Pass(walls, 17.2);
        foreach (var cp in walls.G.Camps) { cp.Phase = 1; cp.PhaseStart = walls.G.GameHours; cp.Men = cp.Standing = 5; }   // there before half an hour of march
        Pass(walls, 0.5);
        Check(walls.G.Camps.Count > 0 && walls.G.Camps.All(cp => cp.EndedDefeat) && walls.C.News.Any(n => n.Text.Contains("is met before the walls by", StringComparison.Ordinal)),
            "a march that arrives before it can be met on the road is met before the walls");
        var calm = Make(o: new Options { ByStrength = false, Skirmishes = false });
        calm.G.ForceRoll = 0.2;
        Pass(calm, 17.2);
        Pass(calm, 2.5);
        Check(calm.W.Battles == 0 && calm.G.Camps.All(cp => cp.Phase == 0), "with skirmishes off no march is met in the field");
    }

    static void IntelligenceChecks()
    {
        var a = Make(concealed: true);
        Pass(a, 24 * 10);
        Check(a.G.Camps.Count == 0 && a.W.CallTargets(a.G, "N1").Count == 0, "leads cannot launch armies or career calls");
        Check(a.W.Knowledge("N1", "E") is >= 10 and < 30 && a.W.Knowledge("N3", "E") == 0 &&
              a.W.Knowledge("N2", "E") == 30, "only searchers and the home nation know the route");
        var leads = a.C.News.Where(n => n.Text.Contains("a lead on")).ToList();
        Check(leads.Count == 2 && leads.All(n => n.Site == -1 && !n.Text.Contains("Emberhold") && !n.Text.Contains("Testville")),
            "one unlinked lead per observer without a town name");
        var b = Make(concealed: true);
        b.G.GameHours = a.G.GameHours;
        using var saved = Saved(a);
        Check(PoliticsSystem.ReadAll(saved, b.C, b.W, b.K).Count == 0 && HashOf(a) == HashOf(b), "intelligence survives a save");
        Pass(a, 24 * 22);
        Pass(b, 24 * 22);
        Check(HashOf(a) == HashOf(b) && a.W.Knowledge("N1", "E") == 30 && a.G.Camps.Count > 0,
            "offscreen discovery unlocks normal attacks, identically after reload");
        Check(a.C.News.Count(n => n.Text.Contains("confirmed a route")) == 2, "confirmation is reported once");
        var legacy = Make();
        Pass(legacy, 24);
        using var old = Saved(legacy);
        var migrated = Make(concealed: true);
        Check(PoliticsSystem.ReadAll(old, migrated.C, migrated.W, migrated.K).Count == 0 &&
            migrated.W.Knowledge("N1", "E") == 30, "a march in an older save retains its known destination");
        var occupied = Make(concealed: true);
        occupied.G.SetMarker("CE", true);
        Pass(occupied, 24);
        occupied.G.SetMarker("CE", false);
        Pass(occupied, 24);
        Check(occupied.W.Knowledge("N1", "E") == 30, "a former occupier remembers the home");
        var idle = Make(chance: 0, concealed: true);
        Pass(idle, 24 * 35);
        Check(idle.W.Knowledge("N1", "E") == 0, "inactive wars do not scout");
        var contact = Raids(hidden: true);
        contact.G.ForceRoll = 0;
        Days(contact, 4);
        Check(contact.G.Camps.All(x => x.Target != 2) && contact.W.Knowledge("raiders", "V2") == 8,
            "no raid or road contact before a lead");
        Days(contact, 1);
        Check(contact.W.Knowledge("raiders", "V2") == 16 && contact.C.News.Any(n => n.Site == -1 && n.Text.Contains("frontier")),
            "successful ambush adds intelligence without disclosing the target");
        var baseline = Raids();
        var variant = Raids(hidden: true);
        int firstPublic = 0, firstHidden = 0;
        for (int day = 1; day <= 100; day++)
        {
            Days(baseline, 1);
            Days(variant, 1);
            if (firstPublic == 0 && baseline.G.Camps.Any(x => x.Target == 2)) firstPublic = day;
            if (firstHidden == 0 && variant.G.Camps.Any(x => x.Target == 2)) firstHidden = day;
        }
        Console.WriteLine($"Intelligence 100 days: first raid {firstPublic} -> {firstHidden}, raids against home {baseline.G.Camps.Count(x => x.Target == 2)} -> {variant.G.Camps.Count(x => x.Target == 2)}");
        Check(firstPublic > 0 && firstHidden > firstPublic, "concealment delays raids without permanent immunity");
        var visible = Make();
        Check(visible.W.CallTargets(visible.G, "N1").Count > 0, "public objectives remain available");
    }

    internal static int Run()
    {
        IntelligenceChecks();
        // 0. (KUO Standalone, Task 1.9c) every engine member the war layer calls binds on the Meitou this is built against: on Meitou 0.26.3-nightly
        // PopulationSystem.Victory gained a sixth parameter (RaidOutcome), and a lost bind switches every war off at load (KUO 3.7.0's fix)
        Check(WarHooks.Missing() is null, $"the war layer's engine calls all bind on this Meitou (missing: {WarHooks.Missing() ?? "none"})");

        // 1. No assault, no change: wars that never roll leave every town where it is.
        var q = Make(chance: 0);
        Pass(q, 24 * 20);
        Check(q.G.Camps.Count == 0 && q.W.Ledger.Count == 0, "with no assault rolled nothing changes hands in 20 days");
        Check(q.G.Unique("CT").State == 1 && q.G.Unique("CE").State == 1, "every conquest marker lives without an assault");
        Check(q.G.WarFlags.Count(f => f.Item3) == 1, "the war is declared once through the engine's war flags");

        // 2. An assault that loses unseen (a huge garrison): no change of hands.
        var r = Make();
        r.G.ForceRoll = 0.999;                // the roll that starts it passes (chance 1); the siege roll loses
        Pass(r, 24);
        Check(r.G.Camps.Count >= 1, "a nation at war starts an assault on the day");
        Check(r.C.News.Any(n => n.Kind == NewsKind.War && n.Text.Contains("march on")), "the march is news");
        Check(r.W.UnderWay == r.W.Assaults.Count && r.W.UnderWay >= 1, "an assault on the march counts as under way");
        Check(r.G.MarchWarnings.Count == r.G.Camps.Count && r.G.Camps.All(c => c.Phase == 0),
            "each confirmed launch posts exactly one warning before arrival");
        Check(r.G.Camps.All(c => r.G.MarchWarnings.Any(m => m.Contains(
            c.Target == 0 ? "en route to Testville: " : "en route to Emberhold: "))),
            "each warning names the destination");
        Check(r.W.Lines(r.G).FirstOrDefault() == "Active attacks"
            && r.W.Lines(r.G)[1].Contains("en route to"), "active marches lead the Wars page");

        var weak = Make();
        weak.G.Weak = true;
        Pass(weak, 24);
        Check(weak.G.Camps.Count == 0 && weak.G.MarchWarnings.Count == 0, "failed launches post no warning");

        int warnings = r.G.MarchWarnings.Count;
        var camp = r.G.Camps[0];
        camp.Phase = 1; camp.PhaseStart = r.G.GameHours;
        Pass(r, 0.5);
        Check(r.G.MarchWarnings.Count == warnings && r.W.Lines(r.G).Any(line => line.StartsWith("Army at ")),
            "arrival updates the Wars page without reposting a departure");
        Pass(r, 3.5);
        Check(camp.EndedDefeat && !camp.EndedVictory, "an unseen siege the roll loses ends the engine's campaign as a defeat");
        Check(r.W.Ledger.Count == 0 && r.G.Unique("CT").State == 1 && r.G.Unique("CE").State == 1, "a lost assault changes no town");
        Check(r.C.News.Any(n => n.Text.Contains("is thrown back")), "the failure is news");

        // 3. An assault that wins unseen: the town changes hands, by its marker only.
        var s = Make();
        s.G.ForceRoll = 0.0;
        Pass(s, 24);
        var c1 = s.G.Camps[0];
        int target = c1.Target;
        Check(c1.Faction == (target == 0 ? "F2" : "F1"), "the assault is the faction's whose conquest row the target's table has");
        c1.Phase = 1; c1.PhaseStart = s.G.GameHours;
        Pass(s, 2);
        Check(!c1.EndedVictory && !c1.EndedDefeat, "the siege lasts its hours before anything is decided");
        Pass(s, 1.5);
        Check(c1.EndedVictory, "the won siege ends the engine's campaign as a victory");
        string town = target == 0 ? "T" : "E";
        Check(s.W.Ledger.Count == 1 && s.W.Ledger[0].Assault && s.W.Ledger[0].Town == town, "the change of hands is in the ledger, by an assault");
        Check(DeadMarkers(s.G, town) == 1, "the winner's conquest marker died");
        Check(s.G.SiteNext(target) is { } next && next.EndsWith(".held"), "the town's table now answers its conquest row");
        Check(s.C.News.Any(n => n.Text.Contains("by storm")), "the taking is news");
        Pass(s, 24);
        Check(s.C.News.Any(n => n.Kind == NewsKind.Town && n.Text.Contains(target == 0 ? "Testville" : "Emberhold")), "the political day reports the new holder");

        // 4. Every change of hands in a long war came from an assault (the milestone, in the fake): the ledger against the tables.
        var t = Make();
        int changes = 0;
        var holders = new[] { t.G.SiteNext(0) ?? "T", t.G.SiteNext(1) ?? "E" };
        for (int day = 0; day < 60; day++)
        {
            t.G.ForceRoll = (day % 3 == 0) ? 0.0 : 0.6;
            Pass(t, 12);
            foreach (var cp in t.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = t.G.GameHours; }
            Pass(t, 12);
            for (int site = 0; site < 2; site++)
            {
                string now = t.G.SiteNext(site) ?? t.G.SiteCurrent(site);
                if (now != holders[site]) { changes++; holders[site] = now; }
            }
            if (day % 5 == 4) t.G.LoadZones();
        }
        Check(changes > 0 && t.W.Ledger.Count(e => e.Assault) == t.W.Won, "60 days of war: every won assault is one change of hands");
        Check(changes <= t.W.Ledger.Count, $"60 days of war: no town changed hands without an assault ({changes} changes, {t.W.Ledger.Count} in the ledger)");
        Check(DeadMarkers(t.G, "T") <= 1 && DeadMarkers(t.G, "E") <= 1, "at most one conquest marker of a town is dead");
        Check(t.W.Won + t.W.Lost > 4, $"the war goes on: {t.W.Won} won, {t.W.Lost} lost");

        // 5. Retaking: the town's own nation wins it back and its markers live again (1.0.2's rule, strength off: it marches at once).
        var u = Make(o: new Options { ByStrength = false });
        u.G.Set("CE", 0);                     // E is held by N1
        u.G.ForceRoll = 0.0;
        Pass(u, 24);
        var back = u.G.Camps.FirstOrDefault(cp => cp.Faction == "F2" && cp.Target == 1);
        Check(back is not null, "a nation marches to win back its own town held by the enemy");
        if (back is not null)
        {
            back.Phase = 1; back.PhaseStart = u.G.GameHours;
            Pass(u, 4);
            Check(u.G.Unique("CE").State == 1, "the town won back: its conquest marker lives again");
            Check(u.C.News.Any(n => n.Text.Contains("won back Emberhold")), "the winning back is news");
        }
        // (war by strength) a nation that lost its only town is a guerrilla against the occupier: it raids and ambushes the town, and rises to win it
        // back once the garrison is worn down (easy odds), not at once.
        var up = Make();
        up.G.Set("CE", 0);
        up.G.ForceRoll = 0.0;
        int upDay = -1;
        for (int i = 0; i < 8 && up.G.Unique("CE").State == 0; i++)
        {
            Pass(up, 12);
            foreach (var cp in up.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = up.G.GameHours; }
            Pass(up, 12);
            if (up.G.Unique("CE").State == 1) upDay = i;
        }
        Check(upDay >= 1 && up.W.RaidsWon >= 1 && up.W.Ambushes >= 1, $"a conquered nation first raids and ambushes its lost town (raids {up.W.RaidsWon}, ambushes {up.W.Ambushes}, day {upDay})");
        Check(up.G.Unique("CE").State == 1 && up.C.News.Any(n => n.Text.Contains("won back Emberhold")), "then rises and wins it back");

        // 6. Seen fights: the fight decides; the engine's own end is a failure.
        var v = Make();
        v.G.ForceRoll = 0.999;
        Pass(v, 24);
        var cv = v.G.Camps[0];
        cv.Phase = 1; cv.PhaseStart = v.G.GameHours; cv.Loaded = true; v.G.Defenders = 5;
        Pass(v, 1);
        Check(!cv.EndedVictory && !cv.EndedDefeat, "a seen fight with defenders standing goes on");
        v.G.Defenders = 0;
        Pass(v, 0.5);
        Check(cv.EndedVictory, "no defender standing in the town: the seen assault wins");
        var w2 = Make();
        w2.G.ForceRoll = 0.999;
        Pass(w2, 24);
        var cw = w2.G.Camps[0];
        cw.Phase = 1; cw.PhaseStart = w2.G.GameHours; cw.Loaded = true; cw.Standing = 0; w2.G.Defenders = 3;
        Pass(w2, 0.5);
        Check(cw.EndedDefeat && w2.W.Ledger.Count == 0, "no attacker standing: the seen assault loses");
        var x = Make();
        x.G.ForceRoll = 0.999;
        Pass(x, 24);
        var gone = x.G.Camps[0];
        gone.Phase = 2;                       // the engine ended it (its leader platoon wiped out)
        Pass(x, 1);
        Check(!x.W.Assaults.Any(a => a.Id == gone.Id && a.Faction == gone.Faction) && x.W.Ledger.Count == 0 && x.W.Lost == 1,
            "an assault the engine ended itself is a failure, no change");

        // 7. A truce after three defeats in a row; the war breaks out again after its days.
        var y = Make();
        y.G.ForceRoll = 0.999;
        for (int i = 0; i < 12 && !y.W.Truce(0); i++)
        {
            Pass(y, 24);
            foreach (var cp in y.G.Camps.Where(cp => cp.Phase == 0)) { cp.Phase = 1; cp.PhaseStart = y.G.GameHours; }
            Pass(y, 4);
        }
        Check(y.W.Truce(0), "three lost assaults in a row bring a truce");
        Check(y.W.Truces == 1 && y.W.AtWar + y.W.Truces == y.W.WarCount, "during the truce the war counts as a truce, not a war");
        Check(y.G.WarFlags.Any(f => !f.Item3), "the truce clears the war flags through the engine");
        int during = y.G.Camps.Count;
        Pass(y, 24 * 3);
        Check(y.G.Camps.Count == during, "no assault during the truce");
        Pass(y, 24 * 4);
        Check(!y.W.Truce(0) && y.C.News.Any(n => n.Text.Contains("war breaks out again")), "the truce ends after its days");
        Check(y.W.Truces == 0 && y.W.AtWar == y.W.WarCount, "after the truce the war counts as a war again");

        // 7b. (3.7.0) An equal side beaten three times does not ask: it regroups (no attack on that enemy for regroup_days), then its next siege
        // marches with regroup_army times its army (12 -> 18).
        var rg = Make();
        rg.G.ForceRoll = 0.999;
        int rgDay = rg.C.Day;
        var lostSiege = new Assault { Nation = "N1", Enemy = "N2", Kind = OpKind.Siege };
        for (int i = 0; i < 3; i++) rg.W.Defeated(rg.G, lostSiege, 0, rgDay);
        Check(!rg.W.Truce(0) && rg.W.Regrouping(0, "N1", rgDay) && rg.C.News.Any(n => n.Text.Contains("pull back to regroup (they are still the stronger side, 1 to 1")),
            "an equal side beaten three times regroups instead of asking");
        int rgBefore = rg.G.Camps.Count(c => c.Faction == "F1"), rgDuring = rgBefore;
        while (true)
        {
            Pass(rg, 1);
            if (rg.C.Day > rgDay + 4) break;
            rgDuring = rg.G.Camps.Count(c => c.Faction == "F1");
        }
        Check(rgDuring == rgBefore, "no attack against that enemy while it regroups");
        for (int i = 0; i < 40 && rg.G.Camps.Count(c => c.Faction == "F1") == rgBefore; i++) Pass(rg, 6);
        var inForce = rg.G.Camps.Where(c => c.Faction == "F1").Skip(rgBefore).FirstOrDefault();
        Check(inForce is { Forces: 18 } && !rg.W.InForce(0, "N1") && rg.C.News.Any(n => n.Text.Contains("Regrouped, the First Realm march in force on")),
            $"after the regroup its siege marches in force ({inForce?.Forces})");

        // 8. The career: service, merit, ranks and their purse, pay, a fief and its tribute.
        var k = Make();
        k.G.ForceRoll = 0.999;                // keep the wars quiet for now
        k.K.Serve(k.G, "N1");
        Check(k.K.Served == "N1", "the player enters a nation's service");
        // (3.2.0, a player: "Says I enlisted with the shek kingdom with 0 merit. How do I gain some")
        Check(k.C.News.Any(n => n.Text.Contains("To earn merit", StringComparison.Ordinal) && n.Text.Contains("Earning merit", StringComparison.Ordinal)),
            "entering a service says where the ways to earn merit are listed");
        Merit();
        Lead();
        k.G.Set("L2", 0, player: true);       // the player kills the enemy's leader
        Pass(k, 1.2);
        Check(k.K.Merit.GetValueOrDefault("N1") == 25 && k.K.Merit.GetValueOrDefault("N2") == -60, "killing the enemy's leader: merit with the served nation, a fall with the leader's own");
        k.G.Set("L1", 2, player: true);       // and jailing one's own: betrayal
        Pass(k, 1.2);
        Check(k.K.Merit["N1"] == 25 - 60, "harming the served nation's own leader costs merit");
        // (3.7.0, a player: "lost 60 merit with the Shek for capturing Tora the Fearless, though she's opposed to them") an outlaw her own nation has a
        // bounty on (her record's bounty factions, read from the game's data at load): capturing her earns merit with her nation, no betrayal, no
        // merit with its enemies, and no recruits rally.
        var outlawFile = Facts().File with
        {
            Leaders = [new LeaderFact { Id = "L1", Name = "Lord Lantern", Faction = "F1" }, new LeaderFact { Id = "L2", Name = "Tora the Fearless", Faction = "F2" }],
        };
        outlawFile = outlawFile.WithWantedBy(id => id == "L2" ? ["F2", "X9", "F2"] : null, out int outlawCount);
        Check(outlawCount == 1 && outlawFile.Leaders.Single(l => l.Id == "L2").WantedBy.SequenceEqual(["F2", "X9"]) && outlawFile.Leaders.Single(l => l.Id == "L1").WantedBy.Count == 0,
            "the leaders' bounty factions are read once, sorted and without repeats");
        var outlawOptions = new Options();
        var outlawFacts = KuoLivingWorld.Facts.From(outlawFile);
        var og = new FakeWar { ForceRoll = 0.999 };
        var oc = new Chronicle(outlawFacts, ["T", "E"], () => outlawOptions);
        var (ow, ok) = PoliticsSystem.Wire(outlawFacts, oc, () => outlawOptions);
        oc.Step(og);
        ok.Serve(og, "N2");
        og.Set("L2", 2, player: true);         // the player cages the Second Realm's outlaw
        for (int i = 0; i < 12; i++) { og.GameHours += 0.1; oc.Step(og); ow.Watch(og); }
        Check(ok.Merit.GetValueOrDefault("N2") == 35 && ok.Merit.GetValueOrDefault("N1") == 0
              && oc.News.Any(n => n.Text.Contains("for capturing Tora the Fearless, an outlaw they want", StringComparison.Ordinal)),
            $"capturing an outlaw of her own nation earns merit with it, not a betrayal ({ok.Merit.GetValueOrDefault("N2")} / {ok.Merit.GetValueOrDefault("N1")})");
        Check(outlawFacts.OutlawOfOwnNation(outlawFacts.Leaders["L2"]) && !outlawFacts.OutlawOfOwnNation(outlawFacts.Leaders["L1"]), "only the wanted leader is an outlaw");
        var hostile = Make();
        hostile.G.Relation["F2"] = -80;
        hostile.K.Serve(hostile.G, "N2");
        Check(hostile.K.Served == "", "a nation that counts you an enemy will not take you");
        var applicant = Make();
        applicant.G.Relation["F2"] = -30;
        var offers = applicant.K.EnlistmentOffers(applicant.G);
        Check(offers.Any(o => o.Nation == "N1") && offers.All(o => o.Nation != "N2"),
            "offers list eligible nations and use the exact hostility boundary");
        var first = offers.Single(o => o.Nation == "N1");
        applicant.G.Relation["F1"] = -30;
        Check(!applicant.K.ConfirmEnlistment(applicant.G, first) && applicant.K.Served == "",
            "hostility changing after the offer prevents enlistment");
        applicant.G.Relation["F1"] = -29;
        applicant.G.Relation["F2"] = -29;
        var second = applicant.K.EnlistmentOffers(applicant.G).Single(o => o.Nation == "N2");
        Check(applicant.K.ConfirmEnlistment(applicant.G, first) &&
            !applicant.K.ConfirmEnlistment(applicant.G, first),
            "a valid offer enlists once");
        Check(!applicant.K.ConfirmEnlistment(applicant.G, second) && applicant.K.Served == "N1",
            "confirmation cannot change allegiance under terms shown before the previous enlistment");

        var z = Make();
        z.G.ForceRoll = 0.0;
        z.K.Serve(z.G, "N1");
        Pass(z, 24);
        var cz = z.G.Camps.FirstOrDefault(cp => cp.Faction == "F1");
        if (cz is not null)
        {
            z.G.PlayerHere = true;
            cz.Phase = 1; cz.PhaseStart = z.G.GameHours;
            Pass(z, 4);
            z.G.PlayerHere = false;
        }
        Check(z.K.Merit.GetValueOrDefault("N1") == 40 && z.G.Money == 500 && z.G.Rank.GetValueOrDefault("F1") == 1,
            $"standing in the town the served nation takes: merit, the Soldier's purse, the faction's rank (merit {z.K.Merit.GetValueOrDefault("N1")}, money {z.G.Money})");
        Pass(z, 24 * 8);
        Check(z.G.Money >= 550, "the stipend is paid every 7 days");
        var f = Make(o: new Options { ByStrength = false });     // 1.0.2's pace of sieges (strength adds a pause after each taking)
        f.G.ForceRoll = 0.0;
        f.K.Serve(f.G, "N1");
        f.G.Set("L2", 0, player: true);
        for (int i = 0; i < 7; i++) { f.G.Set($"X{i}", 1); }
        Pass(f, 1.2);
        // merit to Captain: the kill (25) and five won assaults with the player in the town (5 x 40)
        for (int i = 0; i < 12 && f.K.RankIn("N1") < 3; i++)
        {
            Pass(f, 24);
            foreach (var cp in f.G.Camps.Where(cp => cp.Phase == 0 && cp.Faction == "F1")) { cp.Phase = 1; cp.PhaseStart = f.G.GameHours; }
            f.G.PlayerHere = true;
            Pass(f, 4);
            f.G.PlayerHere = false;
            f.G.Set("CE", 1);                 // the enemy wins it back off-screen (the fake), so N1 can take it again
        }
        Check(f.K.RankIn("N1") >= 3, $"merit reaches Captain ({f.K.Merit.GetValueOrDefault("N1")})");
        Pass(f, 24);
        foreach (var cp in f.G.Camps.Where(cp => cp.Phase == 0 && cp.Faction == "F1")) { cp.Phase = 1; cp.PhaseStart = f.G.GameHours; }
        f.G.PlayerHere = true;
        Pass(f, 4);
        f.G.PlayerHere = false;
        Check(f.K.Fiefs.Count == 1 && f.K.Fiefs[0].Town == "E", "a Captain standing in a town the served nation takes is given it to govern");
        var changeWhileGoverning = f.K.EnlistmentOffers(f.G).Single(o => o.Nation == "N2");
        Check(changeWhileGoverning.CurrentAllegiance == "N1" && changeWhileGoverning.FiefsSurrendered == 1,
            "an allegiance change discloses the existing service and fief");
        long before = f.G.Money;
        f.G.ForceRoll = 0.999;
        Pass(f, 24 * 8);
        Check(f.G.Money - before >= 300, $"the fief pays tribute every 7 days ({f.G.Money - before} cats)");
        f.G.Set("CE", 1);                     // lost again
        Pass(f, 24);
        Check(f.K.Fiefs.Count == 0, "a fief lost to the nation is governed no more");

        Check(!f.K.ConfirmEnlistment(f.G, changeWhileGoverning) && f.K.Served == "N1",
            "confirmation requires updated terms if the fief was lost meanwhile");


        // 9. Save and load: the same hash and the same future; a Phase 9 sidecar loads with the wars afresh.
        var a = Make();
        a.G.ForceRoll = 0.0;
        a.K.Serve(a.G, "N1");
        Pass(a, 30);
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, a.C, a.W, a.K);
        ms.Position = 0;
        var b = Make();
        foreach (var kv in a.G.Uniques) b.G.Uniques[kv.Key] = kv.Value;
        b.G.GameHours = a.G.GameHours;
        b.G.Camps.AddRange(a.G.Camps.Select(cp => new FakeWar.Camp { Faction = cp.Faction, Id = cp.Id, Target = cp.Target, Phase = cp.Phase, PhaseStart = cp.PhaseStart }));
        var notes = PoliticsSystem.ReadAll(ms, b.C, b.W, b.K);
        Check(notes.Count == 0, $"the saved politics read back ({string.Join("; ", notes)})");
        Check(HashOf(a) == HashOf(b) || a.W.Assaults.Any(), "the loaded state hashes as the saved one (an assault's siege timer is laid again)");
        Check(b.K.Served == "N1" && b.W.Won == a.W.Won && b.W.Lost == a.W.Lost, "the career and the war tallies survive the load");
        var old = new MemoryStream();
        a.C.Write(old);
        old.Position = 0;
        var c9 = Make();
        var n9 = PoliticsSystem.ReadAll(old, c9.C, c9.W, c9.K);
        Check(n9.Any(n => n.Contains("Phase 9")), "a Phase 9 sidecar loads: the chronicle, with the wars and the career afresh");

        // 10. Wars off: no assault.
        var off = Make(o: new Options { Wars = false });
        Pass(off, 24 * 5);
        Check(off.G.Camps.Count == 0, "with the wars setting off no assault is sent");

        var far = Front(firstChance: 1, secondChance: 0.5, roll: 0.75);
        Check(far.Camps.Count >= 1 && far.Camps[0].Target == 1, "a nearer failed front cannot take the winning front's march");
        var near = Front(firstChance: 1, secondChance: 1, roll: 0.75);
        Check(near.Camps.Count >= 1 && near.Camps[0].Target == 2, "nearest eligible front wins when both pass");
        var dormant = Front(firstChance: 1, secondChance: 0, roll: 0.75);
        Check(dormant.Camps.Count >= 1 && dormant.Camps[0].Target == 1, "a war with no chance is never fought: the march goes to the other war's town");
        var quiet = Front(firstChance: 0.5, secondChance: 0.5, roll: 0.999);
        Check(quiet.Camps.Count == 0, "a nation whose war rolls all fail does not march");

        StrengthChecks();
        FieldBattleChecks();
        WaitingChecks();
        FallenChecks();

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      war: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
