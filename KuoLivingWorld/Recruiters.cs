using Meitou.Simulation.Movement;
using Meitou.Simulation.Factions;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace KuoLivingWorld;

public sealed record CallRecruiterCommand(bool Cancel) : SimCommand;

sealed record RecruiterDefinition(string Name, string Character, string Squad, string Faction, string[] Circuit);
sealed record RecruiterRoster(RecruiterDefinition[] Recruiters, string[] Nations);

sealed class Recruiters(PopulationData data, RecruiterRoster roster)
{
    internal const string FileName = "kuo-recruiters.json";
    const int Eligible = 8420, Quote = 8421, Confirm = 8422;
    const float Arrival = 160, MaxTravelSeconds = 168, LocalDispatchRadius = 4000;
    const float StandInSpeed = 25, LoadedSpeedEstimate = 65;
    const double AppointmentHours = 2;
    static readonly ConditionalWeakTable<MedicalState, object> Protected = new();
    static readonly object ProtectionMarker = new();
    static HashSet<string> protectedRecords = [];
    internal static volatile CharacterId[] VisibleHandles = [];
    readonly List<CharacterId> loadedRecruiters = new(3);

    internal sealed record Candidate(string Squad, Vector3 Start, Vector3 Destination, string Place, int Priority, Vector3? CallerStart = null, float Speed = StandInSpeed);
    internal sealed record Route(Candidate Candidate, float EstimatedSeconds);
    sealed record Appointment(string Squad, ulong Caller, Vector3 Destination, string Place, bool Rally, double Expires, bool Arrived);
    Task<Route?>? search;
    ulong searchingFor;
    bool redirecting;
    bool restored;
    Appointment? appointment;
    readonly Dictionary<string, Vector2> savedPositions = new(StringComparer.Ordinal);
    /// <summary>The town each recruiter walks to (its site index), kept here and saved: the engine clears a loaded platoon's Target every few ticks
    /// (its package has no mission town), and reading the round back from it sent her to the second stop whenever the player was near.</summary>
    readonly Dictionary<string, int> headings = new(StringComparer.Ordinal);
    double nextPatrol;
    double nextRedirect;
    (CharacterId Speaker, CharacterId Target, EnlistmentOffer Offer)? pendingOffer;
    internal string Status => appointment is { Arrived: true } arrived ? $"{Name(arrived.Squad)} is waiting at {arrived.Place}."
        : appointment is { } enRoute ? $"{Name(enRoute.Squad)} is coming to {enRoute.Place}."
        : search is not null ? "Checking routes…" : "";

    internal static RecruiterRoster? Register(ModContext context, Facts facts)
    {
        string path = Path.Combine(context.Folder, FileName);
        if (!File.Exists(path)) return null;
        try
        {
            var roster = JsonSerializer.Deserialize<RecruiterRoster>(File.ReadAllText(path))
                ?? throw new InvalidDataException("empty roster");
            if (roster.Recruiters.Length != 3 || roster.Recruiters.Select(r => r.Squad).Distinct().Count() != 3 ||
                roster.Recruiters.Select(r => r.Character).Distinct().Count() != 3 ||
                roster.Nations.Distinct().Count() != roster.Nations.Length ||
                roster.Nations.Any(n => !facts.NationsByKey.ContainsKey(n)) ||
                roster.Recruiters.Any(r => r.Circuit.Length < 2 ||
                    r.Circuit.Append(r.Character).Append(r.Squad).Append(r.Faction).Any(id => context.Data.Find(id) is null)))
                throw new InvalidDataException("invalid roster records");

            foreach (string method in new[] { "ApplyHit", "ApplyKo", "Tick", "Die", "BeingEaten", "TakeBlood" })
            {
                var targets = AccessTools.GetDeclaredMethods(typeof(MedicalState)).Where(m => m.Name == method).ToArray();
                if (targets.Length == 0 && method is not ("BeingEaten" or "TakeBlood"))
                    throw new MissingMethodException(typeof(MedicalState).FullName, method);
                foreach (var target in targets)
                    context.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(Recruiters), nameof(AllowMedical)));
            }

