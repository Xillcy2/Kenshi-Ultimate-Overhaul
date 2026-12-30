using System.Numerics;

namespace KuoLivingWorld;

/// <summary>What one war assault looks like in the engine now (its campaign instance): phase 0 travel, 1 at the target, 2 ended. <see cref="Standing"/>:
/// the members on their feet of its loaded squads and the living members of the others (1.3.0: a squad all dead, or of whom some died, no longer
/// counts at its starting size). <see cref="FoughtPlayer"/> (1.3.0): the engine's own mark that its lead squad fought within 30 m of a player
/// character.</summary>
readonly record struct AssaultLook(int Phase, double PhaseStart, int Men, int Standing, bool Loaded, bool FoughtPlayer = false);

/// <summary>
/// (Phase 10) What the war layer reads from and does to the game, beyond the chronicle's <see cref="IPolitics"/>: the engine's own campaigns (started at a
/// placed town, watched, ended), who stands in a town, the war flags and the player's purse and standing. The world implements it (<see cref="WorldGame"/>);
/// the offline check gives a fake one.
/// </summary>
interface IWar : IPolitics
{
    /// <summary>(3.22.0) The record the site's next zone load would give if the conquest markers in <paramref name="alive"/> lived again; null: it stays
    /// as it is. Only asked: nothing changes.</summary>
    string? SiteFreed(int site, IReadOnlySet<string> alive);
    /// <summary>Starts a war assault (the faction's FACTION_CAMPAIGN) at a placed town through the engine's own start, with <paramref name="forces"/> as
    /// its <c>num forces</c> (0: the record's own) times <paramref name="scale"/> (3.8.0, <see cref="Warfare.SpawnScale"/>): the instance id, or -1 with
    /// a reason (too weak, no home town).</summary>
    (int Id, string Result) StartAssault(string faction, string campaign, int site, int forces = 0, double scale = 1);
    /// <summary>(3.8.0) The game's Squad size and Raid size settings (1 in a check's fake world).</summary>
    float SquadSize => 1;
    float RaidSize => 1;
    /// <summary>The assault's look, or null when the engine has no such instance any more.</summary>
    AssaultLook? Assault(string faction, int id);
    /// <summary>(KUO Standalone; the normal KUO 3.9.1 has the same fix, master 01a4911) Whether the engine has made its war managers. After a load it makes them (and reads the save's running campaigns into
    /// them) at its own first tick, which can come after the overhaul's first look: until then every assault reads as gone, and a raid at its town
    /// was scored lost and its engine instance later ended as a stray (step 6's save-load run).</summary>
    bool WarsReady => true;
    /// <summary>Posts the departure of a successfully launched operation to the in-game message feed.</summary>
    void PostMarch(string message) { }
    /// <summary>(3.10.0) A muster: the operation's squads that are not in the world (stand-ins on the map) are put at walkable spots around the town
    /// it mustered at, so the army forms up there and marches from there. Squads in the world are left where they are. How many were moved.</summary>
    int FormUp(string faction, int id, int site) => 0;
    /// <summary>Ends a running assault through the engine's own victory or defeat (its messages; the platoons go home after 3 h); quiet: straight to the
    /// engine's phase 2 (the platoons go home the same way), with no message and no follow-up (a raid).</summary>
    void EndAssault(string faction, int id, bool victory, bool quiet = false);
    /// <summary>Drops the engine's own queued retries of a war campaign (a hostile campaign defeated before it reached its town is queued again by the
    /// engine; only the war layer may start a war campaign).</summary>
    void DropRetries(string faction, string campaign);
    /// <summary>Ends, as defeats, the engine's running instances of the war campaigns that are not in <paramref name="ours"/> (a retry the engine started
    /// by itself before 1.1, which nothing would ever decide): how many.</summary>
    int EndStrays(IReadOnlySet<string> campaigns, IReadOnlyCollection<(string Faction, int Id)> ours);
    /// <summary>Characters of the town's holder standing within its radius when the town is loaded; -1 when it is not (nobody can see it).</summary>
    int DefendersStanding(int site, string? faction);
    /// <summary>A living player character within the town's radius.</summary>
    bool PlayerAt(int site);
    /// <summary>(1.2.0) A living player character within 300 m of a squad of the operation, loaded or a stand-in on the road: the player marches with it.</summary>
    bool PlayerWith(string faction, int id);
    /// <summary>Whether the town is a city or a capital (walls: the unseen defence is stronger).</summary>
    bool Walled(int site);
    /// <summary>A uniform number in [0, 1) from the world seed, the mod's purpose and the key: the same in every run.</summary>
    double Roll(ulong key);
    /// <summary>The engine's war flags between two factions (both ways): set = the engine's declare war, cleared = its end of war.</summary>
    void SetWar(string a, string b, bool war);
    /// <summary>Whether either faction counts the other hostile (the engine's relation at or below its hostile threshold).</summary>
    bool Hostile(string a, string b);
    /// <summary>The player's money.</summary>
    void Pay(long cats);
    /// <summary>The player's relation to a faction (-100..100) and a change of it; the player's faction rank there raised by one.</summary>
    float PlayerRelation(string faction);
    void AddPlayerRelation(string faction, float delta);
    void RaiseRank(string faction);
    /// <summary>(3.5.0) The player's faction rank there (the engine's, saved with the relations; 0 after an import that left the relations out).</summary>
    int PlayerRank(string faction);
    // (1.2.0, the player's hand in the war)
    /// <summary>The player's money (read before a payment: <see cref="Pay"/> with a negative sum takes it).</summary>
    long PlayerMoney { get; }
    /// <summary>The engine's relation of faction a towards b (-100..100), and setting it (an alliance makes the allies' factions friendly).</summary>
    float RelationOf(string a, string b);
    void SetRelation(string a, string b, float value);
    /// <summary>Whether the town's zone is loaded (its people are in the world).</summary>
    bool SiteLoaded(int site);
    /// <summary>The town's radius (world units).</summary>
    float SiteRadius(int site);
    /// <summary>The player's living people and whoever they carry: a key that stays the same across saves, where they stand, their slave state
    /// and faction.</summary>
    IReadOnlyList<PartyMember> PlayerParty();
    /// <summary>The keys of the characters held captive (imprisoned, or slaves) within a loaded town's radius, not the player's; none when it is not
    /// loaded.</summary>
    IReadOnlyList<ulong> CaptivesAt(int site);
    // (1.3.0, the player's fight in the war)
    /// <summary>The blows a player character landed since the last call that knocked down or killed someone who is no player character, no unique,
    /// no slave and no prisoner (seen in the combat step, handed over here): the victim's key, faction and whether the blow killed. Taking them
    /// empties the queue.</summary>
    IReadOnlyList<PlayerBlow> TakePlayerBlows();
}

/// <summary>(1.3.0) A blow of a player character that knocked down (<see cref="Dead"/> false) or killed a character: <see cref="Key"/> stays the same
/// across saves (record, name, portrait serial), <see cref="Faction"/> is the victim's faction's string id; <see cref="MarchFaction"/> and
/// <see cref="March"/> name the engine campaign the victim marched in (its faction's string id and instance id; "" and -1: none).</summary>
/// (3.10.0) <see cref="X"/>, <see cref="Z"/>: where the victim stood; <see cref="Roam"/>: 1 when the victim's squad is a patrol (a roaming squad, not a town's own
/// and not on a march), 2 when that squad is a caravan (it has a shop or pack animals), else 0.
readonly record struct PlayerBlow(ulong Key, string Faction, bool Dead, string MarchFaction = "", int March = -1, float X = 0, float Z = 0, byte Roam = 0);

/// <summary>(1.2.0) One of the player's people, or someone they carry: <see cref="SlaveState"/> is the engine's (0 free, 1 slave, 2 escaped, 3
/// ex-slave), <see cref="Faction"/> the faction's string id. (3.10.0) <see cref="Down"/>: knocked out, imprisoned or otherwise not on their feet.</summary>
readonly record struct PartyMember(ulong Key, float X, float Z, byte SlaveState, string? Faction, bool Carried, bool Down = false);

/// <summary>What an operation of the war layer is: a siege (the town changes hands if it wins) or a raid (it plunders and leaves).</summary>
enum OpKind : byte { Siege = 0, Raid = 1, Support = 2, Relief = 3 }   // (3.11.0) Relief: an ally of the player comes to a town's aid (Allies.cs)

/// <summary>How a nation fights one enemy (war by strength): storms towns, raids, or lies in ambush.</summary>
enum Posture : byte { Offensive = 0, Raiding = 1, Guerrilla = 2 }

/// <summary>One operation of a nation under way (ours: the war layer started it in the engine).</summary>
sealed class Assault
{
    public string Nation = "";
    public string Faction = "";
    public string Campaign = "";
    public int Id = -1;
    public string Town = "";          // the table's placed town record
    public string Enemy = "";         // the nation holding the town when it started
    public int StartDay;
    public double StartHours;
    public double AtTarget = -1;      // game hour it reached the town (phase 1), -1: not yet
    public double LastLook = -1;
    public bool PlayerSaw;            // a player character stood in the town while it was there
    public bool Retake;               // the town's own nation winning it back
    // (war by strength, save version 2)
    public OpKind Kind;
    public int Forces;                // the num forces it was started with (0: the record's)
    public string Staging = "";       // the neutral town it gathered at ("" none)
    public bool Met;                  // the field battle was rolled (once)
    public bool Shaken;               // it won a field battle: the town's garrison meets it shaken
    public int Men;                   // the men the engine gathered, at the last look (not saved: read again)
    // (1.2.0, save version 3)
    public bool Called;               // the player called it (Career page): the posture and odds gates were waived
    public string Joins = "";         // a support (joint assault): the allied nation whose siege of the same town it joins
    // (1.3.0, save version 4)
    public bool PlayerFought;         // the engine marked its lead squad fighting near a player character (kept: the instance goes 3 h after a defeat)
    public double HandMen;            // its men the player's blows already booked as the nation's losses (its end books only the rest)
    // (3.9.0, save version 6)
    public string Answers = "";       // a strike on a second front: the nation of its common cause whose fight it answers
    public string Friend = "";        // (3.23.0, save version 12) the side the nation served asked the player to stand with ("" = not asked)
    public bool Defending;            // that nation was besieged (else it marched on the same enemy)
    public bool Broken;               // not saved: the engine defeated it, or no man of it stands; read by the career when it ends
}

/// <summary>
/// C2, nations and war (architecture 07 section 3; roadmap Phase 10; war by strength 2026-11-12, development/war-by-strength-design.md). Nations at war
/// (the facts' <c>wars</c>) fight by their strength: a nation's men (its towns' squads now, less its recent losses, times its prowess) against its enemy's
/// set its posture: offensive (storms towns), raiding (raids and ambushes, storms only an easy town) or guerrilla (ambushes and raids, never storms one).
/// Once a day a nation with no operation on the way rolls its wars' chances; then it storms the nearest town it can take at the odds its posture asks
/// (a conquest row of the town's table, or a town of its own taken from it), else raids the nearest enemy town it can plunder, through the engine's own
/// campaign start (its own army, sized by its strength). Ambushes of the enemy's patrols and caravans are decided off screen each day; a march may be met
/// in the field. The engine's own phase 1 decision is held for these campaigns (a Harmony prefix, <see cref="WarHold"/>): the war layer decides.
/// Seen by the player (a squad of the assault or the town loaded): the fight decides. Unseen: after the siege hours, the attackers' men against the
/// town's garrison, as a weighted roll. A won siege is the only way a town changes hands between nations: the conquest marker of the winner dies (the
/// table's conquest row holds) and the town's other markers live again; a town won back by its own nation gets every marker's life back. A side that
/// loses sieges or raids in a row asks for a truce (the engine's end of war between the two nations' factions); the war breaks out again after the
/// truce's days. Neutral powers' towns are never attacked; armies of a nation not hostile to them gather there and strike from them.
/// All state hashed and saved beside the save; randomness only through <see cref="IWar.Roll"/>.
/// </summary>
sealed partial class Warfare
{
    internal const int SaveVersion = 13;
    readonly Facts facts;
    readonly Chronicle chronicle;
    readonly Func<Options> options;
    internal Career? Career;

    readonly List<Assault> assaults = [];
    readonly SortedDictionary<string, int> nextAssaultDay = new(StringComparer.Ordinal);    // nation -> first day it may start again
    readonly SortedDictionary<int, int> truceUntil = new();                                  // war index -> last day of the truce (absent: at war)
    readonly SortedDictionary<string, int> lostInRow = new(StringComparer.Ordinal);         // "<war>|<nation>" -> setbacks in a row, in half defeats (3.7.0)
    // (3.7.0, save version 5) a nation beaten often enough that does not ask for a truce, or is refused one, regroups against that enemy
    readonly SortedDictionary<string, int> regroupUntil = new(StringComparer.Ordinal);      // "<war>|<nation>" -> last day it sends no attack on that enemy
    readonly SortedSet<string> regrouped = new(StringComparer.Ordinal);                     // "<war>|<nation>": its next siege of that enemy marches in force
    readonly SortedDictionary<string, int> askedOn = new(StringComparer.Ordinal);           // "<war>|<nation>" -> the day it was last refused a truce
    readonly SortedDictionary<string, int> takenOn = new(StringComparer.Ordinal);           // town -> day it last changed hands by an assault
    readonly List<(int Day, string Town, string From, string To, bool Assault)> ledger = [];  // every change of hands, for the checks
    // (war by strength, save version 2)
    readonly SortedDictionary<string, double> losses = new(StringComparer.Ordinal);         // nation -> men lost lately (they heal day by day)
    readonly SortedDictionary<string, (int Points, int Day)> pressure = new(StringComparer.Ordinal);   // town -> ambush pressure, day it last changed
    readonly SortedDictionary<string, int> plundered = new(StringComparer.Ordinal);         // town -> last day it defends plundered
    // (KUO Standalone, Task 5.3) the waiting wars (when_held) that have broken out; saved in a block of their own after the versioned parts
    readonly SortedSet<int> brokenOut = [];
    readonly bool hasWaiting;                                                               // the facts have a waiting war (they never change)
    int raidsWon, raidsLost, ambushes, ambushesFailed, battles, strays;
    bool declared;
    bool asserted;          // not saved: set once per world
    int won, lost;

