using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using EngineCard = SabberStoneCore.Model.Card;

// Tests AdaptiveTechSwaps and DeckRestrictions (PR #2 Unfair instant counter-tech + PR #3 Hard Ranked Wild Legend pocket-meta):
//   - Fair Hard pocket meta (last 6 settled Ranked Wild matches, >= 3 hits, <= 1 swap, deterministic, non-mutating).
//   - Runtime Hard scope & zero current-deck peeking, rematch series decklist freezing, explicit-planId DeckPlans.ForId resolution.
//   - Opt-in Unfair instant counter tech (weapon/secret/combo/graveyard detection, <= 2 swaps, deterministic, non-mutating).
//   - Strict DeckRestrictions and full legality preservation across all admitted Wild decks in wild-decks-v1.json.
internal static class AdaptiveTechSwapsSuite
{
    private static readonly string[] HighlanderPayoffs = { "LOE_011", "CORE_LOE_011", "WW_0700", "ULD_003" };

    private static readonly string[] CoreProtectedIds =
    {
        "LOOT_542", "SW_091", "UNG_028", "EX1_365", "MAW_016", "SCH_428", "GIL_820", "LOOT_358",
        "LOOT_161", "LOOT_420", "ICC_831", "TTN_960", "OG_133", "ETC_080"
    };

    private static readonly HashSet<string> WeaponTech = new HashSet<string>(StringComparer.Ordinal)
    {
        "CORE_SW_072", "EX1_066", "LOOT_122", "DRG_082"
    };

    private static readonly HashSet<string> SecretTech = new HashSet<string>(StringComparer.Ordinal)
    {
        "OG_254", "GIL_648", "GVG_074", "MAW_032"
    };

    private static readonly HashSet<string> ComboTech = new HashSet<string>(StringComparer.Ordinal)
    {
        "CORE_CFM_790", "CORE_SCH_713", "CORE_REV_946", "FP1_030", "JAM_034", "WC_030",
        "REV_238", "TSC_032", "BAR_074", "YOD_033", "CFM_790"
    };

    private static readonly HashSet<string> GraveyardTech = new HashSet<string>(StringComparer.Ordinal)
    {
        "CORE_SW_066", "EX1_048", "CS2_203", "TSC_926"
    };

    private static readonly TechNeed[] AllNeeds =
    {
        TechNeed.Weapon, TechNeed.Secret, TechNeed.Combo, TechNeed.Graveyard, TechNeed.AggroBoard, TechNeed.BigThreat
    };

    internal static void Run()
    {
        var wildLibrary = NpcDeckLibrary.Parse(Program.Data("wild-decks-v1.json"));
        var admittedWild = wildLibrary.Admitted.ToList();
        Program.Require(admittedWild.Count > 0, "wild-decks-v1 has admitted decks");

        // A flexible Wild deck without pre-existing tech conflicts for focused mode tests.
        var baseDeck = RequireDeck(wildLibrary, "npc-wild-cube-warlock");
        var weaponOpp = RequireDeck(wildLibrary, "npc-wild-kingsbane-rogue");
        var secretOpp = RequireDeck(wildLibrary, "npc-wild-secret-mage");
        var comboOpp = RequireDeck(wildLibrary, "npc-wild-infinite-shudderwock-shaman");
        var graveyardOpp = RequireDeck(wildLibrary, "npc-wild-cube-warlock");
        var bigPriestOpp = RequireDeck(wildLibrary, "npc-wild-big-priest");
        var deathrattleDhOpp = RequireDeck(wildLibrary, "npc-wild-deathrattle-demon-hunter");
        var uldumPriestOpp = RequireDeck(wildLibrary, "npc-wild-uldum-priest");

        // 1. Fair Hard Ranked Wild Legend pocket-meta tests (PR #3)
        TestPocketMeta(baseDeck, admittedWild);

        // 2. Opt-in Unfair instant counter tech tests (PR #2)
        TestInstantCounterTech(baseDeck, weaponOpp, secretOpp, comboOpp, graveyardOpp, deathrattleDhOpp, uldumPriestOpp, bigPriestOpp);

        // 3. Targeted DeckRestrictions & core-card protection tests
        TestProtectedCards(wildLibrary, weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestHighlander(wildLibrary, weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestRenathal(wildLibrary, weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestOddAndEven(wildLibrary, weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestPurePaladin(wildLibrary, weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestNoMinionAndBigRecruitPools(wildLibrary, weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestFabledProtection(weaponOpp, secretOpp, comboOpp, graveyardOpp);
        TestWeaponTechFallback(wildLibrary, weaponOpp);
        TestRuntimeSwappedPlanOverride(wildLibrary, baseDeck, weaponOpp);
        TestRuntimeHardPocketMetaScopeAndZeroLeakage(wildLibrary, baseDeck, weaponOpp, secretOpp);
        TestRuntimeRematchFreezesSwappedDecklist(wildLibrary, baseDeck, weaponOpp, secretOpp);
        TestExplicitPlanIdSwappedPlanResolution(wildLibrary, weaponOpp, secretOpp);
        TestThrowingSwappedPlanHookFallsThrough();

        // 4. Full legality & AutoDeckPlan.Derive matrix across ALL admitted Wild decks
        int checkedSwaps = TestAllAdmittedWildDecks(wildLibrary, admittedWild, weaponOpp, secretOpp, comboOpp, graveyardOpp);

        Console.WriteLine($"PASS adaptive-tech: {admittedWild.Count} admitted Wild decks, {checkedSwaps} swapped variants verified");
    }

    private static void TestPocketMeta(NpcDeckEntry baseDeck, List<NpcDeckEntry> admittedWild)
    {
        Program.Require(AdaptiveTechSwaps.PocketMetaWindow == 6, "PocketMetaWindow is 6");
        Program.Require(AdaptiveTechSwaps.PocketMetaThreshold == 3, "PocketMetaThreshold is 3");
        Program.Require(AdaptiveTechSwaps.PocketMetaMaxSwaps == 1, "PocketMetaMaxSwaps is 1");

        // Empty / null history => no swaps
        var emptySnap = Snapshot(baseDeck);
        var nullRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, null, 42, isWild: true);
        Program.Require(nullRes.Swaps.Count == 0 && nullRes.DetectedNeeds == TechNeed.None && ReferenceEquals(nullRes.Deck, baseDeck),
            "ApplyPocketMeta null history returns original untouched");
        var emptyRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, Array.Empty<PlayerMatchSignal>(), 42, isWild: true);
        Program.Require(emptyRes.Swaps.Count == 0 && emptyRes.DetectedNeeds == TechNeed.None && ReferenceEquals(emptyRes.Deck, baseDeck),
            "ApplyPocketMeta empty history returns original untouched");
        AssertUnchanged(baseDeck, emptySnap, "pocket-meta empty");

        // Signature only accepts recentFinishedMatches (no opponent decklist parameter).
        var method = typeof(AdaptiveTechSwaps).GetMethod("ApplyPocketMeta");
        Program.Require(method != null, "ApplyPocketMeta method exists");
        var paramTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
        Program.Require(paramTypes.Length == 4
            && paramTypes[0] == typeof(NpcDeckEntry)
            && paramTypes[1] == typeof(IReadOnlyList<PlayerMatchSignal>)
            && paramTypes[2] == typeof(int)
            && paramTypes[3] == typeof(bool),
            "ApplyPocketMeta signature takes only (NpcDeckEntry, recentFinishedMatches, seed, isWild)");

        // 2 hits in last 6 (below tightened 3/6 threshold) => 0 swaps
        var twoHits = new List<PlayerMatchSignal>
        {
            new PlayerMatchSignal(TechNeed.Weapon, "a", true),
            new PlayerMatchSignal(TechNeed.Weapon, "b", false),
            new PlayerMatchSignal(TechNeed.Secret, "c", true),
            new PlayerMatchSignal(TechNeed.Secret, "d", false),
            new PlayerMatchSignal(TechNeed.Combo, "e", true),
            new PlayerMatchSignal(TechNeed.Graveyard, "f", false)
        };
        var twoRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, twoHits, 101, isWild: true);
        Program.Require(twoRes.Swaps.Count == 0 && twoRes.DetectedNeeds == TechNeed.None && ReferenceEquals(twoRes.Deck, baseDeck),
            "ApplyPocketMeta with 2/6 hits must perform 0 swaps");

        // 3 hits outside last-6 window => ignored (0 swaps)
        var staleHits = new List<PlayerMatchSignal>
        {
            new PlayerMatchSignal(TechNeed.Weapon, "old-1", true),
            new PlayerMatchSignal(TechNeed.Weapon, "old-2", true),
            new PlayerMatchSignal(TechNeed.Weapon, "old-3", true),
            new PlayerMatchSignal(TechNeed.None, "m1", false),
            new PlayerMatchSignal(TechNeed.None, "m2", false),
            new PlayerMatchSignal(TechNeed.None, "m3", false),
            new PlayerMatchSignal(TechNeed.None, "m4", false),
            new PlayerMatchSignal(TechNeed.None, "m5", false),
            new PlayerMatchSignal(TechNeed.None, "m6", false)
        };
        var staleRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, staleHits, 101, isWild: true);
        Program.Require(staleRes.Swaps.Count == 0 && staleRes.DetectedNeeds == TechNeed.None,
            "ApplyPocketMeta ignores matches beyond last 6");

        // 1 hit outside window + 2 hits inside last 6 => still only 2/6 in window => 0 swaps
        var straddlingHits = new List<PlayerMatchSignal>
        {
            new PlayerMatchSignal(TechNeed.Weapon, "old-0", true),
            new PlayerMatchSignal(TechNeed.None, "m1", false),
            new PlayerMatchSignal(TechNeed.None, "m2", false),
            new PlayerMatchSignal(TechNeed.Weapon, "m3", false),
            new PlayerMatchSignal(TechNeed.None, "m4", false),
            new PlayerMatchSignal(TechNeed.None, "m5", false),
            new PlayerMatchSignal(TechNeed.Weapon, "m6", true)
        };
        var straddleRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, straddlingHits, 101, isWild: true);
        Program.Require(straddleRes.Swaps.Count == 0 && straddleRes.DetectedNeeds == TechNeed.None,
            "ApplyPocketMeta counts only hits inside last 6 (1 old + 2 recent => 0 swaps)");

        // 3 hits inside the last 6 (at Count-6, Count-3, Count-1) => swaps exactly 1 flex card deterministically
        var threeInWindow = new List<PlayerMatchSignal>
        {
            new PlayerMatchSignal(TechNeed.Weapon, "too-old-1", true),
            new PlayerMatchSignal(TechNeed.Weapon, "too-old-2", true),
            new PlayerMatchSignal(TechNeed.Secret, "m1", true),
            new PlayerMatchSignal(TechNeed.None, "m2", false),
            new PlayerMatchSignal(TechNeed.Weapon, "m3", false),
            new PlayerMatchSignal(TechNeed.Secret, "m4", true),
            new PlayerMatchSignal(TechNeed.None, "m5", false),
            new PlayerMatchSignal(TechNeed.Secret, "m6", true)
        };
        var threeSnap = Snapshot(baseDeck);
        var threeRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, threeInWindow, 202, isWild: true);
        Program.Require(threeRes.DetectedNeeds == TechNeed.Secret,
            "Expected Secret only from 3/6 window, got " + threeRes.DetectedNeeds);
        Program.Require(threeRes.Swaps.Count == 1,
            "ApplyPocketMeta swaps at most 1 flex card, got " + threeRes.Swaps.Count);
        Program.Require(threeRes.Swaps[0].Reason == "pocket-meta:Secret",
            "Expected pocket-meta:Secret reason, got " + threeRes.Swaps[0].Reason);
        Program.Require(SecretTech.Contains(threeRes.Swaps[0].AddedCardId),
            "Expected Secret tech card, got " + threeRes.Swaps[0].AddedCardId);
        AssertUnchanged(baseDeck, threeSnap, "pocket-meta 3/6");
        AssertSameResult(threeRes,
            AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, threeInWindow, 202, isWild: true),
            "pocket-meta determinism");