            // 0.23.1 has Kept(Platoon) and Kept(World, Platoon): bind the one-platoon test by its signature (the other calls it); by name
            // alone the lookup is ambiguous and threw, which turned the whole Army Recruiters part off (found 2026-11-25, KUO 1.6.0).
            var kept = AccessTools.Method(typeof(PopulationSystem), "Kept", [typeof(Platoon)]);
            if (kept is not null)
                context.Harmony.Patch(kept, postfix: new HarmonyMethod(typeof(Recruiters), nameof(KeepRecruiter)));
            var finish = AccessTools.Method(typeof(PopulationSystem), "FinishRoamer");
            if (finish is not null)
                context.Harmony.Patch(finish, postfix: new HarmonyMethod(typeof(Recruiters), nameof(ProtectLoaded)));
            PatchBlock("Meitou.Simulation.Carrying.CarrySystem", "CanBeKidnapped", nameof(BlockKidnap));
            PatchBlock("Meitou.Simulation.Carrying.CarrySystem", "Liftable", nameof(BlockLift));
            PatchBlock("Meitou.Simulation.Carrying.CarrySystem", "CanBeKnockedOut", nameof(BlockCapture));
            PatchBlock("Meitou.Simulation.Carrying.CarrySystem", "CanBeLooted", nameof(BlockCapture));
            PatchBlock("Meitou.Simulation.Kidnap.CaptiveSystem", "CanCapture", nameof(BlockCapture));
            // (3.3.0) nobody fights a recruiter and a recruiter fights nobody: the engine's own filters (RecruiterPeace)
            context.AddSystem("kuo recruiters' peace", _ => new RecruiterPeace(), SystemAnchor.Before(StandardParts.Population));
            protectedRecords = roster.Recruiters.Select(r => r.Character).ToHashSet(StringComparer.Ordinal);
            context.AddDialogueCondition(Eligible, check =>
                PoliticsSystem.Current?.RecruiterEligible(check.World, check.Speaker, check.Condition.Value) == true);
            context.AddDialogueEffect(Quote, act => PoliticsSystem.Current?.RecruiterQuote(act, confirm: false));
            context.AddDialogueEffect(Confirm, act => PoliticsSystem.Current?.RecruiterQuote(act, confirm: true));
            RecruiterLabels.Install(context);
            return roster;