    internal IReadOnlyList<Assault> Assaults => assaults;
    internal IReadOnlyList<(int Day, string Town, string From, string To, bool Assault)> Ledger => ledger;
    internal int Won => won;
    /// <summary>(Chronicle box) the wars of the facts; of them those with no running truce, those in a truce; assaults under way. Display values only
    /// (not hashed, not saved). A saved truce for a war the facts no longer list is not counted.</summary>
    internal int WarCount => facts.File.Wars.Where((w, i) => WarDeclared(w) && !Waits(i)).Count();     // (Task 5.3) a war that waits is not counted
    internal int Truces => truceUntil.Keys.Count(k => k >= 0 && k < facts.File.Wars.Count && WarDeclared(facts.File.Wars[k]) && !Waits(k));
    internal int AtWar => WarCount - Truces;
    internal int UnderWay => assaults.Count;
    internal int Lost => lost;
    internal bool Truce(int war) => truceUntil.ContainsKey(war);
    /// <summary>(3.7.0) Whether a nation is regrouping against the enemy of a war on <paramref name="day"/>, and whether its next siege of them
    /// marches in force.</summary>
    internal bool Regrouping(int war, string nation, int day) => regroupUntil.TryGetValue($"{war}|{nation}", out int until) && day <= until;
    internal bool InForce(int war, string nation) => regrouped.Contains($"{war}|{nation}");
    internal int SetbacksInHalves(int war, string nation) => lostInRow.GetValueOrDefault($"{war}|{nation}");
    /// <summary>(war by strength) raids won and lost, ambushes that hit and that failed, field battles; all of them.</summary>
    internal int RaidsWon => raidsWon;
    internal int RaidsLost => raidsLost;
    internal int Ambushes => ambushes;
    internal int AmbushesFailed => ambushesFailed;
    internal int Battles => battles;
    internal int Skirmishes => raidsWon + raidsLost + ambushes + ambushesFailed + battles;
    internal double LossOf(string nation) => losses.GetValueOrDefault(nation);
    internal int PressureOn(string town) => pressure.TryGetValue(town, out var p) ? p.Points : 0;
    internal bool Plundered(string town) => plundered.TryGetValue(town, out int until) && until >= chronicle.Day;

    internal Warfare(Facts facts, Chronicle chronicle, Func<Options> options)
    {
        this.facts = facts;
        this.chronicle = chronicle;
        this.options = options;
        hasWaiting = facts.File.Wars.Any(w => w.Waiting);
    }

    // ---------------------------------------------------------------- (KUO Standalone, Task 5.3) wars that wait until both nations hold a town

    /// <summary>The facts have a waiting war (<see cref="WarFact.WhenHeld"/>). The normal KUO has none: nothing below changes it.</summary>
    bool HasWaiting => hasWaiting;

    /// <summary>A waiting war that has not broken out: it is not shown, fought or joined, and its war flags are never touched.</summary>
    internal bool Waits(int war) => war >= 0 && war < facts.File.Wars.Count && facts.File.Wars[war].Waiting && !brokenOut.Contains(war);

    /// <summary>No fighting in this war now: it waits, or there is a truce. (Every "is this war being fought?" asks this; the truce's own rules ask
    /// <see cref="truceUntil"/>.)</summary>
    internal bool Resting(int war) => truceUntil.ContainsKey(war) || Waits(war);

    /// <summary>Whether a nation has appeared: one whose wars all still wait is not offered, joined or shown (the Career page, the recruiters, the
    /// alliances). A nation with no war has.
    /// (3.24.0) The wars of the player's own power do not count: My Faction lists one, at rest, with every nation, so every nation had risen at once.</summary>
    internal bool Risen(string nation) =>
        !HasWaiting || WarsOf(nation).Where(x => !IsPlayerWar(x.War)).ToList() is not { Count: > 0 } wars || wars.Any(x => !Waits(x.Index));

    /// <summary>The nations that have not risen (for the Career page's list of nations, drawn off the tick).</summary>
    internal IReadOnlyList<string> Unrisen() => HasWaiting ? [.. facts.File.Nations.Select(n => n.Key).Where(k => !Risen(k))] : [];

    internal bool HoldsTown(IPolitics g, string nation) => chronicle.Tracked.Any(s => HolderNation(g, s) == nation);

    /// <summary>Every political day: each waiting war whose nations both hold a town now breaks out (its war flags set once, one news item). It never
    /// waits again, even if a side later loses its last town.</summary>
    void BreakOut(IWar g)
    {
        if (!HasWaiting) return;
        for (int i = 0; i < facts.File.Wars.Count; i++)
        {
            var w = facts.File.Wars[i];
            if (!Waits(i)) continue;
            // (3.24.0) a war for a fallen leader needs the leader gone and a town of each side, as the others: no one marches from nowhere
            if (w.WhenFallen is { Length: > 0 } leader && g.Unique(leader).State == 1) continue;
            if (!HoldsTown(g, w.A) || !HoldsTown(g, w.B)) continue;
            brokenOut.Add(i);
            SetWar(g, w, true);
            chronicle.Tell(NewsKind.War, w.News is { Length: > 0 } news ? news : $"War breaks out between {NationName(w.A)} and {NationName(w.B)}.");
        }
    }

    static readonly IReadOnlyList<ConquestFact> NoConquests = [];
    IReadOnlyList<ConquestFact> ConquestsOf(string town) => facts.ConquestsOfTown.GetValueOrDefault(town, NoConquests);

    string NationName(string key) => facts.NationsByKey.TryGetValue(key, out var n) ? n.Name : key;

    SkirmishRules S => facts.File.Skirmish;

    /// <summary>The nation holding a site now (its table's answer), or null (no nation, or a ruin).</summary>
    string? HolderNation(IPolitics g, int site)
    {
        var h = chronicle.HoldingNow(g, site);
        return h.Condition == "ruined" ? null : facts.NationOf(h.Faction)?.Key;
    }

    /// <summary>The nation that would hold a site as the given record (null: as the one in place).</summary>
    string? HolderNation(IPolitics g, int site, string? record)
    {
        var h = chronicle.HoldingAs(g, site, record);
        return h.Condition == "ruined" ? null : facts.NationOf(h.Faction)?.Key;
    }

    /// <summary>The nation a table town belongs to by its placed record (whose it is when no one has taken it).</summary>
    string? OwnNation(string town) => facts.TownsByRecord.TryGetValue(town, out var t) ? facts.NationOf(t.Faction)?.Key : null;

    IEnumerable<(int Index, WarFact War)> WarsOf(string nation) =>
        facts.File.Wars.Select((w, i) => (i, w)).Where(x => x.w.A == nation || x.w.B == nation);

    static string Other(WarFact w, string n) => w.A == n ? w.B : w.A;

    int WarIndex(string a, string b) => facts.File.Wars.FindIndex(w => (w.A == a && w.B == b) || (w.A == b && w.B == a));

    static Vector2 XZ(Vector3 v) => new(v.X, v.Z);

    // ---------------------------------------------------------------- strength (war by strength)

    bool ByStrength(Options o) => o.ByStrength && S.ByStrength;

    /// <summary>How hard a nation's men fight (the design's prowess, with the arms the player paid for, 1.2.0); 1 without strength.</summary>
    double Prowess(string nation, Options o) =>
        !ByStrength(o) ? 1 : (facts.NationsByKey.TryGetValue(nation, out var n) && n.Prowess > 0 ? n.Prowess : 1) + ArmsOf(nation, o);

    /// <summary>The men the towns a nation holds now keep (resident and bar squads x defence_per_squad; a town it took counts the garrison its
    /// conquest row gives).</summary>
    internal double Men(IPolitics g, string nation)
    {
        double per = facts.File.WarRules.DefencePerSquad, men = 0;
        foreach (int s in chronicle.Tracked)
        {
            if (chronicle.Town(s) is not { } town || HolderNation(g, s) != nation) continue;
            men += Math.Max(0, SquadsOf(town.Town, nation)) * per * LevyShareOf(town.Town, nation);     // (3.20.0) Balance.cs
        }
        return men;
    }

    /// <summary>The men a nation can field now: its towns' men less its losses, with its recruits (1.2.0).</summary>
    internal double Manpower(IPolitics g, string nation, Options o) => Math.Max(0, Men(g, nation) * SurgeMen(g, nation) - LossOf(nation) + RecruitsOf(nation, o));

    /// <summary>A nation's strength: its men less its losses, with its recruits, times its prowess.</summary>
    internal double Strength(IPolitics g, string nation, Options o) => Manpower(g, nation, o) * Prowess(nation, o);

    /// <summary>(3.17.0) The strength in words, for the My Faction tab.</summary>
    internal string StrengthLine(IPolitics g, string nation, Options o)
    {
        double paid = RecruitsOf(nation, o), lost = LossOf(nation);
        return $"Strength {Strength(g, nation, o):0}: {Men(g, nation):0} men in your towns' garrisons" + (paid >= 0.5 ? $", {paid:0} paid recruits" : "")
            + (lost >= 0.5 ? $", {lost:0} lost lately" : "") + ". People in your own squad are not counted.";
    }

    /// <summary>A nation's strength against one enemy: its own, with the share of its allies' against that enemy (1.2.0).</summary>
    internal double Effective(IPolitics g, string nation, string enemy, Options o) =>
        Strength(g, nation, o) * BackerFactor(g, nation, enemy, o) + AllyPart(g, nation, enemy, o);

    internal double Ratio(IPolitics g, string nation, string enemy, Options o) => Effective(g, nation, enemy, o) / Math.Max(1, Effective(g, enemy, nation, o));

    Posture PostureFrom(double ratio) => ratio >= S.OffensiveRatio ? Posture.Offensive : ratio >= S.RaidingRatio ? Posture.Raiding : Posture.Guerrilla;

    /// <summary>How a nation fights an enemy: by the strength ratio; without "strength decides the war", offensive (1.0.2's rule).</summary>
    internal Posture PostureOf(IPolitics g, string nation, string enemy, Options o) =>
        ByStrength(o) ? PostureFrom(Ratio(g, nation, enemy, o)) : Posture.Offensive;

    /// <summary>The army a nation can march (its campaign's num forces): a share of its men, clamped; 0 (the record's own) without strength.</summary>
    internal int Army(IPolitics g, string nation, Options o)
    {
        if (!ByStrength(o)) return 0;
        // (3.8.0) the size limits follow the towns of the player's game (Facts.GarrisonScale: bigger towns, bigger armies; the levy grows with them)
        int lo = Math.Max(1, (int)Math.Round(S.ArmyMin * facts.GarrisonScale)), hi = Math.Max(lo, (int)Math.Round(S.ArmyMax * facts.GarrisonScale));
        return Math.Clamp((int)Math.Round(S.LevyShare * Manpower(g, nation, o)), lo, hi);
    }

    /// <summary>The army's men for weighing (the record's 30 when the army is the record's own).</summary>
    static double ArmyMen(int army) => army > 0 ? army : 30;

    // (3.8.0, the balance pass) The overhaul's armies in the player's game. The engine makes num forces x Raid size men, and a town's squads grow with
    // Squad size; 3.7.0 and before planned with the army as set and rolled with the men the engine made, so the game's Raid size setting tilted every
    // war (an army of 30 against 36 men: planned odds 0.41, real 0.74 at Raid size 2, 0.15 at 0.5). An army is now asked of the engine at its men x
    // Army size x Squad size (divided by Raid size unless armies follow it), what the engine reports is read back in the war's own men (divided by
    // Army size x Squad size), and the war plans with Raid size only when armies follow it.
    static double Positive(double x) => double.IsFinite(x) && x > 0.01 ? x : 1;

    internal static double SpawnScale(IWar g, Options o) => Positive(o.ArmySize) * Positive(g.SquadSize) / (o.ArmiesFollowRaidSize ? 1 : Positive(g.RaidSize));

    internal static double EngineUnit(IWar g, Options o) => Positive(o.ArmySize) * Positive(g.SquadSize);

    internal static double PlanScale(IWar g, Options o) => o.ArmiesFollowRaidSize ? Positive(g.RaidSize) : 1;

    /// <summary>Men the engine reports (an assault's gathered or standing men) in the war's own men.</summary>
    static double WarMen(IWar g, Options o, int engineMen) => Math.Max(0, engineMen) / EngineUnit(g, o);

    int RaidBand(int army)
    {
        int lo = Math.Max(1, S.RaidMin), hi = Math.Max(lo, S.RaidMax);
        return Math.Clamp((int)Math.Round(ArmyMen(army) * S.RaidShare), lo, hi);
    }