        // Multiple qualifying needs (4 Secret, 3 Weapon) still caps strictly at 1 swap and favors highest count.
        var multiQual = new List<PlayerMatchSignal>
        {
            new PlayerMatchSignal(TechNeed.Secret | TechNeed.Weapon, "m1", true),
            new PlayerMatchSignal(TechNeed.Secret | TechNeed.Weapon, "m2", true),
            new PlayerMatchSignal(TechNeed.Secret | TechNeed.Weapon, "m3", false),
            new PlayerMatchSignal(TechNeed.Secret, "m4", true),
            new PlayerMatchSignal(TechNeed.None, "m5", false),
            new PlayerMatchSignal(TechNeed.None, "m6", false)
        };
        var multiRes = AdaptiveTechSwaps.ApplyPocketMeta(baseDeck, multiQual, 203, isWild: true);
        Program.Require((multiRes.DetectedNeeds & (TechNeed.Secret | TechNeed.Weapon)) == (TechNeed.Secret | TechNeed.Weapon),
            "Expected both Secret and Weapon detected");
        Program.Require(multiRes.Swaps.Count == 1 && multiRes.Swaps[0].Reason == "pocket-meta:Secret"
            && SecretTech.Contains(multiRes.Swaps[0].AddedCardId),
            "Multi-qualifying pocket-meta must cap at 1 swap and pick highest-count need (Secret)");

