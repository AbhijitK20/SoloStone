using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Tasks.PlayerTasks;

[Flags]
public enum PlaybookKind
{
    None = 0,
    KingsbaneWeapon = 1,
    WaygateSpellChain = 2,
    KaelthasSpellChain = 4,
    ArannaFatigueQuest = 8,
    MillFatigue = 16,
    ShudderwockCombo = 32,
    DemonSeedQuest = 64,
    HolyWrathCombo = 128,
    DiscardSynergy = 256,
    FaceClockAggro = 512,
    ResurrectBigCheat = 1024,
    CubeDeathrattle = 2048,
    DisruptionControl = 4096
}

// Declarative, fair-view-only archetype playbook inferred strictly from own decklist + static card definitions.
// Kept free of Npc.World references so tests/ai and tests/ai-golden compile cleanly.
public sealed class DeckPlaybook
{
    public static readonly DeckPlaybook Empty = new DeckPlaybook(
        PlaybookKind.None,
        Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
        Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
        Array.Empty<string>());

    public PlaybookKind Kinds { get; }
    public bool Has(PlaybookKind kind) => (Kinds & kind) != 0;

    public IReadOnlyList<string> KeyEngines { get; }
    public IReadOnlyList<string> ComboPieces { get; }
    public IReadOnlyList<string> DiscardPayoffs { get; }
    public IReadOnlyList<string> DiscardEnablers { get; }
    public IReadOnlyList<string> ResurrectPayoffs { get; }
    public IReadOnlyList<string> CubeTargets { get; }
    public IReadOnlyList<string> DisruptionCards { get; }

    private readonly HashSet<string> keyEnginesSet;
    private readonly HashSet<string> comboPiecesSet;
    private readonly HashSet<string> discardPayoffsSet;
    private readonly HashSet<string> discardEnablersSet;
    private readonly HashSet<string> resurrectPayoffsSet;
    private readonly HashSet<string> cubeTargetsSet;
    private readonly HashSet<string> disruptionCardsSet;

    internal bool IsKeyEngine(string cardId) => cardId != null && keyEnginesSet.Contains(cardId);
    internal bool IsComboPiece(string cardId) => cardId != null && comboPiecesSet.Contains(cardId);
    internal bool IsDiscardPayoff(string cardId) => cardId != null && discardPayoffsSet.Contains(cardId);
    internal bool IsDiscardEnabler(string cardId) => cardId != null && discardEnablersSet.Contains(cardId);
    internal bool IsResurrectPayoff(string cardId) => cardId != null && resurrectPayoffsSet.Contains(cardId);
    internal bool IsCubeTarget(string cardId) => cardId != null && cubeTargetsSet.Contains(cardId);
    internal bool IsDisruptionCard(string cardId) => cardId != null && disruptionCardsSet.Contains(cardId);

    public DeckPlaybook(
        PlaybookKind kinds,
        IEnumerable<string> keyEngines,
        IEnumerable<string> comboPieces,
        IEnumerable<string> discardPayoffs,
        IEnumerable<string> discardEnablers,
        IEnumerable<string> resurrectPayoffs,
        IEnumerable<string> cubeTargets,
        IEnumerable<string> disruptionCards)
    {
        Kinds = kinds;
        KeyEngines = CopySorted(keyEngines, out keyEnginesSet);
        ComboPieces = CopySorted(comboPieces, out comboPiecesSet);
        DiscardPayoffs = CopySorted(discardPayoffs, out discardPayoffsSet);
        DiscardEnablers = CopySorted(discardEnablers, out discardEnablersSet);
        ResurrectPayoffs = CopySorted(resurrectPayoffs, out resurrectPayoffsSet);
        CubeTargets = CopySorted(cubeTargets, out cubeTargetsSet);
        DisruptionCards = CopySorted(disruptionCards, out disruptionCardsSet);
    }

    private static IReadOnlyList<string> CopySorted(IEnumerable<string> items, out HashSet<string> set)
    {
        set = new HashSet<string>(StringComparer.Ordinal);
        if (items == null) return Array.AsReadOnly(Array.Empty<string>());
        foreach (var id in items)
            if (!string.IsNullOrEmpty(id)) set.Add(id);
        if (set.Count == 0) return Array.AsReadOnly(Array.Empty<string>());
        var arr = new string[set.Count];
        set.CopyTo(arr);
        Array.Sort(arr, StringComparer.Ordinal);
        return Array.AsReadOnly(arr);
    }

