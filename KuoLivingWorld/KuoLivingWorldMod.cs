namespace KuoLivingWorld;

/// <summary>
/// Kuo Living World: the MeitouClient code layer of Kenshi Ultimate Overhaul (roadmap Phase 9: C1 world clock and events, C4 map and panel).
/// A daily political tick reads what the overhaul's data decided (kuo-world.json): leaders dying, jailed and freed, every town's answer to the
/// world as it is now (before a zone load shows it), ruins resettled after their days. The chronicle window and the political map show it;
/// the settings sit on the game's own Settings screen; all of it is saved beside the save and hashed for the determinism check.
/// The overhaul's data mod works without it (the recovery markers then never die and its towns behave as without the code layer).
/// </summary>
public sealed class KuoLivingWorldMod : IMod
{
    internal static ModContext? Context;
    internal static Facts? Facts;
    internal const string FactsFile = "kuo-world.json";

    /// <summary>(Kenshi Races R4) Whether the race layer applied its patch this session (set by KuoCode before this part starts; since 3.1.0 only
    /// the KUO Kenshi Races add-on's data phase applies it). Off: the peoples' heads, homes and clocks are left out of the facts.</summary>
    public static bool KenshiRacesOn { get; set; }

    public static bool EditionHasPlayerFaction { get => Options.EditionHasPlayerFaction; set => Options.EditionHasPlayerFaction = value; }

