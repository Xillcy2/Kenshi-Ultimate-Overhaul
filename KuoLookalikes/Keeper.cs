using Meitou.Data;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Dialogue;

namespace KuoLookalikes;

/// <summary>
/// Who is protected, decided once a tick in the serial step: every living character whose record is a Lookalike and who has never been in the
/// player's faction. Ever-recruited Lookalikes are remembered in the save (dismissing one does not make them immortal again).
/// </summary>
public sealed class Keeper : ITickSystem, IModSaveData
{
    internal static volatile Keeper? Current;
    /// <summary>How long a held-back Lookalike stays down at least (the coma rule keeps them down longer while vital parts heal).</summary>
    internal const float KnockoutSeconds = 120f;
    /// <summary>The bool field the overhaul writes on its Lookalikes' CHARACTER records (Phase 6b, kuo/lookalikes.py).</summary>
    internal const string Marker = "kuo lookalike";
    /// <summary>(3.9.0) How long after your people's last blow a Lookalike who falls out cold counts as beaten by you, in game hours (the engine's
    /// 11/1200 game hours a second: about 5.5 minutes of game time), so one who drops from bleeding after the fight counts too.</summary>
    internal const double BeatenHours = 3.0;

    readonly HashSet<string> lookalikes;
    readonly HashSet<string> recruited = new(StringComparer.Ordinal);
    readonly ModContext? context;
    volatile HashSet<MedicalState> protectedSet = new(ReferenceEqualityComparer.Instance);
    long caught, logged;
    int living;
    // (3.9.0) the last blow that landed on each Lookalike (Beaten.cs), booked in the serial step; not saved: a save in the minutes between a blow and
    // the knockout forgets it, and the next beating counts again
    readonly object gate = new();
    List<(CharacterId Victim, CharacterId By, bool Player, double Hours)> pending = [];
    readonly Dictionary<CharacterId, (CharacterId By, bool Player, double Hours)> lastBlow = [];
    long beaten;

    public Keeper(GameDatabase db, ModContext? context)
    {
        this.context = context;
        lookalikes = db.OfType(Rec.Character).Where(r => r.GetBool(Marker)).Select(r => r.StringId).ToHashSet(StringComparer.Ordinal);
        context?.Log($"{lookalikes.Count} Lookalikes in this game's data");
    }

    internal bool Protects(MedicalState m) => protectedSet.Contains(m);

    internal void Caught() => Interlocked.Increment(ref caught);

    internal bool IsLookalike(string recordId) => lookalikes.Contains(recordId);

    /// <summary>(3.9.0) A blow that landed on a Lookalike (from the combat step: queued, booked in <see cref="Inputs"/>).</summary>
    internal void Hit(CharacterId victim, CharacterId by, bool player, double hours)
    {
        lock (gate)
        {
            if (pending.Count < 4096) pending.Add((victim, by, player, hours));
        }
    }

