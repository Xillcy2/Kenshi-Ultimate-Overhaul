namespace KuoLivingWorld;

/// <summary>
/// The settings, on the game's own Settings screen (Mods page) through <c>AddSettings</c>. The page sets a property on the interface's thread; the
/// tick reads a copy taken in its serial step (<see cref="Snapshot"/>), so a change never lands in the middle of a political day.
/// </summary>
sealed class Options
{
    [Setting("Towns recover over time", Hint = "A ruin left alone is resettled by the people who held it, after the days below. Off: ruins stay ruins.")]
    public bool Recovery { get; set; } = true;

    [Setting("Days before a ruin is resettled", Hint = "Game days a town must lie in ruins before settlers return. 0 = the overhaul's own number for each town.",
        Min = 0, Max = 120, Step = 1)]
    public int RecoveryDays { get; set; }

    [Setting("Political map", Hint = "Colours every overhaul town on the world map by who holds it now, with a tooltip.")]
    public bool PoliticalMap { get; set; } = true;

    [Setting("Meitou UI theme", Hint = "Use Meitou panels, headers and buttons for KUO windows and the Chronicle box. Off keeps the original KUO look. Works with either game interface.")]
    public bool MeitouTheme { get; set; }

    [Setting("Chronicle box", Hint = "Where the chronicle box sits on the play screen. Hidden: no box (the chronicle key below still opens the big window).",
        Options = ["topRight", "topLeft", "bottomLeft", "bottomRight", "hidden"])]
    public string Button { get; set; } = "topRight";

    // (1.4.0) the chronicle on the keyboard: open the big window with the box hidden, and hide or show the box without the Settings screen
    [Setting("Chronicle key", Hint = "Opens or closes the big chronicle window, also with the box hidden. Ctrl and the key hide or show the chronicle box. Off: no key.",
        Options = ["N", "O", "G", "U", "V", "Off"])]
    public string ChronicleKey { get; set; } = "N";

    [Setting("Events always shown", Hint = "How many of the newest events the chronicle box always shows above its tabs.", Min = 1, Max = 5, Step = 1)]
    public int EventsShown { get; set; } = 3;

    [Setting("Lines in the tab box", Hint = "How many lines one page of the tab box shows (fewer when the screen has no room).", Min = 6, Max = 24, Step = 1)]
    public int TabLines { get; set; } = 12;

    [Setting("News kept", Hint = "How many news items the chronicle keeps in the save.", Min = 50, Max = 1000, Step = 50)]
    public int NewsKept { get; set; } = 300;

    // (Phase 10) nations at war and the player's career
    [Setting("Nations make war", Hint = "Nations at war send real assaults at each other's towns; a town changes hands only when an assault takes it. Off: no new assaults.")]
    public bool Wars { get; set; } = true;

    [Setting("How often nations attack", Hint = "Times the overhaul's chance per day that a nation at war starts an assault.", Min = 0.25f, Max = 4f, Step = 0.25f)]
    public float WarIntensity { get; set; } = 1f;

    [Setting("Truces change faction relations", Hint = "A truce clears the war between the two nations' factions (the game's end of war); the war breaks out again after it.")]
    public bool TrucesChangeRelations { get; set; } = true;

    [Setting("Days an army may march", Hint = "An assault that has not reached its town after this many days turns back.", Min = 1, Max = 10, Step = 1)]
    public int MarchDays { get; set; } = 4;

    // (3.20.0, a Discord thread of 2026-12-27) the long game (Balance.cs)
    [Setting("Days small powers are left alone", Hint = "No army storms the towns of the small rebel powers (the Flotsam Ninjas, the Holy Nation Outlaws, the Anti-Slavers, the Rebel Farmers) before this day of the game. They can still be raided. 0: never sheltered.", Min = 0, Max = 120, Step = 10)]
    public int ShelterDays { get; set; } = 30;

    [Setting("Nations settle their own ruins", Hint = "A nation with ruins of its own (in KUO Standalone the Shek Kingdom's in the Stenn Desert) goes back to them, one after the other. Off: ruins stay empty until you settle them.", VisibleWhen = nameof(SettlersShown))]
    public bool NationsSettle { get; set; } = true;