    int AmbushBand(int army)
    {
        var (lo, hi) = S.Range(S.AmbushBand, 4, 12);
        return Math.Clamp((int)Math.Round(ArmyMen(army) / 4.0), Math.Max(1, lo), Math.Max(1, hi));
    }

    static double Odds(double attack, double defence)
    {
        attack = Math.Max(1, attack);
        defence = Math.Max(1, defence);
        return attack * attack / (attack * attack + defence * defence);
    }

    /// <summary>Books a nation's losses, at most attrition_cap of its men in all: what the losses grew by (1.3.0 reads it).</summary>
    internal double AddLoss(IPolitics g, string nation, double men)
    {
        if (men <= 0 || nation.Length == 0) return 0;
        double before = LossOf(nation);
        double cap = Math.Max(0, S.AttritionCap) * Men(g, nation);
        losses[nation] = Math.Min(cap, before + men);
        if (losses[nation] <= 0) losses.Remove(nation);
        return Math.Max(0, LossOf(nation) - before);
    }

    /// <summary>The political day's healing: losses come back, ambush pressure wears off, plundered towns recover.</summary>
    void Heal(int day)
    {
        foreach (var n in losses.Keys.ToList())
        {
            double v = losses[n] * (1 - Math.Clamp(S.AttritionRecovery, 0, 1));
            if (v < 0.5) losses.Remove(n);
            else losses[n] = v;
        }
        HealHand();
        foreach (var t in pressure.Keys.ToList())
        {
            var p = pressure[t];
            if (day - p.Day < Math.Max(1, S.PressureDays)) continue;
            if (p.Points <= 1) pressure.Remove(t);
            else pressure[t] = (p.Points - 1, day);
        }
        foreach (var t in plundered.Where(x => x.Value < day).Select(x => x.Key).ToList()) plundered.Remove(t);
    }

    // ---------------------------------------------------------------- where a nation strikes from (its towns and neutral ground)

    /// <summary>The places a nation strikes from: the towns it holds now (else where its towns were, or a claimant's claims), and the neutral towns within staging range of
    /// them whose people it is not hostile to (Site = that town, else -1).</summary>
    List<(Vector2 At, int Staging)> Origins(IWar g, string nation)
    {
        var list = new List<(Vector2 At, int Staging)>();
        foreach (int s in chronicle.Tracked)
            if (HolderNation(g, s) == nation) list.Add((XZ(g.SitePosition(s)), -1));
        if (list.Count == 0)
        {
            // A nation that holds no town now marches from where its towns were (the engine finds its home among the towns it holds in the world),
            // and (KUO Standalone, Task 5.1) a claimant from the towns where it has a claimant's row of its own (again): it has no towns of its own.
            // (Task 7.2, review R1 M-1) only while someone still leads it: a claim that ended with its head (not a storm) leaves it nothing to
            // march from, so no daily try that can only fail, and no Career call that can't be answered.
            bool led = Led(g, nation);
            foreach (int s in chronicle.Tracked)
                if (chronicle.Town(s) is { } former
                    && (OwnNation(former.Town) == nation || (led && ConquestsOf(former.Town).Any(c => c.Again && c.Nation == nation))))
                    list.Add((XZ(g.SitePosition(s)), -1));
        }
        if (!options().NeutralStaging || list.Count == 0 || facts.File.Neutrals.Count == 0) return list;
        int own = list.Count;
        float range2 = (float)(S.StagingRange * S.StagingRange);
        foreach (int s in chronicle.Tracked)
        {
            if (!CanUseNeutralTown(g, nation, s)) continue;
            var at = XZ(g.SitePosition(s));
            for (int i = 0; i < own; i++)
            {
                if (Vector2.DistanceSquared(list[i].At, at) > range2) continue;
                list.Add((at, s));
                break;
            }
        }
        return list;
    }

    bool CanUseNeutralTown(IWar g, string nation, int site)
    {
        var holding = chronicle.HoldingNow(g, site);
        return holding.Condition != "ruined" && holding.Faction is { } host && facts.NeutralOf(host) is not null
            && facts.NationsByKey.TryGetValue(nation, out var n) && n.Factions.All(f => !g.Hostile(f, host));
    }

    /// <summary>The nearest place a nation strikes a point from: squared distance and the staging town (-1: one of its own). Own towns win ties.</summary>
    static (float D, int Staging) Nearest(List<(Vector2 At, int Staging)> origins, Vector2 at)
    {
        (float D, int Staging) best = (float.MaxValue, -1);
        foreach (var o in origins)
        {
            float d = Vector2.DistanceSquared(o.At, at);
            if (d < best.D || (d == best.D && o.Staging < 0 && best.Staging >= 0)) best = (d, o.Staging);
        }
        return best;
    }

    string StagingWords(int staging)
    {
        if (staging < 0 || chronicle.Town(staging) is not { } t) return "";
        string who = facts.NeutralOf(t.Faction)?.Name ?? facts.FactionName(t.Faction);
        return $"From {t.Name}, a town of {who}, ";
    }

    static string Lower(string s) => s.Length > 0 && s.StartsWith("The ", StringComparison.Ordinal) ? "the " + s[4..] : s;

