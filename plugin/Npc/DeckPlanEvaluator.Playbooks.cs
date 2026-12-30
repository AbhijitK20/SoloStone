using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;

public sealed partial class DeckPlanEvaluator
{
    // archetype-playbooks (AiFixes): default ON; wired from profile.Fixes in TurnPlanner and GoldenPilot.
    internal bool ArchetypePlaybooks { get; set; } = true;

    private static readonly ConcurrentDictionary<string, bool> weaponBuffCache =
        new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, bool> removalCardCache =
        new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

    private static bool IsWeaponBuffCard(string cardId)
    {
        if (string.IsNullOrEmpty(cardId)) return false;
        if (DeckPlaybook.KnownWeaponBuffs.Contains(cardId)) return true;
        return weaponBuffCache.GetOrAdd(cardId, id => {
            var c = Cards.FromId(id);
            if (c == null || string.IsNullOrEmpty(c.Text)) return false;
            string t = c.Text.Replace('_', ' ').ToLowerInvariant();
            return t.Contains("your weapon") && (t.Contains("+") || t.Contains("attack") || t.Contains("lifesteal") || t.Contains("poisonous") || t.Contains("immune"));
        });
    }

    private bool IsRemovalOrAoeCard(string cardId)
    {
        if (string.IsNullOrEmpty(cardId)) return false;
        for (int i = 0; i < Plan.CardRoles.Count; i++)
            if (Plan.CardRoles[i].CardId == cardId && (Plan.CardRoles[i].Roles & CardRole.Removal) != 0)
                return true;
        return removalCardCache.GetOrAdd(cardId, id => {
            if (CardFrequencies.ClearDamage(id) > 0) return true;
            var c = Cards.FromId(id);
            if (c == null || c.Type != CardType.SPELL || string.IsNullOrEmpty(c.Text)) return false;
            string t = c.Text.Replace('_', ' ').ToLowerInvariant();
            return t.Contains("destroy a") || t.Contains("destroy an") || t.Contains("destroy all")
                || t.Contains("transform a") || t.Contains("silence") || t.Contains("return an enemy");
        });
    }

    internal bool PlaybookBoundaryChanges(FairFacts f)
    {
        var pb = Plan.Playbook;
        if (pb == null || pb.Kinds == PlaybookKind.None) return false;
        var kinds = pb.Kinds;
        if ((kinds & PlaybookKind.KaelthasSpellChain) != 0 && f.Own.SpellsPlayedThisTurn > 0)
            return true;
        if ((kinds & PlaybookKind.DisruptionControl) != 0
            && (f.Turn == 4 || f.Turn == 6 || f.Turn == 7
                || HasBoardCard(f.Own.Board, "FP1_030") || HasBoardCard(f.Own.Board, "JAM_034")))
            return true;
        if ((kinds & PlaybookKind.ShudderwockCombo) != 0 && HasBoardCard(f.Own.Board, "GIL_820"))
            return true;
        if ((kinds & PlaybookKind.WaygateSpellChain) != 0 && f.Own.ExtraTurnsLeft > 0)
            return true;
        return false;
    }

    private static bool HasBoardCard(IReadOnlyList<FairCard> board, string cardId)
    {
        for (int i = 0; i < board.Count; i++)
            if (board[i].CardId == cardId) return true;
        return false;
    }

    // Strictly fair-view, zero-LINQ playbook scoring across all 6 archetype domains.
    internal double PlaybookScore(FairPlayer own, FairPlayer enemy, int turn, long ownLife, long enemyLife,
        IReadOnlyDictionary<string, int> ownDeck, IReadOnlyList<FairCard> hand, IEnumerable<FairCard> secrets,
        FairFacts facts, bool reversed)
    {
        if (!ArchetypePlaybooks) return 0;
        var pb = Plan.Playbook;
        if (pb == null || pb.Kinds == PlaybookKind.None) return 0;

        double total = 0;
        var kinds = pb.Kinds;

        if ((kinds & PlaybookKind.KingsbaneWeapon) != 0)
            total += ScoreKingsbane(own, enemyLife, ownDeck, hand);

        if ((kinds & PlaybookKind.ShudderwockCombo) != 0)
            total += ScoreShudderwock(own, hand);

        if ((kinds & PlaybookKind.HolyWrathCombo) != 0)
            total += ScoreHolyWrath(own, ownLife, ownDeck, hand, facts, reversed);

        if ((kinds & PlaybookKind.WaygateSpellChain) != 0)
            total += ScoreWaygate(own, ownLife, hand, secrets);

        if ((kinds & PlaybookKind.KaelthasSpellChain) != 0)
            total += ScoreKaelthas(own, hand);

        if ((kinds & PlaybookKind.ArannaFatigueQuest) != 0)
            total += ScoreAranna(own, hand);

        if ((kinds & PlaybookKind.MillFatigue) != 0)
            total += ScoreMill(own, enemy, ownLife, hand);

        if ((kinds & PlaybookKind.DemonSeedQuest) != 0)
            total += ScoreDemonSeed(own, ownLife, enemyLife, hand);

        if ((kinds & PlaybookKind.DiscardSynergy) != 0)
            total += ScoreDiscard(own, ownDeck, hand);

        if ((kinds & PlaybookKind.FaceClockAggro) != 0)
            total += ScoreFaceClock(own, enemy, ownLife, enemyLife, hand, secrets, facts, reversed);

        if ((kinds & PlaybookKind.ResurrectBigCheat) != 0)
            total += ScoreResurrect(own, ownLife, ownDeck, hand, pb, facts, reversed);

        if ((kinds & PlaybookKind.CubeDeathrattle) != 0)
            total += ScoreCube(own, ownLife, hand, pb);

        if ((kinds & PlaybookKind.DisruptionControl) != 0)
            total += ScoreDisruption(own, enemy, turn, ownLife, enemyLife, hand, facts, reversed);

        // Hard global bound so playbook guidance never overrides survival threats or real lethal.
        return Math.Max(-60.0, Math.Min(60.0, total));
    }

