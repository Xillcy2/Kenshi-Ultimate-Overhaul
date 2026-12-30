using KuoLivingWorld;
using Meitou.Simulation;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.5.0, a Discord report of 2026-12-02: "Importing resets career progress for me. Faction I'm serving is deselected and merits go back to 0.")
/// The career of a save imported into a new world, on the fake world of the war checks (<see cref="FakeWar"/>: towns T of N1 and E of N2, E falls to
/// N1 when its conquest marker CE dies). A career is made in one world and saved as the game saves it (the politics entry in the mod's sidecar file
/// beside the save), then taken over by the career of a new world (<see cref="PoliticsSystem.TakeCareer"/>, what World ready runs after an import):
/// the nation served, merit, ranks, pay, a town governed while its nation holds it, the engine's faction rank (an import without the relations
/// sets it to 0); nothing paid twice; the settings; what a career from another build or a damaged file gives.
/// </summary>
static class ImportRules
{
    static int failures, passes;
    static readonly string[] Sites = ["T", "E"];
    static readonly Facts F = WarRulesCheck.Facts(chance: 0);     // no assault rolls: nothing moves by itself

    static void Check(bool ok, string what)
    {
        if (ok) passes++;
        else { failures++; Console.WriteLine($"FAIL  {what}"); }
    }

    sealed record Side(FakeWar G, Chronicle C, Warfare W, Career K, Options O);

    static Side Make(Options? o = null)
    {
        var options = o ?? new Options();
        var g = new FakeWar();
        var c = new Chronicle(F, Sites, () => options);
        var (w, k) = PoliticsSystem.Wire(F, c, () => options);
        return new Side(g, c, w, k, options);
    }

    /// <summary>A career in N1's service: a Captain (three ranks, their purses and relation), and Emberhold won at the player's side and given to
    /// govern.</summary>
    static Side Served()
    {
        var a = Make();
        a.C.Step(a.G);
        a.K.Serve(a.G, "N1");
        a.K.Earn(a.G, "N1", 250, "for the check");
        a.G.Set("CE", 0);
        a.K.AssaultEnded(a.G, new Assault { Nation = "N1", Faction = "F1", Town = "E", Enemy = "N2", PlayerSaw = true, Kind = OpKind.Siege }, 1, true);
        return a;
    }

    /// <summary>The politics entry as the game's save gets it (<see cref="PoliticsSystem.Write"/> writes these three first, then more).</summary>
    static byte[] Entry(Side s)
    {
        var ms = new MemoryStream();
        PoliticsSystem.WriteAll(ms, s.C, s.W, s.K);
        ms.Write([7, 7, 7]);       // what follows the career in a real entry (the recruiters, the town repair) is never read here
        return ms.ToArray();
    }