    // (3.18.0) a nation with no town left could never raise an army again
    [Setting("Fallen powers can return", Hint = "A power that has lost its last town, but still has a leader alive and free, rises in one of its own towns after the days below and drives the garrison out. Never in a town you hold or stand in. Needs \"Nations make war\". Off: it is gone for good.")]
    public bool Comebacks { get; set; } = true;

    [Setting("Days before a fallen power returns", Hint = "Game days it must be without a town before it may rise. It then rises within a few days. For 20 days after that no army storms the town.", Min = 5, Max = 120, Step = 5)]
    public int ComebackDays { get; set; } = 30;

    // (3.18.0) the flags on a taken town's buildings (Banners.cs)
    [Setting("Banners follow the town's holder", Hint = "The banners on a town's walls and buildings are those of whoever holds it now. None when they have no banner of their own, for your own faction, and in ruins. Off: the banners of the town's first owner stay.")]
    public bool HolderBanners { get; set; } = true;

    // (3.21.0) the armies' own banners (WarBanners.cs)
    [Setting("Soldiers with a banner in an army, percent", Hint = "How many soldiers of a war's armies and raiding parties wear their nation's banner on their back (the mod Sashimono). The armed people of a town raise theirs too when a siege stands at its walls. Only armies that appear after a change follow it. Lower is faster on a slow computer. 0: only the one or so per squad that Sashimono itself gives.", Min = 0, Max = 100, Step = 5, VisibleWhen = nameof(WarBannersShown))]
    public int WarBannerShare { get; set; } = 35;

    [Setting("Your armies' banner", Hint = "The banner the armies of your own faction (My Faction) march under, in your faction's colours. Needs the setting above.",
        Options = ["Crossed Cleavers", "Beak Thing", "Bonedog", "Bloody Hand", "Empty Bowl", "Beep", "Triquetra", "None"], VisibleWhen = nameof(WarBannersShown))]
    public string OwnWarBanner { get; set; } = "Crossed Cleavers";

    // (War by strength) how nations fight: by their strength, with skirmishes
    [Setting("Strength decides the war", Hint = "A nation storms towns only when it is strong enough; weaker ones raid and ambush patrols and caravans. Off: every nation storms towns as in 1.0.2.")]
    public bool ByStrength { get; set; } = true;

    [Setting("Skirmishes", Hint = "Raids on towns, ambushes of patrols and caravans, and battles in the field between nations at war. Off: sieges only.")]
    public bool Skirmishes { get; set; } = true;

    [Setting("Armies can use neutral towns", Hint = "Lets armies gather and extend their reach from neutral towns that are friendly or indifferent to them. Off: armies use their own territory, and pending musters at neutral towns are dismissed without a merit penalty.")]
    public bool NeutralStaging { get; set; }

    [Setting("How often skirmishes happen", Hint = "Times the overhaul's chance per day of ambushes and field battles.", Min = 0.25f, Max = 4f, Step = 0.25f)]
    public float SkirmishIntensity { get; set; } = 1f;

    // (1.2.0, the player's hand in the war) every part with its own setting; off, it does nothing
    [Setting("News of the war's turns", Hint = "A nation that grows strong enough to storm towns, or falls back to raids and ambushes, is news, with what changed it.")]
    public bool PostureNews { get; set; } = true;

    [Setting("The strong turn on a rising enemy", Hint = "When an enemy grows stronger, a nation strong enough to storm its towns marches on that enemy first for a while.")]
    public bool StrongReact { get; set; } = true;

    [Setting("Career in a nation's service", Hint = "Merit, ranks, pay and towns to govern for the nation you serve (CHRONICLE box > Career > Full).")]
    public bool CareerOn { get; set; } = true;

    // (3.4.0, a player report: "Bought a lot of rep with the HNO ... I'm also in their employment as a simple recruit")
    // (KUO Standalone, Task 2.6a) this row only on the normal KUO's page (FavourNormalShown): Marsha and The Hub are UWE's
    [Setting("Those who serve earn their standing", Hint = "While you serve a nation, its diplomat (Marsha in The Hub, Koin in Heft) sells you no favour, and in the United Cities' service Yamdu sells you no Traders Guild membership. Off: they sell it to you as to anyone.",
        VisibleWhen = nameof(FavourNormalShown))]
    public bool FavourEarned { get; set; } = true;