    // 1. KingsbaneWeapon
    private static double ScoreKingsbane(FairPlayer own, long enemyLife, IReadOnlyDictionary<string, int> ownDeck, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        bool equipped = own.Weapon != null && own.Weapon.CardId == "LOOT_542" && own.Weapon.Durability > 0;
        int buffCount = 0;
        bool hasTutor = false;
        bool hasDoomerang = false;
        bool kbInHand = false;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "LOOT_542") kbInHand = true;
            else if (cid == "ICC_233") hasDoomerang = true;
            else if (DeckPlaybook.KnownKingsbaneTutors.Contains(cid)) hasTutor = true;
            if (IsWeaponBuffCard(cid)) buffCount++;
        }

        if (equipped)
        {
            // Permanent scaling weapon value across recycles.
            score += Math.Min(24.0, own.Weapon.Attack * 2.0) + Math.Min(8.0, own.Weapon.Durability * 1.5);
            if (hasDoomerang && own.Weapon.Attack >= 3)
                score += own.Weapon.Durability == 1 ? 5.5 : 3.0;
        }
        else
        {
            bool kbInDeck = ownDeck != null && ownDeck.TryGetValue("LOOT_542", out int kbCnt) && kbCnt > 0;
            if (buffCount > 0 && (kbInHand || kbInDeck))
                score += Math.Min(11.0, buffCount * 3.5);
            // Discourage breaking Kingsbane to 0 durability when holding buffs and no tutor unless closing out lethal.
            if (!kbInHand && kbInDeck && buffCount > 0 && !hasTutor && enemyLife > 6)
                score -= 9.0;
        }
        return score;
    }

    // 2a. ShudderwockCombo
    private static double ScoreShudderwock(FairPlayer own, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        DeckPlaybook.CountShudderPrereqs(own.PlayedCardIds, out int copyPlayed, out int bouncePlayed, out int payoffPlayed);
        int totalPrereq = copyPlayed + bouncePlayed + payoffPlayed;
        bool shudderReady = (bouncePlayed >= 1 && (copyPlayed >= 1 || payoffPlayed >= 1))
            || (copyPlayed >= 1 && payoffPlayed >= 1);

        int battlecriesInHand = 0;
        bool hasMacaw = false, hasBolner = false, hasShudder = false;
        int bolnerCost = 0;
        int minOtherBattlecryCost = int.MaxValue;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "GIL_820") hasShudder = true;
            else if (cid == "DED_509") hasMacaw = true;
            else if (cid == "SW_115") { hasBolner = true; bolnerCost = c.Cost; }
            else if (c.Type == CardType.MINION && Cards.FromId(cid)[GameTag.BATTLECRY] != 0)
            {
                battlecriesInHand++;
                if (c.Cost < minOtherBattlecryCost) minOtherBattlecryCost = c.Cost;
            }
        }

        if (hasShudder)
        {
            if (!shudderReady) score += 14.0;
        }

        for (int i = 0; i < own.Board.Count; i++)
        {
            var m = own.Board[i];
            if (m.CardId == "GIL_820" && Tag(m, GameTag.NUM_TURNS_IN_PLAY) == 0)
                score += shudderReady ? 8.0 : -8.0;
        }

        if (hasMacaw && totalPrereq == 0)
            score += 6.5;

        if (hasBolner && (battlecriesInHand == 0 || bolnerCost + minOtherBattlecryCost > own.Mana))
            score += 5.5;

        return score;
    }

    // 2b. HolyWrathCombo
    private static double ScoreHolyWrath(FairPlayer own, long ownLife, IReadOnlyDictionary<string, int> ownDeck,
        IReadOnlyList<FairCard> hand, FairFacts facts, bool reversed)
    {
        double score = 0;
        int holyWrathCount = 0;
        bool hasTimeOut = false, hasBanker = false;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "EX1_365") holyWrathCount++;
            else if (cid == "TRL_302") hasTimeOut = true;
            else if (cid == "GIL_815") hasBanker = true;
        }

        if (holyWrathCount > 0 && !own.DeckOrderedHighToLow && own.DeckCount > 2)
        {
            score += Math.Min(22.0, holyWrathCount * 14.0);
        }

        if (own.DeckOrderedHighToLow || own.DeckCount == 1)
        {
            int maxDeckCost = 0;
            bool hwInDeck = false;
            if (ownDeck != null)
            {
                foreach (var kv in ownDeck)
                {
                    if (kv.Value <= 0) continue;
                    if (kv.Key == "EX1_365") hwInDeck = true;
                    var def = Cards.FromId(kv.Key);
                    if (def != null && def.Cost > maxDeckCost) maxDeckCost = def.Cost;
                }
            }
            if (maxDeckCost >= 10 && (holyWrathCount > 0 || hwInDeck))
                score += Math.Min(12.0, maxDeckCost * 0.45);
        }

        if (hasTimeOut && ownLife > 16 && PublicThreatBound(facts, reversed) < ownLife)
            score += 8.0;

        if (hasBanker)
        {
            bool hasBigTargetOnBoard = false;
            for (int i = 0; i < own.Board.Count; i++)
            {
                var m = own.Board[i];
                if (m.CardId == "TRL_300" || m.CardId == "GDB_142" || m.Cost >= 10)
                { hasBigTargetOnBoard = true; break; }
            }
            if (!hasBigTargetOnBoard) score += 7.0;
        }

        return score;
    }

    // 2c. WaygateSpellChain
    private static double ScoreWaygate(FairPlayer own, long ownLife, IReadOnlyList<FairCard> hand, IEnumerable<FairCard> secrets)
    {
        double score = 0;
        bool hasTimeWarp = false, hasWaygateFinisher = false, hasCycloneOrApprentice = false;
        bool hasPotionOfIllusion = false, hasSolidAlibi = false;
        int cheapSpells = 0;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "UNG_028t") hasTimeWarp = true;
            else if (cid == "DAL_603" || cid == "EX1_608") hasCycloneOrApprentice = true;
            else if (cid == "SCH_352") hasPotionOfIllusion = true;
            else if (cid == "REV_504") hasSolidAlibi = true;

            if (DeckPlaybook.KnownWaygateFinishers.Contains(cid)) hasWaygateFinisher = true;
            if (c.Type == CardType.SPELL && c.Cost <= 1 && cid != "UNG_028") cheapSpells++;
        }

        int boardAtk = 0;
        bool engineOnBoard = false, highPotionTargetOnBoard = false;
        for (int i = 0; i < own.Board.Count; i++)
        {
            var m = own.Board[i];
            if (!m.CantAttack && !m.Untouchable && !m.Frozen) boardAtk += Math.Max(0, m.Attack);
            string cid = m.CardId;
            if (cid == "DAL_603" || cid == "EX1_608") engineOnBoard = true;
            if (cid == "TSC_087" || cid == "RLK_803" || cid == "BAR_748" || cid == "TOY_375"
                || cid == "ULD_003" || cid == "WW_0700" || cid == "EX1_608" || cid == "DAL_603"
                || cid == "CORE_EX1_559" || cid == "EX1_559")
                highPotionTargetOnBoard = true;
        }

        if (hasTimeWarp && boardAtk < 6 && !hasWaygateFinisher)
            score += 16.0;

        // Credit queued extra turn cleanly so TurnPlanner beats QuestAssets' -18 hand drop when ready,
        // allow defensive Time Warp at low HP (<= 12), and offset ReplyModel's skipped-reply horizon on empty boards.
        if (own.ExtraTurnsLeft > 0)
            score += (boardAtk >= 6 || hasWaygateFinisher || ownLife <= 12) ? (26.0 + Math.Min(18.0, boardAtk * 2.0)) : -38.0;

        if (hasCycloneOrApprentice && !engineOnBoard && cheapSpells > 0)
            score += Math.Min(8.0, cheapSpells * 2.0);

        if (hasPotionOfIllusion && !highPotionTargetOnBoard)
            score += 8.5;

        if (hasSolidAlibi && ownLife > 18)
            score += 4.0;

        if (secrets != null && ownLife <= 18)
        {
            foreach (var s in secrets)
                if (s.CardId == "EX1_295") { score += 5.0; break; }
        }

        return score;
    }

    // 2d. KaelthasSpellChain
    private static double ScoreKaelthas(FairPlayer own, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        bool hasKaelInHand = false;
        int kaelCost = 0;
        int cheapSpells = 0, bigSpells = 0;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            if (c.CardId == "BT_255") { hasKaelInHand = true; kaelCost = c.Cost; }
            else if (c.Type == CardType.SPELL)
            {
                if (c.Cost <= 1) cheapSpells++;
                else if (c.Cost >= 6) bigSpells++;
            }
        }

        if (hasKaelInHand)
        {
            if (cheapSpells >= 2 && bigSpells >= 1)
                score += own.Mana < kaelCost ? 8.0 : 4.0;
            else
                score += 10.0;
        }

        bool kaelOnBoard = false;
        for (int i = 0; i < own.Board.Count; i++)
        {
            var m = own.Board[i];
            if (m.CardId == "BT_255" && Tag(m, GameTag.SILENCED) == 0) { kaelOnBoard = true; break; }
        }

        if (kaelOnBoard)
        {
            int mod = own.SpellsPlayedThisTurn % 3;
            if (mod == 1) score += 3.0;
            else if (mod == 2 && bigSpells > 0) score += 7.0;
        }

        return score;
    }

    // 2e. ArannaFatigueQuest
    private static double ScoreAranna(FairPlayer own, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        for (int i = 0; i < own.Quests.Count; i++)
        {
            var q = own.Quests[i];
            if (q.CardId == "SW_039" || q.CardId == "SW_039t" || q.CardId == "SW_039t2")
                score += Math.Min(8.0, Tag(q, GameTag.QUEST_PROGRESS) * 1.5);
        }

        bool hasAranna = false;
        int arannaCost = 0;
        int minSelfDmgCost = int.MaxValue;
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "VAC_501") { hasAranna = true; arannaCost = c.Cost; }
            else if (cid == "VAC_419" || cid == "VAC_404" || cid == "VAC_404t1" || cid == "VAC_404t2")
            {
                if (c.Cost < minSelfDmgCost) minSelfDmgCost = c.Cost;
            }
        }

        if (hasAranna && own.DeckCount > 4 && (minSelfDmgCost == int.MaxValue || arannaCost + minSelfDmgCost > own.Mana))
            score += 14.0;

        if (own.DeckCount <= 2 && HasBoardCard(own.Board, "VAC_501"))
            score += 5.0;

        return score;
    }

    // 2f. MillFatigue
    private static double ScoreMill(FairPlayer own, FairPlayer enemy, long ownLife, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        bool hasColdlight = false, hasPair = false, hasVanish = false;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "EX1_050") hasColdlight = true;
            else if (cid == "EX1_144" || cid == "LOE_077" || cid == "BRM_007") hasPair = true;
            else if (cid == "NEW1_004") hasVanish = true;
        }
        if (!hasPair && HasBoardCard(own.Board, "LOE_077")) hasPair = true;

        if (hasColdlight && !hasPair && enemy.Hand.Count < 7 && enemy.DeckCount > 4)
            score += 7.5;

        if (hasVanish && enemy.Board.Count < 3 && enemy.Hand.Count < 8 && ownLife > 14)
            score += 8.0;

        return score;
    }

    // 2g. DemonSeedQuest
    private static double ScoreDemonSeed(FairPlayer own, long ownLife, long enemyLife, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        for (int i = 0; i < own.Quests.Count; i++)
        {
            var q = own.Quests[i];
            string qid = q.CardId;
            if (qid == "SW_091") score += Math.Min(8.0, Tag(q, GameTag.QUEST_PROGRESS) * 1.1);
            else if (qid == "SW_091t") score += 4.0 + Math.Min(8.0, Tag(q, GameTag.QUEST_PROGRESS) * 1.1);
            else if (qid == "SW_091t3") score += 8.0 + Math.Min(8.0, Tag(q, GameTag.QUEST_PROGRESS) * 1.1);
        }

        bool auraActive = false;
        for (int i = 0; i < own.QuestEffects.Count; i++)
            if (own.QuestEffects[i].CardId == "SW_091t5") { auraActive = true; break; }

        if (auraActive)
        {
            score += 12.0;
            if (own.DeckCount <= 3) score += 4.0;
        }

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "SW_091t4" && own.Mana >= c.Cost)
                score -= 5.0; // Strong urgency to play Blightborn Tamsin immediately.
            else if (cid == "GDB_125" && ownLife > 18)
                score += 6.5;
            else if (auraActive && enemyLife <= 18 && (cid == "EX1_302" || cid == "CS2_062" || cid == "EX1_319" || cid == "LOOT_014" || cid == "SCH_514"))
                score += 1.5;
        }

        return score;
    }

    // 3. DiscardSynergy
    private static double ScoreDiscard(FairPlayer own, IReadOnlyDictionary<string, int> ownDeck, IReadOnlyList<FairCard> hand)
    {
        double score = 0;
        int payoffCount = 0, enablerCount = 0;
        int minEnablerCost = int.MaxValue;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (DeckPlaybook.KnownDiscardPayoffs.Contains(cid)) payoffCount++;
            if (DeckPlaybook.KnownDiscardEnablers.Contains(cid))
            {
                enablerCount++;
                if (c.Cost < minEnablerCost) minEnablerCost = c.Cost;
            }
        }

        bool hasImpOnBoard = false, hasOtherEngineOnBoard = false;
        for (int i = 0; i < own.Board.Count; i++)
        {
            string cid = own.Board[i].CardId;
            if (cid == "KAR_089" && Tag(own.Board[i], GameTag.SILENCED) == 0) hasImpOnBoard = true;
            else if (cid == "AT_021" && Tag(own.Board[i], GameTag.SILENCED) == 0) hasOtherEngineOnBoard = true;
        }

        bool deckHasEnabler = enablerCount > 0;
        if (!deckHasEnabler && ownDeck != null)
        {
            foreach (var kv in ownDeck)
                if (kv.Value > 0 && DeckPlaybook.KnownDiscardEnablers.Contains(kv.Key)) { deckHasEnabler = true; break; }
        }

        // Only reward holding discard payoffs when waiting for an enabler (not when an affordable enabler is ready to fire!).
        bool waitingForEnabler = (enablerCount == 0 && deckHasEnabler) || (enablerCount > 0 && own.Mana < minEnablerCost);
        if (payoffCount > 0 && waitingForEnabler)
            score += Math.Min(10.0, payoffCount * 3.5);

        if (hasImpOnBoard)
            score += 6.5 + (enablerCount > 0 ? 3.0 : 0);

        if (hasOtherEngineOnBoard && enablerCount > 0)
            score += 3.5;

        return score;
    }

    // 4. FaceClockAggro (2-turn face-clock reach)
    internal double EstimateTwoTurnReach(FairPlayer own, FairPlayer enemy, IReadOnlyList<FairCard> hand, bool reversed)
        => EstimateTwoTurnReach(own, enemy, hand, reversed, out _);

    private double EstimateTwoTurnReach(FairPlayer own, FairPlayer enemy, IReadOnlyList<FairCard> hand, bool reversed, out double offBoardNextTurn)
    {
        double boardAtk = 0;
        for (int i = 0; i < own.Board.Count; i++)
        {
            var m = own.Board[i];
            if (m.CantAttack || m.CantAttackHeroes || m.Untouchable || m.Frozen || m.Attack <= 0) continue;
            if (ZeroDoomed && m.Doomed) continue;
            boardAtk += (double)m.Attack * Math.Max(1, m.AttackLimit);
        }

        double tauntBlock = 0;
        for (int i = 0; i < enemy.Board.Count; i++)
        {
            var m = enemy.Board[i];
            if (m.Taunt && !m.Stealth && !m.Untouchable && !m.Immune)
                tauntBlock += m.Health + (m.DivineShield ? 2 : 0);
        }

        double weaponSwing = 0;
        double weaponTwoSwings = 0;
        bool canSwingWeapon = own.Weapon != null && own.Weapon.Attack > 0 && own.Weapon.Durability > 0
            && !own.Hero.Frozen && !own.Hero.CantAttackHeroes;
        if (canSwingWeapon)
        {
            weaponSwing = own.Weapon.Attack;
            weaponTwoSwings = own.Weapon.Attack * Math.Min(2, own.Weapon.Durability);
        }

        int hpDmg = own.HeroPower != null ? CardFrequencies.FaceDamage(own.HeroPower.CardId) : 0;
        int hpCost = own.HeroPower != null ? Math.Max(0, own.HeroPower.Cost) : 0;
        int hpMaxUses = hpDmg > 0 ? (own.BaseMana >= 4 ? 2 : 1) : 0;

        // Greedy bounded estimate of next-turn hand + hero-power reach over next-turn mana.
        // Attack damage (board + weapon swings + Charge minions + weapon buffs) routes through Taunt;
        // spells/face burn and hero power bypass Taunt.
        int nextMana = Math.Max(0, Math.Min(own.MaxMana, own.BaseMana + (reversed ? 0 : 1)) - own.OverloadOwed);
        double handBurnReach = 0;
        double handAttackReach = 0;
        int hpPicked = 0;
        int spellPower = 0;
        for (int i = 0; i < own.Board.Count; i++)
            spellPower += Math.Max(0, Tag(own.Board[i], GameTag.SPELLPOWER));

        int usedMask = 0;
        int remainingMana = nextMana;
        int handLimit = Math.Min(10, hand.Count);
        int maxPicks = handLimit + hpMaxUses;
        const int HeroPowerChoice = -2;
        for (int pick = 0; pick < maxPicks && remainingMana >= 0; pick++)
        {
            int bestIdx = -1;
            double bestDmg = 0;
            double bestRatio = 0;
            bool bestIsAttack = false;
            int bestCost = 0;

            for (int i = 0; i < handLimit; i++)
            {
                if ((usedMask & (1 << i)) != 0) continue;
                var c = hand[i];
                if (c.Unknown || c.Cost > remainingMana) continue;
                double dmg = 0;
                bool isAttack = false;
                int burn = CardFrequencies.FaceDamage(c.CardId);
                if (burn > 0)
                {
                    dmg = burn + (c.Type == CardType.SPELL ? spellPower : 0);
                }
                else if (c.Type == CardType.MINION)
                {
                    var def = Cards.FromId(c.CardId);
                    if (def != null && def.Charge && c.Attack > 0)
                    {
                        dmg = c.Attack * (def.Windfury ? 2 : 1);
                        isAttack = true;
                    }
                }
                else if (own.Weapon != null && own.Weapon.Durability > 0 && !own.Hero.Frozen && !own.Hero.CantAttackHeroes
                    && IsWeaponBuffCard(c.CardId))
                {
                    dmg = 2.0;
                    isAttack = true;
                }
                if (dmg <= 0) continue;
                int cost = Math.Max(0, c.Cost);
                double ratio = dmg / Math.Max(0.5, cost);
                bool better = ratio > bestRatio
                    || (ratio == bestRatio && tauntBlock > 0 && !isAttack && bestIsAttack)
                    || (ratio == bestRatio && (!isAttack == !bestIsAttack || tauntBlock <= 0) && dmg > bestDmg);
                if (better)
                {
                    bestRatio = ratio; bestDmg = dmg; bestIdx = i; bestIsAttack = isAttack; bestCost = cost;
                }
            }

            if (hpPicked < hpMaxUses && hpCost <= remainingMana)
            {
                double dmg = hpDmg;
                double ratio = dmg / Math.Max(0.5, hpCost);
                bool better = ratio > bestRatio
                    || (ratio == bestRatio && tauntBlock > 0 && bestIsAttack)
                    || (ratio == bestRatio && (!bestIsAttack || tauntBlock <= 0) && dmg > bestDmg);
                if (better)
                {
                    bestRatio = ratio; bestDmg = dmg; bestIdx = HeroPowerChoice; bestIsAttack = false; bestCost = hpCost;
                }
            }

            if (bestIdx == -1) break;
            remainingMana -= bestCost;
            if (bestIdx == HeroPowerChoice)
            {
                hpPicked++;
            }
            else
            {
                usedMask |= 1 << bestIdx;
                if (bestIsAttack) handAttackReach += bestDmg;
                else handBurnReach += bestDmg;
            }
        }

        double hpReachTwoTurn = hpPicked * (double)hpDmg;
        double hpReachNextTurn = Math.Min(1, hpPicked) * (double)hpDmg;
        double unblockedAttackTwoTurn = Math.Max(0, boardAtk + weaponTwoSwings + handAttackReach - tauntBlock);
        double unblockedOffBoardAttack = Math.Max(0, weaponSwing + handAttackReach - tauntBlock);

        offBoardNextTurn = unblockedOffBoardAttack + handBurnReach + hpReachNextTurn;
        return unblockedAttackTwoTurn + handBurnReach + hpReachTwoTurn;
    }

    private double ScoreFaceClock(FairPlayer own, FairPlayer enemy, long ownLife, long enemyLife,
        IReadOnlyList<FairCard> hand, IEnumerable<FairCard> secrets, FairFacts facts, bool reversed)
    {
        if (enemyLife <= 0 || enemyLife > 20) return 0;
        bool preventsFatal = false;
        if (secrets != null)
        {
            foreach (var s in secrets)
                if (PreventsFatalDamage(s.CardId)) { preventsFatal = true; break; }
        }
        if (!preventsFatal && PublicThreatBound(facts, reversed) >= ownLife)
            return 0;

        double twoTurnReach = EstimateTwoTurnReach(own, enemy, hand, reversed, out double offBoardNextTurn);
        double score = 0;
        if (enemyLife <= twoTurnReach)
        {
            double margin = Math.Min(18.0, (twoTurnReach - enemyLife) * 1.4);
            score += 6.0 + margin;
        }
        if (enemyLife <= offBoardNextTurn)
            score += 14.0;
        return score;
    }

    // 5a. ResurrectBigCheat
    private static double ScoreResurrect(FairPlayer own, long ownLife, IReadOnlyDictionary<string, int> ownDeck,
        IReadOnlyList<FairCard> hand, DeckPlaybook pb, FairFacts facts, bool reversed)
    {
        double score = 0;
        int highDead = 0, polluterDead = 0;
        var dead = own.DeadMinionIds;
        if (dead != null)
        {
            for (int i = 0; i < dead.Count; i++)
            {
                var def = Cards.FromId(dead[i]);
                if (def == null || def.Type != CardType.MINION) continue;
                bool hasDr = def.Power?.DeathrattleTask != null;
                if (pb.IsResurrectPayoff(def.Id) || def.Cost >= 7 || (def.Cost >= 6 && (hasDr || def.IsRace(Race.DEMON) || def.Taunt)))
                    highDead++;
                else if (def.Cost <= 4 && !hasDr)
                    polluterDead++;
            }
        }

        int resInHand = 0, handCheatCount = 0, bigMinionInHand = 0;
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (DeckPlaybook.KnownResurrectSpells.Contains(cid)) resInHand++;
            if (cid == "BOT_099" || cid == "GVG_029") handCheatCount++;
            if (c.Type == CardType.MINION && c.Cost >= 7) bigMinionInHand++;
        }

        bool hasResPlan = resInHand > 0;
        if (!hasResPlan && ownDeck != null)
        {
            foreach (var kv in ownDeck)
                if (kv.Value > 0 && DeckPlaybook.KnownResurrectSpells.Contains(kv.Key)) { hasResPlan = true; break; }
        }

        if (hasResPlan)
        {
            bool safeToPreservePool = ownLife > 10 && PublicThreatBound(facts, reversed) < ownLife;
            if (polluterDead > 0)
                score -= Math.Min(24.0, polluterDead * 10.0);
            if (highDead > 0 && polluterDead == 0)
                score += Math.Min(10.0, highDead * 3.5);

            if (safeToPreservePool)
            {
                int polluterBoard = 0;
                for (int i = 0; i < own.Board.Count; i++)
                {
                    var m = own.Board[i];
                    if (m.Unknown || m.Untouchable) continue;
                    var def = Cards.FromId(m.CardId);
                    if (def != null && def.Cost <= 4 && def.Power?.DeathrattleTask == null && !pb.IsResurrectPayoff(def.Id))
                        polluterBoard++;
                }
                if (polluterBoard > 0)
                    score -= Math.Min(24.0, polluterBoard * 12.0);
            }
        }

        if (resInHand > 0 && highDead == 0)
            score += 9.0;

        if (handCheatCount > 0 && bigMinionInHand == 0)
            score += 8.0;

        return score;
    }

    // 5b. CubeDeathrattle
    private static double ScoreCube(FairPlayer own, long ownLife, IReadOnlyList<FairCard> hand, DeckPlaybook pb)
    {
        double score = 0;
        bool hasCubeInHand = false, hasDarkPact = false, hasActivator = false;
        bool hasNzoth = false, hasGuldan = false, hasTavishOrAv = false;
        int bigDemonsInHand = 0;

        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "LOOT_161") hasCubeInHand = true;
            else if (cid == "LOOT_017") { hasDarkPact = true; hasActivator = true; }
            else if (cid == "ULD_717") hasActivator = true;
            else if (cid == "OG_133") hasNzoth = true;
            else if (cid == "ICC_831") hasGuldan = true;
            else if (cid == "AV_317") hasTavishOrAv = true;
            if (c.Type == CardType.MINION && c.Cost >= 6 && Cards.FromId(cid).IsRace(Race.DEMON))
                bigDemonsInHand++;
        }

        bool hasGoodCubeTarget = false, hasCubeWithHeld = false, hasLackeyOnBoard = false;
        for (int i = 0; i < own.Board.Count; i++)
        {
            var m = own.Board[i];
            if (m.Untouchable || m.Unknown) continue;
            if (m.CardId == "LOOT_306") hasLackeyOnBoard = true;
            if (m.CardId == "LOOT_161" && m.Held != null && m.Held.Count > 0) hasCubeWithHeld = true;
            if (pb.IsCubeTarget(m.CardId) || DeckPlaybook.KnownCubeHighTargets.Contains(m.CardId)
                || (m.Cost >= 5 && m.DeathValue.Any))
                hasGoodCubeTarget = true;
        }

        if (hasCubeInHand && !hasGoodCubeTarget)
            score += 22.0;

        if (hasCubeWithHeld)
            score += hasActivator ? 10.0 : 6.0;

        if (hasDarkPact && ownLife > 14 && !hasLackeyOnBoard && !hasCubeWithHeld)
            score += 6.5;

        if (own.Weapon != null && own.Weapon.CardId == "LOOT_420" && bigDemonsInHand > 0)
            score += 5.0 + Math.Min(5.0, bigDemonsInHand * 2.5);

        if (hasNzoth || hasGuldan || hasTavishOrAv)
        {
            int drDead = 0, demonDead = 0;
            var dead = own.DeadMinionIds;
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    var def = Cards.FromId(dead[i]);
                    if (def == null || def.Type != CardType.MINION) continue;
                    if (def.Power?.DeathrattleTask != null && def.Cost >= 4) drDead++;
                    if (def.IsRace(Race.DEMON) && def.Cost >= 5) demonDead++;
                }
            }
            if ((hasNzoth || hasTavishOrAv) && drDead < 2 && ownLife > 12)
                score += 11.0 - drDead * 4.5;
            if (hasGuldan && demonDead < 2 && ownLife > 12)
                score += 11.0 - demonDead * 4.5;
        }

        return score;
    }

    // 6. DisruptionControl
    private double ScoreDisruption(FairPlayer own, FairPlayer enemy, int turn, long ownLife, long enemyLife,
        IReadOnlyList<FairCard> hand, FairFacts facts, bool reversed)
    {
        double score = 0;
        int enemyAtk = 0;
        int enemyRemovableCount = 0;
        for (int i = 0; i < enemy.Board.Count; i++)
        {
            var m = enemy.Board[i];
            if (m.Untouchable) continue;
            enemyRemovableCount++;
            if (!m.CantAttack && !m.Frozen) enemyAtk += Math.Max(0, m.Attack);
        }

        int ownAtk = 0;
        bool hasHighFriendly = false;
        bool hasLoathebOrStomperOnBoard = false;
        for (int i = 0; i < own.Board.Count; i++)
        {
            var m = own.Board[i];
            if (!m.CantAttack && !m.Untouchable && !m.Frozen) ownAtk += Math.Max(0, m.Attack);
            if (!m.Unknown && !m.Untouchable)
            {
                if (m.Cost >= 4 || DeckPlaybook.KnownComboPieces.Contains(m.CardId)
                    || DeckPlaybook.KnownShudderCopy.Contains(m.CardId)
                    || DeckPlaybook.KnownShudderBounce.Contains(m.CardId)
                    || DeckPlaybook.KnownShudderPayoffs.Contains(m.CardId)
                    || DeckPlaybook.KnownDisruptionCards.Contains(m.CardId))
                    hasHighFriendly = true;
                if ((m.CardId == "FP1_030" || m.CardId == "JAM_034") && Tag(m, GameTag.NUM_TURNS_IN_PLAY) <= 1)
                    hasLoathebOrStomperOnBoard = true;
            }
        }

        bool hasRemovalInHand = false;
        bool hasReno = false, hasRat = false, hasMutanusOrTheotar = false, hasLoathebOrStomper = false, hasBounce = false;
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            if (c.Unknown) continue;
            string cid = c.CardId;
            if (cid == "WW_0700") hasReno = true;
            else if (cid == "CFM_790" || cid == "CORE_CFM_790") hasRat = true;
            else if (cid == "WC_030" || cid == "REV_238") hasMutanusOrTheotar = true;
            else if (cid == "FP1_030" || cid == "JAM_034") hasLoathebOrStomper = true;
            else if (cid == "LOOT_516" || cid == "CORE_LOOT_516" || cid == "EX1_144") hasBounce = true;
            else if (!hasRemovalInHand && IsRemovalOrAoeCard(cid)) hasRemovalInHand = true;
        }

        // WW_0700 Reno, Lone Ranger (removes only interactable enemy minions; Untouchable portals and Locations survive)
        if (hasReno)
        {
            if (reversed && facts.CurrentPlayerId == own.PlayerId && ownLife > 10)
            {
                score += 24.0;
            }
            else if (!reversed && enemyRemovableCount < 2 && enemyAtk < 6 && ownLife > 16)
            {
                score += 24.0;
            }
        }

        // CFM_790 / CORE_CFM_790 Dirty Rat
        if (hasRat && enemy.Hand.Count > 0 && PublicThreatBound(facts, reversed) < ownLife)
        {
            if (turn <= 4 || (!hasRemovalInHand && ownAtk < 5))
                score += 20.0;
        }

        // WC_030 Mutanus & REV_238 Theotar
        if (hasMutanusOrTheotar)
        {
            if (enemy.Hand.Count == 0) score += 10.0;
            else if (enemy.Hand.Count == 1 && turn <= 7) score += 4.0;
        }

        // FP1_030 Loatheb & JAM_034 Speaker Stomper
        if (hasLoathebOrStomper && ownAtk < 4 && turn <= 6 && enemyLife > 15)
            score += 5.0;
        if (hasLoathebOrStomperOnBoard && ownAtk >= 6)
            score += 5.0;

        // LOOT_516 / CORE_LOOT_516 Zola & EX1_144 Shadowstep (strictly bounded at +7 so Defile/survival override).
        if (hasBounce && !hasHighFriendly)
            score += 7.0;

        return score;
    }
}