    static string Sentence(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    /// <summary>A noun with its article: "a samurai patrol", "an Outlaw band".</summary>
    static string A(string noun) => noun.Length > 0 && "AEIOUaeiou".Contains(noun[0]) ? "an " + noun : "a " + noun;

    // ---------------------------------------------------------------- the hour and the day (after the chronicle's)

    internal void Hourly(IWar g, bool newDay)
    {
        var o = options();
        if (!o.Wars || facts.File.Wars.Count == 0) return;
        if (!asserted)
        {
            // Every world's first political hour (a new game or a load): the engine keeps one relation table for the whole session and a load
            // rewrites only the pairs its save lists, so each war's state is set again here: at war, or at rest in a truce (saved beside the save).
            asserted = true;
            declared = true;
            for (int i = 0; i < facts.File.Wars.Count; i++)
            {
                var war = facts.File.Wars[i];
                if (IsPlayerWar(war)) continue; // The saved faction choices reconcile these pairs.
                if (Waits(i)) continue;         // (Task 5.3) a waiting war's flags are never touched (clearing them would change relations); one that broke out is set
                SetWar(g, war, !truceUntil.ContainsKey(i));
            }
            AssertAlliances(g);
            SeedLooks(g, o);
        }
        HandHourly(g, o);
        MusterHourly(g, o);      // (3.10.0) a muster whose march is no longer possible is dismissed at once (nobody walks there for nothing)
        if (!newDay) return;
        int day = chronicle.Day;
        foreach (var (i, w) in facts.File.Wars.Select((w, i) => (i, w)).ToList())
        {
            if (truceUntil.TryGetValue(i, out int until) && day > until)
            {
                truceUntil.Remove(i);
                if (IsPlayerWar(w) && w.Chance <= 0) continue;
                SetWar(g, w, true);
                chronicle.Tell(NewsKind.War, $"The truce is over: war breaks out again between {NationName(w.A)} and {NationName(w.B)}.");
            }
        }
        BreakOut(g);
        FallenHeld(g, day, o);
        Abandon(g);
        EndHeldAgain(g);
        Comebacks(g, day, o);    // (3.18.0) a nation with no town left rises in one of its own
        LongGame(g, day, o);     // (3.20.0)
        SearchHomes(g, day, o);
        Heal(day);
        HandDaily(g, day, o);
        int stray = g.EndStrays(facts.WarCampaignIds, [.. assaults.Select(a => (a.Faction, a.Id))]);
        if (stray > 0)
        {
            strays += stray;
            KuoLivingWorldMod.Context?.Log($"war: ended {stray} war assault(s) the engine had started by itself");
        }
        foreach (var n in facts.File.Nations.Select(n => n.Key).Order(StringComparer.Ordinal))
            if (!Busy(n) && day >= nextAssaultDay.GetValueOrDefault(n)) TryAssault(g, n, day, o);
        RaidsDrawnToPlayer(g, day, o);     // (3.11.0) a city the player stands in draws raids
        if (o.Skirmishes) LayAmbushes(g, day, o);
    }

    internal static bool WarDeclared(WarFact war) => !IsPlayerWar(war) || war.Chance > 0;

    static bool IsPlayerWar(WarFact war) => war.A == "my-faction" || war.B == "my-faction";

    internal void ReconcilePlayerWar(IWar g, WarFact war)
    {
        if (!IsPlayerWar(war)) return;
        int index = WarIndex(war.A, war.B);
        if (index < 0) return;
        if (war.Chance <= 0) truceUntil.Remove(index);
        ApplyWarRelations(g, war, war.Chance > 0 && !truceUntil.ContainsKey(index), forceRelations: true);
    }

    void SetWar(IWar g, WarFact w, bool war) => ApplyWarRelations(g, w, war, forceRelations: false);

    void ApplyWarRelations(IWar g, WarFact w, bool war, bool forceRelations)
    {
        if (!forceRelations && !options().TrucesChangeRelations && !war) return;
        if (!facts.NationsByKey.TryGetValue(w.A, out var a) || !facts.NationsByKey.TryGetValue(w.B, out var b)) return;
        foreach (var fa in a.Factions)
            foreach (var fb in b.Factions)
                g.SetWar(fa, fb, war);
    }

    /// <summary>(Task 7.2) Whether someone still leads a nation: a leader the registry knows of it is alive and free, or it has none in the registry
    /// (the rule <see cref="Abandon"/> uses).</summary>
    bool Led(IWar g, string nation)
    {
        if (!facts.NationsByKey.TryGetValue(nation, out var n)) return false;
        var heads = facts.File.Leaders.Where(l => l.Faction is not null && n.Factions.Contains(l.Faction)).ToList();
        return heads.Count == 0 || heads.Any(l => g.Unique(l.Id).State == 1);
    }

    /// <summary>A nation whose every leader the registry knows is dead or jailed keeps no garrison: the towns it took go back to their tables.</summary>
    void Abandon(IWar g)
    {
        foreach (var n in facts.File.Nations)
        {
            if (Led(g, n.Key)) continue;
            foreach (var c in facts.File.Conquests.Where(c => c.Nation == n.Key && g.Unique(c.Marker).State == 0).ToList())
            {
                g.SetMarker(c.Marker, dead: false);
                int site = chronicle.SiteOf(c.Town);
                ledger.Add((chronicle.Day, c.Town, n.Key, OwnNation(c.Town) ?? "", false));
                chronicle.Tell(NewsKind.War, $"With no one left to lead them, the garrisons of {n.Name} abandon {c.Name}.", site);
            }
        }
    }

    /// <summary>
    /// Only fronts passing their own daily roll can supply a siege or raid target.
    /// Keep the existing focus, distance and town tie-breaks among successful fronts.
    /// </summary>
    void TryAssault(IWar g, string nation, int day, Options o)
    {
        HashSet<int>? fronts = null;
        foreach (var (i, w) in WarsOf(nation))
        {
            if (Resting(i) || Regrouping(i, nation, day)) continue;
            double chance = Math.Clamp(w.Chance * o.WarIntensity * SurgeChance(g, nation), 0, 1);
            ulong key = Rng.StableHash(nation) ^ ((ulong)(uint)day << 20) ^ ((ulong)(uint)i << 48) ^ 0xA55A17u;
            if (g.Roll(key) < chance) (fronts ??= []).Add(i);
        }
        if (fronts is null) return;
        var origins = Origins(g, nation);
        if (origins.Count == 0) return;
        int army = Army(g, nation, o);
        // (1.2.0) a nation that has turned on a rising enemy picks that enemy's towns first, nearest of them
        string? focus = FocusOf(nation, day, o);
        (int Site, string Faction, bool Retake, float D, string Town, string Enemy, int Staging, int Army, int War)? best = null;
        foreach (var (i, w) in WarsOf(nation))
        {
            if (!fronts.Contains(i)) continue;
            string enemy = Other(w, nation);
            if (Beset(enemy, nation)) continue;        // (3.20.0) one siege at a time against a nation
            int force = InForce(i, nation) ? InForceArmy(army) : army;     // (3.7.0) the siege after a regroup marches in force
            if (PickSiege(g, nation, enemy, origins, force, o) is not { } t) continue;
            if (best is null || Before(enemy == focus, t.D, t.Town, best.Value.Enemy == focus, best.Value.D, best.Value.Town))
                best = (t.Site, t.Faction, t.Retake, t.D, t.Town, enemy, t.Staging, force, i);
        }
        if (best is { } b)
        {
            bool inForce = InForce(b.War, nation);
            // (3.10.0) the nation the player serves summons them first (a muster); the regroup's "in force" is spent once it marches or musters
            if (LaunchOrMuster(g, nation, b.Enemy, b.Site, b.Faction, b.Retake, day, OpKind.Siege, b.Army, b.Staging, inForce: inForce) is null && inForce)
                regrouped.Remove($"{b.War}|{nation}");
            return;
        }
        if (!o.Skirmishes) return;
        (int Site, float D, string Town, string Enemy, int Staging)? raid = null;
        int band = RaidBand(army);
        foreach (var (i, w) in WarsOf(nation))
        {
            if (!fronts.Contains(i)) continue;
            string enemy = Other(w, nation);
            if (PickRaid(g, nation, enemy, origins, band, o) is not { } t) continue;
            if (raid is null || Before(enemy == focus, t.D, t.Town, raid.Value.Enemy == focus, raid.Value.D, raid.Value.Town))
                raid = (t.Site, t.D, t.Town, enemy, t.Staging);
        }
        if (raid is { } r) LaunchOrMuster(g, nation, r.Enemy, r.Site, NearestOwnFaction(g, nation, r.Site), false, day, OpKind.Raid, band, r.Staging);
    }

    /// <summary>Whether a target comes before another: a target of the enemy the nation has turned on first (1.2.0), then the nearer, then by record
    /// id.</summary>
    static bool Before(bool focus, float d, string town, bool bestFocus, float bestD, string bestTown) =>
        focus != bestFocus ? focus : d != bestD ? d < bestD : string.CompareOrdinal(town, bestTown) < 0;

    /// <summary>(KUO Standalone, Task 5.5) Whether a town is its holder's last and the holder keeps it (<see cref="NationFact.KeepLastTown"/>): no
    /// one storms it (PickSiege, the Career page's calls).</summary>
    internal bool LastTownKept(IWar g, string holder) =>
        facts.NationsByKey.TryGetValue(holder, out var n) && n.KeepLastTown && chronicle.Tracked.Count(s => HolderNation(g, s) == holder) <= 1;

    /// <summary>The nearest town (to a place the nation strikes from) that the enemy holds now and the nation can take: a conquest row of the nation in
    /// the town's table, or one of the nation's own towns taken from it; by strength, only at the odds the nation's posture against the enemy asks (a
    /// guerrilla storms nothing). With its squared distance, record id and staging town. Ties by record id.</summary>
    (int Site, string Faction, bool Retake, float D, string Town, int Staging)? PickSiege(IWar g, string nation, string enemy,
        List<(Vector2 At, int Staging)> origins, int army, Options o)
    {
        double minOdds = 0;
        bool ownOnly = false;
        if (ByStrength(o))
        {
            // A guerrilla storms no one's town but may rise to win back its own, once raids and ambushes have worn the garrison down (easy odds).
            var posture = PostureOf(g, nation, enemy, o);
            ownOnly = posture == Posture.Guerrilla;
            minOdds = posture == Posture.Offensive ? S.SiegeMinOdds : S.EasySiegeOdds;
        }
        (int Site, string Faction, bool Retake, float D, string Town, int Staging)? best = null;
        if (LastTownKept(g, enemy)) return null;
        foreach (int s in chronicle.Tracked)
        {
            if (chronicle.Town(s) is not { } town || HolderNation(g, s) != enemy || !CanTarget(nation, enemy, town)) continue;
            if (Sheltered(enemy, town.Town, o)) continue;     // (3.20.0) a small power early in a game
            if (Shielded(town.Town)) continue;          // (3.18.0) its people have just come back to it
            if (NotStormed(town.Town, o)) continue;     // (3.25.0) Rebirth, by the setting
            string? faction = null;
            bool retake = false;
            if (OwnNation(town.Town) == nation)
            {
                if (!CanRetake(g, town.Town, nation)) continue;
                faction = town.Faction;
                retake = true;
            }
            else if (!ownOnly && ConquestsOf(town.Town).FirstOrDefault(c => c.Nation == nation) is { } c) faction = c.Faction;
            if (faction is null) continue;
            if (ByStrength(o))
            {
                // A town taken by assault is held: no one storms it in the days after (the winner garrisons it), so towns do not flip back and forth.
                if (takenOn.TryGetValue(town.Town, out int taken) && chronicle.Day - taken < Math.Max(0, facts.File.WarRules.ConquestCooldownDays)) continue;
                // A rising (a guerrilla winning back its own town) needs the garrison worn down first: ambushes on its roads or a raid's plunder.
                if (ownOnly && PressureOn(town.Town) == 0 && !Plundered(town.Town)) continue;
            }
            if (minOdds > 0 && Odds(ArmyMen(army) * PlanScale(g, o) * Prowess(nation, o), Defence(g, town.Town, s, enemy, o, nation)) < minOdds) continue;
            var (d, staging) = Nearest(origins, XZ(g.SitePosition(s)));
            if (best is null || d < best.Value.D || (d == best.Value.D && string.CompareOrdinal(town.Town, best.Value.Town) < 0))
                best = (s, faction, retake, d, town.Town, staging);
        }
        return best;
    }

    /// <summary>The nearest town the enemy holds now within reach of a place the nation strikes from, that a raiding band plunders at the raid odds.
    /// Any of the enemy's towns (a raid takes nothing, so it needs no conquest row).</summary>
    (int Site, float D, string Town, int Staging)? PickRaid(IWar g, string nation, string enemy, List<(Vector2 At, int Staging)> origins, int band, Options o,
        double minOdds = -1)
    {
        if (minOdds < 0) minOdds = S.RaidMinOdds;
        float reach2 = (float)(S.Reach * S.Reach);
        (int Site, float D, string Town, int Staging)? best = null;
        foreach (int s in chronicle.Tracked)
        {
            if (chronicle.Town(s) is not { } town || HolderNation(g, s) != enemy || !CanTarget(nation, enemy, town)) continue;
            var (d, staging) = Nearest(origins, XZ(g.SitePosition(s)));
            if (d > reach2) continue;
            if (Odds(band * PlanScale(g, o) * Prowess(nation, o), RaidGuard(g, town.Town, s, enemy, o)) < minOdds) continue;   // (3.11.0) a city: its outskirts
            float w = RaidWeight(g, s, d, o);        // (3.11.0) raiders weigh a city as nearer
            if (best is null || w < best.Value.D || (w == best.Value.D && string.CompareOrdinal(town.Town, best.Value.Town) < 0))
                best = (s, w, town.Town, staging);
        }
        return best;
    }

    /// <summary>The faction of the nation whose town is nearest a site (its war assault raises the band), else the nation's first.</summary>
    string NearestOwnFaction(IWar g, string nation, int site)
    {
        var at = XZ(g.SitePosition(site));
        (float D, string? Faction) best = (float.MaxValue, null);
        foreach (int s in chronicle.Tracked)
        {
            if (HolderNation(g, s) != nation) continue;
            float d = Vector2.DistanceSquared(XZ(g.SitePosition(s)), at);
            if (d < best.D) best = (d, chronicle.HoldingNow(g, s).Faction);
        }
        return best.Faction ?? facts.NationsByKey.GetValueOrDefault(nation)?.Factions.FirstOrDefault() ?? "";
    }

    /// <summary>(KUO Standalone, step 6 live finding) Why the engine found no town to march from ("NoHome"), in words. The engine changes a town's
    /// people only while nobody is there to see it, so a town the nation is due but the player stands in is still the old holder's: the words say
    /// to leave it. Else the plain reason.</summary>
    internal string NoHomeWords(IWar g, string nation)
    {
        foreach (int s in chronicle.Tracked)
            if (g.SiteNext(s) is not null && g.PlayerAt(s) && HolderNation(g, s) == nation && chronicle.Town(s) is { } t)
                return $"{t.Name} becomes theirs only once you leave it (the game changes a town's people when nobody is there to see it)";
        return "they hold no town their army can march from";
    }

    /// <summary>The war assault of a faction, else of another faction of its nation (in facts order).</summary>
    (string Faction, string Campaign)? CampaignFor(string faction, string nation)
    {
        if (facts.File.WarCampaigns.TryGetValue(faction, out var c)) return (faction, c);
        if (!facts.NationsByKey.TryGetValue(nation, out var n)) return null;
        foreach (var f in n.Factions)
            if (facts.File.WarCampaigns.TryGetValue(f, out var c2)) return (f, c2);
        return null;
    }

    /// <summary>Starts an operation through the engine. Null when it started, else why not (logged). <paramref name="called"/>: the player called
    /// it (1.2.0); <paramref name="joins"/>: a support op joining that allied nation's siege of the town.</summary>
    string? Launch(IWar g, string nation, string enemy, int site, string faction, bool retake, int day, OpKind kind, int forces, int staging,
        bool called = false, string joins = "", bool inForce = false, string answers = "", bool defending = false)
    {
        var town = chronicle.Town(site)!;
        if (kind != OpKind.Relief && !CanTarget(nation, enemy, town)) return "the route to the stronghold is unknown";
        if (kind == OpKind.Siege && Shielded(town.Town)) return "its people have just risen and stand together";
        if (CampaignFor(faction, nation) is not { } camp)
        {
            if (!called) nextAssaultDay[nation] = day + 1;
            return "they have no army that can march";
        }
        var (id, result) = g.StartAssault(camp.Faction, camp.Campaign, site, forces, SpawnScale(g, options()) * HostShare(g, options(), forces));
        if (id < 0)
        {
            if (!called) nextAssaultDay[nation] = day + 1;
            KuoLivingWorldMod.Context?.Log($"war: {NationName(nation)} could not march on {town.Name}: {result}");
            return result switch { "Weak" => "too few of their men could be gathered", "NoHome" => NoHomeWords(g, nation), _ => result };
        }
        var a = new Assault
        {
            Nation = nation, Faction = camp.Faction, Campaign = camp.Campaign, Id = id, Town = town.Town, Enemy = enemy, StartDay = day,
            StartHours = g.GameHours, Retake = retake, Kind = kind, Forces = forces, Staging = staging >= 0 ? chronicle.Town(staging)?.Town ?? "" : "",
            Called = called, Joins = joins, Answers = answers, Defending = defending,
        };
        assaults.Add(a);
        string warning = $"{OperationLabel(kind)} en route to {town.Name}: {NationName(nation)}.";
        g.PostMarch(warning);
        if (staging >= 0 && kind != OpKind.Raid) Cheer(g, "march", camp.Faction, staging);   // (2.1.0) the army shouts at its staging town
        string from = StagingWords(staging);
        string who = from.Length > 0 ? Lower(NationName(nation)) : NationName(nation);
        if (answers.Length > 0)
        {
            // (3.9.0) a strike on a second front for a nation of its common cause
            string call = defending ? $"Answering the call of {Lower(NationName(answers))}" : $"Striking together with {Lower(NationName(answers))}";
            string tail = defending ? ", to draw its armies away from them" : "";
            string fromMid = from.Length > 0 ? "f" + from[1..] : "";
            chronicle.Tell(kind == OpKind.Raid ? NewsKind.Skirmish : NewsKind.War, kind == OpKind.Raid
                ? $"{call}, {fromMid}{Lower(NationName(nation))} send raiders against {town.Name}, held by {NationName(enemy)}{tail}."
                : $"{call}, {fromMid}{Lower(NationName(nation))} march on {town.Name}, held by {NationName(enemy)}{tail}.", site);
        }
        else if (kind == OpKind.Raid)
            chronicle.Tell(NewsKind.Skirmish, $"{from}{who} send raiders against {town.Name}, held by {NationName(enemy)}.", site);
        else if (kind == OpKind.Support)
            chronicle.Tell(NewsKind.War, $"Keeping their alliance, {Lower(NationName(nation))} march with {Lower(NationName(joins))} on {town.Name}.", site);
        else if (kind == OpKind.Relief)
            chronicle.Tell(NewsKind.War, $"Allied to you, {Lower(NationName(nation))} send a relief column to {town.Name} against {Lower(NationName(joins))}.", site);
        else if (called)
            chronicle.Tell(NewsKind.War, retake
                ? $"At your call, {Lower(NationName(nation))} march to win back {town.Name} from {NationName(enemy)}."
                : $"At your call, {Lower(NationName(nation))} march on {town.Name}, held by {NationName(enemy)}.", site);
        else if (inForce)
            chronicle.Tell(NewsKind.War, retake
                ? $"Regrouped, {from}{Lower(who)} march in force to win back {town.Name} from {NationName(enemy)}."
                : $"Regrouped, {from}{Lower(who)} march in force on {town.Name}, held by {NationName(enemy)}.", site);
        else
            chronicle.Tell(NewsKind.War, retake
                ? $"{from}{who} march to win back {town.Name} from {NationName(enemy)}."
                : $"{from}{who} march on {town.Name}, held by {NationName(enemy)}.", site);
        if (kind == OpKind.Siege) JoinAllies(g, a, site, day);
        if (kind == OpKind.Siege && answers.Length == 0) AnswerCalls(g, a, site, day);     // (3.9.0) a strike answers no further calls
        if (kind is OpKind.Siege or OpKind.Raid) CallRelief(g, a, site, day);              // (3.11.0) allies of the player come to its aid
        AskForFriend(g, a, site, day);                     // (3.23.0) a battle of a power the served nation is friendly with
        return null;
    }

    // ---------------------------------------------------------------- ambushes (off screen, once a day and war side)

    /// <summary>Each side of each war (no truce, a chance above 0) rolls its posture's ambush chance; one that passes falls on a patrol or a caravan of
    /// the enemy on the roads around one of the enemy's three nearest towns within reach (never one where the player stands).</summary>
    void LayAmbushes(IWar g, int day, Options o)
    {
        for (int i = 0; i < facts.File.Wars.Count; i++)
        {
            var w = facts.File.Wars[i];
            if (Resting(i) || w.Chance * o.WarIntensity <= 0) continue;
            foreach (var nation in new[] { w.A, w.B })
            {
                string enemy = Other(w, nation);
                int posture = ByStrength(o) ? (int)PostureOf(g, nation, enemy, o) : (int)Posture.Raiding;
                double chance = Math.Clamp(S.AmbushChanceOf(posture) * o.SkirmishIntensity, 0, 1);
                ulong key = Rng.StableHash(nation) ^ ((ulong)(uint)day << 20) ^ ((ulong)(uint)i << 48) ^ 0xA3B05Fu;
                if (g.Roll(key) >= chance) continue;
                Ambush(g, nation, enemy, day, o, key);
            }
        }
    }

    void Ambush(IWar g, string nation, string enemy, int day, Options o, ulong key)
    {
        var origins = Origins(g, nation);
        if (origins.Count == 0) return;
        float reach2 = (float)(S.Reach * S.Reach);
        var near = new List<(float D, int Site, string Town, int Staging)>();
        foreach (int s in chronicle.Tracked)
        {
            if (chronicle.Town(s) is not { } t || HolderNation(g, s) != enemy) continue;
            var (d, staging) = Nearest(origins, XZ(g.SitePosition(s)));
            if (t.Concealed && OwnNation(t.Town) == enemy && Knowledge(nation, t.Town) < Lead) continue;
            if (d <= reach2) near.Add((d, s, t.Town, staging));
        }
        near.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : string.CompareOrdinal(a.Town, b.Town));
        var choices = near.Take(3).Where(x => !g.PlayerAt(x.Site)).ToList();
        if (choices.Count == 0) return;
        var at = choices[Math.Min(choices.Count - 1, (int)(g.Roll(key ^ 0x51DEu) * choices.Count))];
        var e = facts.NationsByKey.GetValueOrDefault(enemy);
        bool caravan = g.Roll(key ^ 0xCA7Au) < S.CaravanShare;
        var (lo, hi) = caravan ? S.Range(S.CaravanMen, 3, 8) : S.Range(S.PatrolMen, 5, 10);
        int men = lo + Math.Min(hi - lo, (int)(g.Roll(key ^ 0x3E40u) * (hi - lo + 1)));
        int band = AmbushBand(Army(g, nation, o));
        double p = Odds(band * Math.Max(1, S.AmbushEdge) * Prowess(nation, o), men * Prowess(enemy, o));
        bool concealed = Knowledge(nation, at.Town) < Confirmed && OwnNation(at.Town) == enemy;
        string town = concealed ? "the frontier" : chronicle.Town(at.Site)?.Name ?? at.Town;
        int reportSite = concealed ? -1 : at.Site;
        string what = caravan ? e?.Caravan ?? "caravan" : e?.Patrol ?? "patrol";
        string from = StagingWords(at.Staging);
        string who = from.Length > 0 ? Lower(NationName(nation)) : NationName(nation);
        if (g.Roll(key ^ 0xA7B5u) < p)
        {
            ambushes++;
            if (concealed) Learn(nation, enemy, at.Town, 6, "Patrol reports");
            AddLoss(g, enemy, men);
            var cur = pressure.GetValueOrDefault(at.Town);
            pressure[at.Town] = (Math.Min(Math.Max(1, S.PressureMax), cur.Points + 1), day);
            chronicle.Tell(NewsKind.Skirmish, caravan
                ? $"{from}{who} fall on {A(what)} on the roads near {town}: its {men} guards are cut down and the goods carried off."
                : $"{from}{who} ambush {A(what)} near {town}: {men} of {NationName(enemy)} fall.", reportSite);
        }
        else
        {
            ambushesFailed++;
            AddLoss(g, nation, Math.Ceiling(band / 2.0));
            chronicle.Tell(NewsKind.Skirmish, Sentence(caravan
                ? $"{from}an ambush of {Lower(NationName(nation))} on {A(what)} near {town} fails: the guards drive them off."
                : $"{from}an ambush of {Lower(NationName(nation))} near {town} goes wrong: the {what} drives them off."), reportSite);
        }
    }