    // (KUO Standalone, Task 2.6a) the same setting on another edition's page, with a hint that names only the base game's diplomat: a Setting's hint
    // is fixed, so the edition gets a row of its own. It is FavourEarned itself, so the rule reads one value and a choice on either row is kept.
    [Setting("Those who serve earn their standing", Hint = "While you serve a nation, its diplomat (Koin in Heft) sells you no favour, and in the United Cities' service Yamdu sells you no Traders Guild membership. Off: they sell it to you as to anyone.",
        VisibleWhen = nameof(FavourEditionShown))]
    public bool FavourEarnedHere { get => FavourEarned; set => FavourEarned = value; }

    // (3.5.0, a player report: "Importing resets career progress for me. Faction I'm serving is deselected and merits go back to 0.")
    [Setting("Keep your career when you import", Hint = "Importing a save into a new world brings your career with it: the nation you serve, your merit and ranks, the towns you govern that their nation still holds, and the power you founded (Chronicle > My Faction). Off: the career starts afresh, like the wars.")]
    public bool CareerImport { get; set; } = true;

    // (3.25.0, a player report: "the Dust Bandits, Hill Marauders and Black Dragon Ninja's retake their towers when I import the game")
    [Setting("Jailed leaders stay jailed when you import", Hint = "The game's import remembers dead leaders and forgets jailed ones, so a leader you jailed is free again in the imported world and takes the old towers and towns back. On: whoever sat in a jail in the save you import is a prisoner in the new world too. Only when you import with Import Dead NPCs on.")]
    public bool JailedImport { get; set; } = true;

    [Setting("Call assaults", Hint = "From the rank of Sergeant you may call an assault of the nation you serve on an enemy town (Career > Full). If you are there, the fight decides it.")]
    public bool CallAssaults { get; set; } = true;

    [Setting("Pay for recruits and arms", Hint = "Your money can put recruits in the ranks of the nation you serve and arm its men (Career > Full).")]
    public bool WarChest { get; set; } = true;

    // (3.23.0, a Discord request: "help out ideologically aligned smaller factions ... missions ... contribute cats to their cause")
    [Setting("Help other powers", Hint = "Your money can put recruits in the ranks of a power you do not serve (Career > Other powers), and the nation you serve may ask you to stand with a friendly power in a siege or raid, for merit. Off: you can help only the nation you serve.")]
    public bool HelpPowers { get; set; } = true;

    [Setting("Alliances you broker", Hint = "From the rank of Commander you may broker an alliance of the nation you serve with another enemy of its enemy (Career > Full).")]
    public bool Alliances { get; set; } = true;

    // (3.9.0, a Discord question: "If a certain faction is having difficulty defending, why won't they seek aid or alliance from other factions?")
    [Setting("Nations of a common cause help each other", Hint = "A nation under siege, or that has just lost a town, calls on the nations that share its cause (the Holy Nation Outlaws and the Flotsam Ninjas against the Holy Nation; the Anti-Slavers and the Rebel Farmers against the United Cities). They count on each other's strength against the common enemy for a while, and strike its nearest towns at the same time, which draws its armies off. Off: each fights alone (an alliance you broker still holds).",
        VisibleWhen = nameof(CommonCauseShown))]
    public bool CommonCause { get; set; } = true;

    // (3.10.0, a Discord request: "staging areas for raids, sieges etc. ... with consequences for not showing up with sufficient manpower")
    [Setting("Musters before your nation's attacks", Hint = "While you serve a nation and your people could get there in time, it summons you before it marches: be at its muster town with as many of your people as your rank asks when the army leaves (Career > Field orders). The army forms up there and marches from there. Answering earns merit; coming short or missing it costs merit, and failing three in a row brings a reprimand, five a dismissal. Off: armies march at once and nobody is summoned.",
        VisibleWhen = nameof(MustersShown))]
    public bool Musters { get; set; } = true;

