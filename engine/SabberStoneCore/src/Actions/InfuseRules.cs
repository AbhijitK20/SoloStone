using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Kettle;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Native Infuse support for Murder at Castle Nathria (set 1691) and future Wild Infuse cards.
    /// Kept in Actions so no SnapshotSchema namespace-discovered type IDs shift.
    /// </summary>
    public static class InfuseRules
    {
        private const GameTag AttackSum = (GameTag)33200;
        private const GameTag Initialized = (GameTag)33201;

        public static bool IsInternalTag(GameTag tag) => (int)tag >= 33200 && (int)tag <= 33201;

        private sealed class Definition
        {
            internal readonly string TargetId;
            internal readonly int Threshold;
            internal readonly Func<Minion, bool> Filter;
            internal readonly bool Endless;
            internal readonly string AttackSumEnchantId;
            internal readonly int SecondStageOffset;

            internal Definition(string targetId, int threshold, Func<Minion, bool> filter,
                bool endless, string attackSumEnchantId, int secondStageOffset)
            {
                TargetId = targetId;
                Threshold = threshold;
                Filter = filter;
                Endless = endless;
                AttackSumEnchantId = attackSumEnchantId;
                SecondStageOffset = secondStageOffset;
            }
        }

        private static readonly Dictionary<string, Definition> Definitions =
            new Dictionary<string, Definition>(StringComparer.Ordinal);

        public static void Register(string cardId, string targetId, int threshold,
            Func<Minion, bool> filter = null, bool endless = false,
            string attackSumEnchantId = null, int secondStageOffset = 0)
        {
            if (string.IsNullOrEmpty(cardId) || threshold <= 0)
                throw new ArgumentException("Invalid Infuse registration.");
            Definitions[cardId] = new Definition(targetId, threshold, filter, endless, attackSumEnchantId, secondStageOffset);
        }

        public static bool HasInfuse(Card card) => card != null && Definitions.ContainsKey(card.Id);

        internal static void CaptureFriendlyDeath(Minion fallen)
        {
            if (fallen == null || Definitions.Count == 0) return;
            var owner = fallen.Controller;
            if (owner == null) return;

            bool infuseInDeck = owner.BoardZone.Interactable.Any(m =>
                !m.IsSilenced && !m.IsDead && !m.ToBeDestroyed && m.Card.Id == "MAW_031");

            var candidates = new List<int>();
            foreach (var card in owner.HandZone)
                if (Definitions.ContainsKey(card.Card.Id)) candidates.Add(card.Id);
            if (infuseInDeck)
                foreach (var card in owner.DeckZone)
                    if (Definitions.ContainsKey(card.Card.Id)) candidates.Add(card.Id);

            if (candidates.Count == 0) return;
            var game = owner.Game;
            int fallenAttack = Math.Max(0, fallen.AttackDamage);

            for (int i = 0; i < candidates.Count; i++)
            {
                if (!game.IdEntityDic.TryGetValue(candidates[i], out var card)) continue;
                if (card.Controller != owner) continue;
                bool inHand = card.Zone == owner.HandZone;
                bool inDeck = infuseInDeck && card.Zone == owner.DeckZone;
                if (!inHand && !inDeck) continue;
                if (!Definitions.TryGetValue(card.Card.Id, out var def)) continue;
                if (def.Filter != null && !def.Filter(fallen)) continue;

                if (card[Initialized] == 0)
                {
                    card[GameTag.TAG_SCRIPT_DATA_NUM_1] = def.Threshold;
                    if (def.Endless && card[GameTag.TAG_SCRIPT_DATA_NUM_2] < 6)
                        card[GameTag.TAG_SCRIPT_DATA_NUM_2] = 6;
                    card[Initialized] = 1;
                }

                if (def.AttackSumEnchantId != null)
                    card[AttackSum] = card[AttackSum] + fallenAttack;

                int remaining = card[GameTag.TAG_SCRIPT_DATA_NUM_1];
                if (remaining <= 0) remaining = def.Threshold;
                remaining--;

                if (remaining > 0)
                {
                    card[GameTag.TAG_SCRIPT_DATA_NUM_1] = remaining;
                    if (def.SecondStageOffset > 0)
                        card[GameTag.TAG_SCRIPT_DATA_NUM_2] = remaining + def.SecondStageOffset;
                    continue;
                }

                if (def.Endless)
                {
                    card[GameTag.TAG_SCRIPT_DATA_NUM_1] = def.Threshold;
                    card[GameTag.TAG_SCRIPT_DATA_NUM_2] = Math.Max(6, card[GameTag.TAG_SCRIPT_DATA_NUM_2]) + 1;
                    continue;
                }

                int bonusAttack = card[AttackSum];
                card[AttackSum] = 0;
                card[Initialized] = 0;
                card[GameTag.TAG_SCRIPT_DATA_NUM_1] = 0;
                Upgrade(card, Cards.FromId(def.TargetId), inHand, bonusAttack, def.AttackSumEnchantId);
            }
        }

        private static void Upgrade(IPlayable card, Card target, bool inHand, int bonusAttack, string attackSumEnchantId)
        {
            if (target == null) return;
            var owner = card.Controller;
            var old = card.Card;

            if (inHand)
            {
                owner.HandZone.Auras.ForEach(a => a.DeApply(card));
            }
            var attachments = card.AppliedEnchantments?.ToArray() ?? Array.Empty<Enchantment>();
            if (card is Playable playable) playable.ResetCost();
            foreach (var tag in old.Tags.Keys.Except(target.Tags.Keys).ToArray())
                if (tag != GameTag.COST && card.NativeTags.ContainsKey(tag)) card[tag] = 0;

            var retained = card.AppliedEnchantments?.ToList();
            var result = Generic.ChangeEntityBlock(owner, card, target, false);
            result.AppliedEnchantments = retained;
            foreach (var e in attachments.Where(e => result.AppliedEnchantments?.Contains(e) == true))
                e.RebindCardStateTarget(result);

            result[GameTag.TAG_SCRIPT_DATA_NUM_1] = target[GameTag.TAG_SCRIPT_DATA_NUM_1];
            if (target[GameTag.TAG_SCRIPT_DATA_NUM_2] != 0)
                result[GameTag.TAG_SCRIPT_DATA_NUM_2] = target[GameTag.TAG_SCRIPT_DATA_NUM_2];
            if (Definitions.ContainsKey(target.Id))
                result[Initialized] = 1;

            if (target.Type == CardType.MINION && result is Minion minion)
            {
                result.NativeTags.Remove(GameTag.ATK);
                result.NativeTags.Remove(GameTag.HEALTH);
                minion.AttackDamage = target.ATK;
                minion.BaseHealth = target.Health;
                foreach (var attachment in attachments)
                {
                    var enchant = attachment.Card.Power?.Enchant;
                    if (enchant == null) continue;
                    for (int i = 0; i < enchant.Effects.Length; i++)
                    {
                        var effect = enchant.Effects[i];
                        if (effect.Tag != GameTag.ATK && effect.Tag != GameTag.HEALTH) continue;
                        if (enchant.UseScriptTag && i < 2)
                            effect = effect.ChangeValue(i == 1 && attachment.ScriptTag2 >= 0 ? attachment.ScriptTag2 : attachment.ScriptTag1);
                        effect.ApplyTo(result);
                    }
                }
            }
            else if (target.Type == CardType.WEAPON && result is Weapon weapon)
            {
                result.NativeTags.Remove(GameTag.ATK);
                result.NativeTags.Remove(GameTag.DURABILITY);
                weapon.AttackDamage = target.ATK;
                weapon.Durability = target[GameTag.DURABILITY];
            }

            if (attackSumEnchantId != null && bonusAttack > 0)
            {
                Generic.AddEnchantmentBlock(owner.Game, Cards.FromId(attackSumEnchantId), result, result, bonusAttack, bonusAttack);
            }

            if (inHand && owner.Game.History && owner.Game.PowerHistory?.Enabled == true)
            {
                var change = owner.Game.PowerHistory.Last.OfType<PowerHistoryChangeEntity>().LastOrDefault(e => e.Entity.Id == result.Id);
                if (change != null)
                {
                    foreach (var tag in old.Tags.Keys.Union(target.Tags.Keys)) change.Entity.Tags[tag] = target[tag];
                    change.Entity.Tags[GameTag.TAG_SCRIPT_DATA_NUM_1] = result[GameTag.TAG_SCRIPT_DATA_NUM_1];
                    if (result[GameTag.TAG_SCRIPT_DATA_NUM_2] != 0)
                        change.Entity.Tags[GameTag.TAG_SCRIPT_DATA_NUM_2] = result[GameTag.TAG_SCRIPT_DATA_NUM_2];
                    change.Entity.Tags[GameTag.COST] = result.Cost;
                    if (result is Minion current)
                    {
                        change.Entity.Tags[GameTag.ATK] = current.AttackDamage;
                        change.Entity.Tags[GameTag.HEALTH] = current.BaseHealth;
                    }
                    change.Entity.Tags[GameTag.CARD_ALTERNATE_COST] = (int)CostRules.PaymentKind(result);
                }
            }

            if (inHand) CostRules.RefreshHandAuras(owner.Game);
        }
    }
}