    // Verified static card sets (Ordinal lookup, zero per-node allocation).
    internal static readonly HashSet<string> KnownDiscardPayoffs = new HashSet<string>(StringComparer.Ordinal)
    {
        "BT_300", "RLK_534", "RLK_532", "AT_022", "KAR_205", "SCH_147"
    };

    internal static readonly HashSet<string> KnownDiscardEnablers = new HashSet<string>(StringComparer.Ordinal)
    {
        "BT_301", "ULD_163", "DMF_119", "LOOT_417", "WON_100", "WON_103", "EX1_308"
    };

    internal static readonly HashSet<string> KnownDiscardEngines = new HashSet<string>(StringComparer.Ordinal)
    {
        "KAR_089", "AT_021"
    };

    internal static readonly HashSet<string> KnownDiscardAll = new HashSet<string>(StringComparer.Ordinal)
    {
        "KAR_089", "BT_300", "BT_301", "RLK_534", "RLK_532", "AT_022", "KAR_205",
        "ULD_163", "DMF_119", "LOOT_417", "SCH_147", "WON_100", "WON_103",
        "AT_021", "EX1_308"
    };

    internal static readonly HashSet<string> KnownResurrectOrCheat = new HashSet<string>(StringComparer.Ordinal)
    {
        "ICC_235", "ICC_213", "LOOT_507", "DAL_724", "BRM_017",
        "KAR_114", "DAL_052", "BOT_099", "GVG_029", "REV_923",
        "CS2_038", "FP1_025", "WON_335"
    };

    internal static readonly HashSet<string> KnownResurrectSpells = new HashSet<string>(StringComparer.Ordinal)
    {
        "ICC_213", "LOOT_507", "DAL_724", "BRM_017"
    };

    internal static readonly HashSet<string> KnownBigCheats = new HashSet<string>(StringComparer.Ordinal)
    {
        "ICC_235", "KAR_114", "DAL_052", "BOT_099", "GVG_029", "REV_923"
    };

    internal static readonly HashSet<string> KnownDisruptionCards = new HashSet<string>(StringComparer.Ordinal)
    {
        "WW_0700", "CFM_790", "CORE_CFM_790", "WC_030", "REV_238",
        "FP1_030", "JAM_034", "LOOT_516", "CORE_LOOT_516", "EX1_144"
    };

    internal static readonly HashSet<string> KnownKingsbaneTutors = new HashSet<string>(StringComparer.Ordinal)
    {
        "LOOT_033", "TRL_124", "ETC_418", "AV_201"
    };

    internal static readonly HashSet<string> KnownWeaponBuffs = new HashSet<string>(StringComparer.Ordinal)
    {
        "CS2_074", "CORE_CS2_074", "ICC_221", "GVG_022", "GVG_023", "OG_267",
        "BAR_318", "BAR_323", "YOP_015", "DMF_709", "NEW1_024", "SCH_305"
    };

    internal static readonly HashSet<string> KnownShudderCopy = new HashSet<string>(StringComparer.Ordinal)
    {
        "CFM_668", "TSC_960"
    };

    internal static readonly HashSet<string> KnownShudderBounce = new HashSet<string>(StringComparer.Ordinal)
    {
        "LOOT_358", "LOOT_516", "CORE_LOOT_516"
    };

    internal static readonly HashSet<string> KnownShudderPayoffs = new HashSet<string>(StringComparer.Ordinal)
    {
        "FP1_030", "AV_255", "WC_030", "WW_0700", "RLK_222", "LOE_077", "DED_509"
    };

    internal static readonly HashSet<string> KnownKeyEngines = new HashSet<string>(StringComparer.Ordinal)
    {
        "LOOT_542", "LOOT_033", "KAR_089", "AT_021", "LOOT_420",
        "BT_307", "MAW_016", "SCH_428", "ICC_235", "KAR_114", "DAL_052",
        "TSC_086", "EX1_608", "BT_255", "LOE_077", "SW_115", "BAR_860",
        "LOOT_161", "DAL_603", "UNG_028", "SW_091", "SW_039", "VAC_501"
    };