    // (3.10.0, the owner: "make it a setting")
    [Setting("Raids are mustered too", Hint = "With musters on, your nation's raids summon you too, asking half the people a siege asks. Off: only sieges and the assaults you call are mustered; raids march at once.",
        VisibleWhen = nameof(MustersShown))]
    public bool MusterRaids { get; set; } = true;

    // (3.10.0, the same thread: "So you follow a certain path into and out of an enemy area looking for opportunities ... scores get tallied")
    [Setting("Ambushes you lay", Hint = "While you serve a nation at war, you may lie in wait on the roads near an enemy town (Career > Field orders): reach them in time, fall on a patrol or caravan of the enemy, and the fight is scored two hours after the first blow, for merit; your ambushes wear the town's garrison down as the nations' own do. Off: no such orders.",
        VisibleWhen = nameof(SortiesShown))]
    public bool Sorties { get; set; } = true;

    // (3.10.0, the player's "the timer stops within 1/2/3 ingame hours"; the owner: "make it a setting")
    [Setting("Ambush fight hours", Hint = "How many game hours after your first blow an ambush you lay is scored (1, 2 or 3). An ambush already fighting keeps the hours it started with.",
        Min = 1, Max = 3, Step = 1, VisibleWhen = nameof(SortiesShown))]
    public int AmbushFightHours { get; set; } = 2;

    // (3.11.0, a Discord thread of 2026-12-16: "once you're allies, all they really do is stop charging you taxes or provide minor help in small-scale battles")
    [Setting("Allies come to your aid", Hint = "When a nation lays siege to or raids a town of your own power, or the town your people stand in, a nearby nation allied with you (its relation to you 50 or more) that is at war with or hostile to the attackers may send a relief column: half the time at 50, always at 100. Seen, the column fights; unseen, it adds to the town's defence. Off: allies stay home.")]
    public bool AlliesRelieve { get; set; } = true;

    [Setting("Allies trade at better prices", Hint = "Shops whose people are allied with you (relation 50 or more) sell to you for 10% less and pay you 10% more, up to 20% at relation 100. Off: everyone trades at the game's prices.")]
    public bool AlliesTrade { get; set; } = true;

    // (3.11.0, the same thread: "it has seemed peaceful in the major cities so far")
    [Setting("Raids reach the cities", Hint = "Raiders strike the outskirts of cities and capitals too (not their walls), and a city your people stand in draws raids from the nations at war with its holder. Off: raids go only where a raid could beat the whole garrison, as before.")]
    public bool CityRaids { get; set; } = true;

    [Setting("Recruits from deeds", Hint ="Slaves you free and bring to an Anti-Slaver town, captives of the Holy Nation you bring to a Flotsam town, and enemy leaders you jail swell a nation's ranks.")]
    public bool Deeds { get; set; } = true;

    [Setting("Reinforced towns", Hint = "A nation with many recruits stations more soldiers at its main town's gates (seen when the town next loads).")]
    public bool ReinforcedTowns { get; set; } = true;

    // (1.3.0, the player's fight in the war)
    [Setting("Your fighting wears nations down", Hint = "Soldiers of a nation at war that your people kill or knock out count as its losses (at most 20 men a day for each nation; they heal as other losses do). Those of a nation at war with the one you serve also earn you a little merit.")]
    public bool PlayerBlows { get; set; } = true;

    // (3.5.0, a player report: "everyone involved had bounties (even holy chosen fodder!) so I basically got a free 20k")
    [Setting("Armies at war are not wanted", Hint = "A soldier of a nation's army storming or raiding a town is not made wanted there for fighting its guards, so you can't hand him in for a bounty. Off: the game's own rule, where every soldier who trades blows with a town's guard is wanted by that town.")]
    public bool WarNoBounties { get; set; } = true;

    // (1.4.0, a player report) prisoners and towns that change hands
    [Setting("Prisoners stay where you jail them", Hint = "A leader you hand to another faction's jail stays in his cell after a load, even when his home town has changed hands since. Off: the game's own rule lets him go and his home town makes him again.")]
    public bool CaptivesStay { get; set; } = true;