    // ---------------------------------------------------------------- watching the operations (every few game minutes)

    internal void Watch(IWar g)
    {
        if (assaults.Count == 0 || !g.WarsReady) return;
        double now = g.GameHours;
        var o = options();
        var r = facts.File.WarRules;
        foreach (var a in assaults.ToList())
        {
            if (!assaults.Contains(a)) continue;      // ended this round with the siege it joined (1.2.0)
            if (a.LastLook >= 0 && now - a.LastLook < 0.05) continue;
            a.LastLook = now;
            int site = chronicle.SiteOf(a.Town);
            var look = g.Assault(a.Faction, a.Id);
            // (1.3.0) the engine's mark of a fight with the player, read at every look and kept: a defeated instance is gone 3 hours later, and the
            // look that sees the defeat may come after it (a load, a long tick).
            if (look is { FoughtPlayer: true }) a.PlayerFought = true;
            if (look is not { } l || l.Phase == 2)
            {
                a.Broken = true;
                Finish(g, a, site, victory: false, endEngine: false, why: a.Kind == OpKind.Raid ? "scattered before they reach" : a.Kind is OpKind.Support or OpKind.Relief
                    ? "scattered on the way" : "is broken before it can take the town");
                continue;
            }
            a.Men = (int)Math.Round(WarMen(g, o, l.Men, a));
            if (!l.Loaded && l.Standing <= 0)
            {
                // (1.3.0) No man of it left standing (its squads died while they were in the world, then left it): broken, whatever the engine
                // gathered at the start. The rolls below weigh only the men standing (1.2.0 counted a squad at its starting size, dead or not).
                a.Broken = true;
                bool there = a.AtTarget >= 0;
                Finish(g, a, site, victory: false, endEngine: true, why: a.Kind == OpKind.Raid ? (there ? "cut down at" : "scattered before they reach")
                    : a.Kind is OpKind.Support or OpKind.Relief ? "scattered on the way" : there ? "is cut down at the walls" : "is broken before it can take the town");
                continue;
            }
            if (l.Phase == 0)
            {
                if (now - a.StartHours > o.MarchDays * 24.0)
                    Finish(g, a, site, victory: false, endEngine: true, why: a.Kind == OpKind.Raid ? "lost on the way to" : "never reaches the town and turns back");
                else if (a.Kind == OpKind.Siege && !a.Met && o.Skirmishes && !l.Loaded && now - a.StartHours >= S.InterceptAfterHours
                         && !(a.Called && g.PlayerAt(site)) && !g.PlayerWith(a.Faction, a.Id))
                    FieldBattle(g, a, site, l, o);       // (1.2.0) not a march the player is with, nor a called one the player waits for at its town
                continue;
            }
            if (a.Kind == OpKind.Siege && !a.Met && o.Skirmishes && !l.Loaded && g.DefendersStanding(site, chronicle.HoldingNow(g, site).Faction) < 0
                && !g.PlayerWith(a.Faction, a.Id))
            {
                // A march too short to be met on the road is met before the walls (unseen, once).
                FieldBattle(g, a, site, l, o, walls: true);
                if (!assaults.Contains(a)) continue;
            }
            if (a.AtTarget < 0)
            {
                a.AtTarget = now;
                chronicle.Tell(a.Kind == OpKind.Raid ? NewsKind.Skirmish : NewsKind.War, a.Kind == OpKind.Raid
                    ? $"The raiders of {Lower(NationName(a.Nation))} fall upon {chronicle.Town(site)?.Name}."
                    : a.Kind == OpKind.Support ? $"{NationName(a.Nation)} have reached {chronicle.Town(site)?.Name} and join the siege of {Lower(NationName(a.Joins))}."
                    : a.Kind == OpKind.Relief ? $"The relief column of {Lower(NationName(a.Nation))} reaches {chronicle.Town(site)?.Name} and stands against {Lower(NationName(a.Joins))}."
                    : $"{NationName(a.Nation)} have reached {chronicle.Town(site)?.Name} and lay siege to it.", site);
                if (a.Kind is OpKind.Siege or OpKind.Raid) CallRelief(g, a, site, chronicle.Day);    // (3.11.0) the player may have come meanwhile
                if (!assaults.Contains(a)) continue;
            }
            if (g.PlayerAt(site)) a.PlayerSaw = true;
            if (a.Kind == OpKind.Relief)
            {
                // (3.11.0) a relief column stands while the attack it came for is there, and ends with it (Finish); one that finds none goes home.
                if (!assaults.Any(x => x.Kind is (OpKind.Siege or OpKind.Raid) && x.Town == a.Town && x.Nation == a.Joins)) Finish(g, a, site, true, true, null);
                continue;
            }
            if (a.Kind == OpKind.Support)
            {
                // (1.2.0) a joint assault stands with its ally's siege and ends with it (Finish); one that finds no siege of its ally there goes home.
                if (!assaults.Any(x => x.Kind == OpKind.Siege && x.Town == a.Town && x.Nation == a.Joins)) Finish(g, a, site, false, true, null);
                continue;
            }
            double hours = now - a.AtTarget;
            var holder = chronicle.HoldingNow(g, site);
            string holderNation = facts.NationOf(holder.Faction)?.Key ?? a.Enemy;
            int defenders = g.DefendersStanding(site, holder.Faction);
            if (a.Kind == OpKind.Raid)
            {
                if (l.Loaded)
                {
                    // Seen: the band plunders while it stands; it gets away if a third of it is still on its feet when its hours are up.
                    if (l.Standing == 0) Finish(g, a, site, false, true, "cut down at");
                    else if (hours >= S.RaidHours) Finish(g, a, site, l.Standing * 3 >= Math.Max(1, l.Men), true, "beaten off at");
                    continue;
                }
                if (hours < S.RaidHours || (defenders >= 0 && hours < S.RaidHours * 2)) continue;
                double band = Math.Max(1, WarMen(g, o, l.Standing, a)) * Prowess(a.Nation, o);        // (1.3.0) the men still standing (above 0: see the break above)
                double guard = RaidGuard(g, a.Town, site, holderNation, o) + ReliefDefence(g, a, o);    // (3.11.0) a city's outskirts; allies' relief
                // (3.9.0) a side struck on a second front by the other's common cause fights with part of its strength drawn off
                band *= DrawnFactor(DrawnBy(g, a.Nation, holderNation, a.Town));
                guard *= DrawnFactor(DrawnBy(g, holderNation, a.Nation, a.Town));
                ulong rk = Rng.StableHash(a.Town) ^ ((ulong)(uint)a.StartDay << 24) ^ (Rng.StableHash(a.Nation) << 1) ^ 0x7A1Du;
                Finish(g, a, site, g.Roll(rk) < Odds(band, guard), true, "beaten off at");
                continue;
            }
            if (l.Loaded || defenders >= 0)
            {
                // Seen: the fight itself decides.
                if (l.Loaded && l.Standing == 0) Finish(g, a, site, false, true, "is cut down at the walls");
                else if (defenders == 0 && hours >= 0.25) Finish(g, a, site, true, true, null);
                else if (hours >= r.LoadedGiveUpHours) Finish(g, a, site, false, true, "cannot break the defence and withdraws");
                continue;
            }
            if (hours < r.SiegeHours) continue;
            double attack = Math.Max(1, WarMen(g, o, l.Standing, a)) * Prowess(a.Nation, o) + JointAttack(g, a, o);     // (1.3.0) the men still standing
            double defence = (Defence(g, a.Town, site, holderNation, o, a.Nation) + ReliefDefence(g, a, o)) * (a.Shaken ? 0.75 : 1);   // (3.11.0) allies' relief
            // (3.9.0) a side struck on a second front by the other's common cause fights with part of its strength drawn off
            string? attackerDrawn = DrawnBy(g, a.Nation, holderNation, a.Town), defenderDrawn = DrawnBy(g, holderNation, a.Nation, a.Town);
            attack *= DrawnFactor(attackerDrawn) * BackerFactor(g, a.Nation, holderNation, o);          // (3.20.0) the Guild's goods
            defence *= DrawnFactor(defenderDrawn) * BackerFactor(g, holderNation, a.Nation, o);
            ulong key = Rng.StableHash(a.Town) ^ ((ulong)(uint)a.StartDay << 24) ^ (Rng.StableHash(a.Nation) << 1) ^ 0x5EED5u;
            bool taken = g.Roll(key) < Odds(attack, defence);
            if (taken && defenderDrawn is not null)
                chronicle.Tell(NewsKind.War, $"With {Lower(NationName(defenderDrawn))} striking at them elsewhere, {Lower(NationName(holderNation))} cannot hold {chronicle.Town(site)?.Name ?? a.Town} in strength.", site);
            Finish(g, a, site, taken, true, !taken && attackerDrawn is not null
                ? $"is thrown back from the walls, with part of its strength drawn off by {Lower(NationName(attackerDrawn))}" : "is thrown back from the walls");
        }
    }