        // Deck restrictions hold under pocket-meta swaps across admitted Wild decks.
        foreach (var deck in admittedWild)
        {
            var snap = Snapshot(deck);
            var signals = BuildWindowSignals(TechNeed.Secret | TechNeed.Weapon | TechNeed.Combo | TechNeed.Graveyard, 3);
            var res = AdaptiveTechSwaps.ApplyPocketMeta(deck, signals, 204, isWild: true);
            Program.Require(res.Swaps.Count <= AdaptiveTechSwaps.PocketMetaMaxSwaps,
                deck.Id + ": pocket-meta exceeded max 1 swap");
            AssertUnchanged(deck, snap, "pocket-meta admitted " + deck.Id);
            foreach (var swap in res.Swaps)
            {
                Program.Require(!DeckRestrictions.IsProtectedCard(swap.RemovedCardId),
                    deck.Id + ": pocket-meta removed protected card " + swap.RemovedCardId);
                Program.Require(swap.Reason.StartsWith("pocket-meta:", StringComparison.Ordinal),
                    deck.Id + ": pocket-meta swap missing pocket-meta: tag");
            }
            if (DeckRestrictions.IsNoMinionDeck(deck))
                Program.Require(res.Swaps.Count == 0, deck.Id + ": no-minion deck must receive 0 pocket-meta minion swaps");
            if (DeckRestrictions.IsOdd(deck))
                Program.Require(res.Swaps.All(s => (Cards.FromId(s.AddedCardId).Cost % 2) == 1), deck.Id + ": odd parity violated");
            if (DeckRestrictions.IsEven(deck))
                Program.Require(res.Swaps.All(s => (Cards.FromId(s.AddedCardId).Cost % 2) == 0), deck.Id + ": even parity violated");
            if (DeckRestrictions.IsPurePaladin(deck))
                Program.Require(res.Deck.ExpandedCardIds().All(id => Cards.FromId(id).Class == CardClass.PALADIN),
                    deck.Id + ": pure paladin violated");
            if (DeckRestrictions.IsHighlander(deck))
            {
                var groups = res.Deck.ExpandedCardIds().GroupBy(LocalCardCatalog.DeckCopyGroup, StringComparer.Ordinal);
                Program.Require(groups.All(g => g.Count() == 1), deck.Id + ": highlander violated by pocket-meta");
            }
            if (DeckRestrictions.IsRenathal(deck))
                Program.Require(res.Deck.ExpandedCardIds().Count() == 40, deck.Id + ": Renathal size drifted under pocket-meta");
            if (DeckRestrictions.IsProtectedBigRecruitPool(deck))
                Program.Require(res.Swaps.All(s => Cards.FromId(s.AddedCardId).Type != CardType.MINION),
                    deck.Id + ": big-recruit pool violated by pocket-meta");
        }
    }

    private static void TestInstantCounterTech(
        NpcDeckEntry baseDeck,
        NpcDeckEntry weaponOpp,
        NpcDeckEntry secretOpp,
        NpcDeckEntry comboOpp,
        NpcDeckEntry graveyardOpp,
        NpcDeckEntry deathrattleDhOpp,
        NpcDeckEntry uldumPriestOpp,
        NpcDeckEntry bigPriestOpp)
    {
        Program.Require(AdaptiveTechSwaps.UnfairMaxSwaps == 2, "UnfairMaxSwaps is 2");

        // Weapon deck (Kingsbane Rogue)
        var weaponSnap = Snapshot(baseDeck);
        var weaponRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, weaponOpp.ExpandedCardIds().ToList(), 314, isWild: true);
        Program.Require((weaponRes.DetectedNeeds & TechNeed.Weapon) != 0,
            "InstantCounterTech detects Weapon on " + weaponOpp.Id + " (got " + weaponRes.DetectedNeeds + ")");
        Program.Require(weaponRes.Swaps.Count >= 1 && weaponRes.Swaps.Count <= AdaptiveTechSwaps.UnfairMaxSwaps,
            "InstantCounterTech swaps 1..2 vs Weapon, got " + weaponRes.Swaps.Count);
        Program.Require(weaponRes.Swaps.All(s => s.Reason.StartsWith("unfair-counter:", StringComparison.Ordinal)),
            "InstantCounterTech tags swaps with unfair-counter:<need> reason");
        Program.Require(weaponRes.Swaps.Any(s => WeaponTech.Contains(s.AddedCardId)),
            "InstantCounterTech adds Weapon tech vs " + weaponOpp.Id + ": " + string.Join(", ", weaponRes.Swaps.Select(s => s.AddedCardId)));
        AssertUnchanged(baseDeck, weaponSnap, "unfair vs weapon");
        AssertSameResult(weaponRes,
            AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, weaponOpp.ExpandedCardIds().ToList(), 314, isWild: true),
            "unfair determinism vs weapon");

        // Secret deck (Secret Mage)
        var secretSnap = Snapshot(baseDeck);
        var secretRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, secretOpp.ExpandedCardIds().ToList(), 315, isWild: true);
        Program.Require((secretRes.DetectedNeeds & TechNeed.Secret) != 0,
            "InstantCounterTech detects Secret on " + secretOpp.Id + " (got " + secretRes.DetectedNeeds + ")");
        Program.Require(secretRes.Swaps.Count >= 1 && secretRes.Swaps.Count <= AdaptiveTechSwaps.UnfairMaxSwaps,
            "InstantCounterTech swaps 1..2 vs Secret, got " + secretRes.Swaps.Count);
        Program.Require(secretRes.Swaps.Any(s => SecretTech.Contains(s.AddedCardId)),
            "InstantCounterTech adds Secret tech vs " + secretOpp.Id + ": " + string.Join(", ", secretRes.Swaps.Select(s => s.AddedCardId)));
        AssertUnchanged(baseDeck, secretSnap, "unfair vs secret");

        // Secret deck with EX1_295 (Ice Block)
        var iceBlockList = new List<string> { "EX1_295", "EX1_295", "EX1_287" };
        var iceRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, iceBlockList, 316, isWild: true);
        Program.Require((iceRes.DetectedNeeds & TechNeed.Secret) != 0,
            "InstantCounterTech detects Secret on EX1_295 list (got " + iceRes.DetectedNeeds + ")");
        Program.Require(iceRes.Swaps.Count == 1 && SecretTech.Contains(iceRes.Swaps[0].AddedCardId),
            "InstantCounterTech adds Secret tech vs EX1_295 list");

        // Combo deck (Infinite Shudderwock Shaman)
        var comboSnap = Snapshot(baseDeck);
        var comboRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, comboOpp.ExpandedCardIds().ToList(), 317, isWild: true);
        Program.Require((comboRes.DetectedNeeds & TechNeed.Combo) != 0,
            "InstantCounterTech detects Combo on " + comboOpp.Id + " (got " + comboRes.DetectedNeeds + ")");
        Program.Require(comboRes.Swaps.Count >= 1 && comboRes.Swaps.Count <= AdaptiveTechSwaps.UnfairMaxSwaps,
            "InstantCounterTech swaps 1..2 vs Combo, got " + comboRes.Swaps.Count);
        Program.Require(comboRes.Swaps.Any(s => ComboTech.Contains(s.AddedCardId)),
            "InstantCounterTech adds Combo tech vs " + comboOpp.Id + ": " + string.Join(", ", comboRes.Swaps.Select(s => s.AddedCardId)));
        AssertUnchanged(baseDeck, comboSnap, "unfair vs combo");

        // Graveyard / Deathrattle decks (Cube Warlock, Deathrattle DH, and Uldum Resurrect Priest).
        foreach (var gyOpp in new[] { graveyardOpp, deathrattleDhOpp, uldumPriestOpp })
        {
            var gySnap = Snapshot(baseDeck);
            var gyRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, gyOpp.ExpandedCardIds().ToList(), 318, isWild: true);
            Program.Require((gyRes.DetectedNeeds & TechNeed.Graveyard) != 0,
                "InstantCounterTech detects Graveyard on " + gyOpp.Id + " (got " + gyRes.DetectedNeeds + ")");
            Program.Require(gyRes.Swaps.Count >= 1 && gyRes.Swaps.Count <= AdaptiveTechSwaps.UnfairMaxSwaps,
                "InstantCounterTech swaps 1..2 vs " + gyOpp.Id + ", got " + gyRes.Swaps.Count);
            AssertUnchanged(baseDeck, gySnap, "unfair vs " + gyOpp.Id);
            AssertSameResult(gyRes,
                AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, gyOpp.ExpandedCardIds().ToList(), 318, isWild: true),
                "unfair determinism vs " + gyOpp.Id);
        }
        var bigPriestNeeds = AdaptiveTechSwaps.DetectNeeds(bigPriestOpp.ExpandedCardIds());
        Program.Require((bigPriestNeeds & TechNeed.Combo) != 0,
            "DetectNeeds detects Combo on spell-heavy " + bigPriestOpp.Id + " (got " + bigPriestNeeds + ")");

        // Pure Graveyard signal (6 Deathrattle minions, no Weapon/Secret/Combo) adds Graveyard tech
        var pureGy = new List<string> { "FP1_007", "FP1_007", "EX1_096", "EX1_096", "EX1_012", "FP1_004" };
        var pureGyRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, pureGy, 319, isWild: true);
        Program.Require(pureGyRes.DetectedNeeds == TechNeed.Graveyard,
            "DetectNeeds sees Graveyard only on 6-deathrattle list, got " + pureGyRes.DetectedNeeds);
        Program.Require(pureGyRes.Swaps.Count == 1 && GraveyardTech.Contains(pureGyRes.Swaps[0].AddedCardId),
            "InstantCounterTech adds Graveyard tech on pure graveyard list");

        // Empty opponent list => 0 swaps
        var emptyOppRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, Array.Empty<string>(), 320, isWild: true);
        Program.Require(emptyOppRes.Swaps.Count == 0 && emptyOppRes.DetectedNeeds == TechNeed.None && ReferenceEquals(emptyOppRes.Deck, baseDeck),
            "InstantCounterTech empty opponent returns original untouched");

        // Non-trivial multi-need caps strictly at 2 swaps
        var megaOpp = weaponOpp.ExpandedCardIds().Concat(secretOpp.ExpandedCardIds()).Concat(comboOpp.ExpandedCardIds())
            .Concat(graveyardOpp.ExpandedCardIds()).ToList();
        var megaRes = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, megaOpp, 321, isWild: true);
        Program.Require(megaRes.Swaps.Count == AdaptiveTechSwaps.UnfairMaxSwaps,
            "InstantCounterTech caps strictly at 2 swaps on multi-need opponent, got " + megaRes.Swaps.Count);
        AssertSameResult(megaRes,
            AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, megaOpp, 321, isWild: true),
            "unfair determinism on multi-need");
    }

    private static void TestProtectedCards(NpcDeckLibrary wildLibrary, params NpcDeckEntry[] opponents)
    {
        foreach (string id in CoreProtectedIds)
        {
            Program.Require(DeckRestrictions.IsProtectedCard(id),
                "Core/win-condition card must be protected: " + id);
        }

        // Also check restriction enablers
        foreach (string id in new[] { "GIL_826", "GIL_692", "REV_018", "LOE_011", "CORE_LOE_011", "WW_0700", "ULD_003" })
        {
            Program.Require(DeckRestrictions.IsProtectedCard(id),
                "Restriction enabler must be protected: " + id);
        }

        var megaOpp = opponents.SelectMany(o => o.ExpandedCardIds()).ToList();

        // Check every card in admitted Wild decks that is a Quest, Hero, or Titan is protected
        const GameTag TitanTag = (GameTag)2772;
        const GameTag QuestlineTag = (GameTag)1725;
        const GameTag SideQuestTag = (GameTag)1192;
        foreach (var deck in wildLibrary.Admitted)
        {
            var expanded = deck.ExpandedCardIds().ToList();
            var mustKeep = expanded.Where(id =>
            {
                if (CoreProtectedIds.Contains(id)) return true;
                EngineCard c = SafeCard(id);
                if (c == null) return true;
                return c.Type == CardType.HERO || c.IsQuest || HasTag(c, TitanTag)
                    || HasTag(c, QuestlineTag) || HasTag(c, SideQuestTag);
            }).Distinct(StringComparer.Ordinal).ToList();

            var res = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, megaOpp, 555, isWild: true);
            var after = new HashSet<string>(res.Deck.ExpandedCardIds(), StringComparer.Ordinal);
            foreach (string id in mustKeep)
            {
                Program.Require(after.Contains(id),
                    $"Protected card {id} removed from {deck.Id} by unfair counter-tech");
            }
            foreach (var swap in res.Swaps)
            {
                Program.Require(!DeckRestrictions.IsProtectedCard(swap.RemovedCardId),
                    $"Protected card {swap.RemovedCardId} swapped out of {deck.Id}");
            }
        }
    }

    private static void TestHighlander(NpcDeckLibrary wildLibrary, params NpcDeckEntry[] opponents)
    {
        var bloodDk = RequireDeck(wildLibrary, "npc-wild-xl-blood-dk");
        Program.Require(!DeckRestrictions.IsHighlander(bloodDk) && DeckRestrictions.IsRenathal(bloodDk),
            "npc-wild-xl-blood-dk is Renathal (non-Highlander)");

        var ids = wildLibrary.Admitted
            .Where(d => DeckRestrictions.IsHighlander(d))
            .Select(d => d.Id)
            .ToArray();
        Program.Require(ids.Contains("npc-wild-xl-reno-shudderwock-shaman") && ids.Contains("npc-wild-xl-reno-tamsin-warlock"),
            "Expected admitted Highlander decks present");
        foreach (string id in ids)
        {
            var deck = RequireDeck(wildLibrary, id);
            var origCards = deck.ExpandedCardIds().ToList();
            Program.Require(DeckRestrictions.IsHighlander(deck), id + " is detected as Highlander");
            var origPayoffs = origCards.Where(c => HighlanderPayoffs.Contains(c) || c == "REV_018").Distinct(StringComparer.Ordinal).ToList();

            foreach (var opp in opponents)
            {
                var snap = Snapshot(deck);
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, opp.ExpandedCardIds().ToList(), 42, isWild: true);
                AssertHighlanderInvariants(deck, origPayoffs, unfair, "unfair vs " + opp.Id);
                AssertUnchanged(deck, snap, "highlander unfair " + id);
            }
        }
    }

    private static void AssertHighlanderInvariants(NpcDeckEntry original, List<string> origPayoffs, TechSwapResult res, string ctx)
    {
        var after = res.Deck.ExpandedCardIds().ToList();
        var dupIds = after.GroupBy(c => c, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Program.Require(dupIds.Count == 0,
            $"{original.Id} ({ctx}): duplicate card IDs after swap: {string.Join(", ", dupIds)}");

        var dupGroups = after.GroupBy(LocalCardCatalog.DeckCopyGroup, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key + "[" + string.Join(",", g) + "]")
            .ToList();
        Program.Require(dupGroups.Count == 0,
            $"{original.Id} ({ctx}): duplicate copy groups after swap: {string.Join(", ", dupGroups)}");

        foreach (string p in origPayoffs)
        {
            Program.Require(after.Contains(p), $"{original.Id} ({ctx}): lost payoff/enabler {p}");
        }
    }

    private static void TestRenathal(NpcDeckLibrary wildLibrary, params NpcDeckEntry[] opponents)
    {
        var renathalDecks = wildLibrary.Admitted
            .Where(d => d.ExpandedCardIds().Contains("REV_018", StringComparer.Ordinal))
            .ToList();
        Program.Require(renathalDecks.Count > 0, "wild-decks-v1 has admitted Renathal decks");

        foreach (var deck in renathalDecks)
        {
            Program.Require(DeckRestrictions.IsRenathal(deck), deck.Id + " detected as Renathal");
            Program.Require(deck.ExpandedCardIds().Count() == 40, deck.Id + " starts at 40 cards");
            foreach (var opp in opponents)
            {
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, opp.ExpandedCardIds().ToList(), 88, isWild: true);
                var after = unfair.Deck.ExpandedCardIds().ToList();
                Program.Require(after.Count == 40,
                    $"{deck.Id} vs {opp.Id}: Renathal deck size drifted to {after.Count}");
                Program.Require(after.Contains("REV_018"),
                    $"{deck.Id} vs {opp.Id}: REV_018 removed");
            }
        }
    }

    private static void TestOddAndEven(NpcDeckLibrary wildLibrary, params NpcDeckEntry[] opponents)
    {
        var oddDecks = wildLibrary.Admitted
            .Where(d => d.ExpandedCardIds().Contains("GIL_826", StringComparer.Ordinal))
            .ToList();
        Program.Require(oddDecks.Count > 0, "wild-decks-v1 has admitted Odd (GIL_826) decks");

        foreach (var deck in oddDecks)
        {
            Program.Require(DeckRestrictions.IsOdd(deck), deck.Id + " detected as Odd");
            foreach (var opp in opponents)
            {
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, opp.ExpandedCardIds().ToList(), 91, isWild: true);
                var after = unfair.Deck.ExpandedCardIds().ToList();
                Program.Require(after.Contains("GIL_826"), $"{deck.Id} vs {opp.Id}: GIL_826 removed");
                foreach (var swap in unfair.Swaps)
                {
                    var card = Cards.FromId(swap.AddedCardId);
                    Program.Require((card.Cost % 2) == 1,
                        $"{deck.Id} vs {opp.Id}: added even-cost card {swap.AddedCardId} (cost {card.Cost})");
                }
            }
        }

        var evenIds = new[] { "npc-wild-won-even-shaman", "npc-wild-shaman-even-totem-modern", "npc-wild-even-shaman", "npc-wild-even-unholy-dk" };
        foreach (string id in evenIds)
        {
            var deck = RequireDeck(wildLibrary, id);
            Program.Require(DeckRestrictions.IsEven(deck), deck.Id + " detected as Even");
            foreach (var opp in opponents)
            {
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, opp.ExpandedCardIds().ToList(), 93, isWild: true);
                var after = unfair.Deck.ExpandedCardIds().ToList();
                Program.Require(after.Contains("GIL_692"), $"{deck.Id} vs {opp.Id}: GIL_692 removed");
                foreach (var swap in unfair.Swaps)
                {
                    var card = Cards.FromId(swap.AddedCardId);
                    Program.Require((card.Cost % 2) == 0,
                        $"{deck.Id} vs {opp.Id}: added odd-cost card {swap.AddedCardId} (cost {card.Cost})");
                }
            }
        }
    }

    private static void TestPurePaladin(NpcDeckLibrary wildLibrary, params NpcDeckEntry[] opponents)
    {
        var pure = RequireDeck(wildLibrary, "npc-wild-paladin-pure");
        Program.Require(DeckRestrictions.IsPurePaladin(pure), "npc-wild-paladin-pure detected as Pure Paladin");

        foreach (var opp in opponents)
        {
            var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(pure, opp.ExpandedCardIds().ToList(), 77, isWild: true);
            foreach (string cid in unfair.Deck.ExpandedCardIds())
            {
                var card = Cards.FromId(cid);
                Program.Require(card.Class == CardClass.PALADIN,
                    $"Pure Paladin vs {opp.Id}: non-Paladin card {cid} ({card.Class}) present");
            }
        }
    }

    private static void TestNoMinionAndBigRecruitPools(NpcDeckLibrary wildLibrary, params NpcDeckEntry[] opponents)
    {
        foreach (string id in new[] { "npc-wild-outland-spell-mage" })
        {
            var spellMage = RequireDeck(wildLibrary, id);
            Program.Require(DeckRestrictions.IsNoMinionDeck(spellMage), id + " detected as no-minion deck");
            foreach (var opp in opponents)
            {
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(spellMage, opp.ExpandedCardIds().ToList(), 61, isWild: true);
                Program.Require(unfair.Swaps.Count == 0,
                    $"{id} vs {opp.Id}: no-minion Spell Mage must not receive minion tech swaps");
            }
        }
        var dmfWheel = RequireDeck(wildLibrary, "npc-wild-dmf-wheel-spell-mage");
        Program.Require(!DeckRestrictions.IsNoMinionDeck(dmfWheel), "npc-wild-dmf-wheel-spell-mage runs DMF_004 minion");

        foreach (string id in new[] { "npc-wild-big-priest", "npc-wild-big-shaman", "npc-wild-casual-big-druid" })
        {
            var bigDeck = RequireDeck(wildLibrary, id);
            Program.Require(DeckRestrictions.IsProtectedBigRecruitPool(bigDeck), id + " detected as protected big/recruit pool");
            foreach (var opp in opponents)
            {
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(bigDeck, opp.ExpandedCardIds().ToList(), 63, isWild: true);
                foreach (var swap in unfair.Swaps)
                {
                    var added = Cards.FromId(swap.AddedCardId);
                    Program.Require(added.Type != CardType.MINION,
                        $"{id} vs {opp.Id}: added minion {swap.AddedCardId} (cost {added.Cost}) into recruit pool");
                }
            }
        }
        // Y'Shaarj (OG_042) alone marks a deck with minions as a protected Big-recruit pool.
        Program.Require(DeckRestrictions.IsProtectedBigRecruitPool(new[] { "OG_042", "CS2_182", "CS2_172" }),
            "OG_042 alone marks a Big-recruit pool");
    }

    private static void TestFabledProtection(params NpcDeckEntry[] opponents)
    {
        var standardLibrary = NpcDeckLibrary.Parse(Program.Data("decks-v1.json"));
        var heraldDk = standardLibrary.Find("npc-recipe-herald-death-knight");
        Program.Require(heraldDk != null, "Missing npc-recipe-herald-death-knight in decks-v1.json");

        foreach (string id in new[] { "TIME_619", "TIME_619t", "TIME_619t2" })
        {
            Program.Require(DeckRestrictions.IsProtectedCard(id), "Fabled primary/companion must be protected: " + id);
            Program.Require(!DeckRestrictions.IsValidSwap(heraldDk, id, "CORE_SW_072", isWild: false),
                "IsValidSwap must reject removing Fabled card/companion " + id);
        }
        // Adding any Fabled primary or companion via tech swaps is also rejected.
        string flexCard = heraldDk.ExpandedCardIds().First(id => !DeckRestrictions.IsProtectedCard(id));
        foreach (string fabledAdd in new[] { "TIME_009", "TIME_009t1", "TIME_619", "TIME_619t2" })
        {
            Program.Require(!DeckRestrictions.IsValidSwap(heraldDk, flexCard, fabledAdd, isWild: false),
                "IsValidSwap must reject adding Fabled primary/companion " + fabledAdd);
        }

        var megaOpp = opponents.SelectMany(o => o.ExpandedCardIds()).ToList();
        var allOppLists = opponents.Select(o => o.ExpandedCardIds().ToList()).Concat(new[] { megaOpp }).ToList();
        foreach (var oppCards in allOppLists)
        {
            var res = AdaptiveTechSwaps.ApplyInstantCounterTech(heraldDk, oppCards, 719, isWild: false);
            var after = res.Deck.ExpandedCardIds().ToList();
            foreach (string id in new[] { "TIME_619", "TIME_619t", "TIME_619t2" })
            {
                Program.Require(after.Contains(id), "Herald DK lost Fabled primary/companion " + id);
            }
            LocalDecks.ValidateFabled(after);
            Program.Require(!SabberStoneCore.Actions.FabledRules.DeckErrors(after).Any(),
                "Herald DK swapped deck has FabledRules.DeckErrors");
        }

        // Also check every admitted Standard deck carrying any Fabled primary/companion.
        foreach (var deck in standardLibrary.Admitted)
        {
            var orig = deck.ExpandedCardIds().ToList();
            var fabledIds = orig.Where(id => SabberStoneCore.Actions.FabledRules.IsFabled(id) || LocalDecks.IsFabledCompanion(id))
                .Distinct(StringComparer.Ordinal).ToList();
            if (fabledIds.Count == 0) continue;
            var res = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, megaOpp, 720, isWild: false);
            var after = res.Deck.ExpandedCardIds().ToList();
            foreach (string id in fabledIds)
                Program.Require(after.Contains(id), deck.Id + " lost Fabled card/companion " + id);
            LocalDecks.ValidateFabled(after);
        }
    }

    private static void TestWeaponTechFallback(NpcDeckLibrary wildLibrary, NpcDeckEntry weaponOpp)
    {
        Program.Require(!WeaponTech.Contains("UNG_937"), "UNG_937 (Primalfin Lookout) removed from WeaponTech");
        foreach (string id in WeaponTech)
        {
            var card = Cards.FromId(id);
            Program.Require(card != null && card.Collectible && card.Implemented, "WeaponTech card playable: " + id);
            Program.Require((card.Text ?? string.Empty).IndexOf("weapon", StringComparison.OrdinalIgnoreCase) >= 0,
                "WeaponTech card text references weapon: " + id + " (" + card.Text + ")");
            Program.Require(card.PlayRequirements == null || !card.PlayRequirements.ContainsKey(PlayReq.REQ_TARGET_WITH_DEATHRATTLE),
                "WeaponTech card must not carry REQ_TARGET_WITH_DEATHRATTLE: " + id);
        }

        // Force fallback past CORE_SW_072 and EX1_066 by making a 40-card Highlander deck that already carries both.
        var renoDeck = RequireDeck(wildLibrary, "npc-wild-xl-reno-shudderwock-shaman");
        var expanded = renoDeck.ExpandedCardIds().ToList();
        int expectedSize = expanded.Count;
        var replaceIds = expanded.Where(id => !DeckRestrictions.IsProtectedCard(id) && !WeaponTech.Contains(id)).Take(2).ToList();
        Program.Require(replaceIds.Count == 2, "Found 2 flex slots for weapon fallback test");
        expanded[expanded.IndexOf(replaceIds[0])] = "CORE_SW_072";
        expanded[expanded.IndexOf(replaceIds[1])] = "EX1_066";
        Program.Require(expanded.Count == expectedSize, "Weapon fallback deck retains exact size");
        var grouped = expanded.GroupBy(x => x, StringComparer.Ordinal).Select(g => new NpcDeckCard(g.Key, g.Count())).ToList();
        var fallbackDeck = new NpcDeckEntry("test-weapon-fallback", 1, "Weapon Fallback", renoDeck.Class, renoDeck.Hero,
            renoDeck.Origin, renoDeck.Admission, null, renoDeck.Tags, renoDeck.Source, grouped, renoDeck.Sideboards);
        var res = AdaptiveTechSwaps.ApplyInstantCounterTech(fallbackDeck, weaponOpp.ExpandedCardIds().ToList(), 404, isWild: true);
        Program.Require(res.Swaps.Count >= 1 && res.Swaps.Any(s => s.AddedCardId == "LOOT_122" || s.AddedCardId == "DRG_082"),
            "Weapon fallback picked verified weapon tech (LOOT_122/DRG_082), got: " + string.Join(", ", res.Swaps.Select(s => s.AddedCardId)));
    }

    private static void TestRuntimeSwappedPlanOverride(NpcDeckLibrary wildLibrary, NpcDeckEntry baseDeck, NpcDeckEntry weaponOpp)
    {
        var skills = SkillCatalog.Parse(Program.Data("skills-v1.json"));
        var personalities = PersonalityCatalog.Parse(Program.Data("personalities-v1.json"));
        var npc = new NpcIdentity("npc.t.swap", 1, "Swap Tester", "", false, 1500,
            personalities.Archetypes[0].Id, DeckTaste.Netdecker, new[] { baseDeck.Class }, new[] { baseDeck.Id },
            null, null, 0, skills.Tiers[skills.Tiers.Count - 1].Id);
        var catalogs = new NpcWorldCatalogs(wildLibrary, skills, personalities, new NpcIdentity[0], null, null);
        var world = new NpcWorld(1, 999, catalogs, new[] { npc });
        var skill = skills.Find(npc.SkillId);
        var pers = personalities.Find(npc.PersonalityId);
        var profile = NpcEncounterProfiles.Build(npc, baseDeck, pers, skill);
        var enc = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 31415, "ranked", NpcDifficultyIds.Unfair);
        var oppDeck = NpcDeckLibrary.ToLocalDeck(baseDeck, npc.DisplayName);
        var playerDeck = NpcDeckLibrary.ToLocalDeck(weaponOpp, "Player");

        var expectedSwaps = AdaptiveTechSwaps.ApplyInstantCounterTech(baseDeck, playerDeck.CardIds, enc.MatchSeed, oppDeck.IsWild);
        Program.Require(expectedSwaps.Swaps.Count > 0, "Expected unfair counter tech swaps for runtime override test");

        NpcWorldRuntime.Install(world, new LadderMatchmaker(world));
        try
        {
            var cachedPlan = NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId);
            Program.Require(cachedPlan != null, "Cached unswapped plan resolved");

            // Fair difficulty (Hard) must leave the deck untouched even when ApplyMatchTech is called.
            var hardEnc = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 31415, "ranked", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(hardEnc);
            var hardLocal = NpcWorldRuntime.ApplyMatchTech(oppDeck, playerDeck);
            Program.Require(ReferenceEquals(hardLocal, oppDeck), "ApplyMatchTech leaves Hard encounter untouched");
            NpcWorldRuntime.End();

            // Unfair difficulty swaps tech and overrides PlanForId strictly for the active match.
            NpcWorldRuntime.Begin(enc);
            var swappedLocal = NpcWorldRuntime.ApplyMatchTech(oppDeck, playerDeck);
            Program.Require(!ReferenceEquals(swappedLocal, oppDeck), "ApplyMatchTech returned swapped LocalDeck for Unfair");

            var activePlan = NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId);
            Program.Require(activePlan != null && !ReferenceEquals(activePlan, cachedPlan),
                "PlanForId returned match-local swapped plan while active");

            foreach (var swap in expectedSwaps.Swaps)
            {
                Program.Require(activePlan.CardRoles.Any(r => string.Equals(r.CardId, swap.AddedCardId, StringComparison.Ordinal)),
                    "Swapped plan includes role for added tech card " + swap.AddedCardId);
                if (!expectedSwaps.Deck.ExpandedCardIds().Contains(swap.RemovedCardId, StringComparer.Ordinal))
                {
                    Program.Require(!activePlan.CardRoles.Any(r => string.Equals(r.CardId, swap.RemovedCardId, StringComparison.Ordinal)),
                        "Swapped plan omits fully removed card " + swap.RemovedCardId);
                }
            }

            // Legacy "extreme" encounter difficulty also routes to Unfair counter-tech.
            var legacyEnc = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 31415, "ranked", NpcDifficultyIds.LegacyExtreme);
            NpcWorldRuntime.Begin(legacyEnc);
            var legacySwapped = NpcWorldRuntime.ApplyMatchTech(oppDeck, playerDeck);
            Program.Require(!ReferenceEquals(legacySwapped, oppDeck), "ApplyMatchTech treats legacy extreme as Unfair");

            NpcWorldRuntime.End();
            var restoredPlan = NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId);
            Program.Require(ReferenceEquals(restoredPlan, cachedPlan),
                "End() restored cached unswapped plan without mutating it");
        }
        finally
        {
            NpcWorldRuntime.Uninstall();
        }
    }

    private static void TestRuntimeHardPocketMetaScopeAndZeroLeakage(
        NpcDeckLibrary wildLibrary, NpcDeckEntry baseDeck, NpcDeckEntry weaponOpp, NpcDeckEntry secretOpp)
    {
        var skills = SkillCatalog.Parse(Program.Data("skills-v1.json"));
        var personalities = PersonalityCatalog.Parse(Program.Data("personalities-v1.json"));
        var standardLibrary = NpcDeckLibrary.Parse(Program.Data("decks-v1.json"));
        var stdDeck = standardLibrary.Admitted.First();
        var npc = new NpcIdentity("npc.t.hard-pm", 1, "Hard Pocket Tester", "", false, 1500,
            personalities.Archetypes[0].Id, DeckTaste.Netdecker, new[] { baseDeck.Class }, new[] { baseDeck.Id },
            null, null, 0, skills.Tiers[skills.Tiers.Count - 1].Id);
        var catalogs = new NpcWorldCatalogs(wildLibrary, skills, personalities, new NpcIdentity[0], null, null);
        var world = new NpcWorld(1, 1001, catalogs, new[] { npc });
        var skill = skills.Find(npc.SkillId);
        var pers = personalities.Find(npc.PersonalityId);
        var profile = NpcEncounterProfiles.Build(npc, baseDeck, pers, skill);
        var oppDeck = NpcDeckLibrary.ToLocalDeck(baseDeck, npc.DisplayName);
        var weaponPlayerDeck = NpcDeckLibrary.ToLocalDeck(weaponOpp, "Player-Weapon");
        var secretPlayerDeck = NpcDeckLibrary.ToLocalDeck(secretOpp, "Player-Secret");
        var stdOppLocal = NpcDeckLibrary.ToLocalDeck(stdDeck, "Std-NPC");
        var classicOppLocal = new LocalDeck(baseDeck.Id, baseDeck.Name, baseDeck.Hero, npc.DisplayName, "", DeckStyle.Value,
            Array.Empty<string>(), baseDeck.ExpandedCardIds().ToArray(), classic: true, wild: false, drafted: false);
        var draftedOppLocal = new LocalDeck(baseDeck.Id, baseDeck.Name, baseDeck.Hero, npc.DisplayName, "", DeckStyle.Value,
            Array.Empty<string>(), baseDeck.ExpandedCardIds().ToArray(), classic: false, wild: true, drafted: true);

        var threeSecretSignals = BuildWindowSignals(TechNeed.Secret, 3);
        var sixSecretSignals = BuildWindowSignals(TechNeed.Secret, 6);
        var twoSecretSignals = BuildWindowSignals(TechNeed.Secret, 2);

        NpcWorldRuntime.Install(world, new LadderMatchmaker(world));
        try
        {
            var cachedPlan = NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId);

            // Below threshold (2/6) on Hard Ranked Wild Legend => untouched.
            var belowEnc = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 777, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(belowEnc);
            NpcWorldRuntime.SetRecentFinishedSignals(twoSecretSignals);
            var belowRes = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(ReferenceEquals(belowRes, oppDeck), "Hard Legend with 2/6 signals must not swap");
            NpcWorldRuntime.End();

            // Positive case + zero current-deck peeking: changing player's current deck list produces identical swapped cards.
            List<string> refSwappedCards = null;
            foreach (var currentPlayerDeck in new[] { weaponPlayerDeck, secretPlayerDeck, null })
            {
                var legendEnc = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 888, "legend-field", NpcDifficultyIds.Hard);
                NpcWorldRuntime.Begin(legendEnc);
                NpcWorldRuntime.SetRecentFinishedSignals(threeSecretSignals);
                var swapped = NpcWorldRuntime.ApplyMatchTech(oppDeck, currentPlayerDeck);
                Program.Require(!ReferenceEquals(swapped, oppDeck), "Hard Ranked Wild Legend with 3/6 Secret signals must swap");
                var swappedCards = swapped.CardIds.ToList();
                var added = swappedCards.Except(oppDeck.CardIds, StringComparer.Ordinal).ToList();
                if (added.Count == 0)
                    added = swappedCards.GroupBy(c => c, StringComparer.Ordinal)
                        .Where(g => g.Count() > oppDeck.CardIds.Count(x => x == g.Key))
                        .Select(g => g.Key).ToList();
                Program.Require(added.Count == 1 && SecretTech.Contains(added[0]),
                    "Hard pocket-meta must add 1 Secret tech card from signals (never Weapon from playerDeck), got: " + string.Join(",", added));
                Program.Require(swappedCards.All(c => !WeaponTech.Contains(c)),
                    "Hard pocket-meta must not peek at player's Kingsbane Rogue deck");
                if (refSwappedCards == null) refSwappedCards = swappedCards;
                else Program.Require(refSwappedCards.SequenceEqual(swappedCards),
                    "Hard pocket-meta output changed when current player deck changed (deck peeking leak!)");
                var activePlan = NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId);
                Program.Require(activePlan != null && !ReferenceEquals(activePlan, cachedPlan),
                    "Hard pocket-meta swapped plan must override cached plan while active");
                NpcWorldRuntime.End();
                Program.Require(ReferenceEquals(NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId), cachedPlan),
                    "End() must restore cached plan after Hard pocket-meta swap");
            }

            // Negative scope cases (all must stay completely untouched even with 6/6 Secret signals pushed):
            var blockedCases = new (string Label, NpcDeckEntry Entry, LocalDeck Opp, string Reason, string Difficulty)[]
            {
                ("below-Legend fixed-field", baseDeck, oppDeck, "fixed-field", NpcDifficultyIds.Hard),
                ("Casual", baseDeck, oppDeck, "casual", NpcDifficultyIds.Hard),
                ("Playtest", baseDeck, oppDeck, "playtest", NpcDifficultyIds.Hard),
                ("Arena reason", baseDeck, oppDeck, "arena", NpcDifficultyIds.Hard),
                ("Arena drafted", baseDeck, draftedOppLocal, "legend-field", NpcDifficultyIds.Hard),
                ("Standard", stdDeck, stdOppLocal, "legend-field", NpcDifficultyIds.Hard),
                ("Classic", baseDeck, classicOppLocal, "legend-field", NpcDifficultyIds.Hard),
                ("Easy", baseDeck, oppDeck, "legend-field", NpcDifficultyIds.Easy),
                ("Medium", baseDeck, oppDeck, "legend-field", NpcDifficultyIds.Medium),
            };
            foreach (var c in blockedCases)
            {
                var enc = new NpcEncounter(npc, c.Entry, skill, pers, profile, 1500, 999, c.Reason, c.Difficulty);
                NpcWorldRuntime.Begin(enc);
                NpcWorldRuntime.SetRecentFinishedSignals(sixSecretSignals);
                var res = NpcWorldRuntime.ApplyMatchTech(c.Opp, weaponPlayerDeck);
                Program.Require(ReferenceEquals(res, c.Opp),
                    "Hard pocket-meta must NOT trigger on " + c.Label);
                NpcWorldRuntime.End();
            }
        }
        finally
        {
            NpcWorldRuntime.Uninstall();
        }
    }

    private static void TestRuntimeRematchFreezesSwappedDecklist(
        NpcDeckLibrary wildLibrary, NpcDeckEntry baseDeck, NpcDeckEntry weaponOpp, NpcDeckEntry secretOpp)
    {
        var skills = SkillCatalog.Parse(Program.Data("skills-v1.json"));
        var personalities = PersonalityCatalog.Parse(Program.Data("personalities-v1.json"));
        var npc = new NpcIdentity("npc.t.rematch", 1, "Rematch Freeze Tester", "", false, 1500,
            personalities.Archetypes[0].Id, DeckTaste.Netdecker, new[] { baseDeck.Class }, new[] { baseDeck.Id },
            null, null, 0, skills.Tiers[skills.Tiers.Count - 1].Id);
        var catalogs = new NpcWorldCatalogs(wildLibrary, skills, personalities, new NpcIdentity[0], null, null);
        var world = new NpcWorld(1, 2002, catalogs, new[] { npc });
        var skill = skills.Find(npc.SkillId);
        var pers = personalities.Find(npc.PersonalityId);
        var profile = NpcEncounterProfiles.Build(npc, baseDeck, pers, skill);
        var oppDeck = NpcDeckLibrary.ToLocalDeck(baseDeck, npc.DisplayName);
        var weaponPlayerDeck = NpcDeckLibrary.ToLocalDeck(weaponOpp, "Player-Weapon");
        var secretPlayerDeck = NpcDeckLibrary.ToLocalDeck(secretOpp, "Player-Secret");

        NpcWorldRuntime.Install(world, new LadderMatchmaker(world));
        try
        {
            var cachedPlan = NpcWorldRuntime.PlanForId(baseDeck.EffectivePlanId);

            // A. Multi-game Hard Ranked Wild Legend rematch series freezes exact swapped decklist and plan.
            var g1 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 1001, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(g1);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 3));
            var g1Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(!ReferenceEquals(g1Local, oppDeck), "Rematch series Game 1 expected a Hard pocket-meta swap");
            var g1Cards = g1Local.CardIds.ToList();
            var g1Plan = DeckPlans.ForId(baseDeck.EffectivePlanId);
            Program.Require(g1Plan != null && !ReferenceEquals(g1Plan, cachedPlan), "Rematch series Game 1 expected swapped plan");
            NpcWorldRuntime.End();
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), cachedPlan),
                "End() after Game 1 restores cached plan");

            // Game 2: different seed + shifted signals (6/6 Weapon) => exact same Game 1 swapped decklist & plan.
            var g2 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 2002, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(g2);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Weapon, 6));
            var g2Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(!ReferenceEquals(g2Local, oppDeck) && g2Local.CardIds.SequenceEqual(g1Cards),
                "Rematch Game 2 must replay exact Game 1 swapped decklist despite new seed and shifted signals");
            var g2Plan = DeckPlans.ForId(baseDeck.EffectivePlanId);
            Program.Require(ReferenceEquals(g2Plan, g1Plan),
                "Rematch Game 2 must restore exact Game 1 swapped plan via DeckPlans.ForId");
            NpcWorldRuntime.End();

            // Game 3: another seed + empty signals => STILL exact same Game 1 swapped decklist & plan.
            var g3 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 3003, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(g3);
            NpcWorldRuntime.SetRecentFinishedSignals(Array.Empty<PlayerMatchSignal>());
            var g3Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, secretPlayerDeck);
            Program.Require(!ReferenceEquals(g3Local, oppDeck) && g3Local.CardIds.SequenceEqual(g1Cards),
                "Rematch Game 3 must replay exact Game 1 swapped decklist even with empty signals");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), g1Plan),
                "Rematch Game 3 must restore exact Game 1 swapped plan via DeckPlans.ForId");
            NpcWorldRuntime.End();

            // B. Game 1 with 0 swaps (< 3/6 signals) -> rematch with shifted 6/6 signals MUST stay unswapped.
            var zeroG1 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 4001, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(zeroG1);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 2));
            Program.Require(ReferenceEquals(NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck), oppDeck),
                "0-swap Game 1 should stay unswapped");
            NpcWorldRuntime.End();

            var zeroG2 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 4002, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(zeroG2);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Weapon, 6));
            Program.Require(ReferenceEquals(NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck), oppDeck),
                "Rematch after 0-swap Game 1 must stay unswapped (no surprise mid-rematch swap)");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), cachedPlan),
                "Rematch after 0-swap Game 1 keeps cached plan");
            NpcWorldRuntime.End();

            // C. Non-rematch Begin clears frozen rematch state so it cannot leak to a later rematch.
            var leakG1 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 4101, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(leakG1);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 3));
            Program.Require(!ReferenceEquals(NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck), oppDeck),
                "Expected swap before non-rematch reset test");
            NpcWorldRuntime.End();

            var otherMatch = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 4102, "fixed-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(otherMatch);
            NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            NpcWorldRuntime.End();

            var afterResetRematch = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 4103, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(afterResetRematch);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Weapon, 6));
            Program.Require(ReferenceEquals(NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck), oppDeck),
                "Non-rematch Begin must clear frozen rematch state");
            NpcWorldRuntime.End();

            // D. Unfair rematch also freezes its Game 1 swapped decklist across rematches.
            var unfairG1 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 5001, "legend-field", NpcDifficultyIds.Unfair);
            NpcWorldRuntime.Begin(unfairG1);
            var unfairG1Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(!ReferenceEquals(unfairG1Local, oppDeck), "Unfair Game 1 expected counter-tech swap");
            var unfairG1Cards = unfairG1Local.CardIds.ToList();
            var unfairG1Plan = DeckPlans.ForId(baseDeck.EffectivePlanId);
            NpcWorldRuntime.End();

            var unfairG2 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 5002, "rematch", NpcDifficultyIds.Unfair);
            NpcWorldRuntime.Begin(unfairG2);
            var unfairG2Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, secretPlayerDeck);
            Program.Require(!ReferenceEquals(unfairG2Local, oppDeck) && unfairG2Local.CardIds.SequenceEqual(unfairG1Cards),
                "Unfair rematch must freeze Game 1 swapped decklist despite new seed and player deck");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), unfairG1Plan),
                "Unfair rematch must restore exact Game 1 swapped plan");
            NpcWorldRuntime.End();

            // Finding 5: Direct ApplyUnfairCounterTech during a rematch must return the frozen Game 1 decklist without re-rolling.
            var unfairG3 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 5003, "rematch", NpcDifficultyIds.Unfair);
            NpcWorldRuntime.Begin(unfairG3);
            var unfairG3Direct = NpcWorldRuntime.ApplyUnfairCounterTech(oppDeck, secretPlayerDeck);
            Program.Require(!ReferenceEquals(unfairG3Direct, oppDeck) && unfairG3Direct.CardIds.SequenceEqual(unfairG1Cards),
                "Direct ApplyUnfairCounterTech during rematch must replay frozen Game 1 decklist without re-rolling");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), unfairG1Plan),
                "Direct ApplyUnfairCounterTech during rematch must restore frozen Game 1 swapped plan");
            var unfairG3DirectNull = NpcWorldRuntime.ApplyUnfairCounterTech(oppDeck, null);
            Program.Require(!ReferenceEquals(unfairG3DirectNull, oppDeck) && unfairG3DirectNull.CardIds.SequenceEqual(unfairG1Cards),
                "Direct ApplyUnfairCounterTech during rematch with null playerDeck must still replay frozen Game 1 decklist");
            NpcWorldRuntime.End();

            // Finding 2: Hard (swapped G1) -> Medium rematch (unswapped G2, invalidates freeze) -> Hard rematch (G3 stays unswapped).
            var f2G1 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 7001, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(f2G1);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 3));
            var f2G1Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(!ReferenceEquals(f2G1Local, oppDeck), "Finding 2 Game 1 expected Hard pocket-meta swap");
            NpcWorldRuntime.End();

            var f2G2 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 7002, "rematch", NpcDifficultyIds.Medium);
            NpcWorldRuntime.Begin(f2G2);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Weapon, 6));
            var f2G2Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(ReferenceEquals(f2G2Local, oppDeck), "Finding 2 Game 2 Medium rematch must be unswapped");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), cachedPlan),
                "Finding 2 Game 2 Medium rematch must keep cached plan");
            NpcWorldRuntime.End();

            var f2G3 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 7003, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(f2G3);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 6));
            var f2G3Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(ReferenceEquals(f2G3Local, oppDeck),
                "Finding 2 Game 3 Hard rematch must stay unswapped and not resurrect Game 1 after invalidated Medium Game 2");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), cachedPlan),
                "Finding 2 Game 3 Hard rematch must keep cached plan");
            NpcWorldRuntime.End();

            // Finding 3: Hard (swapped G1) -> non-rematch Begin() + AbortLaunch() -> subsequent Hard rematch preserves G1's frozen swap.
            var f3G1 = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 8001, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(f3G1);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 3));
            var f3G1Local = NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck);
            Program.Require(!ReferenceEquals(f3G1Local, oppDeck), "Finding 3 Game 1 expected Hard pocket-meta swap");
            var f3G1Cards = f3G1Local.CardIds.ToList();
            var f3G1Plan = DeckPlans.ForId(baseDeck.EffectivePlanId);
            Program.Require(f3G1Plan != null && !ReferenceEquals(f3G1Plan, cachedPlan), "Finding 3 Game 1 expected swapped plan");
            NpcWorldRuntime.End();

            var f3Aborted = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 8002, "fixed-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(f3Aborted);
            NpcWorldRuntime.AbortLaunch();
            Program.Require(NpcWorldRuntime.Active == null, "AbortLaunch must clear Active");

            var f3Rematch = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 8003, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(f3Rematch);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Weapon, 6));
            var f3RematchLocal = NpcWorldRuntime.ApplyMatchTech(oppDeck, secretPlayerDeck);
            Program.Require(!ReferenceEquals(f3RematchLocal, oppDeck) && f3RematchLocal.CardIds.SequenceEqual(f3G1Cards),
                "Finding 3 Hard rematch after aborted non-rematch launch must preserve Game 1 frozen swapped decklist");
            Program.Require(ReferenceEquals(DeckPlans.ForId(baseDeck.EffectivePlanId), f3G1Plan),
                "Finding 3 Hard rematch after aborted non-rematch launch must restore Game 1 swapped plan");
            NpcWorldRuntime.End();
        }
        finally
        {
            NpcWorldRuntime.Uninstall();
        }

        // E. Cold restart rematch (no frozen state in memory) stays unswapped even with 6/6 signals pushed.
        NpcWorldRuntime.Install(world, new LadderMatchmaker(world));
        try
        {
            var coldRematch = new NpcEncounter(npc, baseDeck, skill, pers, profile, 1500, 6001, "rematch", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(coldRematch);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 6));
            Program.Require(ReferenceEquals(NpcWorldRuntime.ApplyMatchTech(oppDeck, weaponPlayerDeck), oppDeck),
                "Rematch after cold restart (no frozen state) must stay unswapped");
            NpcWorldRuntime.End();
        }
        finally
        {
            NpcWorldRuntime.Uninstall();
        }
    }

    private static void TestExplicitPlanIdSwappedPlanResolution(
        NpcDeckLibrary wildLibrary, NpcDeckEntry weaponOpp, NpcDeckEntry secretOpp)
    {
        var baseWarrior = RequireDeck(wildLibrary, "npc-wild-pirate-warrior");
        var handWritten = DeckPlans.DragonWarrior;
        var explicitDeck = new NpcDeckEntry("npc-wild-test-dragon-warrior", 1, "Test Explicit PlanId Warrior",
            baseWarrior.Class, baseWarrior.Hero, baseWarrior.Origin, baseWarrior.Admission, handWritten.Id,
            baseWarrior.Tags, baseWarrior.Source, baseWarrior.Cards, baseWarrior.Sideboards);
        Program.Require(explicitDeck.EffectivePlanId == handWritten.Id, "Explicit PlanId should be EffectivePlanId");

        var testLib = new NpcDeckLibrary(wildLibrary.Schema, wildLibrary.LibraryVersion, wildLibrary.ActiveMeta,
            wildLibrary.Decks.Concat(new[] { explicitDeck }));
        var skills = SkillCatalog.Parse(Program.Data("skills-v1.json"));
        var personalities = PersonalityCatalog.Parse(Program.Data("personalities-v1.json"));
        var npc = new NpcIdentity("npc.t.explicit-plan", 1, "Explicit Plan Tester", "", false, 1500,
            personalities.Archetypes[0].Id, DeckTaste.Netdecker, new[] { explicitDeck.Class }, new[] { explicitDeck.Id },
            null, null, 0, skills.Tiers[skills.Tiers.Count - 1].Id);
        var catalogs = new NpcWorldCatalogs(testLib, skills, personalities, new NpcIdentity[0], null, null);
        var world = new NpcWorld(1, 3003, catalogs, new[] { npc });
        var skill = skills.Find(npc.SkillId);
        var pers = personalities.Find(npc.PersonalityId);
        var profile = NpcEncounterProfiles.Build(npc, explicitDeck, pers, skill);
        var oppDeck = NpcDeckLibrary.ToLocalDeck(explicitDeck, npc.DisplayName);
        var playerDeck = NpcDeckLibrary.ToLocalDeck(weaponOpp, "Player-Weapon");

        // Sanity check the swap produces a new card (use 3/6 Secret signals).
        var expectedSwap = AdaptiveTechSwaps.ApplyPocketMeta(explicitDeck, BuildWindowSignals(TechNeed.Secret, 3), 7007, isWild: true);
        Program.Require(expectedSwap.Swaps.Count == 1,
            "Expected explicit-planId test deck to swap 1 Secret tech card, got " + expectedSwap.Swaps.Count);
        string addedCardId = expectedSwap.Swaps[0].AddedCardId;

        NpcWorldRuntime.Install(world, new LadderMatchmaker(world));
        try
        {
            // BEFORE swap: resolves to exact static hand-written plan instance.
            Program.Require(ReferenceEquals(DeckPlans.ForId(handWritten.Id), handWritten),
                "Before swap, DeckPlans.ForId(explicitPlanId) must return static hand-written instance");

            // DURING active swap: resolves to match-local swapped plan overlaying hand-written plan.
            var enc = new NpcEncounter(npc, explicitDeck, skill, pers, profile, 1500, 7007, "legend-field", NpcDifficultyIds.Hard);
            NpcWorldRuntime.Begin(enc);
            NpcWorldRuntime.SetRecentFinishedSignals(BuildWindowSignals(TechNeed.Secret, 3));
            var swappedLocal = NpcWorldRuntime.ApplyMatchTech(oppDeck, playerDeck);
            Program.Require(!ReferenceEquals(swappedLocal, oppDeck), "Expected explicit-planId deck to swap under Hard Legend 3/6");

            var activePlan = DeckPlans.ForId(handWritten.Id);
            Program.Require(activePlan != null && !ReferenceEquals(activePlan, handWritten),
                "During swap, DeckPlans.ForId(explicitPlanId) must return match-local swapped plan (not static instance)");
            Program.Require(activePlan.CardRoles.Any(r => string.Equals(r.CardId, addedCardId, StringComparison.Ordinal)),
                "Swapped explicit-planId plan must contain derived role for added tech card " + addedCardId);
            Program.Require(ReferenceEquals(activePlan.Weights, handWritten.Weights),
                "Swapped explicit-planId plan must preserve hand-written Weights");
            Program.Require(activePlan.Holds.SequenceEqual(handWritten.Holds),
                "Swapped explicit-planId plan must preserve hand-written Holds");
            Program.Require(activePlan.AggressionCurve.SequenceEqual(handWritten.AggressionCurve),
                "Swapped explicit-planId plan must preserve hand-written AggressionCurve");
            Program.Require(activePlan.MulliganRules.SequenceEqual(handWritten.MulliganRules),
                "Swapped explicit-planId plan must preserve hand-written MulliganRules");
            Program.Require(activePlan.Hints.SequenceEqual(handWritten.Hints),
                "Swapped explicit-planId plan must preserve hand-written Hints");

            NpcWorldRuntime.End();

            // AFTER ClearSwappedPlan() (via End()): reverts cleanly to static hand-written plan.
            Program.Require(ReferenceEquals(DeckPlans.ForId(handWritten.Id), handWritten),
                "After End(), DeckPlans.ForId(explicitPlanId) must revert to static hand-written instance");
        }
        finally
        {
            NpcWorldRuntime.Uninstall();
        }
    }

    private static void TestThrowingSwappedPlanHookFallsThrough()
    {
        var previousHook = NpcWorldHooks.SwappedPlanForId;
        var previousLog = DeckPlans.SeamLog;
        var logged = new List<string>();
        try
        {
            DeckPlans.SeamLog = msg => logged.Add(msg);
            NpcWorldHooks.SwappedPlanForId = _ => throw new InvalidOperationException("swapped hook boom");

            var plan = DeckPlans.ForId(DeckPlans.DragonWarrior.Id);
            Program.Require(ReferenceEquals(plan, DeckPlans.DragonWarrior),
                "Throwing SwappedPlanForId hook must still fall through to static DeckPlans.DragonWarrior");
            Program.Require(DeckPlans.LastSeamError != null
                && DeckPlans.LastSeamError.Contains("swapped hook failed")
                && DeckPlans.LastSeamError.Contains("swapped hook boom"),
                "Throwing SwappedPlanForId hook must record error in DeckPlans.LastSeamError, got: " + DeckPlans.LastSeamError);
            Program.Require(logged.Count == 1 && logged[0] == DeckPlans.LastSeamError,
                "Throwing SwappedPlanForId hook must log via DeckPlans.SeamLog");
        }
        finally
        {
            NpcWorldHooks.SwappedPlanForId = previousHook;
            DeckPlans.SeamLog = previousLog;
        }
    }

    private static IReadOnlyList<PlayerMatchSignal> BuildWindowSignals(TechNeed need, int hits)
    {
        var list = new List<PlayerMatchSignal>(AdaptiveTechSwaps.PocketMetaWindow);
        for (int i = 0; i < AdaptiveTechSwaps.PocketMetaWindow; i++)
            list.Add(new PlayerMatchSignal(i < hits ? need : TechNeed.None, "m-" + i, i % 2 == 0));
        return list;
    }

    private static int TestAllAdmittedWildDecks(
        NpcDeckLibrary wildLibrary,
        List<NpcDeckEntry> admittedWild,
        params NpcDeckEntry[] opponents)
    {
        int verifiedVariants = 0;
        foreach (var deck in admittedWild)
        {
            var snap = Snapshot(deck);
            foreach (var opp in opponents)
            {
                var unfair = AdaptiveTechSwaps.ApplyInstantCounterTech(deck, opp.ExpandedCardIds().ToList(), 2026, isWild: true);
                AssertUnchanged(deck, snap, "matrix unfair " + deck.Id + " vs " + opp.Id);
                AssertValidVariant(wildLibrary, deck, unfair, "unfair-vs-" + opp.Id);
                verifiedVariants++;
            }
        }
        return verifiedVariants;
    }

    private static void AssertValidVariant(NpcDeckLibrary wildLibrary, NpcDeckEntry original, TechSwapResult res, string label)
    {
        var swapped = res.Deck;
        string ctx = original.Id + " [" + label + "]";

        var lib = new NpcDeckLibrary(wildLibrary.Schema, wildLibrary.LibraryVersion, wildLibrary.ActiveMeta, new[] { swapped });
        var problems = lib.Validate();
        Program.Require(problems.Count == 0, ctx + " NpcDeckLibrary.Validate failed: " + string.Join("; ", problems));

        var expanded = swapped.ExpandedCardIds().ToList();
        int expectedSize = LocalDecks.DeckSize(original.ExpandedCardIds());
        Program.Require(expanded.Count == expectedSize, $"{ctx}: size {expanded.Count} != expected {expectedSize}");
        Program.Require(swapped.Cards.GroupBy(c => c.Id, StringComparer.Ordinal).All(g => g.Count() == 1),
            ctx + ": duplicate card rows");

        CardClass deckClass;
        Program.Require(Enum.TryParse(swapped.Class, true, out deckClass), ctx + ": invalid class " + swapped.Class);

        var expandedCards = expanded.Select(Cards.FromId).ToList();
        var touristClass = LocalDecks.TouristClass(expandedCards, deckClass);

        var copyGroupCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        bool isHighlander = DeckRestrictions.IsHighlander(original);
        bool isPure = DeckRestrictions.IsPurePaladin(original);
        bool isOdd = DeckRestrictions.IsOdd(original);
        bool isEven = DeckRestrictions.IsEven(original);

        foreach (string id in expanded)
        {
            var card = Cards.FromId(id);
            Program.Require(card != null, $"{ctx}: unknown card {id}");
            Program.Require(LocalDecks.IsLegalWildCard(id), $"{ctx}: illegal Wild card {id}");
            if (isPure)
                Program.Require(card.Class == CardClass.PALADIN, $"{ctx}: Pure Paladin violated by {id} ({card.Class})");
            else
                Program.Require(LocalDecks.IsAllowedInDeck(card, deckClass, touristClass),
                    $"{ctx}: class legality violated by {id} ({card.Class} vs {deckClass}, tourist {touristClass})");

            string group = LocalCardCatalog.DeckCopyGroup(id);
            copyGroupCounts.TryGetValue(group, out int c);
            copyGroupCounts[group] = c + 1;
            int maxCopies = isHighlander || card.Rarity == Rarity.LEGENDARY ? 1 : 2;
            Program.Require(copyGroupCounts[group] <= maxCopies,
                $"{ctx}: copy group {group} exceeded limit ({copyGroupCounts[group]} > {maxCopies}) for {id}");
        }

        if (isOdd)
        {
            Program.Require(expanded.Contains("GIL_826"), ctx + ": lost GIL_826");
            foreach (var swap in res.Swaps)
                Program.Require((Cards.FromId(swap.AddedCardId).Cost % 2) == 1,
                    $"{ctx}: Odd deck added even card {swap.AddedCardId}");
        }
        if (isEven)
        {
            Program.Require(expanded.Contains("GIL_692"), ctx + ": lost GIL_692");
            foreach (var swap in res.Swaps)
                Program.Require((Cards.FromId(swap.AddedCardId).Cost % 2) == 0,
                    $"{ctx}: Even deck added odd card {swap.AddedCardId}");
        }

        foreach (var swap in res.Swaps)
        {
            Program.Require(!DeckRestrictions.IsProtectedCard(swap.RemovedCardId),
                $"{ctx}: removed protected card {swap.RemovedCardId}");
            Program.Require(!original.Sideboards.Any(sb => string.Equals(sb.Owner, swap.RemovedCardId, StringComparison.Ordinal)),
                $"{ctx}: removed sideboard owner {swap.RemovedCardId}");
        }

        var plan = AutoDeckPlan.Derive(swapped);
        Program.Require(plan != null && plan.DeckId == swapped.Id && plan.MulliganRules.Count > 0 && plan.CardRoles.Count > 0,
            ctx + ": AutoDeckPlan.Derive failed or returned empty plan");
    }

    private static NpcDeckEntry RequireDeck(NpcDeckLibrary library, string id)
    {
        var deck = library.Find(id);
        Program.Require(deck != null, "Missing required deck in wild-decks-v1.json: " + id);
        return deck;
    }

    private static List<string> Snapshot(NpcDeckEntry deck) => deck.ExpandedCardIds().ToList();

    private static void AssertUnchanged(NpcDeckEntry deck, List<string> before, string ctx)
    {
        var after = deck.ExpandedCardIds().ToList();
        Program.Require(before.SequenceEqual(after), "Source NpcDeckEntry mutated in " + ctx);
    }

    private static void AssertSameResult(TechSwapResult a, TechSwapResult b, string ctx)
    {
        Program.Require(a.DetectedNeeds == b.DetectedNeeds, ctx + ": DetectedNeeds mismatch");
        Program.Require(a.Swaps.Count == b.Swaps.Count, ctx + ": swap count mismatch");
        for (int i = 0; i < a.Swaps.Count; i++)
        {
            Program.Require(a.Swaps[i].RemovedCardId == b.Swaps[i].RemovedCardId
                && a.Swaps[i].AddedCardId == b.Swaps[i].AddedCardId
                && a.Swaps[i].Reason == b.Swaps[i].Reason,
                ctx + ": swap[" + i + "] mismatch");
        }
        Program.Require(a.Deck.ExpandedCardIds().SequenceEqual(b.Deck.ExpandedCardIds()),
            ctx + ": resulting card list mismatch");
    }

    private static EngineCard SafeCard(string id)
    {
        try { return Cards.FromId(id); }
        catch (KeyNotFoundException) { return null; }
    }

    private static bool HasTag(EngineCard card, GameTag tag)
    {
        return card != null && card.Tags != null && card.Tags.TryGetValue(tag, out int v) && v > 0;
    }
}