    // (3.14.0, a player report: "the scorched ones attacked me to 'Free their leader' when I havent even left the leviathan coast")
    [Setting("Rescuers come only where their leader is held", Hint = "A faction sends people to free its leader only while you hold them: in a cage you own, or carried by one of yours. Off: a leader you once captured keeps bringing rescues on your base, also after you handed them to another faction's jail.")]
    public bool RescuesNeedCaptive { get; set; } = true;

    // (Standalone 1.6.2, a player report: "taken every holy nation outpost and, somehow, they are still sending massive, regular raids to my base")
    [Setting("Beaten nations stop raiding you", Hint = "A nation that holds no town sends no more raids on your towns, neither to free a leader you hold nor for revenge. It raids again if it wins a town back. Off: the game's own rule, where even an empty ruin that still bears its name is enough to march from.")]
    public bool BeatenNationsStop { get; set; } = true;

    // (3.25.0, a player report: "Mist Ghouls will attack your settlement even when you're at 30 opinion with them")
    [Setting("Friends do not raid you", Hint = "A people whose relation to you is 20 or more sends no hostile raid on your towns (the Mist Ghouls raid even their friends otherwise). Off: the game's own rule, which looks only at how rich your town is.")]
    public bool FriendsDontRaid { get; set; } = true;

    // (3.25.0, the same report: "making recruitment of fogmen tied to a consumable resource rather than being a random % chance")
    [Setting("Fogmen join for meat", Hint = "A fogman listens to a fogman, to someone wearing Ornamental Bones and to an ally of the Fogmen, and joins for raw or foul raw meat you carry: 2 for a worker, 4 for a soldier or a heavy worker, 8 for a prince or a heavy, 15 for a praetorian. Off: UWE's rule, where about one fogman in a hundred ever answers.",
        VisibleWhen = nameof(UweShown))]
    public bool FogmenMeat { get; set; } = true;

    // (3.26.0, a suggestion: "some kind of Corpse Disposal machine that turns corpses into a Bone crafting material") Butchery.cs
    [Setting("Bones and meat from a body, percent", Min = 0, Max = 300, Step = 25, Hint = "What the Butcher's Block gives for a dead person: at 100, two bones (for the Bone Armour Bench) and four pieces of foul raw meat (food for cannibals, hivers and fogmen, and a fogman's price). Animals and Skeletons give nothing. 0: the block only clears bodies away.",
        VisibleWhen = nameof(UweShown))]
    public int BodyYield { get; set; } = 100;

    // (3.2.0, a player report: "when I hand over bounties at the HNO, they get loose immediately")
    [Setting("Captives stay down at the hand-over", Hint = "A captive you hand to a guard (a bounty, an arrest or a slave) is knocked out as you hand them over, as when you put an enemy down, so the guard can take them from you. Off: the game's own rule, where a guard can't take someone who woke up on your shoulder, so you are left carrying them.")]
    public bool CaptivesHeld { get; set; } = true;

    // (3.2.0, a player report: "the shopkeepers ... seem to leave their positions to join in on fights")
    [Setting("Shopkeepers stay in their shop", Hint = "A shopkeeper helps the guards in a fight inside the shop and always defends themself, but does not follow a guard's fight outside. Off: the game's own rule, where they run out to help.")]
    public bool ShopkeepersStay { get; set; } = true;

    [Setting("Towns change hands cleanly", Hint = "When an overhaul town changes hands, the people of its former holder leave with it (as after a load), so the two do not fight there for good. Off: they stay (the game's own rule).")]
    public bool FreshTowns { get; set; } = true;

    // (3.15.0, a player report: "i killed the meat lord on the spot and captured it, yet it turned into cannibals remnant's town")
    [Setting("Taken towns stay taken", Hint = "A town you or a nation has taken keeps its new owner when another mod (such as Reactive World) has a version of its own for that town. A town already lost that way comes back when its area next loads. Off: the other mod may turn it.")]
    public bool TakenStays { get; set; } = true;

    // (3.25.0, a player report: "Stumble Inn switched hands from the HNO to Flotsam Ninja's while I was sieging Stack with the HNO")
    [Setting("Friends wait for a town to fall", Hint = "When a nation's leaders of a town die or are jailed, a friend of its cause (the Flotsam Ninjas for the Holy Nation Outlaws, and the other way round) does not move into the town while the nation still holds another one. Off: the friend takes it at once, without a fight.",
        VisibleWhen = nameof(CommonCauseShown))]
    public bool FriendsWait { get; set; } = true;