    /// <summary>A march (unseen, once) may be met on the road by the nation whose town it goes to, if that nation is no guerrilla against it. Lost: the
    /// assault is broken in the field. Won: the defender loses men and the town meets the siege shaken.</summary>
    void FieldBattle(IWar g, Assault a, int site, AssaultLook l, Options o, bool walls = false)
    {
        a.Met = true;
        string e = a.Enemy;
        if (!facts.NationsByKey.ContainsKey(e)) return;
        double ratio = ByStrength(o) ? Ratio(g, e, a.Nation, o) : 1;
        if (ByStrength(o) && PostureFrom(ratio) == Posture.Guerrilla) return;
        double chance = Math.Clamp(S.InterceptChance * Math.Min(1, ratio) * o.SkirmishIntensity, 0, 1);
        ulong key = Rng.StableHash(a.Town) ^ ((ulong)(uint)a.StartDay << 24) ^ (Rng.StableHash(a.Nation) << 2) ^ 0xF1E1Du;
        if (g.Roll(key) >= chance) return;
        double hostMen = ArmyMen(Army(g, e, o)) * PlanScale(g, o);
        double marching = Math.Max(1, WarMen(g, o, l.Standing, a));      // (1.3.0) the men still standing, not the count gathered at the start
        double attack = marching * Prowess(a.Nation, o), host = hostMen * Prowess(e, o);
        battles++;
        string town = chronicle.Town(site)?.Name ?? a.Town;
        if (g.Roll(key ^ 0xBA77u) < Odds(attack, host))
        {
            a.Shaken = true;
            AddLoss(g, e, hostMen * 0.5);
            AddLoss(g, a.Nation, marching * 0.2);
            chronicle.Tell(NewsKind.Skirmish, walls
                ? $"{NationName(e)} meet the host of {Lower(NationName(a.Nation))} before the walls of {town} and are beaten: the siege begins."
                : $"{NationName(e)} meet the host of {Lower(NationName(a.Nation))} on the road to {town} and are beaten: the march goes on.", site);
        }
        else
        {
            AddLoss(g, e, hostMen * 0.2);
            Finish(g, a, site, false, true, walls ? $"is met before the walls by {Lower(NationName(e))} and broken" : $"is met in the field by {Lower(NationName(e))} and broken");
        }
    }

    /// <summary>A town's unseen defence: its squads' men (by strength, a taken town's are the garrison its conquest row places), its walls, a new
    /// garrison, the ambushes on its roads, a raid's plunder, the holder's prowess.</summary>
    internal double Defence(IWar g, string town, int site, string? holderNation, Options o, string? attacker = null)
    {
        var r = facts.File.WarRules;
        int squads = holderNation is null ? facts.File.Defence.GetValueOrDefault(town, 2)
            : Math.Max(facts.File.Defence.GetValueOrDefault(town, 2), OwnNation(town) == holderNation ? SquadsOf(town, holderNation, 2) : 0);
        if (ByStrength(o) && holderNation is not null && OwnNation(town) != holderNation
            && ConquestsOf(town).FirstOrDefault(c => c.Nation == holderNation) is { } held) squads = held.DefenceSquads;
        double d = Math.Max(1, squads) * r.DefencePerSquad;
        if (g.Walled(site)) d *= r.DefenceWalls;
        if (!ByStrength(o) && takenOn.TryGetValue(town, out int when) && chronicle.Day - when < 7) d *= r.GarrisonShock;   // by strength: the town is held instead
        if (o.Skirmishes)
        {
            d *= Math.Max(0, 1 - S.PressureCut * PressureOn(town));
            if (Plundered(town)) d *= S.RaidShock;
        }
        if (holderNation is not null) d *= Prowess(holderNation, o) * FrontFactor(g, site, holderNation, attacker);     // (3.20.0) Bast while its champion lives
        return d;
    }

    void Finish(IWar g, Assault a, int site, bool victory, bool endEngine, string? why)
    {
        if (!assaults.Remove(a)) return;          // ended already (a joint march ends with its siege)
        if (!victory && a.Kind is (OpKind.Raid or OpKind.Siege) && (a.Broken || a.AtTarget >= 0))
            TraceAttack(g, a.Enemy, a.Nation);
        AidFinished(g, a);                         // (3.9.0) the enemy still answers a strike of a common cause for a while
        if (a.Broken && a.PlayerFought && a.AtTarget < 0) breaks++;     // (1.3.0) a march the player fought, broken on the road
        if (endEngine) g.EndAssault(a.Faction, a.Id, victory, quiet: a.Kind is OpKind.Raid or OpKind.Support or OpKind.Relief);
        g.DropRetries(a.Faction, a.Campaign);
        int day = chronicle.Day;
        var o = options();
        nextAssaultDay[a.Nation] = day + Math.Max(0, facts.File.WarRules.CooldownDays);
        string townName = chronicle.Town(site)?.Name ?? a.Town;
        int war = WarIndex(a.Nation, a.Enemy);
        double men = Math.Max(1, a.Men > 0 ? a.Men : ArmyMen(a.Forces));
        if (a.Kind == OpKind.Relief)
        {
            ReliefEnded(g, a, site, victory, men, why);
            return;
        }
        if (a.Kind == OpKind.Support)
        {
            SupportEnded(g, a, site, victory, men, why);
            return;
        }
        if (a.Kind == OpKind.Raid)
        {
            if (victory)
            {
                raidsWon++;
                plundered[a.Town] = day + Math.Max(1, S.RaidDays);
                AddLoss(g, a.Enemy, Math.Max(1, men * 0.3));
                lostInRow.Remove($"{war}|{a.Nation}");
                chronicle.Tell(NewsKind.Skirmish, $"{NationName(a.Nation)} raid {townName}, burn what they cannot carry and slip away with the plunder.", site);
            }
            else
            {
                raidsLost++;
                AddLoss(g, a.Nation, OwnLoss(a, men * 0.5));
                chronicle.Tell(NewsKind.Skirmish, $"The raiders of {Lower(NationName(a.Nation))} are {why ?? "beaten off at"} {townName}.", site);
                Defeated(g, a, war, day);
            }
            EndReliefs(g, a, site, victory);       // (3.11.0)
            Career?.AssaultEnded(g, a, site, victory);
            return;
        }
        if (victory)
        {
            string from = HolderNation(g, site) ?? a.Enemy;
            // (Task 7.2, review R1 I-2) keep_last_town also holds at the moment of victory: two sieges picked while the defender held two towns (its
            // enemy's own and one the player called, or a common cause's strike) could otherwise take both; the second is beaten but not held
            bool lastKept = from != a.Nation && LastTownKept(g, from);
            bool held = !lastKept && Capture(g, a, site);
            if (held) won++;                              // (review R1 I-1) the Wars page counts assaults that have taken a town
            takenOn[a.Town] = day;
            if (ByStrength(o)) nextAssaultDay[a.Nation] = day + Math.Max(Math.Max(0, facts.File.WarRules.CooldownDays), facts.File.WarRules.ConquestCooldownDays);
            ledger.Add((day, a.Town, from, held ? a.Nation : HolderNation(g, site) ?? "", true));
            lostInRow.Remove($"{war}|{a.Nation}");
            AddLoss(g, from, Math.Max(1, facts.File.Defence.GetValueOrDefault(a.Town, 2)) * facts.File.WarRules.DefencePerSquad * 0.5);
            AddLoss(g, a.Nation, OwnLoss(a, men * 0.25));
            chronicle.Tell(NewsKind.War, lastKept ? $"{NationName(a.Nation)} beat the garrison of {townName}, but {Lower(NationName(from))} hold on to their last town."
                : !held ? $"{NationName(a.Nation)} beat the garrison of {townName} but cannot hold it."
                : a.Retake ? $"{NationName(a.Nation)} have won back {townName}." : $"{NationName(a.Nation)} have taken {townName} by storm.", site);
            if (held) Cheer(g, "town_taken", a.Faction, site);       // (2.1.0) the victors cheer in the town
            Career?.AssaultEnded(g, a, site, true, held);
            if (a.Called && held) callsWon++;
        }
        else
        {
            lost++;
            AddLoss(g, a.Nation, OwnLoss(a, men * 0.5));
            chronicle.Tell(NewsKind.War, $"The assault of {NationName(a.Nation)} on {townName} {why ?? "fails"}.", site);
            Career?.AssaultEnded(g, a, site, false);
            Defeated(g, a, war, day);
        }
        EndSupports(g, a, site, victory);
        EndReliefs(g, a, site, victory);           // (3.11.0)
    }

    /// <summary>(2.1.0, Kenshi Races R6) Tells the gestures that something happened at a town (KuoRaces.Gestures.GestureEvents): the faction's
    /// people there play its clips. Nothing without the gestures (Kenshi Races not loaded) or in a check's fake world.</summary>
    static void Cheer(IWar g, string kind, string faction, int site)
    {
        if (g is not WorldGame wg || wg.Engine is not { } w) return;
        var at = g.SitePosition(site);
        KuoRaces.Gestures.GestureEvents.Post(w, kind, faction, at.X, at.Z, g.SiteRadius(site) / 10f);
    }

    /// <summary>
    /// One more setback in a row (a siege thrown back counts 1, a raid beaten off truce_raid_weight; kept in halves). (3.7.0, a player's report: "do you
    /// think it's weird that the HN could get the HNO to agree to a truce after messing up 3 small raids?") A side whose setbacks reach
    /// truce_after_defeats reconsiders the war: by strength it asks for a truce only when it is losing (weaker than its enemy, or war-weary), and the
    /// enemy refuses when it is much the stronger and not war-weary itself; a side that does not ask, or is refused, regroups instead (no attack on that
    /// enemy for regroup_days, then its next siege of them marches in force). Without strength deciding the war, 1.0's rule: it asks and the truce comes.
    /// </summary>
    internal void Defeated(IWar g, Assault a, int war, int day)
    {
        if (war < 0) return;
        var r = facts.File.WarRules;
        var o = options();
        string k = $"{war}|{a.Nation}";
        int points = a.Kind == OpKind.Raid ? Math.Max(0, (int)Math.Round(r.TruceRaidWeight * 2)) : 2;
        if (points == 0) return;
        lostInRow[k] = lostInRow.GetValueOrDefault(k) + points;
        int need = Math.Max(1, r.TruceAfterDefeats) * 2;
        if (lostInRow[k] < need || truceUntil.ContainsKey(war)) return;
        string beaten = SetbackWords(lostInRow[k]);
        lostInRow.Remove(k);
        string enemy = Other(facts.File.Wars[war], a.Nation);
        if (!ByStrength(o))
        {
            StartTruce(g, war, day, $"{beaten}, {NationName(a.Nation)} ask for a truce");
            return;
        }
        var (ask, why) = TruceAsk(g, a.Nation, enemy, o);
        if (!ask)
        {
            Regroup(g, war, a.Nation, enemy, day, $"{beaten}, {NationName(a.Nation)} pull back to regroup ({why})");
            return;
        }
        if (askedOn.TryGetValue(k, out int asked) && day - asked < Math.Max(0, r.TruceAskDays))
        {
            Regroup(g, war, a.Nation, enemy, day, $"{beaten}, {NationName(a.Nation)} pull back to regroup ({Lower(NationName(enemy))} refused them a truce on day {asked})");
            return;
        }
        var (refuse, refuseWhy) = TruceRefused(g, enemy, a.Nation, o);
        if (refuse)
        {
            askedOn[k] = day;
            Regroup(g, war, a.Nation, enemy, day, $"{beaten}, {NationName(a.Nation)} ask {Lower(NationName(enemy))} for a truce and are refused ({refuseWhy}): they pull back to regroup");
            return;
        }
        askedOn.Remove(k);
        StartTruce(g, war, day, $"{beaten}, {NationName(a.Nation)} ask for a truce ({why}) and {Lower(NationName(enemy))} agree");
    }

    /// <summary>(3.7.0) Whether a nation beaten often enough asks for a truce: only when it is losing the war, by strength or by its losses.</summary>
    internal (bool Ask, string Why) TruceAsk(IPolitics g, string nation, string enemy, Options o)
    {
        double ratio = Ratio(g, nation, enemy, o), weary = Weariness(g, nation);
        if (weary >= facts.File.WarRules.TruceWeariness) return (true, $"they have lost {weary:P0} of their men");
        if (ratio < 1) return (true, $"they are the weaker side, {ratio:0.##} to 1");
        return (false, $"they are still the stronger side, {ratio:0.##} to 1, and can afford their losses");
    }

    /// <summary>(3.7.0) Whether the nation asked refuses: it is truce_refuse_ratio times as strong as the asker and not war-weary itself.</summary>
    internal (bool Refuse, string Why) TruceRefused(IPolitics g, string nation, string asker, Options o)
    {
        double ratio = Ratio(g, nation, asker, o), weary = Weariness(g, nation);
        if (weary >= facts.File.WarRules.TruceWeariness) return (false, "");
        if (ratio >= facts.File.WarRules.TruceRefuseRatio) return (true, $"they are {ratio:0.##} times as strong and press their advantage");
        return (false, "");
    }

    /// <summary>(3.8.0, the balance pass) Whether a nation at war with the player's own power makes peace when the player asks (My Faction), and why. A
    /// nation the power took no town from makes peace; one it took <paramref name="townsTaken"/> from answers by the truce rule: it refuses while it is
    /// truce_refuse_ratio times as strong as the power and not war-weary itself (by strength; without strength deciding the war, 1.0's rule: it
    /// agrees). The player may still buy the peace (reparations) or hand the towns back.</summary>
    internal (bool Accept, string Why) PeaceAnswer(IWar g, string nation, int townsTaken)
    {
        var o = options();
        if (townsTaken <= 0) return (true, "you hold none of their towns");
        if (!ByStrength(o)) return (true, "they are weary of the war");
        var (refuse, why) = TruceRefused(g, nation, Career.PlayerPower, o);
        if (refuse) return (false, why);
        double weary = Weariness(g, nation);
        return (true, weary >= facts.File.WarRules.TruceWeariness ? $"they have lost {weary:P0} of their men" : "they would rather keep what they have left");
    }