    internal static readonly HashSet<string> KnownComboPieces = new HashSet<string>(StringComparer.Ordinal)
    {
        "GIL_820", "EX1_365", "TRL_300", "GDB_142", "MAW_016", "SCH_428",
        "UNG_028", "UNG_028t", "DAL_603", "EX1_608", "SCH_352", "RLK_803",
        "BT_255", "VAC_501", "EX1_050", "BRM_007", "NEW1_004",
        "SW_091", "SW_091t4", "OG_133", "ICC_831", "AV_317", "LOOT_161", "LOOT_017"
    };

    internal static readonly HashSet<string> KnownWaygateFinishers = new HashSet<string>(StringComparer.Ordinal)
    {
        "CORE_EX1_559", "EX1_559", "EX1_105", "EX1_586", "EX1_620", "UNG_079", "SW_108", "RLK_803"
    };

    internal static readonly HashSet<string> KnownSpellChainEnablers = new HashSet<string>(StringComparer.Ordinal)
    {
        "EX1_608", "BT_255", "LOE_077", "SW_115", "BT_307", "BAR_860"
    };

    internal static readonly HashSet<string> KnownSurvivalStalls = new HashSet<string>(StringComparer.Ordinal)
    {
        "EX1_295", "TRL_302", "REV_504"
    };

    internal static readonly HashSet<string> KnownCubeHighTargets = new HashSet<string>(StringComparer.Ordinal)
    {
        "LOOT_368", "LOOT_306", "FP1_012", "EX1_016", "CORE_EX1_016", "GVG_021", "REV_923", "LOOT_353"
    };

    public static DeckPlaybook Infer(IEnumerable<string> cardIds, bool isAggro = false, bool isCombo = false)
    {
        if (cardIds == null) return Empty;
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in cardIds)
            if (!string.IsNullOrEmpty(id)) unique.Add(id);
        if (unique.Count == 0) return Empty;

        bool HasId(string id) => unique.Contains(id);

        var kinds = PlaybookKind.None;

        if (HasId("LOOT_542"))
            kinds |= PlaybookKind.KingsbaneWeapon;

        if (HasId("UNG_028") || (HasId("EX1_295") && (HasId("RLK_803") || HasId("SCH_352") || HasId("DAL_603"))))
            kinds |= PlaybookKind.WaygateSpellChain;

        if (HasId("BT_255"))
            kinds |= PlaybookKind.KaelthasSpellChain;

        if (HasId("VAC_501"))
            kinds |= PlaybookKind.ArannaFatigueQuest;

        if (HasId("EX1_050") && (HasId("BRM_007") || HasId("NEW1_004") || HasId("EX1_144")))
            kinds |= PlaybookKind.MillFatigue;

        if (HasId("GIL_820"))
            kinds |= PlaybookKind.ShudderwockCombo;

        if (HasId("SW_091"))
            kinds |= PlaybookKind.DemonSeedQuest;

        if (HasId("EX1_365") && (HasId("MAW_016") || HasId("SCH_428") || HasId("TRL_300") || HasId("GDB_142")))
            kinds |= PlaybookKind.HolyWrathCombo;

        int discardCount = 0;
        int pirateCount = 0;
        bool hasResurrectCheat = false;
        bool hasDisruption = false;

        var engines = new List<string>();
        var combos = new List<string>();
        var discardPayoffs = new List<string>();
        var discardEnablers = new List<string>();
        var resurrectPayoffs = new List<string>();
        var cubeTargets = new List<string>();
        var disruption = new List<string>();

        foreach (var id in unique)
        {
            if (KnownDiscardAll.Contains(id)) discardCount++;
            if (KnownDiscardPayoffs.Contains(id)) discardPayoffs.Add(id);
            if (KnownDiscardEnablers.Contains(id)) discardEnablers.Add(id);
            if (KnownKeyEngines.Contains(id)) engines.Add(id);
            if (KnownComboPieces.Contains(id)) combos.Add(id);
            if (KnownResurrectOrCheat.Contains(id)) hasResurrectCheat = true;
            if (KnownDisruptionCards.Contains(id)) { hasDisruption = true; disruption.Add(id); }

            var card = Cards.FromId(id);
            if (card == null || card.Type == CardType.INVALID) continue;
            if (card.Type == CardType.MINION)
            {
                if (card.IsRace(Race.PIRATE)) pirateCount++;
                bool hasDr = card.Power?.DeathrattleTask != null;
                if (card.Cost >= 7 || (card.Cost >= 6 && (hasDr || card.IsRace(Race.DEMON) || card.Taunt)))
                    resurrectPayoffs.Add(id);
                if (KnownCubeHighTargets.Contains(id) || (card.Cost >= 5 && (hasDr || card.IsRace(Race.DEMON))))
                    cubeTargets.Add(id);
            }
        }