    public void Initialize(ModContext c)
    {
        ModWindowStyling.MeitouWindowTheme.Install(c);
        Context = c;
        string? own = Directory.EnumerateFiles(c.Folder, "*.mod").Select(Path.GetFileName).FirstOrDefault();
        string path = Path.Combine(c.Folder, FactsFile);
        // (KUO Standalone) the facts first: their edition block says what this edition needs and cannot run beside
        FactsFile? read = null;
        string? unread = null;
        if (!File.Exists(path)) unread = $"{FactsFile} is missing from the mod folder: Kuo Living World is off";
        else
        {
            try { read = KuoLivingWorld.FactsFile.Parse(File.ReadAllText(path)); }
            catch (Exception e) { unread = $"{FactsFile} is unreadable ({e.Message}): Kuo Living World is off"; }
        }
        // (3.1.1) the data files checked against what KUO is built on (the original Kaizo beside Kaizo Expanded, a missing requirement, the order)
        DataCheck.Warnings = DataCheck.Session(c.Data.Files, own, read is not null, read?.Edition);
        foreach (var w in DataCheck.Warnings) c.LogError(w);
        if (read is null)
        {
            c.LogError(unread!);
            return;
        }
        FactsFile f = read;
        TownRepair.Use(f.Edition);          // (KUO Standalone) one rule for both old-save repairs, before any save is read
        Options.Use(f.Edition);             // (KUO Standalone, Task 2.6a) which edition's settings rows show, before the page is made
        f = f.WithRaceLayer(KenshiRacesOn, out int peoplesLeftOut);
        Options.WarBannersInGame = f.Edition is null && WarBanners.Present(c.Data);     // (3.21.0)
        Options.SettlersInFacts = f.Conquests.Any(x => x.Settles);     // (3.20.0)
        Options.UseCauses(f.CommonCauses.Count);     // (KUO Standalone, Task 7.0) the common causes' row shows only with a cause in the facts in use
        Options.UseFieldOrders(f.Muster is not null, f.Sortie is not null);     // (3.10.0) musters and ambushes: their rows only with their blocks
        // (3.7.0) who wants each leader, from the game's own records (an outlaw of her own nation is not one of its leaders to betray)
        f = f.WithWantedBy(id => c.Data.Find(id) is { } r ? [.. r.GetReferences("bounty factions").Select(x => x.TargetStringId)] : null, out int outlaws);
        // (3.8.0) every town's garrison counted in the player's own game (another mod's bigger or smaller towns count in the war)
        f = f.WithLiveDefence(id => c.Data.Find(id) is { } r ? r.ReferenceCount("residents") + r.ReferenceCount("bar squads") : null,
            out int defenceCounted, out int defenceDiffer, out string defenceExample);
        var facts = KuoLivingWorld.Facts.From(f, id => c.Data.Find(id) is not null);
        facts.RaceLayerOn = KenshiRacesOn;
        facts.GarrisonScale = KuoLivingWorld.FactsFile.ScaleOf(KuoLivingWorld.FactsFile.BuiltTotal, KuoLivingWorld.FactsFile.LiveTotal);
        // (3.8.0) the economy factor: the player's prices against the overhaul's own (Economy.cs)
        try
        {
            var constants = c.Data.Find(Economy.ConstantsRecord);
            (facts.EconomyFactor, facts.EconomyNote) = Economy.Compute(f.Economy,
                key => constants is null ? null : constants.GetFloat(key, float.NaN) is var v && !float.IsNaN(v) ? v : null);
        }
        catch (Exception e) { facts.EconomyFactor = 1; facts.EconomyNote = $"could not read the game's prices ({e.GetType().Name}): amounts as designed"; }
        Facts = facts;
        foreach (var p in facts.Problems) c.LogError(p);
        if (f.Towns.Count > 0 && f.Towns.All(t => c.Data.Find(t.Town) is null))
        {
            c.LogError($"none of the overhaul's towns is in the game's data (is {OwnFile(f)} enabled?): Kuo Living World is off");
            return;
        }
        // (KUO Standalone) other mods that also decide our towns' fate (replacement towns on our records that our tables don't have): one line
        if (FateCheck.Line(facts, id => c.Data.Find(id)?.GetReferences("override town").Select(r => r.TargetStringId) ?? []) is { } fates) c.Log(fates);

        try { c.AddSettings(Options.Live); }
        catch (Exception e) { c.LogError($"settings page unavailable ({e.Message}): defaults are used"); }
        Options.Take();
        // the chronicle box: its remembered fold and tab, and the game's own text measurer (the estimate when it cannot be reached)
        string box = UiState.Load();
        string wrap;
        try { wrap = TextWrap.Install(c.Harmony); }
        catch (Exception e) { wrap = $"estimate (lookup failed: {e.GetType().Name})"; }

        // (Phase 10) the war layer: the engine's campaign members, the hold on its own assault decision for our war assaults, the nations' colours
        WarHold.Campaigns = facts.WarCampaignIds;
        string wars = facts.File.Wars.Count == 0 ? "none in the facts" : WarHooks.Install(c.Harmony);
        if (wars != "on" && facts.File.Wars.Count > 0) { WarHold.Campaigns = new HashSet<string>(); c.LogError($"wars {wars}: no assaults will be sent"); }
        // (3.2.0) a war host storms the people of the town it marches on, not everyone there (its own recruits, its allies, neutral traders)
        string targets = "none in the facts";
        if (facts.File.Wars.Count > 0)
        {
            try { targets = WarHooks.InstallTargets(c.Harmony); }
            catch (Exception e) { targets = $"off ({e.GetType().Name}: {e.Message})"; }
            if (targets != "on") c.LogError($"war hosts' targets {targets}: an army storming a town may attack everyone there, its own recruits too");
        }
        // (3.2.0) a captive handed to a guard stays down (a bounty, an arrest, a slave)
        string held;
        try { held = HandOverHooks.Install(c.Harmony); }
        catch (Exception e) { held = $"off ({e.GetType().Name}: {e.Message})"; }
        if (held != "on") c.LogError($"captives at the hand-over {held}: one who woke up while carried gets loose, the game's own rule");
        // (3.2.0) shopkeepers mind their shop
        string shops;
        try { shops = ShopPosts.Install(c.Harmony); }
        catch (Exception e) { shops = $"off ({e.GetType().Name}: {e.Message})"; }
        if (shops != "on") c.LogError($"shopkeepers {shops}: they run out to help their guards, the game's own rule");
        // (3.10.1) the people living in an open building (its housemates) let visitors in, as the original reads the building's flag
        string homes;
        try { homes = HomeStrangers.Install(c.Harmony); }
        catch (Exception e) { homes = $"off ({e.GetType().Name}: {e.Message})"; }
        if (homes != "on") c.LogError($"open buildings {homes}: a squad marked private that lives in an open building (the Skeleton Enforcers' barracks guards) throws visitors out");
        // (1.3.0) the player's blows (FactionDeeds.Blow): soldiers the player cuts down count as their nation's losses
        string blows;
        if (facts.File.Wars.Count == 0) blows = "none in the facts";
        else
        {
            try { blows = BlowHook.Install(c.Harmony); }
            catch (Exception e) { blows = $"off ({e.GetType().Name}: {e.Message})"; }
            if (blows != "on") c.LogError($"the player's blows {blows}: they will not count in the war");
        }
        // (3.5.0) an army of the war is not made wanted by the town it fights (no bounty on its soldiers for trading blows with the guards)
        string bounties;
        if (facts.File.Wars.Count == 0) bounties = "none in the facts";
        else
        {
            try { bounties = WarBounties.Install(c.Harmony); }
            catch (Exception e) { bounties = $"off ({e.GetType().Name}: {e.Message})"; }
            if (bounties != "on") c.LogError($"armies at war {bounties}: a soldier who fights a town's guards is wanted there, the game's own rule");
        }
        // (3.20.0) the player's own goods, visitors locked in, guards with no gear, the makers made one
        string house, guards, makers;
        try { house = Household.Install(c.Harmony); } catch (Exception e) { house = $"off ({e.GetType().Name}: {e.Message})"; }
        try { guards = GuardRepair.Install(c.Harmony); } catch (Exception e) { guards = $"off ({e.GetType().Name}: {e.Message})"; }
        try { makers = OldMakers.Install(c.Harmony, facts.File.MergedMakers); } catch (Exception e) { makers = $"off ({e.GetType().Name}: {e.Message})"; }
        if (house != "on") c.LogError($"your own faction's goods {house}: its people may take you for a thief, and locked-in visitors for burglars");
        if (guards != "on") c.LogError($"guards with no gear {guards}: they stay so");
        if (makers != "on") c.LogError($"old weapon makers {makers}: some weapons of an older save lose their maker's name");
        c.Log($"your own faction's goods and locked-in visitors {house}; guards with no gear {guards}; old weapon makers {makers} ({facts.File.MergedMakers.Count})");
        // (1.4.0) prisoners held away from home stay held after a load; a town that changes holder loses its earlier holder's people
        string captives, fresh;
        try { (captives, fresh) = TownHands.Install(c.Harmony); }
        catch (Exception e) { (captives, fresh) = ($"off ({e.GetType().Name}: {e.Message})", $"off ({e.GetType().Name})"); }
        if (captives != "on") c.LogError($"prisoners {captives}: a leader in another faction's jail may be let go after a load");
        if (fresh != "on") c.LogError($"towns changing hands {fresh}: a town's former holder may stay and fight the new one");
        // (2.1.2) towns an older version emptied are made afresh once, at their first load from a save made before 2.1.2
        string repair;
        try { repair = TownRepair.Install(c.Harmony); }
        catch (Exception e) { repair = $"off ({e.GetType().Name}: {e.Message})"; }
        if (repair != "on" && repair != TownRepair.NotNeeded) c.LogError($"town repair {repair}: a town an older version emptied stays so in an old save");
        // (1.4.0) the chronicle key
        string keys;
        try { keys = ChronicleKeys.Install(c.Harmony); }
        catch (Exception e) { keys = $"off ({e.GetType().Name}: {e.Message})"; }
        if (keys != "on") c.LogError($"chronicle key {keys}");
        // research needs its prerequisites (ResearchPrereqs.cs): the engine lets a research one step past an unfinished one be queued and finished
        string research;
        try { research = ResearchPrereqs.Install(c.Harmony, c.Data); }
        catch (Exception e) { research = $"off ({e.GetType().Name}: {e.Message})"; }
        if (research != "on") c.LogError($"research prerequisites {research}: the game's own research rule is used");
        // (3.14.0) a rescue raid needs its leader in the player's hands (RescueGate.cs)
        string rescues;
        try { rescues = RescueGate.Install(c.Harmony, c.Data); }
        catch (Exception e) { rescues = $"off ({e.GetType().Name}: {e.Message})"; }
        if (rescues.StartsWith("off", StringComparison.Ordinal)) c.LogError($"rescue raids {rescues}: a leader you handed over still brings rescues on your base");
        // (Standalone 1.6.2) a nation that holds no town sends no raids on the player (HomelessRaids.cs)
        string beaten;
        try { beaten = HomelessRaids.Install(c.Harmony); }
        catch (Exception e) { beaten = $"off ({e.GetType().Name}: {e.Message})"; }
        if (beaten != "on") c.LogError($"raids of beaten nations {beaten}: a nation without a town may still raid you");
        // (3.25.0) a people that thinks well of the player sends no raid (FriendlyRaids.cs); fogmen talk and join for meat (Fogmen.cs)
        string friends;
        try { friends = FriendlyRaids.Install(c.Harmony); }
        catch (Exception e) { friends = $"off ({e.GetType().Name}: {e.Message})"; }
        if (friends != "on") c.LogError($"raids of friends {friends}: the Mist Ghouls may raid you whatever they think of you");
        if (f.Edition is null)
        {
            try { Fogmen.Register(c); }
            catch (Exception e) { c.LogError($"fogmen: {e.GetType().Name} {e.Message} (they answer as in UWE)"); }
            // (3.26.0) the Butcher's Block gives bones and meat for a body (Butchery.cs)
            string block;
            try { block = Butchery.Install(c.Harmony, c.Data); }
            catch (Exception e) { block = $"off ({e.GetType().Name}: {e.Message})"; }
            if (block != "on") c.LogError($"the Butcher's Block {block}: it only clears bodies away");
        }
        // (3.14.0) UWE's grind, by the player's choice (UweEase.cs)
        string grind;
        try { grind = UweEase.Install(c.Harmony, c.Data, Options.Live); }
        catch (Exception e) { grind = $"as UWE ({e.GetType().Name}: {e.Message})"; c.LogError($"UWE's grind {grind}"); }
        c.Log($"rescue raids need their leader held {rescues} ({RescueGate.Leaders.Count}); UWE's grind: {grind}");
        // (3.15.0) taken towns stay taken, the tribes' towns, and the Drifters' peace (TownKeep.cs, DrifterPeace.cs)
        string keep, peace;
        try { keep = TownKeep.Install(c.Harmony, c.Data); }
        catch (Exception e) { keep = $"off ({e.GetType().Name}: {e.Message})"; }
        if (keep != "on") c.LogError($"taken towns {keep}: another mod's version may take a town you took");
        try { peace = DrifterPeace.Install(c.Harmony); }
        catch (Exception e) { peace = $"off ({e.GetType().Name}: {e.Message})"; }
        if (peace != "on") c.LogError($"Drifters' peace {peace}: one Drifter's fight may turn a people against them all");
        // (3.18.0) a taken town's banners are its holder's (Banners.cs)
        string banners;
        try { banners = Banners.Install(c.Harmony, c.Data); }
        catch (Exception e) { banners = $"off ({e.GetType().Name}: {e.Message})"; }
        if (banners != "on") c.LogError($"banners of taken towns {banners}: a taken town keeps its first owner's banners");
        c.Log($"taken towns stay taken {keep}; Drifters keep out of feuds {peace}; banners follow the holder {banners}");
        // (3.21.0) the armies march under their banners (WarBanners.cs); the normal KUO only
        if (f.Edition is null)
        {
            string marching;
            try { marching = WarBanners.Install(c.Harmony, c.Data, c.RngPurpose); }
            catch (Exception e) { marching = $"off ({e.GetType().Name}: {e.Message})"; }
            if (marching != "on") c.LogError($"war banners {marching}: armies march without them");
            else c.Log($"war banners on: {Options.Live.WarBannerShare}% of every army's soldiers");
        }
        MapLayer.NationColours = facts.File.Nations.SelectMany(n => n.Factions.Select(f => (Name: facts.FactionName(f), n.Colour)))
            .GroupBy(x => x.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => MapLayer.Hex(g.First().Colour), StringComparer.Ordinal);

        // (3.4.0) a nation's diplomat sells no favour to whoever serves it
        string diplomats = ServiceStates.Register(c, facts);

        var roster = Recruiters.Register(c, facts);
        c.AddSystem(PoliticsSystem.SystemName, build => { TownHands.Data = build.Data; Household.Reset(); return PoliticsSystem.Current = new PoliticsSystem(facts, build.Data, roster); },
            SystemAnchor.Before(StandardParts.Population));
        c.AddUi(new ChronicleWindow());
        string map = MapLayer.Install(c);
        c.AddDebugCommand("Kuo Living World: chronicle", _ => Status());
        c.AddDebugCommand("Kuo Living World: open or close the chronicle", _ => { ChronicleState.Open = !ChronicleState.Open; return ChronicleState.Open ? "chronicle open" : "chronicle closed"; });
        c.AddDebugCommand("Kuo Living World: wars", _ => WarStatus());
        c.Log($"economy x{facts.EconomyFactor:0.##} ({facts.EconomyNote}); garrisons counted in the game for {defenceCounted} of {f.Defence.Count} towns, " +
              (defenceDiffer == 0 ? "all as the overhaul's build" : $"{defenceDiffer} differ from the overhaul's build (most: {defenceExample})") +
              $"; squads x{facts.GarrisonScale:0.##} in all, armies sized to match");
        c.Log($"ready: {f.Leaders.Count} leaders, {f.Towns.Count} town tables, {f.Recovery.Count} recovery clocks, " +
              $"{f.Nations.Count} nations, {f.Wars.Count} wars, {f.Conquests.Count} conquest markers (wars {wars}, hosts' targets {targets}, blows {blows}, armies not wanted {bounties}); {f.CommonCauses.Count} common causes; musters {(f.Muster is null ? "not in the facts" : "on")}, ambushes {(f.Sortie is null ? "not in the facts" : "on")}; captives at the hand-over {held}; shopkeepers {shops}; open buildings {homes}; " +
              $"diplomats refuse their own {diplomats}; " +
              $"political map {map}; chronicle box {box}, text {wrap}, key {keys}; prisoners {captives}, towns changing hands {fresh}, old towns repaired {repair}; " +
              $"research prerequisites {research}; peoples {(KenshiRacesOn ? "on" : $"off ({peoplesLeftOut} facts left out)")}; outlaw leaders {outlaws}; facts build {(f.Build.Length >= 12 ? f.Build[..12] : f.Build)}");
    }

    /// <summary>(KUO Standalone) The .mod of the overhaul's edition, for the player's messages.</summary>
    internal static string OwnFile(FactsFile f) => f.Edition?.File ?? "Kenshi Ultimate Overhaul.mod";

    internal static string WarStatus()
    {
        if (PoliticsSystem.Current is not { } sys) return "Kuo Living World: no world yet";
        var v = sys.WarView;
        return $"Kuo Living World wars: {v.Won} assaults won, {v.Lost} lost; " + string.Join("; ", v.Wars) +
               (v.Served.Length > 0 ? $"; you serve {v.Served}" : "");
    }

    internal static string Status()
    {
        if (PoliticsSystem.Current is not { } sys) return "Kuo Living World: no world yet";
        var v = sys.Chronicle.Published;
        string problems = Facts is { Problems.Count: > 0 } f ? $"; problems: {string.Join("; ", f.Problems)}" : "";
        return $"Kuo Living World: day {v.Day}, {v.Leaders} leaders, {sys.Chronicle.TrackedSites} towns, {v.News.Count} news, {v.Clocks} ruins on the clock, " +
               $"{v.Sites.Count(s => s.Faction != s.SeenFaction || s.Condition != s.SeenCondition)} changes not yet seen{problems}";
    }
}