    // (3.25.0, a player report: "make Rebirth a conquerable city. The faction that takes it should receive a boost in strength from recruiting the Slaves")
    [Setting("Rebirth can be conquered", Hint = "The nations at war with the Holy Nation may storm Rebirth, and whoever takes it gains the slaves held there as recruits. Off: no nation marches on Rebirth (one that already holds it keeps it).",
        VisibleWhen = nameof(UweShown))]
    public bool RebirthFalls { get; set; } = true;

    // (3.15.0, a player report: "the cannibal towns don't revert until you get ALL their bounties, have to behead each faction")
    [Setting("Cannibal tribes take over each other's towns", Hint = "When a cannibal tribe loses its lord, the next tribe whose lord still lives moves into its towns, so the north is free only once every lord is gone. Off: a tribe's towns are free as soon as its own lord is gone (a village with a second lord of its own, once both are).",
        VisibleWhen = nameof(UweShown))]
    public bool TribesInherit { get; set; } = true;

    // (3.15.0, a player report: "Kral's Chosen fights the Tech Hunters, then anyone in the Drifters faction is also instantly an enemy")
    [Setting("Drifters keep out of feuds", Hint = "The Drifters' standing with other peoples never changes because of a fight between them, and Drifters start no fights with peoples they are not at odds with. A standing already spoiled is put right when you load. Your own standing changes as always. Off: one Drifter's fight makes every Drifter an enemy.")]
    public bool DriftersNeutral { get; set; } = true;

    // (3.20.0, player reports)
    [Setting("Your own faction's goods are yours", Hint = "Taking, opening or entering anything in your own faction's towns is no crime, and nobody there attacks you for it. Hurting its people still is. Off: your people treat you as a thief, the game's own rule.", VisibleWhen = nameof(RisingPowerShown))]
    public bool OwnGoods { get; set; } = true;

    [Setting("Locked-in visitors start no riot", Hint = "A traveller who breaks a door to get OUT of a building he was locked into at night is not a burglar, so a caravan's visit no longer ends in a war. Off: the game's own rule.")]
    public bool LockedInVisitors { get; set; } = true;

    [Setting("Repair guards with no gear", Hint = "A town's soldiers who have neither gear nor skill (a mod they came from was changed or removed) are made afresh with their squad when the town next loads. Off: they stay as they are.")]
    public bool RepairGuards { get; set; } = true;

    // (2.1.2, a player report) towns 2.1.1 and earlier emptied
    // (KUO Standalone) shown only while the edition needs the repair (RepairTownsShown): never on KUO Standalone's page
    [Setting("Repair towns emptied by older versions", Hint = "In a save made before 2.1.2, a town that lost its shopkeepers, barmen or guards to the overhaul (or whose bar or house one of the overhaul's people had taken) is made afresh the first time it loads. Off: such towns stay as the save has them.",
        VisibleWhen = nameof(RepairTownsShown))]
    public bool RepairTowns { get; set; } = true;

    // (research prerequisites, a player report: "researches can be started without the prerequisite")
    [Setting("Research needs its prerequisites", Hint = "A research is offered only when what it needs is researched or already in the queue ahead of it. Off: the game's own rule, which lets a research one step past an unfinished prerequisite be queued and finished.")]
    public bool ResearchPrereqs { get; set; } = true;

    // (3.14.0, Discord feedback on UWE's grind) UWE's slower crafting, copper and research (UweEase.cs); off: as UWE. Taken at the game's start.
    [Setting("Plate beating trains armour smithing", Hint = "The plate beating, chainmail and leather tanning benches use and train Armour smithing, as in the base game. Off: Labouring, as UWE sets it. Restart the game to apply.",
        SubGroup = "UWE's grind", VisibleWhen = nameof(UweShown))]
    public bool SmithBenches { get; set; }