    /// <summary>(3.9.0) The blows since the last tick, in the order they landed; then every Lookalike out cold whose last blow was one of the player's
    /// people's (within <see cref="BeatenHours"/>) is remembered as beaten by the player: his squad's "defeated my squad" memory (tag 7, the one the
    /// join line asks for), as the engine writes it after a whole-squad beating.</summary>
    void BookBeatings(World world)
    {
        List<(CharacterId Victim, CharacterId By, bool Player, double Hours)> blows;
        lock (gate)
        {
            blows = pending;
            pending = [];
        }
        foreach (var b in blows) lastBlow[b.Victim] = (b.By, b.Player, b.Hours);
        if (lastBlow.Count == 0) return;
        var table = world.Characters;
        var memory = world.SystemOf<DialogueSystem>()?.Memory;
        List<CharacterId>? done = null;
        foreach (var (victim, last) in lastBlow.OrderBy(x => x.Key.Slot).ThenBy(x => x.Key.Generation))
        {
            bool drop = !last.Player || world.GameHours - last.Hours > BeatenHours;
            if (!table.TryResolveNext(victim, out int slot) || table.Cold(slot) is not { } v || v.Medical is not { } m || m.Dead
                || world.Player.Includes(v) || recruited.Contains(v.RecordId))
                drop = true;
            else if (!drop && m.Unconscious && memory is not null && table.TryResolveNext(last.By, out int bs) && world.Player.Includes(table.Cold(bs)))
            {
                bool had = (memory.Find(world, v.SquadId, last.By)?.Long >> MemoryTag.DefeatedMySquad & 1) == 1;
                memory.Remember(world, v.SquadId, last.By, MemoryTag.DefeatedMySquad);
                if (!had)
                {
                    beaten++;
                    context?.Log($"{v.Name} was beaten by your people and will hear you out now");
                }
                drop = true;
            }
            if (drop) (done ??= []).Add(victim);
        }
        if (done is not null) foreach (var d in done) lastBlow.Remove(d);
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (!ReferenceEquals(Current, this)) Current = this;
        long c = Interlocked.Read(ref caught);    // counted in the parallel body step, logged here (serial)
        if (c != logged)
        {
            context?.Log($"{c - logged} Lookalike death(s) turned into a knockout (this session {c})");
            logged = c;
        }
        try
        {
            BookBeatings(world);
        }
        catch (Exception e)
        {
            context?.LogError($"tick {world.Tick}: could not book a beating: {e.Message}");
            lastBlow.Clear();
        }
        try
        {
            var set = new HashSet<MedicalState>(ReferenceEqualityComparer.Instance);
            var table = world.Characters;
            int n = 0;
            for (int slot = 0; slot < table.HighWater; slot++)
            {
                if (!table.Next[slot].Alive || table.Cold(slot) is not { } cold || !lookalikes.Contains(cold.RecordId)) continue;
                if (cold.IsPlayer || cold.Faction == world.Player.Faction)
                {
                    recruited.Add(cold.RecordId);
                    continue;
                }
                if (recruited.Contains(cold.RecordId) || cold.Medical is not { Dead: false } m) continue;
                set.Add(m);
                n++;
            }
            protectedSet = set;
            living = n;
        }
        catch (Exception e)
        {
            context?.LogError($"tick {world.Tick}: {e.Message}; nobody protected this tick");
            protectedSet = new HashSet<MedicalState>(ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>
    /// Back from death's door, in place: every vital part above the point the death checks test (flesh - stun under -max HP), vital parts and stumps
    /// treated (fully bandaged damage does not degenerate), bleeding stopped, blood and hunger off their floors. The game's own coma rule then keeps
    /// them down until their vital parts heal back over the knockout point.
    /// </summary>
    internal static void Clamp(MedicalState m)
    {
        foreach (var p in m.Parts)
        {
            if (p.IsVital && p.Flesh - p.Stun < -0.9f * p.MaxHp) p.Flesh = p.Stun - 0.9f * p.MaxHp;
            if (p.IsVital || p.Limb == LimbState.Stump) p.Bandage = MathF.Max(p.Bandage, p.MaxHp - p.Flesh);
        }
        if (m.Wounds is List<float> w) w.Clear();
        if (m.Blood < 1) m.Blood = 1;
        if (m.Hunger < 1.5f) m.Hunger = 1.5f;
    }

    internal string Status() =>
        $"Kuo Lookalikes: {lookalikes.Count} in the data, {living} alive and protected now, {recruited.Count} ever recruited (mortal), " +
        $"{Interlocked.Read(ref caught)} deaths turned into knockouts this session, {beaten} beaten by your people this session " +
        $"(blows seen: {(BlowHook.Installed ? "yes" : "no")})";

    /// <summary>Version 1: the record ids of every Lookalike ever in the player's faction.</summary>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(1);
        w.Write(recruited.Count);
        foreach (var id in recruited.Order(StringComparer.Ordinal)) w.Write(id);
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int version = r.ReadInt32();
        if (version != 1)
        {
            context?.LogError($"save data version {version} is newer than this Kuo Lookalikes: nobody counts as recruited");
            return;
        }
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) recruited.Add(r.ReadString());
    }
}