        if (discardCount >= 3)
            kinds |= PlaybookKind.DiscardSynergy;

        bool pirateAggro = HasId("TSC_086") || HasId("SW_028") || HasId("VAC_933")
            || (HasId("CFM_637") && (HasId("DRG_056") || HasId("CS2_146")))
            || (!isCombo && pirateCount >= 5);
        if (isAggro || pirateAggro)
            kinds |= PlaybookKind.FaceClockAggro;

        if (hasResurrectCheat)
            kinds |= PlaybookKind.ResurrectBigCheat;

        if (HasId("LOOT_161") || HasId("OG_133") || HasId("AV_317"))
            kinds |= PlaybookKind.CubeDeathrattle;

        if (hasDisruption)
            kinds |= PlaybookKind.DisruptionControl;

        if (kinds == PlaybookKind.None) return Empty;

        return new DeckPlaybook(kinds, engines, combos, discardPayoffs, discardEnablers,
            resurrectPayoffs, cubeTargets, disruption);
    }

    // Lightweight O(hand + board) ordering bias for TurnBeam.Order(); zero LINQ/allocations.
    public static double ActionOrderBonus(FairFacts facts, BotAction action, DeckPlaybook playbook)
    {
        if (playbook == null || playbook.Kinds == PlaybookKind.None || facts == null || action == null)
            return 0;

        var own = facts.Own;
        var enemy = facts.Opponent;
        var hand = own.Hand;
        var board = own.Board;

        if (action.Type == PlayerTaskType.PLAY_CARD)
        {
            FairCard source = null;
            for (int i = 0; i < hand.Count; i++)
                if (hand[i].EntityId == action.Source) { source = hand[i]; break; }
            if (source == null || source.Unknown || string.IsNullOrEmpty(source.CardId))
                return 0;

            string cid = source.CardId;
            double bonus = 0;

            // Setup/enablers first.
            if (playbook.Has(PlaybookKind.DiscardSynergy) && KnownDiscardEngines.Contains(cid))
            {
                if (HandContainsAny(hand, KnownDiscardEnablers, source.EntityId))
                    bonus += 18;
            }

            if (KnownSpellChainEnablers.Contains(cid))
            {
                bool hasFollowup = false;
                for (int i = 0; i < hand.Count; i++)
                {
                    var h = hand[i];
                    if (h.Unknown || h.EntityId == source.EntityId) continue;
                    if (h.Type == CardType.SPELL || (h.Type == CardType.MINION && Cards.FromId(h.CardId)[GameTag.BATTLECRY] != 0))
                    { hasFollowup = true; break; }
                }
                if (hasFollowup) bonus += 16;
            }

            if (playbook.Has(PlaybookKind.HolyWrathCombo))
            {
                if ((cid == "MAW_016" || cid == "SCH_428") && HandContains(hand, "EX1_365"))
                    bonus += 22;
                else if (cid == "EX1_365" && !own.DeckOrderedHighToLow && own.DeckCount > 2)
                    bonus -= 20;
            }

            if (playbook.Has(PlaybookKind.KingsbaneWeapon))
            {
                bool kingsbaneEquipped = own.Weapon != null && own.Weapon.CardId == "LOOT_542";
                if (!kingsbaneEquipped && (cid == "LOOT_542" || cid == "LOOT_033" || cid == "ETC_418" || cid == "TRL_124"))
                    bonus += 20;
                else if (!kingsbaneEquipped && KnownWeaponBuffs.Contains(cid)
                    && (HandContains(hand, "LOOT_542") || facts.OwnDeckKnowledge.ContainsKey("LOOT_542")))
                    bonus -= 16;
            }

            if (playbook.Has(PlaybookKind.CubeDeathrattle))
            {
                if (cid == "LOOT_161" && HasGoodCubeTargetOnBoard(board, playbook))
                    bonus += 15;
                else if ((cid == "LOOT_017" || cid == "ULD_717") && HandContains(hand, "LOOT_161") && HasGoodCubeTargetOnBoard(board, playbook))
                    bonus -= 12;
            }

            if (KnownSurvivalStalls.Contains(cid) && own.EffectiveLife <= 15)
                bonus += 18;

            if (playbook.Has(PlaybookKind.DemonSeedQuest) && cid == "SW_091t4")
                bonus += 25;

            // Face burn priority when in 2-turn lethal reach for FaceClockAggro.
            if (playbook.Has(PlaybookKind.FaceClockAggro)
                && action.Target == enemy.Hero.EntityId
                && source.Type == CardType.SPELL
                && CardFrequencies.FaceDamage(cid) > 0
                && IsInQuickTwoTurnReach(own, enemy, hand))
            {
                bonus += 12;
            }

            // Deprioritize premature combo-breakers.
            if (playbook.Has(PlaybookKind.ShudderwockCombo) && cid == "GIL_820")
            {
                if (!IsShudderReady(own.PlayedCardIds)) bonus -= 20;
            }

            if (playbook.Has(PlaybookKind.DisruptionControl))
            {
                if ((cid == "CFM_790" || cid == "CORE_CFM_790") && facts.Turn <= 4 && own.EffectiveLife > 14)
                    bonus -= 15;
                else if ((cid == "LOOT_516" || cid == "CORE_LOOT_516") && !HasHighValueFriendlyMinion(board))
                    bonus -= 14;
            }

            if (playbook.Has(PlaybookKind.WaygateSpellChain) && cid == "UNG_028t")
            {
                if (TotalBoardAttack(board) < 6 && !HandContainsAny(hand, KnownWaygateFinishers, source.EntityId))
                    bonus -= 18;
            }

            return bonus;
        }

        if ((action.Type == PlayerTaskType.MINION_ATTACK || action.Type == PlayerTaskType.HERO_ATTACK)
            && playbook.Has(PlaybookKind.FaceClockAggro)
            && action.Target == enemy.Hero.EntityId
            && IsInQuickTwoTurnReach(own, enemy, hand))
        {
            return 12;
        }

        return 0;
    }

    // Short diversity bucket key for TurnBeam frontier preservation.
    public static string BucketKey(FairFacts facts, DeckPlaybook playbook)
    {
        if (playbook == null || playbook.Kinds == PlaybookKind.None || facts == null)
            return "";

        var own = facts.Own;
        var enemy = facts.Opponent;

        if (own.DeckOrderedHighToLow) return "setup";
        if (playbook.Has(PlaybookKind.KingsbaneWeapon) && own.Weapon != null && own.Weapon.CardId == "LOOT_542" && own.Weapon.Attack >= 3)
            return "setup";
        if (playbook.Has(PlaybookKind.DemonSeedQuest))
        {
            for (int i = 0; i < own.QuestEffects.Count; i++)
                if (own.QuestEffects[i].CardId == "SW_091t5") return "setup";
        }
        for (int i = 0; i < own.Board.Count; i++)
        {
            string cid = own.Board[i].CardId;
            if (cid == "KAR_089" || cid == "BT_255" || cid == "LOE_077" || cid == "SW_115"
                || cid == "BAR_860" || cid == "EX1_608" || cid == "LOOT_161")
                return "setup";
        }
        if (own.Weapon != null && own.Weapon.CardId == "LOOT_420") return "setup";

        for (int i = 0; i < own.Hand.Count; i++)
        {
            var c = own.Hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "GIL_820" || cid == "EX1_365" || cid == "UNG_028t" || cid == "BT_255"
                || cid == "VAC_501" || cid == "EX1_050" || cid == "WW_0700"
                || cid == "OG_133" || cid == "ICC_831" || cid == "AV_317")
                return "combo-hold";
        }

        if (playbook.Has(PlaybookKind.FaceClockAggro) && enemy.EffectiveLife <= 18)
            return "face";

        return "";
    }

    private static bool HandContains(IReadOnlyList<FairCard> hand, string cardId)
    {
        for (int i = 0; i < hand.Count; i++)
            if (!hand[i].Unknown && hand[i].CardId == cardId) return true;
        return false;
    }

    private static bool HandContainsAny(IReadOnlyList<FairCard> hand, HashSet<string> ids, int excludeEntityId)
    {
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (!c.Unknown && c.EntityId != excludeEntityId && ids.Contains(c.CardId)) return true;
        }
        return false;
    }

    private static int TotalBoardAttack(IReadOnlyList<FairCard> board)
    {
        int sum = 0;
        for (int i = 0; i < board.Count; i++)
            if (!board[i].CantAttack && !board[i].Untouchable && !board[i].Frozen) sum += Math.Max(0, board[i].Attack);
        return sum;
    }

    private static bool HasGoodCubeTargetOnBoard(IReadOnlyList<FairCard> board, DeckPlaybook playbook)
    {
        for (int i = 0; i < board.Count; i++)
        {
            var m = board[i];
            if (m.Untouchable || m.Unknown) continue;
            if (playbook.IsCubeTarget(m.CardId) || KnownCubeHighTargets.Contains(m.CardId)) return true;
            if (m.Cost >= 5 && m.DeathValue.Any) return true;
        }
        return false;
    }

    private static bool HasHighValueFriendlyMinion(IReadOnlyList<FairCard> board)
    {
        for (int i = 0; i < board.Count; i++)
        {
            var m = board[i];
            if (m.Unknown || m.Untouchable) continue;
            if (m.Cost >= 4 || KnownComboPieces.Contains(m.CardId) || KnownShudderCopy.Contains(m.CardId)
                || KnownShudderBounce.Contains(m.CardId) || KnownShudderPayoffs.Contains(m.CardId)
                || KnownDisruptionCards.Contains(m.CardId))
                return true;
        }
        return false;
    }

    internal static void CountShudderPrereqs(IReadOnlyList<string> played, out int copyPlayed, out int bouncePlayed, out int payoffPlayed)
    {
        copyPlayed = 0;
        bouncePlayed = 0;
        payoffPlayed = 0;
        if (played == null) return;
        for (int i = 0; i < played.Count; i++)
        {
            string id = played[i];
            if (KnownShudderCopy.Contains(id)) copyPlayed++;
            else if (KnownShudderBounce.Contains(id)) bouncePlayed++;
            else if (KnownShudderPayoffs.Contains(id)) payoffPlayed++;
        }
    }

    internal static bool IsShudderReady(IReadOnlyList<string> played)
    {
        CountShudderPrereqs(played, out int copyPlayed, out int bouncePlayed, out int payoffPlayed);
        return (bouncePlayed >= 1 && (copyPlayed >= 1 || payoffPlayed >= 1))
            || (copyPlayed >= 1 && payoffPlayed >= 1);
    }

    private static bool IsInQuickTwoTurnReach(FairPlayer own, FairPlayer enemy, IReadOnlyList<FairCard> hand)
    {
        long enemyLife = enemy.EffectiveLife;
        if (enemyLife <= 0) return true;
        int attackReach = TotalBoardAttack(own.Board);
        if (own.Weapon != null && own.Weapon.Attack > 0 && own.Weapon.Durability > 0 && !own.Hero.Frozen && !own.Hero.CantAttackHeroes)
            attackReach += own.Weapon.Attack * Math.Min(2, own.Weapon.Durability);
        int tauntBlock = 0;
        for (int i = 0; i < enemy.Board.Count; i++)
        {
            var m = enemy.Board[i];
            if (m.Taunt && !m.Stealth && !m.Untouchable && !m.Immune)
                tauntBlock += m.Health + (m.DivineShield ? 2 : 0);
        }
        int reach = Math.Max(0, attackReach - tauntBlock);
        int manaBudget = own.Mana + Math.Min(own.MaxMana, own.BaseMana + 1);
        if (own.HeroPower != null)
        {
            int hpDmg = CardFrequencies.FaceDamage(own.HeroPower.CardId);
            int hpCost = Math.Max(0, own.HeroPower.Cost);
            if (hpDmg > 0 && hpCost <= manaBudget)
            {
                reach += hpDmg;
                manaBudget -= hpCost;
            }
        }
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown || c.Cost > manaBudget) continue;
            int burn = CardFrequencies.FaceDamage(c.CardId);
            if (burn > 0) { reach += burn; manaBudget -= Math.Max(0, c.Cost); }
        }
        return enemyLife <= reach;
    }
}