    [Setting("Copper as in the base game", Hint = "Copper is mined at the base game's rate (UWE: 40% slower), and no town pays less than full price for raw copper. Off: UWE's mining rate and the overhaul's prices (half price in many towns). Restart the game to apply.",
        SubGroup = "UWE's grind", VisibleWhen = nameof(UweShown))]
    public bool BaseCopper { get; set; }

    [Setting("Ancient science books in UWE's research", Hint = "None for storage: the larger item storages cost only ordinary books. None up to tech level 3: neither does UWE's other early research. Half as many: that, and UWE's later research asks for half its ancient books. The base game's research keeps its cost. Restart the game to apply.",
        Options = [UweEase.BooksUwe, UweEase.BooksStorage, UweEase.BooksEarly, UweEase.BooksFewer], SubGroup = "UWE's grind", VisibleWhen = nameof(UweShown))]
    public string AncientBooks { get; set; } = UweEase.BooksUwe;

    // (3.15.0, Discord: "Including the stealing nerf?")
    [Setting("Locks as in the base game", Hint = "Doors, chests and cages lock as hard as each people's do in the base game (UWE: much harder, 70 instead of 40 in the United Cities). The barrels and shelves UWE locks stay locked, but easy. Locks already in your save keep their level. Restart the game to apply.",
        SubGroup = "UWE's grind", VisibleWhen = nameof(UweShown))]
    public bool BaseLocks { get; set; }

    [Setting("Loot sells as in the base game", Hint = "Looted and stolen goods bring half their price and looted gear a quarter, as in the base game. Off: the overhaul's 40% and 15%, which is already more than UWE pays. Restart the game to apply.",
        SubGroup = "UWE's grind", VisibleWhen = nameof(UweShown))]
    public bool BaseLoot { get; set; }

    // (3.25.0, a player report: "not sure the shitty metal wallhouses in this town are meant to cost 67,500 cats")
    [Setting("House prices, percent of UWE's", Hint = "What a building in a town costs to buy. UWE asks about twice the base game's price in most towns, so 50 is close to the base game. Restart the game to apply.",
        Min = 10, Max = 200, Step = 10, SubGroup = "UWE's grind", VisibleWhen = nameof(UweShown))]
    public int HousePrices { get; set; } = 100;

    [Setting("Pay and tribute", Hint = "Times the overhaul's pay, purses and tribute (and your own power's tribute).", Min = 0f, Max = 4f, Step = 0.25f)]
    public float PayMultiplier { get; set; } = 1f;

    // (3.8.0, the balance pass) the overhaul in the player's own game: its economy, its raid and squad sizes
    [Setting("Prices and pay follow your game's economy", Hint = "Every cat amount of the overhaul (pay, purses, tribute, recruits and arms, alliances, a founding charter, reparations) is scaled by what an ordinary soldier's kit sells for in your game against the overhaul's own prices, worked out from the game's price settings at load (another mod may change them). The Career page shows the factor. Off: the amounts as the overhaul sets them.")]
    public bool EconomyFollows { get; set; } = true;

    [Setting("Army size", Hint = "Times the men in every army, raid and ally the overhaul sends. The war plans with it, so a town falls as easily as at 1; armies are only bigger or smaller.", Min = 0.25f, Max = 4f, Step = 0.25f)]
    public float ArmySize { get; set; } = 1f;

    // (3.20.0, a player: "150+ NPCs at ark was kind of a nightmare on my machine")
    [Setting("Most soldiers in one army", Hint = "For slower computers: no army of the overhaul brings more soldiers than this into the world. Each then counts for more men, so towns you are not at fall as before; a siege you watch is easier for the defenders. 0: no limit.", Min = 0, Max = 100, Step = 5)]
    public int MostSoldiers { get; set; }

    [Setting("Armies follow the game's raid size", Hint = "On: the overhaul's armies grow and shrink with the game's Raid size setting as well, and its wars plan with it (with big raids towns change hands faster). Off: the game's Raid size changes only the game's own raids. Either way they follow the Squad size setting, as the towns' garrisons do.")]
    public bool ArmiesFollowRaidSize { get; set; }

    [Setting("Serving makes enemies", Hint = "Each rank you gain in a nation's service costs you standing with the nations at war with it. Off: only the nation you serve notices your rise.")]
    public bool ServingMakesEnemies { get; set; }