            void PatchBlock(string type, string method, string patch)
            {
                if (AccessTools.TypeByName(type) is { } t && AccessTools.Method(t, method) is { } target)
                    context.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(Recruiters), patch));
            }
        }
        catch (Exception e)
        {
            context.LogError($"Army recruiters unavailable: {e.GetBaseException().Message}");
            return null;
        }
    }

    static bool IsProtected(CharacterCold? c) => c is { IsPlayer: false } && protectedRecords.Contains(c.RecordId);
    static bool BlockKidnap(CharacterTable __0, int __1) => !IsProtected(__0.Cold(__1));
    static bool BlockLift(World __0, int __2) => !IsProtected(__0.Characters.Cold(__2));
    static bool BlockCapture(CharacterCold __0) => !IsProtected(__0);
    static void ProtectLoaded(World __0) => Protect(__0);

    static bool AllowMedical(MedicalState __instance) => !Protected.TryGetValue(__instance, out _);

    static void KeepRecruiter(Platoon __0, ref bool __result)
    {
        if (PoliticsSystem.Current?.RecruiterTemplate(__0.TemplateId) == true) __result = true;
    }

    internal bool OwnsTemplate(string id) => roster.Recruiters.Any(r => r.Squad == id);

    string Name(string squad) => roster.Recruiters.First(r => r.Squad == squad).Name;

    internal bool EligibleNation(Career career, IWar game, World world, CharacterId speaker, int index) =>
        IsRecruiter(world, speaker) && Offer(career, game, index) is not null;

    EnlistmentOffer? Offer(Career career, IWar game, int index) => index >= 0 && index < roster.Nations.Length
        ? career.EnlistmentOffers(game).FirstOrDefault(o => o.Nation == roster.Nations[index]) : null;

    bool IsRecruiter(World world, CharacterId speaker) =>
        world.Characters.TryResolveNext(speaker, out int slot) &&
        world.Characters.Cold(slot) is { IsPlayer: false, Medical.Incapacitated: false } npc &&
        roster.Recruiters.Any(r => r.Character == npc.RecordId);

    internal void Dialogue(Career career, IWar game, DialogueAct act, bool confirm)
    {
        if (!IsRecruiter(act.World, act.Speaker) || !Able(act.World, act.Target, out _)) return;
        var offer = Offer(career, game, act.Effect.Value);
        if (!confirm)
        {
            pendingOffer = offer is null ? null : (act.Speaker, act.Target, offer);
            return;
        }
        var pending = pendingOffer;
        pendingOffer = null;
        if (offer is null || pending is not { } quoted || quoted.Speaker != act.Speaker ||
            quoted.Target != act.Target || quoted.Offer != offer || !career.ConfirmEnlistment(game, offer))
        {
            act.World.Post("The terms have changed. Ask the Army Recruiter again.");
            return;
        }
        act.World.Post($"You have entered the service of {offer.Name}. To earn merit, join their battles: see Earning merit on the Chronicle's Career page.");
        if (appointment?.Squad == roster.Recruiters.First(r => r.Character ==
            act.World.Characters.Cold(act.Speaker.Slot)!.RecordId).Squad)
            End(act.World);
    }

    internal void Command(World world, bool cancel)
    {
        if (cancel)
        {
            if (appointment is not null || search is not null)
            {
                End(world);
                world.Post("Recruiter call cancelled.");
            }
            return;
        }
        if (!Options.Snapshot.CareerOn)
        {
            world.Post("Army recruitment is disabled in settings.");
            return;
        }
        if (appointment is not null || search is not null)
        {
            world.Post(Status);
            return;
        }
        var callers = world.Player.Selection.Concat(world.Squads.Find(world.Player.Squad)?.Members ?? []);
        foreach (var id in callers)
        {
            if (!Able(world, id, out var caller)) continue;
            searchingFor = WorldGame.KeyOf(caller);
            BeginSearch(world, world.Characters.Next[id.Slot].Position);
            return;
        }
        world.Post("Select a character who can meet the Army Recruiter.");
    }

    void BeginSearch(World world, Vector3 target, string? assigned = null)
    {
        redirecting = assigned is not null;
        var candidates = new List<Candidate>();
        foreach (var record in roster.Recruiters)
        {
            if (assigned is not null && assigned != record.Squad) continue;
            if (Find(world, record.Squad) is not { Dead: false, Imprisoned: false } platoon) continue;
            Vector3 start = Position(world, platoon);
            float speed = platoon.State == PlatoonState.Loaded ? LoadedSpeedEstimate : StandInSpeed;
            float maxRoute = Math.Min(LocalDispatchRadius, MaxTravelSeconds * speed);
            if (Vector3.Distance(start, target) <= maxRoute)
                candidates.Add(new(record.Squad, start, target, "your position", 0, Speed: speed));
            foreach (var stop in Stops(world, record))
                if (Vector3.Distance(stop.At, target) <= 1500 && Vector3.Distance(start, stop.At) <= maxRoute)
                    candidates.Add(new(record.Squad, start, stop.At, $"the road outside {stop.Name}", 1, target, speed));
        }
        IWalkability navigation = world.Walkability;
        search = Task.Run(() => Choose(candidates, navigation));
    }

    internal static Route? Choose(List<Candidate> candidates, IWalkability navigation)
    {
        Route? best = null;
        foreach (var candidate in candidates.OrderBy(c => c.Priority).ThenBy(c => c.Squad, StringComparer.Ordinal))
        {
            if (best is not null && candidate.Priority > best.Candidate.Priority) break;
            var path = navigation.FindPath(candidate.Start, candidate.Destination);
            if (!Reaches(path, candidate.Destination)) continue;
            if (candidate.CallerStart is { } caller && !Reaches(navigation.FindPath(caller, candidate.Destination), candidate.Destination))
                continue;
            float length = 0;
            for (int i = 1; i < path.Points.Count; i++)
                length += Vector3.Distance(path.Points[i - 1], path.Points[i]);
            float seconds = length / candidate.Speed;
            if (length <= LocalDispatchRadius && seconds <= MaxTravelSeconds && (best is null || seconds < best.EstimatedSeconds))
                best = new Route(candidate, seconds);
        }
        return best;
    }

    static bool Reaches(PathResult path, Vector3 destination) =>
        path.Found && Vector3.Distance(path.Points[^1], destination) <= Arrival;

    internal void Step(World world)
    {
        if (!world.Player.Exists || world.Player.InCreation) return;
        Protect(world);
        loadedRecruiters.Clear();
        foreach (string record in protectedRecords)
            if (world.Uniques.Find(record) is { Handle.IsNone: false } unique) loadedRecruiters.Add(unique.Handle);
        if (!VisibleHandles.SequenceEqual(loadedRecruiters)) VisibleHandles = loadedRecruiters.ToArray();
        EnsureRoster(world);
        if (restored)
        {
            nextRedirect = world.GameHours + 0.15;
            restored = false;
        }
        if (search is { IsCompleted: true } completed)
        {
            search = null;
            if (completed.Status == TaskStatus.RanToCompletion && completed.Result is { Candidate: var chosen } &&
                Find(world, chosen.Squad) is not null && FindCaller(world, searchingFor) is not null)
            {
                double expires = redirecting && appointment is { } current ? current.Expires : world.GameHours + AppointmentHours;
                appointment = new(chosen.Squad, searchingFor, chosen.Destination, chosen.Place, chosen.Priority != 0, expires, false);
                nextRedirect = world.GameHours + 0.1;
                world.Post(Status);
            }
            else
            {
                if (completed.IsFaulted) KuoLivingWorldMod.Context?.LogError($"Recruiter path query: {completed.Exception?.GetBaseException().Message}");
                if (redirecting && appointment is { } previous)
                    world.Post($"The recruiter will still meet you at {previous.Place}.");
                else
                    world.Post("No Army Recruiter can reach you here. Try again from a road near a covered settlement.");
            }
        }
        if (appointment is { } booking)
        {
            var platoon = Find(world, booking.Squad);
            var caller = FindCaller(world, booking.Caller);
            if (world.GameHours >= booking.Expires || platoon is null || caller is null)
            {
                End(world);
                world.Post("The recruiter appointment ended. Call again from a reachable road.");
            }
            else
            {
                Vector3 at = Position(world, platoon);
                if (!booking.Arrived && !booking.Rally && search is null && world.GameHours >= nextRedirect &&
                    Vector3.Distance(caller.Value, booking.Destination) > 320)
                {
                    nextRedirect = world.GameHours + 0.15;
                    searchingFor = booking.Caller;
                    BeginSearch(world, caller.Value, booking.Squad);
                }
                if (!booking.Arrived && platoon.State == PlatoonState.Loaded && Vector3.Distance(at, booking.Destination) <= Arrival)
                {
                    appointment = booking = booking with { Arrived = true };
                    world.Post(Status);
                }
                Drive(world, platoon, booking.Destination, booking.Arrived, called: true);
            }
        }
        if (world.GameHours < nextPatrol) return;
        nextPatrol = world.GameHours + 0.02;
        foreach (var definition in roster.Recruiters)
        {
            var stops = Stops(world, definition);
            if (stops.Count < 2) continue;
            var platoon = Find(world, definition.Squad);
            if (platoon is null || platoon.TemplateId == appointment?.Squad) continue;
            int next = stops.FindIndex(s => s.Site == headings.GetValueOrDefault(definition.Squad, platoon.Target));
            if (next < 0) next = 1;
            if (Reached(world, platoon, stops[next]))
                next = (next + 1) % stops.Count;
            headings[definition.Squad] = platoon.Target = stops[next].Site;
            Drive(world, platoon, stops[next].At, hold: false);
        }
    }

    void EnsureRoster(World world)
    {
        foreach (var definition in roster.Recruiters)
        {
            // One a save holds dead (deleted by a fight far away before RecruiterPeace.Judge): nothing may kill a recruiter, and the engine never
            // makes a dead unique again, so her entry is freed and she is made anew.
            if (world.Uniques.Find(definition.Character) is { State: UniqueState.Dead, Handle.IsNone: true }) world.Uniques.Return(definition.Character);
            var platoon = Find(world, definition.Squad);
            if (platoon is null && Stops(world, definition) is [var home, ..])
                platoon = Spawn(world, definition, home);
            if (platoon is not null)
            {
                Vector3 position = Position(world, platoon);
                savedPositions[definition.Squad] = new(position.X, position.Z);
            }
        }
    }

    sealed record Stop(int Site, string Name, Vector3 At);

    List<Stop> Stops(World world, RecruiterDefinition definition)
    {
        var stops = new List<Stop>();
        for (int i = 0; i < definition.Circuit.Length; i++)
        {
            int site = SiteIndex(definition.Circuit[i]);
            int other = SiteIndex(definition.Circuit[(i + 1) % definition.Circuit.Length]);
            if (site < 0 || other < 0) continue;
            var home = data.Sites[site];
            Vector3 toward = data.Sites[other].Position - home.Position;
            toward.Y = 0;
            if (toward.LengthSquared() < 1) continue;
            var at = home.Position + Vector3.Normalize(toward) * 500;
            if (!WalkableSpots.Nearest(world.Walkability, new(at.X, at.Z), out var ground, 500)) continue;
            stops.Add(new Stop(site, home.Town.Name, Ground(world, ground)));
        }
        return stops;
    }

    /// <summary>Whether a recruiter has reached a stop of her round: beside it in the world; far from the player, at the town's edge, where the
    /// engine halts a travelling squad (PopulationSystem.StandIn), 2,500 short of the stop at Squin: she stood there for good.</summary>
    bool Reached(World world, Platoon platoon, Stop stop)
    {
        Vector3 at = Position(world, platoon);
        if (Vector3.Distance(at, stop.At) <= Arrival) return true;
        if (platoon.State != PlatoonState.Unloaded) return false;
        var site = data.Sites[stop.Site];
        return Vector2.Distance(platoon.Position, new(site.Position.X, site.Position.Z)) <= MathF.Max(site.Town.Radius, 500) + Arrival;
    }

    int SiteIndex(string id)
    {
        for (int i = 0; i < data.Sites.Count; i++)
            if (data.Sites[i].Record.Id == id) return i;
        return -1;
    }

    Platoon? Spawn(World world, RecruiterDefinition definition, Stop home)
    {
        if (data.Db.Find(definition.Squad) is not { } record) return null;
        int faction = data.Relations.IndexOf(definition.Faction);
        if (faction < 0) return null;
        var template = SquadTemplate.From(record);
        ulong key = Rng.Mix(Rng.StableHash(definition.Squad));
        var (package, job) = EngineCalls.NewPlatoonPackage(data, template, faction);
        var platoon = new Platoon
        {
            Id = world.Platoons.NextId(),
            Origin = home.Site,
            TemplateId = template.Id,
            Faction = faction,
            Key = key,
            Package = package,
            Job = job,
            Size = 1,
            Position = savedPositions.GetValueOrDefault(definition.Squad, new(home.At.X, home.At.Z)),
            Persistent = true,
        };
        world.Platoons.Add(platoon);
        return platoon;
    }

    static Platoon? Find(World world, string squad) => world.Platoons.All
        .Where(p => p.TemplateId == squad && !p.Dead).OrderBy(p => p.Id).FirstOrDefault();

    static bool Able(World world, CharacterId id, out CharacterCold caller)
    {
        if (world.Characters.TryResolveNext(id, out int slot) &&
            world.Characters.Cold(slot) is { IsPlayer: true, Animal: null, IsImprisoned: false, Medical.Incapacitated: false } c &&
            c.CarriedBy.IsNone)
        {
            caller = c;
            return true;
        }
        caller = null!;
        return false;
    }

    static Vector3? FindCaller(World world, ulong key)
    {
        for (int i = 0; i < world.Characters.HighWater; i++)
            if (world.Characters.Next[i].Alive && Able(world, world.Characters.IdOf(i), out var caller) &&
                WorldGame.KeyOf(caller) == key)
                return world.Characters.Next[i].Position;
        return null;
    }

    static Vector3 Ground(World world, Vector2 at) => new(at.X, world.Walkability.GroundHeight(at.X, at.Y), at.Y);

    static Vector3 Position(World world, Platoon platoon) =>
        world.Squads.Find(platoon.SquadId) is { } squad && world.Characters.TryResolveNext(squad.Leader, out int slot)
            ? world.Characters.Next[slot].Position : Ground(world, platoon.Position);

    readonly Dictionary<int, (Vector3 Destination, bool Hold, double Retry)> orders = [];

    void Drive(World world, Platoon platoon, Vector3 target, bool hold, bool called = false)
    {
        // Off screen the engine walks her to her round's town whatever Point says: a called one is held and sent to the meeting point instead.
        // The hold isn't saved; this runs every tick of an appointment, so it is taken again after a load.
        if (platoon.Held != called) PopulationSystem.HoldPlatoon(world, platoon.Id, called);
        var meeting = new Vector2(target.X, target.Z);
        if (called && platoon.Held && platoon.ModGoal != meeting) PopulationSystem.SendPlatoon(world, platoon.Id, meeting);
        platoon.Point = new(target.X, target.Z);
        platoon.WaitLeft = hold ? 10000 : 0;
        if (platoon.State != PlatoonState.Loaded || world.Squads.Find(platoon.SquadId) is not { } squad)
        {
            orders.Remove(platoon.Id);
            return;
        }
        // A called recruiter runs: her package walks, 15 units a second, too slow to come in the two hours an appointment lasts.
        var speed = called ? SpeedMode.Free : Squad.NoForceSpeed;
        if (squad.ForceSpeed != speed) squad.ForceSpeed = speed;
        if (orders.TryGetValue(platoon.Id, out var previous) && previous.Destination == target &&
            previous.Hold == hold && (hold || world.GameHours < previous.Retry)) return;
        orders[platoon.Id] = (target, hold, world.GameHours + 0.15);
        if (hold) world.Defer(new StopCommand([squad.Leader]) { Tick = world.Tick + 1 });
        else world.Defer(new MoveOrder([squad.Leader], target) { Tick = world.Tick + 1 });
    }

    static void Protect(World world)
    {
        foreach (string record in protectedRecords)
            if (world.Uniques.Find(record) is { Handle.IsNone: false } unique &&
                world.Characters.TryResolveNext(unique.Handle, out int slot) &&
                world.Characters.Cold(slot) is { IsPlayer: false, Medical: { } medical })
                Protected.GetValue(medical, _ => ProtectionMarker);
    }

    void End(World world)
    {
        search = null;
        if (appointment is { } booking && Find(world, booking.Squad) is { } platoon)
        {
            platoon.WaitLeft = 0;
            platoon.Point = null;
            orders.Remove(platoon.Id);
        }
        appointment = null;
        nextPatrol = 0;
    }

    internal void Hash(ref StateHasher hash)
    {
        foreach (var definition in roster.Recruiters)
            hash.Add(headings.GetValueOrDefault(definition.Squad, -1));
        if (appointment is not { } booking) return;
        hash.Add(Rng.StableHash(booking.Squad));
        hash.Add(booking.Caller);
        hash.Add(booking.Destination.X);
        hash.Add(booking.Destination.Y);
        hash.Add(booking.Destination.Z);
        hash.Add(BitConverter.DoubleToInt64Bits(booking.Expires));
        hash.Add(booking.Arrived);
        hash.Add(booking.Rally);
    }

    internal void Write(Stream stream)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(3);
        writer.Write(savedPositions.Count);
        foreach (var (squad, position) in savedPositions.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            writer.Write(squad);
            writer.Write(position.X);
            writer.Write(position.Y);
        }
        writer.Write(appointment is not null);
        if (appointment is { } booking) WriteAppointment(writer, booking);
        // (version 3) where each is walking, by the town's record: a site's index belongs to one load order
        writer.Write(headings.Count);
        foreach (var (squad, site) in headings.OrderBy(h => h.Key, StringComparer.Ordinal))
        {
            writer.Write(squad);
            writer.Write(data.Sites[site].Record.Id);
        }
    }

    static void WriteAppointment(BinaryWriter writer, Appointment booking)
    {
        writer.Write(booking.Squad);
        writer.Write(booking.Caller);
        writer.Write(booking.Destination.X);
        writer.Write(booking.Destination.Y);
        writer.Write(booking.Destination.Z);
        writer.Write(booking.Place);
        writer.Write(booking.Rally);
        writer.Write(booking.Expires);
        writer.Write(booking.Arrived);
    }

    internal void Read(Stream stream)
    {
        if (stream.Position == stream.Length) return;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int version = reader.ReadInt32();
        if (version is not (1 or 2 or 3)) return;
        if (version >= 2)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > roster.Recruiters.Length) throw new InvalidDataException("invalid saved recruiter count");
            for (int i = 0; i < count; i++)
            {
                string squad = reader.ReadString();
                Vector2 position = new(reader.ReadSingle(), reader.ReadSingle());
                if (OwnsTemplate(squad) && float.IsFinite(position.X) && float.IsFinite(position.Y))
                    savedPositions[squad] = position;
            }
        }
        if (reader.ReadBoolean()) ReadAppointment(reader);
        if (version < 3) return;
        int walking = reader.ReadInt32();
        if (walking < 0 || walking > roster.Recruiters.Length) throw new InvalidDataException("invalid saved recruiter heading count");
        for (int i = 0; i < walking; i++)
        {
            string squad = reader.ReadString();
            int site = SiteIndex(reader.ReadString());
            if (OwnsTemplate(squad) && site >= 0) headings[squad] = site;
        }
    }

    void ReadAppointment(BinaryReader reader)
    {
        var booking = new Appointment(reader.ReadString(), reader.ReadUInt64(),
            new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), reader.ReadString(),
            reader.ReadBoolean(), reader.ReadDouble(), reader.ReadBoolean());
        if (OwnsTemplate(booking.Squad) && double.IsFinite(booking.Expires) &&
            float.IsFinite(booking.Destination.X) && float.IsFinite(booking.Destination.Y) && float.IsFinite(booking.Destination.Z))
        {
            appointment = booking;
            restored = true;
        }
    }
}
