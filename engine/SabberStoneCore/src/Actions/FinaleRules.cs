using System;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Costs;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Native Finale (tag 2820): triggers when playing the card leaves the player with 0 remaining Mana.
    /// Eligibility is captured right after play payment so later Mana refreshes or suspended Discover choices
    /// observe the committed payment state, and survives clones/snapshots via an internal entity tag.
    /// </summary>
    public static class FinaleRules
    {
        public const GameTag FinaleTag = (GameTag)2820;
        public const GameTag RiffTag = (GameTag)2819;
        internal const GameTag CapturedFinale = (GameTag)33361;

        public static bool IsInternalTag(GameTag tag) => tag == CapturedFinale;

        /// <summary>In-hand PoweredUp predicate: true while paying this card would leave 0 remaining Mana.</summary>
        public static bool IsReady(IPlayable card)
        {
            if (card == null || card.Zone != card.Controller.HandZone || card.Card[FinaleTag] <= 0) return false;
            var quote = CostRules.Quote(card.Controller, card);
            return quote.Kind == CostPaymentKind.Mana
                ? card.Controller.RemainingMana == quote.Amount
                : card.Controller.RemainingMana == 0;
        }

        /// <summary>Captures Finale state immediately after CostRules.CommitPayment commits resources.</summary>
        internal static void CapturePlay(Controller c, IPlayable source)
        {
            if (c == null || source?.Card == null || source.Card[FinaleTag] <= 0) return;
            var lastPayment = c.Game.HistoryFacts.Query.Payments().LastOrDefault();
            bool spentLast = lastPayment != null && lastPayment.EntityId == source.Id && lastPayment.SpentLastMana;
            bool active = spentLast || c.RemainingMana == 0;
            source[CapturedFinale] = active ? 1 : -1;
        }

        internal static void FinishPlay(IPlayable source)
        {
            if (source != null && source[CapturedFinale] != 0)
                source.NativeTags.Remove(CapturedFinale);
        }

        /// <summary>True when this Finale card's bonus effect should activate.</summary>
        public static bool IsActive(IEntity source)
        {
            if (source == null) return false;
            int captured = source[CapturedFinale];
            if (captured != 0) return captured > 0;
            return source.Controller != null && source.Controller.RemainingMana == 0;
        }
    }
}
