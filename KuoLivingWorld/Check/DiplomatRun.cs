using System.Numerics;
using System.Text.Json;
using KuoLivingWorld;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace KuoLivingWorldCheck;

/// <summary>
/// (3.4.0, a Discord report of 2026-12-01: "Bought a lot of rep with the HNO ... I'm also in their employment as a simple recruit ... through
/// Marsha") The diplomats on the engine's own code and the real data: the player talks to each and every reply is tried, as deep as the
/// conversation goes, so a sale cannot hide behind one. A sale is a reply that takes cats and raises the relation; what each takes and gives is
/// read from the purse and the relation. Not covered here: the outpost deal (it needs a player town; the toolchain's checks read it), and the
/// claim of the states through the game's mod host (the live run).
/// </summary>
static class DiplomatRun
{
    static int fails, passes;
    static bool verbose;

    static void Line(bool ok, string what)
    {
        if (ok) passes++; else fails++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    }

    sealed record Who(string Name, string Record, string Faction, string Nation);

    static readonly Who Marsha = new("Marsha", "5011237-Universal Wasteland Expansion.mod", "42022-rebirth.mod", "holy-nation-outlaws");
    static readonly Who Koin = new("Koin", "58879-Dialogue.mod", "defaultEmpireFactionSID", "united-cities");
    static readonly Who Halle = new("Halle", "5011901-Universal Wasteland Expansion.mod", "2757432-Dune Rebels.mod", "");

    /// <summary>The Traders Guild's lifetime membership (the guild is of KUO's United Cities); the cheaper one needs an outpost.</summary>
    static readonly Who Yamdu = new("Yamdu", "59137-Dialogue.mod", "1088-gamedata.base", "united-cities");

    const string Member = "100,000 +75";
    const string Rich = "20,000 +7, 50,000 +15, 100,000 +35", Poor = "5,000 +1, 10,000 +3";