    /// <summary>(3.8.0) For My Faction's "A rising power makes enemies": the nations at peace with the player's power that hold a town within realm
    /// rising_range of one of <paramref name="realm"/> (the power's towns), each with the power's strength as a share of theirs. Sorted by key.</summary>
    internal List<(string Nation, double Share)> RisingNeighbours(IWar g, IReadOnlyList<string> realm)
    {
        var list = new List<(string, double)>();
        if (realm.Count == 0) return list;
        var o = options();
        double r2 = facts.File.Realm.RisingRange * facts.File.Realm.RisingRange;
        var mine = realm.Select(chronicle.SiteOf).Where(s => s >= 0).Select(s => XZ(g.SitePosition(s))).ToList();
        double power = Strength(g, Career.PlayerPower, o);
        foreach (var n in facts.File.Nations.Select(n => n.Key).Where(k => k != Career.PlayerPower).Order(StringComparer.Ordinal))
        {
            if (AtWarNow(Career.PlayerPower, n) || !Risen(n)) continue;
            bool near = chronicle.Tracked.Any(s => HolderNation(g, s) == n && mine.Any(p => Vector2.DistanceSquared(p, XZ(g.SitePosition(s))) <= r2));
            if (near) list.Add((n, power / Math.Max(1, Strength(g, n, o))));
        }
        return list;
    }

    /// <summary>(3.7.0) A nation's recent losses as a share of the men its towns hold.</summary>
    internal double Weariness(IPolitics g, string nation) => LossOf(nation) / Math.Max(1, Men(g, nation));

    /// <summary>The opening words of the news when a side reconsiders the war (a siege thrown back counts 1, a raid beaten off truce_raid_weight).</summary>
    static string SetbackWords(int halves) => halves <= 2 ? "Beaten once" : $"After {halves / 2.0:0.#} failed attacks in a row (a raid beaten off counts half)";

    void StartTruce(IWar g, int war, int day, string why)
    {
        truceUntil[war] = day + Math.Max(1, facts.File.WarRules.TruceDays);
        var w = facts.File.Wars[war];
        foreach (var n in new[] { w.A, w.B })
        {
            regroupUntil.Remove($"{war}|{n}");
            regrouped.Remove($"{war}|{n}");
            lostInRow.Remove($"{war}|{n}");
        }
        SetWar(g, w, false);
        chronicle.Tell(NewsKind.War, $"{why}: {NationName(w.A)} and {NationName(w.B)} lay down their arms for {facts.File.WarRules.TruceDays} days.");
        TruceBreaksAlliances(g, war);
        TruceBreaksPacts(war);
    }

    void Regroup(IWar g, int war, string nation, string enemy, int day, string why)
    {
        var r = facts.File.WarRules;
        string k = $"{war}|{nation}";
        int days = Math.Max(0, r.RegroupDays);
        if (days > 0) regroupUntil[k] = day + days;
        if (r.RegroupArmy > 1) regrouped.Add(k);
        chronicle.Tell(NewsKind.War, days > 0
            ? $"{why}. They send no attack against {Lower(NationName(enemy))} until day {day + days + 1}" + (r.RegroupArmy > 1 ? ", and then march in force." : ".")
            : $"{why}.");
    }

    /// <summary>(3.7.0) The army of a siege after a regroup: regroup_army times the usual, up to regroup_army times the largest army.</summary>
    int InForceArmy(int army)
    {
        double m = Math.Max(1, facts.File.WarRules.RegroupArmy);
        if (army <= 0) return 0;
        return Math.Clamp((int)Math.Round(army * m), army, (int)Math.Round(Math.Max(Math.Max(1, S.ArmyMin), S.ArmyMax) * facts.GarrisonScale * m));
    }

    /// <summary>(3.25.0) A town with spoils (Rebirth) nobody storms while "Rebirth can be conquered" is off.</summary>
    bool NotStormed(string town, Options o) => !o.RebirthFalls && facts.File.Spoils.Any(s => s.Town == town);

    /// <summary>The town changes hands: the winner's marker dies, the others live; a town won back by its own nation gets every marker's life back.</summary>
    internal void SetTownConqueror(IWar g, string town, string? nation)
    {
        // (3.25.0) the captives of a town like Rebirth, once each time its own people lose it
        if (nation is not null && facts.File.Spoils.FirstOrDefault(s => s.Town == town) is { Men: > 0 } spoils && options().RebirthFalls
            && OwnNation(town) != nation && ConquestsOf(town) is { Count: > 0 } all && all.Any(c => c.Nation == nation) && all.All(c => g.Unique(c.Marker).State != 0))
        {
            recruits[nation] = recruits.GetValueOrDefault(nation) + spoils.Men;
            string news = spoils.Slavers.Contains(nation) && spoils.SlaverNews.Length > 0 ? spoils.SlaverNews : spoils.News;
            if (news.Length > 0) chronicle.Tell(NewsKind.War, string.Format(System.Globalization.CultureInfo.InvariantCulture, news, NationName(nation)), chronicle.SiteOf(town));
        }
        foreach (var c in ConquestsOf(town))
        {
            bool dead = c.Nation == nation;
            if ((g.Unique(c.Marker).State == 0) != dead) g.SetMarker(c.Marker, dead);
        }
    }

    /// <summary>(KUO Standalone, Task 5.1) A won siege: the town changes hands (<see cref="SetTownConqueror"/>), and returns whether the table now gives
    /// it to the winner. A leader's fall can give a town to an enemy with no marker dead: reviving the markers then changes nothing, so the winner's own
    /// row ("held again") takes it. With no such row the town is beaten but not held (the chronicle says so; the ledger records who holds it).</summary>
    bool Capture(IWar g, Assault a, int site)
    {
        SetTownConqueror(g, a.Town, a.Retake ? null : a.Nation);
        if (HolderNation(g, site) == a.Nation) return true;
        if (ConquestsOf(a.Town).FirstOrDefault(c => c.Nation == a.Nation) is not { } own) return false;
        g.SetMarker(own.Marker, dead: true);
        return HolderNation(g, site) == a.Nation;
    }

    /// <summary>(KUO Standalone, Task 5.1) Whether a won siege can give a town back to its own nation: through a row of its own ("held again"), or by
    /// ending a conquest (one of the town's markers is dead). A town its table gave away when a leader fell, with no such row, cannot be won back, so
    /// the nation does not march on it (the false "won back" news, then a town that never changed hands). (3.22.0) Ending the conquest must really give
    /// it to them: with their ruler of the town gone its table hands it to someone else (Stack to the Shek without Seta), so it was offered, then refused.</summary>
    bool CanRetake(IWar g, string town, string nation)
    {
        var rows = ConquestsOf(town);
        if (rows.Any(c => c.Nation == nation)) return true;
        if (!rows.Any(c => g.Unique(c.Marker).State == 0) || chronicle.SiteOf(town) is not (>= 0 and var site)) return false;
        return HolderNation(g, site, g.SiteFreed(site, rows.Select(c => c.Marker).ToHashSet(StringComparer.Ordinal))) == nation;
    }

    /// <summary>(3.22.0, "both stack and bad teeth have been retaken by HN") Once a day: a town its table gave to another nation because its leader fell is
    /// held in strength for the days a stormed town is (<c>conquest_cooldown_days</c>). It had no such days, so its old nation, still strong, was often
    /// before it the next morning. Not for a town taken by a conquest (those have them already) or by the player's power.</summary>
    void FallenHeld(IWar g, int day, Options o)
    {
        if (!ByStrength(o)) return;
        foreach (int s in chronicle.ChangedToday)
            if (chronicle.Town(s) is { } t && HolderNation(g, s) is { } h && h != OwnNation(t.Town) && h != Career.PlayerPower
                && !ConquestsOf(t.Town).Any(c => g.Unique(c.Marker).State == 0)) takenOn[t.Town] = day;
    }

    /// <summary>(KUO Standalone, Task 5.1) Once a day: a nation's own "held again" row ends as soon as the table would give it the town anyway (its
    /// leader is back), so the town is restored and a later fall counts again. (Step 4b) A claimant's row (<see cref="ConquestFact.Again"/>) ends the
    /// same way once its claim gives it the town; while the claim does not, the claimant keeps the town by conquest, until its head is gone
    /// (<see cref="Abandon"/>). Nothing for a conquest row of another nation, so nothing at all in a game with no such rows.</summary>
    void EndHeldAgain(IWar g)
    {
        foreach (var c in facts.File.Conquests)
        {
            if (!(OwnNation(c.Town) == c.Nation || c.Again) || g.Unique(c.Marker).State != 0) continue;
            int site = chronicle.SiteOf(c.Town);
            if (site < 0) continue;
            g.SetMarker(c.Marker, dead: false);
            if (HolderNation(g, site) != c.Nation) g.SetMarker(c.Marker, dead: true);
        }
    }

    // ---------------------------------------------------------------- what the player sees

    static string OperationLabel(OpKind kind) => kind switch
    {
        OpKind.Raid => "Raiders",
        OpKind.Support => "Reinforcements",
        OpKind.Relief => "Relief column",
        _ => "Army",
    };

    static string PostureWords(Posture p) => p switch
    {
        Posture.Offensive => "strong enough to storm towns",
        Posture.Raiding => "raids and ambushes; storms only a weakly held town",
        _ => "too few to storm a town: ambushes and raids",
    };

    internal IReadOnlyList<string> Lines(IPolitics g)
    {
        var o = options();
        var list = new List<string>();
        if (assaults.Count > 0 || musters.Count > 0)
        {
            list.Add("Active attacks");
            MusterLines(list);       // (3.10.0) armies gathering at a muster town come first: they have not marched yet
            foreach (var a in assaults.OrderBy(a => a.AtTarget >= 0))
            {
                string target = facts.TownsByRecord.GetValueOrDefault(a.Town)?.Name ?? a.Town;
                string status = a.AtTarget < 0 ? "en route to" : "at";
                list.Add($"{OperationLabel(a.Kind)} {status} {target}: {NationName(a.Nation)} (since day {a.StartDay})");
            }
        }
        for (int i = 0; i < facts.File.Wars.Count; i++)
        {
            var w = facts.File.Wars[i];
            if (!WarDeclared(w) || Waits(i)) continue;      // (Task 5.3) a war that waits has no line
            list.Add(truceUntil.TryGetValue(i, out int until)
                ? $"{NationName(w.A)} and {NationName(w.B)}: truce until day {until}"
                : $"{NationName(w.A)} and {NationName(w.B)}: at war");
            if (!ByStrength(o) || truceUntil.ContainsKey(i)) continue;
            foreach (var n in new[] { w.A, w.B })
            {
                list.Add($"  {NationName(n)}: strength {Strength(g, n, o):0}{StrengthNote(g, n, Other(w, n), o)}, {PostureWords(PostureOf(g, n, Other(w, n), o))}");
                // (3.7.0) a nation regrouping, and how close a side is to reconsidering the war
                if (regroupUntil.TryGetValue($"{i}|{n}", out int rg) && rg >= chronicle.Day)
                    list.Add($"    regrouping until day {rg + 1}{(regrouped.Contains($"{i}|{n}") ? ", then marching in force" : "")}");
                else if (regrouped.Contains($"{i}|{n}"))
                    list.Add("    regrouped: its next siege of them marches in force");
                int halves = lostInRow.GetValueOrDefault($"{i}|{n}");
                if (halves > 0)
                    list.Add($"    {halves / 2.0:0.#} of {Math.Max(1, facts.File.WarRules.TruceAfterDefeats)} failed attacks before it reconsiders the war");
            }
        }
        HandLines(g, o, list);
        AidLines(list);
        FightLines(list);
        ComebackLines(o, list);  // (3.18.0)
        LongGameLines(g, o, list);  // (3.20.0)
        SortieLines(list);       // (3.10.0) the ambushes the player laid
        if (o.Skirmishes && Skirmishes > 0)
            list.Add($"Skirmishes: {ambushes} {(ambushes == 1 ? "ambush" : "ambushes")} struck, {ambushesFailed} failed; {raidsWon} {(raidsWon == 1 ? "raid" : "raids")} " +
                     $"plundered, {raidsLost} beaten off; {battles} {(battles == 1 ? "battle" : "battles")} in the field");
        foreach (var nf in facts.File.Neutrals)
        {
            var towns = new List<string>();
            foreach (int s in chronicle.Tracked)
            {
                var h = chronicle.HoldingNow(g, s);
                if (h.Condition != "ruined" && h.Faction is { } f && nf.Factions.Contains(f) && chronicle.Town(s) is { } t) towns.Add(t.Name);
            }
            if (towns.Count == 0) continue;
            string names = towns.Count <= 4 ? string.Join(", ", towns) : $"{string.Join(", ", towns.Take(4))} and {towns.Count - 4} more";
            string use = o.NeutralStaging ? "Armies on peaceful terms with the owners can gather there." : "KUO armies keep their staging out of these towns.";
            list.Add($"Neutral ground: {names} ({nf.Name}). {use}");
        }
        return list;
    }

    // ---------------------------------------------------------------- hash, save

