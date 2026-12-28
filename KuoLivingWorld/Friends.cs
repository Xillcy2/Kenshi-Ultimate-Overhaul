namespace KuoLivingWorld;

/// <summary>(3.23.0) Career > Other powers: the player's money puts recruits in another power's ranks.</summary>
public sealed record AidPowerCommand(string Nation, int Men) : SimCommand;

/// <summary>
/// (3.23.0) Helping the other powers without serving them (a Discord request of 2026-12-28: "It might be nice to more actively help out ideologically
/// aligned smaller factions ... maybe they could send me on missions for the other smaller factions as well. And/or make it possible to contribute cats
/// to their cause").
///
/// A friend is a power that has risen, does not count the player an enemy, and is not at war with the nation served (without a nation served: any such
/// power). The player's own power is no one's friend here: it has its own war chest.
///
/// Money: recruits for a friend, at the war chest's price and in its steps. They count and fade as a served nation's do. A friend takes at most the
/// war chest's share of its own men or <see cref="InfluenceRules.FriendCapMin"/>, whichever is more: a power of one village would take 8 otherwise.
/// (Real 32-day wars: funded, the main edition's Flotsam Ninjas stormed two towns of the Holy Nation; unfunded, none.)
///
/// Requests: when a friend starts a siege or a raid, or is the target of one, the nation served may ask the player to stand with it: one request at a
/// time, one every <see cref="InfluenceRules.FriendAskDays"/> days. The side is fixed when it asks (<see cref="Assault.Friend"/>, saved). It pays the
/// merit the same deed for the nation itself pays (Career.FriendBattle), and only when the fight was near the player: standing in the town is not
/// enough, unlike in the nation's own battles, because the player may be at home there. Staying away costs nothing.
/// Setting "Help other powers". State: wars block version 12.
/// </summary>
sealed partial class Warfare
{
    int lastFriendAsk = -100000;
    internal int LastFriendAsk => lastFriendAsk;

    static bool FriendsOn(Options o) => o.CareerOn && o.HelpPowers;

    bool WarDeclaredBetween(string a, string b) => facts.File.Wars.Where((w, i) => WarDeclared(w) && !Waits(i))
        .Any(w => (w.A == a && w.B == b) || (w.A == b && w.B == a));

    /// <summary>Whether a power is one the player may help while serving <paramref name="served"/> ("" = no one). A truce does not make an enemy a friend.</summary>
    internal bool IsFriend(IWar g, string served, string nation) =>
        nation.Length > 0 && nation != served && nation != Career.PlayerPower && facts.NationsByKey.TryGetValue(nation, out var n) && Risen(nation)
        && n.LeadFaction.Length > 0 && g.PlayerRelation(n.LeadFaction) > -30 && (served.Length == 0 || !WarDeclaredBetween(served, nation));

    /// <summary>The powers the player may help now, the weakest first.</summary>
    internal List<string> Friends(IWar g, Options o)
    {
        string served = Career?.Served ?? "";
        return [.. facts.File.Nations.Select(n => n.Key).Where(k => IsFriend(g, served, k))
            .OrderBy(k => Strength(g, k, o)).ThenBy(k => k, StringComparer.Ordinal)];
    }

    // ---------------------------------------------------------------- money

    (bool Ok, string Why) FriendState(Options o)
    {
        if (!FriendsOn(o)) return (false, "helping other powers is off (setting)");
        if (!o.WarChest) return (false, "paying for recruits and arms is off (setting)");
        return ByStrength(o) ? (true, "") : (false, "strength does not decide the war in this game (setting), so recruits would change nothing");
    }

    /// <summary>The most recruits a friend takes; 0 without a town (no one to raise them).</summary>
    double FriendCap(IPolitics g, string nation) =>
        Men(g, nation) is var men && men <= 0 ? 0 : Math.Max(Math.Max(0, I.RecruitCap) * men, Math.Max(0, I.FriendCapMin));

    int FriendRoom(IPolitics g, string nation)
    {
        int step = Math.Max(1, I.RecruitStep);
        return (int)Math.Floor(Math.Max(0, FriendCap(g, nation) - recruits.GetValueOrDefault(nation)) / step) * step;
    }

