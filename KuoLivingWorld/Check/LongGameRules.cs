using KuoLivingWorld;

namespace KuoLivingWorldCheck;

/// <summary>(3.20.0) The long game (Balance.cs) over the fake world of the other war rules: Testville is the First Realm's, Emberhold the Second's.</summary>
static class LongGameRules
{
    static int failures, passes;
    static void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "pass" : "FAIL")}  {what}"); if (ok) passes++; else failures++; }

    sealed record Rig(FakeWar G, Chronicle C, Warfare W, Career K, Options O);

    static Rig Make(Func<FactsFile, FactsFile>? edit = null, Action<FakeWar>? world = null, Options? o = null)
    {
        o ??= new Options { ByStrength = false, Skirmishes = false, ShelterDays = 0 };
        var file = WarRulesCheck.Facts(1).File;
        var facts = Facts.From(edit?.Invoke(file) ?? file);
        var g = new FakeWar { ForceRoll = 0 };
        world?.Invoke(g);
        var c = new Chronicle(facts, ["T", "E"], () => o);
        var (w, k) = PoliticsSystem.Wire(facts, c, () => o);
        c.Step(g);
        return new Rig(g, c, w, k, o);
    }

    static void Days(Rig r, int days) { for (int h = 0; h < days * 24; h++) { r.G.GameHours += 1; r.C.Step(r.G); r.W.Watch(r.G); } }
    static int Told(Rig r, string text) => r.C.News.Count(n => n.Text.Contains(text));
    static int Camps(Rig r, int target) => r.G.Camps.Count(c => c.Target == target);
    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;
    static List<NationFact> With(FactsFile f, string key, Func<NationFact, NationFact> edit) => f.Nations.Select(n => n.Key == key ? edit(n) : n).ToList();

    internal static int Run()
    {
        failures = passes = 0;
        // shelter
        FactsFile Small(FactsFile f) => f with { Balance = new LongGameFacts(), Nations = With(f, "N1", n => n with { Sheltered = true }) };
        var s = Make(Small, o: new Options { ByStrength = false, Skirmishes = false, ShelterDays = 10 });
        Days(s, 9);
        Check(Camps(s, 0) == 0 && Camps(s, 1) > 0, "a sheltered power's own town is not stormed in the first days, its enemy's is");
        Check(s.W.Lines(s.G).Any(l => l.Contains("Until day 10") && l.Contains("First Realm")), "the Wars page says until when");
        Days(s, 12);
        Check(Camps(s, 0) > 0, "after them the war comes to it");
        var never = Make(Small);
        Days(never, 9);
        Check(Camps(never, 0) > 0, "0 days in the settings: never sheltered");

        // garrison floor and partners
        double men = Make().W.Men(Make().G, "N1");
        var floor = Make(f => f with { Nations = With(f, "N1", n => n with { GarrisonFloor = 6 }) });
        Check(men > 0 && Near(floor.W.Men(floor.G, "N1"), men * 2) && Near(floor.W.Men(floor.G, "N2"), men), "a garrison floor of 6 doubles a power of one 3-squad town, and only its");
        Check(Near(floor.W.Defence(floor.G, "T", 0, "N1", floor.O), 2 * Make().W.Defence(Make().G, "T", 0, "N1", floor.O)), "and its walls with it");
        var part = Make(f => f with { Nations = With(f, "N1", n => n with { Partners = new() { ["F1"] = 0.5 } }) });
        Check(Near(part.W.Men(part.G, "N1"), men * 0.5), "a partner's towns send half their men");

        // a front
        FactsFile Front(FactsFile f) => f with { Fronts = [new FrontFact { Name = "The Pass", Nations = ["N1", "N2"], Town = "T", Radius = 1000, Factor = 1.75, Guards = new() { ["N1"] = "G1", ["N2"] = "G2" } }] };
        var fr = Make(Front, g => { g.Set("G1", 1); g.Set("G2", 1); });
        double plain = Make().W.Defence(Make().G, "T", 0, "N1", fr.O);
        Check(Near(fr.W.Defence(fr.G, "T", 0, "N1", fr.O, "N2"), plain * 1.75), "a town of the front is 1.75 times harder for the other side to take while its holder's champion lives");
        Check(Near(fr.W.Defence(fr.G, "T", 0, "N1", fr.O, "N3"), plain) && Near(fr.W.Defence(fr.G, "T", 0, "N1", fr.O), plain), "no harder for anyone else");
        var wide = Make(f => Front(f) with { Fronts = [Front(f).Fronts[0] with { Radius = 0 }] }, g => { g.Set("G1", 1); g.Set("G2", 1); });
        Check(Near(wide.W.FrontFactor(wide.G, 1, "N2", "N1"), 1.75), "with no radius it holds for every town of theirs");
        Check(Near(fr.W.FrontFactor(fr.G, 1, "N2", "N1"), 1), "a town outside it is not");
        fr.G.Set("G1", 2);
        Check(Near(fr.W.Defence(fr.G, "T", 0, "N1", fr.O, "N2"), plain), "jailed: the line is broken");
        Check(Near(fr.W.FrontFactor(fr.G, 0, "N2", "N1"), 1.75), "the other side's still holds what it holds there");

        // a surge
        FactsFile Surge(FactsFile f) => f with { Surges = [new SurgeFact { Nation = "N1", Fallen = "BUG", Men = 0.5, Chance = 2, News = "The old enemy is gone." }] };
        var su = Make(Surge, g => g.Set("BUG", 1));
        double before = su.W.Manpower(su.G, "N1", su.O);
        Days(su, 1);
        double lossless = su.W.Men(su.G, "N1");
        su.G.Set("BUG", 0);
        Check(Near(su.W.Manpower(su.G, "N1", su.O) + su.W.LossOf("N1"), lossless * 1.5) && before > 0, "its old enemy dead, a nation has half as many men again");
        Days(su, 2);
        Check(Told(su, "The old enemy is gone.") == 1, "told once");
        var late = Make(Surge, g => g.Set("BUG", 0));
        Days(late, 3);
        Check(Told(late, "The old enemy is gone.") == 0, "a game where it was dead already is told nothing");
        var unknown = Make(Surge);
        Check(Near(unknown.W.Manpower(unknown.G, "N1", unknown.O), before), "a person the game does not know lets no one loose");

        // (3.25.0) spoils: a town full of captives arms whoever takes it, once each time its own people lose it
        FactsFile Spoil(FactsFile f) => f with { Spoils = [new SpoilsFact { Town = "E", Men = 40, News = "The cages stand open. {0} arm them.", Slavers = ["N3"], SlaverNews = "New masters." }] };
        var sp = Make(Spoil);
        Days(sp, 1);
        double none = sp.W.RecruitsOf("N1", sp.O);
        sp.W.SetTownConqueror(sp.G, "E", "N1");
        Check(none == 0 && Near(sp.W.RecruitsOf("N1", sp.O), 40) && Told(sp, "The cages stand open.") == 1, $"a town with captives: 40 recruits for whoever takes it, told once ({sp.W.RecruitsOf("N1", sp.O):0.#})");
        sp.W.SetTownConqueror(sp.G, "E", "N1");
        Check(Near(sp.W.RecruitsOf("N1", sp.O), 40), "  not again while they hold it");
        sp.W.SetTownConqueror(sp.G, "E", null);
        sp.W.SetTownConqueror(sp.G, "E", "N1");
        Check(sp.W.RecruitsOf("N1", sp.O) > 79, "  again once its own people had it back");
        sp.O.RebirthFalls = false;
        sp.W.SetTownConqueror(sp.G, "E", null);
        double held = sp.W.RecruitsOf("N1", sp.O);
        sp.W.SetTownConqueror(sp.G, "E", "N1");
        Check(Near(sp.W.RecruitsOf("N1", sp.O), held), "  none with \"Rebirth can be conquered\" off");

        // the Guild
        FactsFile Guild(FactsFile f) => f with { Defence = new() { ["T"] = 3, ["E"] = 6 }, Backer = new BackerFact { Faction = "TG", Leader = "LONG", Share = 0.15, Discount = 0.25 } };
        var gu = Make(Guild, g => g.Set("LONG", 1));
        Check(Near(gu.W.BackerFactor(gu.G, "N1", "N2", gu.O), 1.15) && Near(gu.W.BackerFactor(gu.G, "N2", "N1", gu.O), 1), "the weaker side fights 15% stronger, the stronger does not");
        Check(Near(gu.W.ChestShare(gu.G), 0.75), "recruits and arms cost a quarter less");
        gu.G.Relation["TG"] = -50;
        Check(Near(gu.W.ChestShare(gu.G), 1), "not for an enemy of the Guild");
        gu.G.Relation["TG"] = 0; gu.G.Set("LONG", 0);
        Check(Near(gu.W.BackerFactor(gu.G, "N1", "N2", gu.O), 1) && Near(gu.W.ChestShare(gu.G), 1), "its master dead: neither");

        // one siege at a time
        FactsFile Three(FactsFile f) => f with
        {
            Balance = new LongGameFacts { SiegesAtOnce = 1 },
            Factions = new(f.Factions) { ["F3"] = "The Third Folk" },
            Nations = [.. f.Nations, new NationFact { Key = "N3", Name = "The Third Realm", Factions = ["F3"] }],
            Wars = [new WarFact { A = "N1", B = "N2", Chance = 1 }, new WarFact { A = "N3", B = "N1", Chance = 1 }],
            Conquests = [.. f.Conquests, new ConquestFact { Town = "E", Name = "Emberhold", Nation = "N3", Faction = "F3", Marker = "C3", Record = "E.third", DefenceSquads = 3 },
                new ConquestFact { Town = "T", Name = "Testville", Nation = "N3", Faction = "F3", Marker = "CX", Record = "T.third", DefenceSquads = 3 }],
            WarCampaigns = new(f.WarCampaigns) { ["F3"] = "WAR3" },
            Towns = f.Towns.Select(t => t.Town == "E" ? t with { Rows = [.. t.Rows, new RowFact { Record = "E.third", Name = "Emberhold (held by N3)", Condition = "occupied", Faction = "F3" }] } : t).ToList(),
        };
        int Most(Rig r) { int m = 0; for (int h = 0; h < 24 * 25; h++) { r.G.GameHours += 1; r.C.Step(r.G); r.W.Watch(r.G); m = Math.Max(m, r.W.Assaults.Count(a => a.Kind == OpKind.Siege && a.Enemy == "N1")); } return m; }
        void ThirdHoldsE(FakeWar g) { g.Tables = (w, site) => site == 1 ? "E.third" : null; g.Current[1] = "E.third"; }
        void SecondToo(FakeWar g) { ThirdHoldsE(g); }
        int one = Most(Make(Three, SecondToo)), free = Most(Make(f => Three(f) with { Balance = null }, SecondToo));
        Check(one <= 1, $"never more than one siege against a nation at a time ({one}; without the rule {free})");

        // a ruin settled again
        FactsFile Ruin(FactsFile f) => f with
        {
            Balance = new LongGameFacts { SettleAfterDays = 5, SettleEveryDays = 20 }, Wars = [new WarFact { A = "N1", B = "N2", Chance = 0 }],
            Towns = f.Towns.Select(t => t.Town == "T" ? t with { Rows = [new RowFact { Record = "T.ruin", Name = "Testville", Condition = "ruined", Faction = "" }, new RowFact { Record = "T.set", Name = "Testville", Condition = "occupied", Faction = "F1" }] } : t).ToList(),
            Conquests = [f.Conquests[1], new ConquestFact { Town = "T", Name = "Testville", Nation = "N1", Faction = "F1", Marker = "CS", Record = "T.set", DefenceSquads = 4, Settles = true }],
        };
        void InRuins(FakeWar g) { g.Tables = (w, site) => site == 0 ? w.Unique("CS").State == 0 ? "T.set" : "T.ruin" : null; g.Current[0] = "T.ruin"; g.SetMarker("CE", true); g.Current[1] = "E.held"; }
        string Holder(Rig r) => r.C.HoldingNow(r.G, 0).Faction ?? "";
        var ru = Make(Ruin, InRuins);
        Days(ru, 3);
        Check(Holder(ru) != "F1", "a ruin stays one in the first days");
        Days(ru, 4);
        Check(Holder(ru) == "F1" && Told(ru, "The First Realm return to Testville") == 1, "then its old nation goes back to it, told once");
        var near = Make(Ruin, g => { InRuins(g); g.LoadedSites.Add(0); });
        Days(near, 9);
        Check(Holder(near) != "F1", "never while the player is near");
        near.G.LoadedSites.Clear(); near.O.NationsSettle = false; Days(near, 3);
        Check(Holder(near) != "F1", "setting off: it stays a ruin");
        near.O.NationsSettle = true; Days(near, 2);
        Check(Holder(near) == "F1", "on again: settled");
        var homeless = Make(Ruin, g => { InRuins(g); g.SetMarker("CE", false); g.Current[1] = "E"; });
        Days(homeless, 9);
        Check(Holder(homeless) != "F1", "a nation with no town settles none");

        // army cap
        var cap = new Options { MostSoldiers = 40 };
        double share = Warfare.HostShare(ru.G, cap, 60);
        Check(share is > 0 and < 1 && Near(Warfare.HostShare(ru.G, new Options(), 60), 1), $"at most 40 soldiers: a host of 60 forces is made at {share:0.00} of its size; no limit: whole");

        // a save made before the new wars: the wars after them move on, the ones before stay
        FactsFile Old(FactsFile f) => f with { Wars = [new WarFact { A = "N1", B = "N2", Chance = 0 }, new WarFact { A = Career.PlayerPower, B = "N1", Chance = 0 }] };
        FactsFile New(FactsFile f) => f with { Wars = [new WarFact { A = "N1", B = "N2", Chance = 0 }, new WarFact { A = "N2", B = "N1", Chance = 0, Added = true }, new WarFact { A = Career.PlayerPower, B = "N1", Chance = 0 }] };
        var old = Make(Old);
        old.W.SetTruceForCheck(0, 50); old.W.SetTruceForCheck(1, 60);
        byte[] Bytes(Warfare w) { var ms = new MemoryStream(); using (var b = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) w.Write(b); return ms.ToArray(); }
        var now = Make(New);
        string? note = now.W.Read(new BinaryReader(new MemoryStream(Bytes(old.W))));
        Check(note is null && now.W.TruceUntilForCheck(0) == 50 && now.W.TruceUntilForCheck(1) == 0 && now.W.TruceUntilForCheck(2) == 60, $"an older save's truces stay with their own wars ({note ?? "read"})");
        byte[] again = Bytes(now.W);
        var twice = Make(New);
        twice.W.Read(new BinaryReader(new MemoryStream(again)));
        Check(BitConverter.ToInt32(again, 0) == 11 && twice.W.TruceUntilForCheck(2) == 60 && Bytes(twice.W).SequenceEqual(again), "saved again (version 11) and read: not moved twice, the same bytes");
        Check(BitConverter.ToInt32(Bytes(old.W), 0) < 11, "facts without new wars write the versions they did");

        // (3.24.0) the wars that version added: 3.23.0's saves (version 11 here) and older ones both land on the right wars
        FactsFile Newest(FactsFile f) => New(f) with { Wars = [.. New(f).Wars.Take(2), new WarFact { A = "N2", B = "N1", Chance = 0, Later = true }, New(f).Wars[2]] };
        foreach (var (what, bytes) in new[] { ("before 3.20.0", Bytes(old.W)), ("of 3.20.0 to 3.23.0", again) })
        {
            var last = Make(Newest);
            string? said = last.W.Read(new BinaryReader(new MemoryStream(bytes)));
            Check(said is null && last.W.TruceUntilForCheck(0) == 50 && last.W.TruceUntilForCheck(2) == 0 && last.W.TruceUntilForCheck(3) == 60, $"a save {what}: its truces stay with their own wars ({said ?? "read"})");
            byte[] third = Bytes(last.W);
            var reread = Make(Newest);
            reread.W.Read(new BinaryReader(new MemoryStream(third)));
            Check(BitConverter.ToInt32(third, 0) == 13 && reread.W.TruceUntilForCheck(3) == 60 && Bytes(reread.W).SequenceEqual(third), $"a save {what}, saved again (version 13) and read: not moved twice");
        }
        Console.WriteLine($"long game: {passes} passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