    internal static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("diplomats <order.json> [--show]   (--show: say what is for sale, judge nothing: an older .mod)"); return 2; }
        bool show = args.Contains("--show");
        verbose = args.Contains("--verbose");
        var order = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
        var install = GameInstall.Open(order.GetProperty("install").GetString()!);
        var lo = LoadOrder.BaseGame(install);
        lo.Entries.AddRange(order.GetProperty("mods").EnumerateArray().Select(m => new LoadOrderEntry(m.GetProperty("name").GetString()!, m.GetProperty("path").GetString()!)));
        var kuo = order.GetProperty("kuo");
        string path = kuo.GetProperty("path").GetString()!;
        lo.Entries.Add(new LoadOrderEntry(kuo.GetProperty("name").GetString()!, path));
        var setup = Determinism.LoadSetup(install, lo);

        var facts = FactsFile.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "kuo-world.json")));
        var states = new List<(string, ModWorldState)>();
        foreach (var f in facts.ServiceStates)
        {
            if (setup.Db.Find(f.State) is not { Type: FcsRecordType.WorldEventState }) { Line(false, $"{f.State} ({f.Nation}) is a world state of the .mod"); continue; }
            var s = new ModWorldState("KuoCode", f.State);
            ModWorldStates.Claim(s);                          // the game's mod host does this for ModContext.AddWorldState
            states.Add((f.Nation, s));
        }
        ServiceStates.Use(states);

        if (show)
        {
            foreach (var who in new[] { Marsha, Halle, Koin, Yamdu })
                foreach (int purse in new[] { 1_000_000, 15_000 })
                    Console.WriteLine($"info  {who.Name}, a purse of {purse:N0}, {(who.Nation.Length > 0 ? "serving the nation" : "serving no one")}: " +
                                      Sold(Explore(setup, who, who.Nation, purse)));
            return 0;
        }

        foreach (var who in new[] { Marsha, Halle, Koin })
        {
            Line(Sold(Explore(setup, who, "", 1_000_000)) is var rich && rich == Rich, $"{who.Name} sells a rich outsider: {rich}");
            Line(Sold(Explore(setup, who, "", 15_000)) is var poor && poor == Poor, $"{who.Name} sells a poorer outsider: {poor}");
        }
        foreach (var who in new[] { Marsha, Koin })
        {
            var t = Explore(setup, who, who.Nation, 1_000_000);
            Line(t.Sales.Count == 0, $"{who.Name} sells nothing to someone in the nation's service, whatever they answer ({t.Views} different sets of replies heard): {Sold(t)}");
            Line(t.Replies.Contains("I already serve you. Can I pay for better standing?"), "  they can ask for it");
            Line(!t.Replies.Any(r => r.Contains("alliance") || r.Contains("money option") || r.Contains("influence option")), "  and no reply leads to a sale");
            Line(t.Said.Any(x => x.Contains("earn it", StringComparison.OrdinalIgnoreCase)), "  the diplomat says it is earned");
            Line(t.Said.Any(x => x.StartsWith("A case of proving your use", StringComparison.Ordinal)), "  and whom to strike");
            Line(t.Said.Any(x => x.Contains("recruits and arms")), "  and what cats can do instead");
            Line(Sold(Explore(setup, who, who.Nation, 15_000)) == "nothing", "  a smaller purse buys nothing either");

            string other = who == Marsha ? Koin.Nation : Marsha.Nation;
            var o = Explore(setup, who, other, 1_000_000);
            Line(Sold(o) == Rich && !o.Replies.Any(r => r.StartsWith("I already serve you")), $"{who.Name} sells to someone who serves {other}: {Sold(o)}");
            foreach (bool career in new[] { false, true })
            {
                if (career) Options.Live.FavourEarned = false; else Options.Live.CareerOn = false;
                Options.Take();
                try
                {
                    var off = Explore(setup, who, who.Nation, 1_000_000);
                    Line(Sold(off) == Rich, $"{who.Name}, with {(career ? "the setting" : "the career")} off, sells as before: {Sold(off)}");
                }
                finally { Options.Live.FavourEarned = Options.Live.CareerOn = true; Options.Take(); }
            }
        }
        Guild(setup);
        Leaving(setup, states);
        Console.WriteLine($"{(fails == 0 ? "PASS" : "FAIL")}  diplomats: {passes} checks passed, {fails} failed");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>Yamdu's membership: sold to anyone but those in the United Cities' service; his talk about war stays for everyone.</summary>
    static void Guild(Determinism.Setup setup)
    {
        const string ask = "I already serve the Empire. Can I join the Traders Guild?", war = "Let's talk about war.";
        var open = Explore(setup, Yamdu, "", 1_000_000);
        Line(Sold(open) == Member && !open.Replies.Contains(ask), $"Yamdu sells an outsider the membership: {Sold(open)}");
        var own = Explore(setup, Yamdu, Yamdu.Nation, 1_000_000);
        Line(own.Sales.Count == 0, $"Yamdu sells nothing to someone in the United Cities' service, whatever they answer ({own.Views} different sets of replies heard): {Sold(own)}");
        Line(own.Replies.Contains(ask) && !own.Replies.Any(r => r.Contains("alliance") || r.Contains("sign me up")), "  they can ask, and no reply leads to the membership");
        Line(own.Said.Any(x => x.Contains("for outsiders")), "  he says why");
        Line(open.Replies.Contains(war) && own.Replies.Contains(war) && open.Said.Where(x => x.Contains("Stone Golem")).All(own.Said.Contains),
            "  his talk about war is the same for both");
        var other = Explore(setup, Yamdu, Marsha.Nation, 1_000_000);
        Line(Sold(other) == Member, $"Yamdu sells it to someone who serves {Marsha.Nation}: {Sold(other)}");
        Options.Live.FavourEarned = false;
        Options.Take();
        try { Line(Sold(Explore(setup, Yamdu, Yamdu.Nation, 1_000_000)) is var off && off == Member, $"Yamdu, with the setting off, sells as before: {off}"); }
        finally { Options.Live.FavourEarned = true; Options.Take(); }
    }

    static string Sold(Told t) => t.Sales.Count == 0 ? "nothing" : string.Join(", ", t.Sales.Order().Select(s => $"{s.Cost:N0} +{s.Gain:0.##}"));

    /// <summary>Entering and leaving the service in one world: the state follows, and nothing is left behind (so nothing is hashed or saved).</summary>
    static void Leaving(Determinism.Setup setup, List<(string Nation, ModWorldState State)> states)
    {
        using var w = NewWorld(setup);
        var hno = states.Single(s => s.Nation == Marsha.Nation).State;
        var uc = states.Single(s => s.Nation == Koin.Nation).State;
        ServiceStates.Step(w, "");
        Line(w.ModStatesOrNull is null, "a world without service has no mod states at all");
        ServiceStates.Step(w, Marsha.Nation);
        Line(hno.Value(w) == true && uc.Value(w) is null, "entering a service sets that nation's state only");
        ServiceStates.Step(w, Koin.Nation);
        Line(hno.Value(w) is null && uc.Value(w) == true, "changing it moves it");
        ServiceStates.Step(w, "shek-kingdom");
        Line(hno.Value(w) is null && uc.Value(w) is null && w.ModStatesOrNull is not { Count: > 0 }, "a nation without a diplomat, or leaving, clears both");
    }

    sealed class Told
    {
        internal readonly SortedSet<(long Cost, float Gain)> Sales = [];
        internal readonly HashSet<string> Replies = [], Said = [];
        internal int Views;
    }

    static World NewWorld(Determinism.Setup setup)
    {
        var systems = StandardSystems.Build(setup.Data, setup.Walk, new StandardSystemOptions { SynchronousPaths = true, Population = new PopulationSettings { Background = false } }).Systems;
        return new World(new WorldSettings { Seed = 1, Threads = 1, PublishSnapshots = false, TickSeconds = 1f / 30 }, setup.Walk, systems);
    }

    /// <summary>Talks to the diplomat again and again until every reply of every line heard was tried (a sale ends its walk and is undone).</summary>
    static Told Explore(Determinism.Setup setup, Who who, string served, long purse)
    {
        var told = new Told();
        var relations = setup.Data.Relations;
        relations.Reset();
        using var w = NewWorld(setup);
        try
        {
            var pop = w.Systems.OfType<PopulationSystem>().Single();
            var talk = w.Systems.OfType<DialogueSystem>().Single();
            int f = relations.IndexOf(who.Faction), player = setup.Data.PlayerFaction;
            var at = new Vector2(-150000, -150000);                  // open country, no town
            var man = pop.SpawnSandbox(w, "510-gamedata.base", at, player: true, faction: null);
            var npc = pop.SpawnSandbox(w, who.Record, at + new Vector2(14, 0), player: false, faction: f);

            void Tick(int n = 1)
            {
                for (; n > 0; n--) { ServiceStates.Step(w, served); w.RunTick(); }
            }

            void Reset()
            {
                w.Player.Money = purse;
                relations.Reset();
                relations.Set(f, player, 0);
            }

            ConversationView? Start()
            {
                w.Commands.Enqueue(new EndConversation { Tick = w.Tick });
                Tick(2);
                Reset();
                w.Commands.Enqueue(new TalkOrder(man, npc) { Tick = w.Tick });
                for (int i = 0; i < 300 && talk.PublishConversation() is null; i++) Tick();
                return talk.PublishConversation();
            }

            ConversationView? Choose(int i)
            {
                w.Commands.Enqueue(new DialogueChoice(i) { Tick = w.Tick });
                Tick();
                return talk.PublishConversation();
            }

            Tick(60);                                                // the population reads the world states
            // The engine picks at random between equal answers ("There are three ways" or "And how do you propose to go ahead?"), so a path
            // cannot be walked again by its numbers. Walk instead, always on an untried reply of the line heard (else on any), until 40 walks in a
            // row find no untried one.
            var tried = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var any = new Random(1);
            for (int dry = 0, walks = 0; dry < 40; dry++)
            {
                if (++walks > 4000) { Line(false, $"{who.Name}: the conversation ends"); break; }
                var view = Start();
                if (view is null) { Line(false, $"{who.Name} talks to the player"); break; }
                for (int step = 0; view is not null && step < 20; step++)
                {
                    told.Said.Add(view.Text);
                    string heard = string.Join("|", view.Choices);
                    if (!tried.TryGetValue(heard, out var done))
                    {
                        tried[heard] = done = new HashSet<string>(StringComparer.Ordinal);
                        if (verbose) Console.WriteLine($"info      {view.Text} -> {string.Join(" | ", view.Choices)}");
                    }
                    int i = Enumerable.Range(0, view.Choices.Count).FirstOrDefault(k => !done.Contains(view.Choices[k]), -1);
                    if (i < 0) i = any.Next(view.Choices.Count);
                    if (done.Add(view.Choices[i])) dry = -1;
                    told.Replies.Add(view.Choices[i]);
                    Reset();
                    var next = Choose(i);
                    long cost = purse - w.Player.Money;
                    float gain = relations.Get(f, player);
                    if (cost != 0 || gain != 0)
                    {
                        told.Sales.Add((cost, gain));                // also one that takes no cats, or only takes them
                        break;
                    }
                    view = next;
                }
            }
            told.Views = tried.Count;
        }
        finally { relations.Reset(); }
        return told;
    }
}