    internal void AidPower(IWar g, string nation, int asked)
    {
        var o = options();
        var (ok, why) = FriendState(o);
        if (!ok) { chronicle.Tell(NewsKind.Career, $"You cannot help another power: {why}."); return; }
        if (!IsFriend(g, Career?.Served ?? "", nation))
        {
            chronicle.Tell(NewsKind.Career, $"{NationName(nation)} cannot take your money now.");
            return;
        }
        int step = Math.Max(1, I.RecruitStep), room = FriendRoom(g, nation);
        if (room < step)
        {
            chronicle.Tell(NewsKind.Career, Men(g, nation) <= 0 ? $"{NationName(nation)} hold no town to raise recruits in."
                : $"{NationName(nation)} can take no more recruits now.");
            return;
        }
        int men = Math.Min(Math.Max(step, asked / step * step), room);
        long price = men * RecruitPriceFor(g, nation, o);
        if (g.PlayerMoney < price) { chronicle.Tell(NewsKind.Career, $"{men} recruits cost {price} cats; you have {g.PlayerMoney}."); return; }
        g.Pay(-price);
        spent += price;
        recruitsBought += men;
        recruits[nation] = recruits.GetValueOrDefault(nation) + men;
        chronicle.Tell(NewsKind.Career, $"Your silver puts {men} new recruits in {Pos(Lower(NationName(nation)))} ranks ({price} cats).");
    }

    // ---------------------------------------------------------------- requests

    /// <summary>The side of a battle the nation served would have the player stand with ("" = neither): its friend, if that is a small
    /// power or one it has a cause in common with; between two, the weaker.</summary>
    internal string FriendSide(IWar g, string served, string attacker, string holder, Options o)
    {
        if (served.Length == 0 || served == Career.PlayerPower || attacker == served || holder == served
            || attacker == Career.PlayerPower || holder == Career.PlayerPower) return "";
        bool a = IsFriend(g, served, attacker) && WorthAsking(g, served, attacker, o), h = IsFriend(g, served, holder) && WorthAsking(g, served, holder, o);
        if (a && h) return Strength(g, attacker, o) <= Strength(g, holder, o) ? attacker : holder;
        return a ? attacker : h ? holder : "";
    }

    /// <summary>A nation asks help for the small powers, and for those it may ally with or shares a common cause with whatever their size (the Holy
    /// Nation Outlaws ask for the Shek, not for the United Cities, though both fight the Holy Nation); never for people hostile to its own, nor for <see cref="InfluenceRules.FriendNever"/>.</summary>
    bool WorthAsking(IWar g, string served, string friend, Options o) =>
        !I.FriendNever.Contains(friend) && !g.Hostile(facts.NationsByKey[served].LeadFaction, facts.NationsByKey[friend].LeadFaction)
        && !g.Hostile(facts.NationsByKey[friend].LeadFaction, facts.NationsByKey[served].LeadFaction)
        && (facts.File.AllianceOptions.Any(x => (x.A == served && x.B == friend) || (x.B == served && x.A == friend))
        || facts.File.CommonCauses.Any(c => c.Nations.Contains(served) && c.Nations.Contains(friend))
        || Strength(g, friend, o) < I.FriendSmall * facts.File.Nations.Max(n => Strength(g, n.Key, o)));

    /// <summary>A siege or raid of two other powers has started: the nation served may ask the player to stand with its friend in it.</summary>
    internal void AskForFriend(IWar g, Assault a, int site, int day)
    {
        var o = options();
        if (!FriendsOn(o) || Career is null || a.Kind is not (OpKind.Siege or OpKind.Raid) || day - lastFriendAsk < Math.Max(1, I.FriendAskDays)
            || assaults.Any(x => x.Friend.Length > 0)) return;
        string side = FriendSide(g, Career.Served, a.Nation, a.Enemy, o);
        if (side.Length == 0) return;
        a.Friend = side;
        lastFriendAsk = day;
        string town = chronicle.Town(site)?.Name ?? a.Town, who = Lower(NationName(side));
        chronicle.Tell(NewsKind.Career, $"{NationName(Career.Served)} ask you to stand with {who}: " + (side == a.Nation
            ? $"fight beside them {(a.Kind == OpKind.Raid ? "in their raid on" : "when they storm")} {town}."
            : $"help them hold {town} against {Lower(NationName(a.Nation))}.") + $" +{Career.FriendMerit(a)} merit if they win.", site);
    }