    internal void Hash(ref StateHasher h)
    {
        h.Add(declared);
        h.Add(won);
        h.Add(lost);
        h.Add(assaults.Count);
        foreach (var a in assaults)
        {
            h.Add(Rng.StableHash(a.Nation)); h.Add(Rng.StableHash(a.Faction)); h.Add(a.Id); h.Add(Rng.StableHash(a.Town)); h.Add(a.StartDay);
            h.Add(a.StartHours); h.Add(a.AtTarget); h.Add(a.PlayerSaw); h.Add(a.Retake);
            h.Add((int)a.Kind); h.Add(a.Forces); h.Add(Rng.StableHash(a.Staging)); h.Add(a.Met); h.Add(a.Shaken);
        }
        foreach (var (n, d) in nextAssaultDay) { h.Add(Rng.StableHash(n)); h.Add(d); }
        foreach (var (w, d) in truceUntil) { h.Add(w); h.Add(d); }
        foreach (var (k, d) in lostInRow) { h.Add(Rng.StableHash(k)); h.Add(d); }
        foreach (var (k, d) in regroupUntil) { h.Add(Rng.StableHash(k)); h.Add(d); }
        foreach (var k in regrouped) h.Add(Rng.StableHash(k));
        foreach (var (k, d) in askedOn) { h.Add(Rng.StableHash(k)); h.Add(d); }
        foreach (var (k, d) in takenOn) { h.Add(Rng.StableHash(k)); h.Add(d); }
        h.Add(ledger.Count);
        foreach (var (n, v) in losses) { h.Add(Rng.StableHash(n)); h.Add(v); }
        foreach (var (t, p) in pressure) { h.Add(Rng.StableHash(t)); h.Add(p.Points); h.Add(p.Day); }
        foreach (var (t, d) in plundered) { h.Add(Rng.StableHash(t)); h.Add(d); }
        h.Add(raidsWon); h.Add(raidsLost); h.Add(ambushes); h.Add(ambushesFailed); h.Add(battles); h.Add(strays);
        HandHash(ref h);
        FightHash(ref h);
        AidHash(ref h);
        if (FieldOrdersSaved)
        {
            MusterHash(ref h);       // (3.10.0) only with a [muster] or [sortie] in the facts: without, the hash KUO 3.9.1 gives
            SortieHash(ref h);
        }
        if (reports.Count > 0)
        {
            h.Add(reports.Count);
            foreach (var (key, value) in reports) { h.Add(Rng.StableHash(key)); h.Add(value); }
        }
        if (HasWaiting)
        {
            // (Task 5.3) only with a waiting war in the facts: the normal KUO's hash stays as it was
            h.Add(brokenOut.Count);
            foreach (int i in brokenOut) h.Add(i);
        }
        ComebackHash(ref h);         // (3.18.0) nothing without a fallen nation or a shield
        FriendsHash(ref h);          // (3.23.0) nothing before the first request
    }

    internal void Write(BinaryWriter w)
    {
        // (3.10.0) version 7 only with musters or ambushes in the facts (the normal KUO's); without (KUO Standalone's), byte for byte version 6
        // (3.18.0) version 10 only with a nation that waits for a way back, or a shielded town; it always has version 9's block and its flag
        bool comeback = ComebackSaved;
        bool added = facts.File.Wars.Any(x => x.Added);     // (3.20.0) version 11: version 10, its wars numbered with the ones 3.20.0 added
        bool friends = FriendsSaved;                         // (3.23.0) version 12: a request to stand with a friend was made; it has every block before it
        // (3.24.0) version 13: version 12, its wars numbered with the ones 3.24.0 added
        bool later = facts.File.Wars.Any(x => x.Later);
        if (later) friends = true;
        if (added || friends) comeback = true;
        w.Write(later ? SaveVersion : friends ? 12 : added ? 11 : comeback ? 10 : reports.Count > 0 ? 9 : FieldOrdersSaved ? 8 : 6);
        w.Write(declared);
        w.Write(won);
        w.Write(lost);
        w.Write(assaults.Count);
        foreach (var a in assaults)
        {
            w.Write(a.Nation); w.Write(a.Faction); w.Write(a.Campaign); w.Write(a.Id); w.Write(a.Town); w.Write(a.Enemy); w.Write(a.StartDay);
            w.Write(a.StartHours); w.Write(a.AtTarget); w.Write(a.PlayerSaw); w.Write(a.Retake);
            w.Write((byte)a.Kind); w.Write(a.Forces); w.Write(a.Staging); w.Write(a.Met); w.Write(a.Shaken);
        }
        w.Write(nextAssaultDay.Count);
        foreach (var (n, d) in nextAssaultDay) { w.Write(n); w.Write(d); }
        w.Write(truceUntil.Count);
        foreach (var (k, d) in truceUntil) { w.Write(k); w.Write(d); }
        w.Write(lostInRow.Count);
        foreach (var (k, d) in lostInRow) { w.Write(k); w.Write(d); }
        w.Write(takenOn.Count);
        foreach (var (k, d) in takenOn) { w.Write(k); w.Write(d); }
        w.Write(ledger.Count);
        foreach (var e in ledger) { w.Write(e.Day); w.Write(e.Town); w.Write(e.From); w.Write(e.To); w.Write(e.Assault); }
        // version 2
        w.Write(losses.Count);
        foreach (var (n, v) in losses) { w.Write(n); w.Write(v); }
        w.Write(pressure.Count);
        foreach (var (t, p) in pressure) { w.Write(t); w.Write(p.Points); w.Write(p.Day); }
        w.Write(plundered.Count);
        foreach (var (t, d) in plundered) { w.Write(t); w.Write(d); }
        w.Write(raidsWon); w.Write(raidsLost); w.Write(ambushes); w.Write(ambushesFailed); w.Write(battles); w.Write(strays);
        // version 3
        HandWrite(w);
        // version 4
        FightWrite(w);
        // version 5 (3.7.0): regroups and refused truces
        w.Write(regroupUntil.Count);
        foreach (var (k, d) in regroupUntil) { w.Write(k); w.Write(d); }
        w.Write(regrouped.Count);
        foreach (var k in regrouped) w.Write(k);
        w.Write(askedOn.Count);
        foreach (var (k, d) in askedOn) { w.Write(k); w.Write(d); }
        // version 6 (3.9.0): common causes
        AidWrite(w);
        if (comeback || reports.Count > 0) { WriteReports(w); w.Write(FieldOrdersSaved); }
        // version 7 (3.10.0): musters and the ambushes the player lays
        if (FieldOrdersSaved)
        {
            MusterWrite(w);
            SortieWrite(w);
            MusterCauseWrite(w);     // version 8 (3.10.5): the cause a mustered second front answers
        }
        if (comeback) ComebackWrite(w);     // version 10 (3.18.0)
        if (friends) FriendsWrite(w, added);        // version 12 (3.23.0)
        // (KUO Standalone, Task 5.3) the waiting wars that broke out, only when the facts have a waiting war (a game without one writes the bytes it
        // always did). Keep it last, after every versioned part (a later version's data goes before it): it is found by its magic, not a version.
        if (HasWaiting)
        {
            w.Write(BrokenOutMagic);
            w.Write(BrokenOutVersion);
            w.Write(brokenOut.Count);
            foreach (int i in brokenOut) w.Write(i);
        }
    }

    const int BrokenOutMagic = 0x4B57574B;      // "KWWK": no version or count of the wars or career blocks is this large
    const int BrokenOutVersion = 1;

    /// <summary>(KUO Standalone, Task 5.3) The block of the broken-out waiting wars, if the save has one. On a stream that can seek, the next int is
    /// looked at and put back when it is not the block's magic (a save made with no waiting war: the career's block follows); on one that cannot, the
    /// block is read exactly when the facts have a waiting war. So a save still loads when the facts later gain or lose waiting wars. War indexes the
    /// facts do not have, or whose war does not wait, are left out. A note when the block cannot be read (the career after it starts afresh).</summary>
    string? ReadBrokenOut(BinaryReader r)
    {
        brokenOut.Clear();
        var s = r.BaseStream;
        if (s.CanSeek)
        {
            if (s.Length - s.Position < 4) return null;
            long at = s.Position;
            if (r.ReadInt32() != BrokenOutMagic) { s.Position = at; return null; }
        }
        else if (!HasWaiting) return null;
        else if (r.ReadInt32() != BrokenOutMagic) return "saved wars have no block of the waiting wars these facts expect: the career after them starts afresh";
        int v = r.ReadInt32();
        if (v != BrokenOutVersion) return $"saved waiting wars version {v} is not {BrokenOutVersion}: the career after them starts afresh";
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            int i = r.ReadInt32();
            if (i >= 0 && i < facts.File.Wars.Count && facts.File.Wars[i].Waiting) brokenOut.Add(i);
        }
        return null;
    }

    /// <summary>A saved wars block: version 10 (3.18.0: the fallen nations' clocks and shields), version 9 (scouts' reports), version 8 (3.10.5: the cause a mustered second front answers), version 7 (3.10.0: musters, the player's ambushes), version 6 (3.9.0: common causes), version 5 (3.7.0: regroups, refused truces), version 4, 1.2.0's version 3 (the player's fight starts empty), 1.1.0's version 2 (the player's hand starts
    /// empty too) or 1.0.2's version 1 (its operations are sieges; the strength state starts empty too).</summary>
    internal string? Read(BinaryReader r)
    {
        int v = r.ReadInt32();
        bool before = v < 11, beforeLater = v < 13;
        if (v is < 1 or > SaveVersion) return $"saved wars version {v} is not {SaveVersion}: the wars start afresh";
        declared = r.ReadBoolean();
        won = r.ReadInt32();
        lost = r.ReadInt32();
        assaults.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var a = new Assault
            {
                Nation = r.ReadString(), Faction = r.ReadString(), Campaign = r.ReadString(), Id = r.ReadInt32(), Town = r.ReadString(), Enemy = r.ReadString(),
                StartDay = r.ReadInt32(), StartHours = r.ReadDouble(), AtTarget = r.ReadDouble(), PlayerSaw = r.ReadBoolean(), Retake = r.ReadBoolean(),
            };
            if (v >= 2)
            {
                a.Kind = (OpKind)r.ReadByte(); a.Forces = r.ReadInt32(); a.Staging = r.ReadString(); a.Met = r.ReadBoolean(); a.Shaken = r.ReadBoolean();
            }
            assaults.Add(a);
        }
        nextAssaultDay.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) nextAssaultDay[r.ReadString()] = r.ReadInt32();
        truceUntil.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) truceUntil[r.ReadInt32()] = r.ReadInt32();
        lostInRow.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) lostInRow[r.ReadString()] = r.ReadInt32();
        takenOn.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) takenOn[r.ReadString()] = r.ReadInt32();
        ledger.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) ledger.Add((r.ReadInt32(), r.ReadString(), r.ReadString(), r.ReadString(), r.ReadBoolean()));
        losses.Clear(); pressure.Clear(); plundered.Clear();
        raidsWon = raidsLost = ambushes = ambushesFailed = battles = strays = 0;
        if (v >= 2)
        {
            for (int n = r.ReadInt32(); n > 0; n--) losses[r.ReadString()] = r.ReadDouble();
            for (int n = r.ReadInt32(); n > 0; n--) pressure[r.ReadString()] = (r.ReadInt32(), r.ReadInt32());
            for (int n = r.ReadInt32(); n > 0; n--) plundered[r.ReadString()] = r.ReadInt32();
            raidsWon = r.ReadInt32(); raidsLost = r.ReadInt32(); ambushes = r.ReadInt32(); ambushesFailed = r.ReadInt32(); battles = r.ReadInt32();
            strays = r.ReadInt32();
        }
        HandRead(r, v);
        FightRead(r, v);
        regroupUntil.Clear(); regrouped.Clear(); askedOn.Clear();
        if (v >= 5)
        {
            for (int n = r.ReadInt32(); n > 0; n--) regroupUntil[r.ReadString()] = r.ReadInt32();
            for (int n = r.ReadInt32(); n > 0; n--) regrouped.Add(r.ReadString());
            for (int n = r.ReadInt32(); n > 0; n--) askedOn[r.ReadString()] = r.ReadInt32();
        }
        AidRead(r, v);
        ReadReports(r, v);
        bool legacyOrders = v < 9, comeback = v >= 10, friends = v >= 12;
        if (!legacyOrders && !r.ReadBoolean()) v = 6;
        MusterRead(r, v);        // (3.10.0) version 7; older blocks start them empty
        SortieRead(r, v);
        MusterCauseRead(r, v);   // (3.10.5) version 8
        ComebackRead(r, comeback);   // (3.18.0) version 10; older blocks start the clocks at the first day after the load
        if (FriendsRead(r, friends) is { } numbered) before = !numbered;     // (3.23.0) version 12 says whether its wars have 3.20.0's numbers
        if (legacyOrders)
        {
            // Pre-intelligence saves already gave the troops these destinations.
            foreach (var order in musters) RememberOrder(order.Nation, order.Town);
            if (sortie is { } mission) RememberOrder(mission.Nation, mission.Town);
        }
        if (before) MoveOldWars(x => x.Added);          // (3.20.0) in this order: the first are numbered before the second
        if (beforeLater) MoveOldWars(x => x.Later);     // (3.24.0)
        if (ReadBrokenOut(r) is { } waiting) return waiting;      // (Task 5.3) after every versioned part
        // The engine does not save a campaign's phase timer: an assault at the walls lays its siege again from the load.
        foreach (var a in assaults) { a.AtTarget = -1; a.LastLook = -1; }
        return null;
    }
}

/// <summary>
/// Holds the engine's own phase 1 decision (<c>PopulationSystem.UpdateAssault</c>: an unseen assault wins after 4 hours with no effect on the world) for
/// the war assaults, so <see cref="Warfare.Watch"/> decides them. Every other campaign is the game's as before. The ids come from the facts (immutable).
/// </summary>
static class WarHold
{
    internal static volatile IReadOnlySet<string> Campaigns = new HashSet<string>();
    internal static volatile bool On = true;
    internal static bool Holds(string campaignId) => On && Campaigns.Contains(campaignId);
}