    /// <summary>A sidecar file as the game writes it (meitou-mods/&lt;id&gt;.dat: MTMD, version 1, the entries).</summary>
    static byte[] Sidecar(params (string Name, byte[] Data)[] entries)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(0x444D544Du);
            w.Write(1);
            w.Write(entries.Length);
            foreach (var (name, data) in entries) { w.Write(name); w.Write(data.Length); w.Write(data); }
        }
        return ms.ToArray();
    }

    static ulong HashOf(Career k)
    {
        var h = new StateHasher();
        k.Hash(ref h);
        return h.Value;
    }

    static bool SameMerit(Career a, Career b) => a.Merit.Count == b.Merit.Count && a.Merit.All(kv => b.Merit.TryGetValue(kv.Key, out int m) && m == kv.Value);

    internal static int Run()
    {
        var a = Served();
        Check(a.K.Served == "N1" && a.K.RankIn("N1") == 3 && a.K.Fiefs.Count == 1 && a.G.Rank.GetValueOrDefault("F1") == 3 && a.K.Paid > 0,
            $"the career to import: a Captain of N1 governing Emberhold (rank {a.K.RankIn("N1")}, {a.K.Fiefs.Count} towns, faction rank {a.G.Rank.GetValueOrDefault("F1")}, paid {a.K.Paid})");
        byte[] entry = Entry(a);

        // 1. The file beside the save: found by the mod's id, read by its format.
        string dir = Path.Combine(Path.GetTempPath(), "kuo-import-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "meitou-mods"));
            File.WriteAllBytes(Path.Combine(dir, "meitou-mods", "KuoCode.dat"), Sidecar(("someone else", [1, 2, 3]), (PoliticsSystem.SystemName, entry)));
            byte[]? got = PoliticsSystem.SidecarEntry(dir, "KuoCode", out string why);
            Check(got is not null && got.SequenceEqual(entry), $"the politics entry is read from the imported save's sidecar ({why})");
            Check(PoliticsSystem.SidecarEntry(dir, "SomeOtherMod", out why) is null && why.Contains("without the overhaul", StringComparison.Ordinal),
                $"  a save with no file of the mod: nothing, and why ({why})");
            Check(PoliticsSystem.SidecarEntry(null, "KuoCode", out why) is null && why.Length > 0, $"  no folder told: nothing, and why ({why})");
            File.WriteAllBytes(Path.Combine(dir, "meitou-mods", "KuoCode.dat"), Sidecar(("someone else", [1, 2, 3])));
            Check(PoliticsSystem.SidecarEntry(dir, "KuoCode", out why) is null && why.Contains("no politics", StringComparison.Ordinal),
                $"  a file without the politics entry: nothing, and why ({why})");
        }
        finally { Directory.Delete(dir, recursive: true); }
        bool Throws(byte[] file) { try { PoliticsSystem.ReadSidecar(file); return false; } catch (InvalidDataException) { return true; } }
        Check(Throws([1, 2, 3, 4, 5, 6, 7, 8]) && Throws(Sidecar((PoliticsSystem.SystemName, entry))[..20]), "  a file that is not one, or is cut short, is refused (logged, the career starts afresh)");

        // 2. A new world that kept nothing of the relations (the engine's faction rank is 0) and in which N1 holds Emberhold.
        var b = Make();
        b.G.Set("CE", 0);
        string note = PoliticsSystem.TakeCareer(F, Sites, b.K, b.G, entry, b.O, out var lines);
        Check(b.K.Served == "N1" && SameMerit(a.K, b.K) && b.K.RankIn("N1") == 3 && b.K.Paid == a.K.Paid, $"the career comes with the import: N1, the same merit, rank and pay ({note})");
        Check(b.K.Fiefs.Count == 1 && b.K.Fiefs[0].Town == "E" && b.K.Fiefs[0].Since == a.K.Fiefs[0].Since, "  and Emberhold, which N1 still holds");
        Check(HashOf(b.K) == HashOf(a.K), "  the career hashes as the one saved");
        Check(b.G.Rank.GetValueOrDefault("F1") == 3, $"  the faction rank the import reset is raised back to the career's (3: {b.G.Rank.GetValueOrDefault("F1")})");
        Check(b.G.Money == 0 && b.G.Relation.Count == 0, $"  nothing paid twice: no purse ({b.G.Money}), no relation ({b.G.Relation.Count})");
        Check(lines.Count > 0 && lines[0].Contains("you serve The First Realm as a Captain (", StringComparison.Ordinal), $"  the news says so ({(lines.Count > 0 ? lines[0] : "none")})");
        Check(lines.Any(l => l.Contains("know you as a Captain again", StringComparison.Ordinal)) && lines.Any(l => l.Contains("still govern Emberhold", StringComparison.Ordinal)),
            $"  and names the rank and the town ({string.Join(" | ", lines)})");
        Check(b.W.Won == 0 && b.C.News.Count == 0, "  the wars and the chronicle stay as made (they start afresh, as the game's world does)");

        // 3. The career goes on in the new world: pay on its day, the town's tribute, merit added to the merit brought.
        b.C.Step(b.G);
        for (int i = 0; i < 24 * 8; i++) { b.G.GameHours += 1; b.C.Step(b.G); }
        Check(b.G.Money > 0 && b.C.News.Any(n => n.Text.StartsWith("Your pay as a Captain", StringComparison.Ordinal)) && b.C.News.Any(n => n.Text.StartsWith("Tribute from Emberhold", StringComparison.Ordinal)),
            $"  the pay and the tribute come in the new world ({b.G.Money} cats in 8 days)");
        int before = b.K.Merit["N1"];
        b.K.Earn(b.G, "N1", 10, "for the check");
        Check(b.K.Merit["N1"] == before + 10, "  new merit adds to the merit brought");

        var secondImport = Make();
        secondImport.G.Set("CE", 0);
        PoliticsSystem.TakeCareer(F, Sites, secondImport.K, secondImport.G, Entry(b), secondImport.O, out _);
        Check(secondImport.K.Served == "N1" && SameMerit(secondImport.K, b.K)
              && secondImport.K.RankIn("N1") == b.K.RankIn("N1") && secondImport.K.Paid == b.K.Paid,
            "saving after an import and importing again keeps the updated merit, rank and pay");

        // 4. The relations came with the import (the faction rank is still 3): it is not raised again.
        var c = Make();
        c.G.Set("CE", 0);
        c.G.Rank["F1"] = 3;
        PoliticsSystem.TakeCareer(F, Sites, c.K, c.G, entry, c.O, out lines);
        Check(c.G.Rank["F1"] == 3 && !lines.Any(l => l.Contains("again", StringComparison.Ordinal)), $"an import that kept the relations: the faction rank stays 3 ({c.G.Rank["F1"]})");

        // 5. Emberhold is N2's again in the new world (Import Dead NPCs off: the conquest marker lives): the town is not governed.
        var d = Make();
        PoliticsSystem.TakeCareer(F, Sites, d.K, d.G, entry, d.O, out lines);
        Check(d.K.Served == "N1" && d.K.Fiefs.Count == 0 && lines.Any(l => l == "You no longer govern Emberhold: The First Realm do not hold it in this world."),
            $"a town its nation does not hold in the new world is not governed, and the news says why ({string.Join(" | ", lines)})");
        d.C.Step(d.G);
        for (int i = 0; i < 24 * 8; i++) { d.G.GameHours += 1; d.C.Step(d.G); }
        Check(!d.C.News.Any(n => n.Text.Contains("Emberhold", StringComparison.Ordinal)), "  and no tribute or loss of it is told later");

        // 6. The settings: off, the career starts afresh.
        foreach (var off in new[] { new Options { CareerImport = false }, new Options { CareerOn = false } })
        {
            var e = Make(off);
            note = PoliticsSystem.TakeCareer(F, Sites, e.K, e.G, entry, off, out lines);
            Check(e.K.Served == "" && e.K.Merit.Count == 0 && lines.Count == 0 && e.G.Rank.Count == 0 && note.Contains("setting", StringComparison.Ordinal),
                $"{(off.CareerOn ? "Keep your career when you import" : "the career")} off: nothing is brought ({note})");
        }

        // 7. A career of a build whose nations these facts do not know (N9): that nation and its town are left behind, the rest comes.
        var odd = new MemoryStream();
        using (var w = new BinaryWriter(odd, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(-PoliticsSystem.SaveVersion);
            w.Flush();
            a.C.Write(odd);
            a.W.Write(w);
            w.Write(Career.SaveVersion);
            w.Write("N9"); w.Write(3); w.Write(3); w.Write(1234L);
            w.Write(2); w.Write("N1"); w.Write(50); w.Write("N9"); w.Write(300);
            w.Write(1); w.Write("N9"); w.Write(3);
            w.Write(1); w.Write("Z"); w.Write("N9"); w.Write(3); w.Write(3);
        }
        var f = Make();
        note = PoliticsSystem.TakeCareer(F, Sites, f.K, f.G, odd.ToArray(), f.O, out lines);
        Check(f.K.Served == "" && f.K.Merit.Count == 1 && f.K.Merit["N1"] == 50 && f.K.Fiefs.Count == 0 && f.G.Rank.Count == 0 && f.K.Paid == 1234,
            $"an unknown nation's service, merit, rank and town are left behind; N1's merit and the pay come ({note})");
        Check(lines.Count == 1 && lines[0].StartsWith("Your merit came with you", StringComparison.Ordinal), $"  the news: merit, no service ({string.Join(" | ", lines)})");
        f.C.Step(f.G);
        for (int i = 0; i < 24 * 8; i++) { f.G.GameHours += 1; f.C.Step(f.G); }
        Check(f.G.Money == 0, "  no pay without a service");

        // 8. A sidecar with no career (a Phase 9 save: the chronicle alone): the career starts afresh.
        var p9 = new MemoryStream();
        a.C.Write(p9);
        var h = Make();
        note = PoliticsSystem.TakeCareer(F, Sites, h.K, h.G, p9.ToArray(), h.O, out lines);
        Check(h.K.Served == "" && lines.Count == 0 && note.Contains("no career", StringComparison.Ordinal), $"a save with no career in it: the career starts afresh ({note})");

        // 9. Nobody served: merit kept, service none.
        var n = Make();
        n.C.Step(n.G);
        n.K.Serve(n.G, "N2");
        n.K.Earn(n.G, "N2", 45, "for the check");
        n.K.Serve(n.G, "");
        var m = Make();
        PoliticsSystem.TakeCareer(F, Sites, m.K, m.G, Entry(n), m.O, out lines);
        Check(m.K.Served == "" && m.K.Merit.GetValueOrDefault("N2") == 45 && m.G.Rank.GetValueOrDefault("F2") == 1,
            $"a player who left the service keeps the merit and the rank reached, and serves no nation ({string.Join(" | ", lines)})");

        // 10. (3.25.0) the leaders who sat in a jail: prisoners again, unless they came with the player's people or the player left the dead behind
        var saved = new Dictionary<string, (byte, bool)> { ["DEAD"] = (0, true), ["JAILED"] = (2, true), ["TAKEN"] = (2, false), ["MINE"] = (2, true), ["FREE"] = (1, false) };
        byte? Now(string id) => id switch { "DEAD" => 0, "MINE" => 1, _ => null };
        var again = PoliticsSystem.Jailed(saved, Now, deadKept: true).OrderBy(l => l.Id).ToList();
        Check(again.SequenceEqual([("JAILED", true), ("TAKEN", false)]), $"jailed leaders are prisoners again, with whose doing it was ({string.Join(", ", again)})");
        Check(PoliticsSystem.Jailed(saved, _ => null, deadKept: false).Count == 0, "  not when the import left the dead leaders behind (everyone starts afresh)");
        saved.Remove("DEAD");
        Check(PoliticsSystem.Jailed(saved, _ => null, deadKept: false).Count == 3, "  a save with no dead leader still brings its prisoners");
        var jail = Make();
        jail.C.Step(jail.G);
        Check(jail.C.Leaders.Count > 0, $"  the chronicle knows its leaders ({jail.C.Leaders.Count})");

        Console.WriteLine($"{(failures == 0 ? "PASS" : "FAIL")}      import: {passes} checks passed, {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>"career &lt;save folder&gt;...": the career each save's sidecar holds, as an import would bring it (read only; the overhaul's real facts,
    /// a fake world in which every faction rank is 0 and every town is its own faction's).</summary>
    internal static int Show(string[] folders)
    {
        var facts = Facts.From(FactsFile.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "kuo-world.json"))), _ => true);
        string[] sites = [.. facts.File.Towns.Select(t => t.Town)];
        foreach (string folder in folders)
        {
            byte[]? entry;
            string why;
            try { entry = PoliticsSystem.SidecarEntry(folder, "KuoCode", out why); }
            catch (InvalidDataException e) { Console.WriteLine($"{folder}: unreadable ({e.Message})"); continue; }
            if (entry is null) { Console.WriteLine($"{folder}: {why}"); continue; }
            var o = new Options();
            var c = new Chronicle(facts, sites, () => o);
            var (_, k) = PoliticsSystem.Wire(facts, c, () => o);
            Console.WriteLine($"{folder}: {PoliticsSystem.TakeCareer(facts, sites, k, new FakeWar(), entry, o, out _)}");
            foreach (var line in k.Lines()) Console.WriteLine($"    {line}");
        }
        return 0;
    }
}