    // (KUO Standalone, Task 2.7) only on the normal KUO's page (RisingPowerShown): My Faction is its only reader (RealmApi.RisingPowerOn, through its
    // bridge), and another edition has no My Faction, so there the row would name a part that isn't there and change nothing.
    [Setting("A rising power makes enemies", Hint = "Your own power (Chronicle > My Faction): a nation near one of your towns that is not at war with you takes notice once your strength reaches a quarter of its own, warns you, and may then declare war. Off: only the wars you choose.",
        VisibleWhen = nameof(RisingPowerShown))]
    public bool RisingPower { get; set; } = true;

    // (3.1.0) the gestures' settings (1.6.0-3.0.0 a "Gestures (with Kenshi Races)" sub-group here) are the KUO Kenshi Races add-on's own
    // page now (KuoRaces.Gestures.GestureOptions): KUO alone has no race layer and no gestures, so its page names none.

    /// <summary>(KUO Standalone) The town repair's row shows only while saves of this edition can need it (TownRepair.Use, before the page is made).</summary>
    public bool RepairTownsShown => TownRepair.Needed;

    /// <summary>(KUO Standalone, Task 2.6a) Whether these settings are another edition's (its facts' `edition` block), set once by <see cref="Use"/>
    /// before the page is made. The diplomats' row shows its normal KUO hint or the edition's.</summary>
    internal static bool OtherEdition { get; set; }

    internal static void Use(EditionFact? edition) => OtherEdition = edition is not null;

    /// <summary>(3.14.0) UWE's grind: only the edition built on UWE has these rows.</summary>
    public bool UweShown => !OtherEdition;

    public bool FavourNormalShown => !OtherEdition;

    public bool FavourEditionShown => OtherEdition;

    /// <summary>(KUO Standalone, Task 2.7) My Faction's "A rising power makes enemies" shows only on the normal KUO's page.</summary>
    internal static bool EditionHasPlayerFaction { get; set; }
    public bool RisingPowerShown => !OtherEdition || EditionHasPlayerFaction;

    /// <summary>(KUO Standalone, Task 7.0) Whether the facts in use (after the race layer) name a common cause, set once by <see cref="UseCauses"/>
    /// before the page is made: "Nations of a common cause help each other" does nothing without one, so it shows only then. Shown until counted.</summary>
    internal static bool CausesInFacts { get; set; } = true;

    internal static void UseCauses(int causes) => CausesInFacts = causes > 0;

    /// <summary>(3.20.0) the ruins' row shows only with a ruin to settle in the facts in use.</summary>
    internal static bool SettlersInFacts { get; set; }
    public bool SettlersShown => SettlersInFacts;

    /// <summary>(3.21.0) the banner rows show only in the normal KUO with the banner mod's records in the game.</summary>
    internal static bool WarBannersInGame { get; set; } = true;
    public bool WarBannersShown => WarBannersInGame;

    public bool CommonCauseShown => CausesInFacts;

    /// <summary>(3.10.0) Whether the facts in use have a [muster] and a [sortie] block, set once by <see cref="UseFieldOrders"/> before the page is made:
    /// their rows show only then (KUO Standalone's facts have neither). Shown until counted.</summary>
    internal static bool MustersInFacts { get; set; } = true;
    internal static bool SortiesInFacts { get; set; } = true;

    internal static void UseFieldOrders(bool musters, bool sorties) => (MustersInFacts, SortiesInFacts) = (musters, sorties);

    public bool MustersShown => MustersInFacts;

    public bool SortiesShown => SortiesInFacts;

    internal int DaysFor(int design) => RecoveryDays > 0 ? RecoveryDays : Math.Max(1, design);

    /// <summary>Recruits count in a nation's strength while one of the two parts that make them is on (both off: 1.1.0's strength).</summary>
    internal bool RecruitsCount => WarChest || Deeds;

    internal Options Copy() => (Options)MemberwiseClone();

    /// <summary>The live object (set by the Settings page) and the copy the tick reads.</summary>
    internal static Options Live = new();
    static Options snapshot = new();
    internal static Options Snapshot => snapshot;
    internal static void Take() => snapshot = Live.Copy();
}