    // ---------------------------------------------------------------- the Career page

    internal (string Text, List<(string Nation, int Men, string Label)> Offers) FriendsView(IWar g, Options o)
    {
        var offers = new List<(string, int, string)>();
        if (!FriendsOn(o)) return ("Helping other powers is off (setting).", offers);
        string text = "";
        if (assaults.FirstOrDefault(x => x.Friend.Length > 0) is { } ask && Career is { Served.Length: > 0 })
        {
            string town = facts.TownsByRecord.GetValueOrDefault(ask.Town)?.Name ?? ask.Town;
            text = $"{NationName(Career.Served)} ask you to stand with {Lower(NationName(ask.Friend))} at {town} (+{Career.FriendMerit(ask)} merit if they win; be in the fight). ";
        }
        else if (Career is { Served.Length: > 0 } && Career.Served != Career.PlayerPower)
            text = $"{NationName(Career.Served)} may ask you to stand with a friendly power in a battle (News). ";
        var (ok, why) = FriendState(o);
        if (!ok) return (text + $"You cannot pay for recruits now: {why}.", offers);
        var friends = Friends(g, o);
        if (friends.Count == 0) return (text + "No other power would take your money now.", offers);
        text += $"Your money can put recruits in a friendly power's ranks: more men, bigger armies, bolder attacks. They fade {I.RecruitDecay * 100:0}% a day. Your purse: {g.PlayerMoney} cats.";
        int step = Math.Max(1, I.RecruitStep);
        foreach (string k in friends)
        {
            int room = FriendRoom(g, k);
            string state = $"strength {Strength(g, k, o):0}{StormsFrom(g, k, o)}";
            if (room < step) offers.Add((k, 0, $"{NationName(k)}: {state}; {(Men(g, k) <= 0 ? "no town to raise recruits in" : "their ranks are full for now")}"));
            else offers.Add((k, Math.Min(room, step * 2), $"{NationName(k)}: {Math.Min(room, step * 2)} recruits for {Math.Min(room, step * 2) * RecruitPriceFor(g, k, o)} cats ({state})"));
        }
        return (text, offers);
    }

    /// <summary>"; can storm weak towns from N" for a power too weak to storm any town now; "" else.</summary>
    string StormsFrom(IWar g, string nation, Options o)
    {
        if (facts.NationsByKey[nation].RaidsOnly) return ", raids only";
        var foes = WarsOf(nation).Where(x => WarDeclared(x.War) && !Waits(x.Index)).Select(x => Other(x.War, nation)).Distinct().ToList();
        if (foes.Count == 0 || foes.Any(e => PostureOf(g, nation, e, o) != Posture.Guerrilla)) return "";
        double need = foes.Min(e => S.RaidingRatio * Math.Max(1, Effective(g, e, nation, o)));
        return $"; can storm weak towns from {Math.Ceiling(need):0}";
    }

    // ---------------------------------------------------------------- hash, save (wars block version 12)

    bool FriendsSaved => lastFriendAsk >= 0;

    void FriendsHash(ref StateHasher h)
    {
        if (!FriendsSaved) return;           // no request yet: the hash 3.22.0 gives
        foreach (var a in assaults) h.Add(Rng.StableHash(a.Friend));
        h.Add(lastFriendAsk);
    }

    void FriendsWrite(BinaryWriter w, bool warsAdded)
    {
        w.Write(warsAdded);
        w.Write(assaults.Count);
        foreach (var a in assaults) w.Write(a.Friend);
        w.Write(lastFriendAsk);
    }

    /// <summary>Whether the saved wars are numbered with the ones 3.20.0 added; null for an older block (its version says it).</summary>
    bool? FriendsRead(BinaryReader r, bool saved)
    {
        lastFriendAsk = -100000;
        if (!saved) return null;
        bool added = r.ReadBoolean();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            string friend = r.ReadString();
            if (i < assaults.Count) assaults[i].Friend = friend;
        }
        lastFriendAsk = r.ReadInt32();
        return added;
    }
}
