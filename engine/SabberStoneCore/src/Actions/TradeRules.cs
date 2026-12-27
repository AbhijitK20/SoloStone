using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks;
using SabberStoneCore.Tasks.SimpleTasks;

namespace SabberStoneCore.Actions
{
    public static class TradeRules
    {
        private static readonly Dictionary<int, Action<Game, Controller, IPlayable>> BeforeDrawHandlers =
            new Dictionary<int, Action<Game, Controller, IPlayable>>();
        private static readonly Dictionary<int, Action<Game, Controller, IPlayable>> AfterDrawHandlers =
            new Dictionary<int, Action<Game, Controller, IPlayable>>();
        private static readonly HashSet<int> TradeDiscoverMinions = new HashSet<int>();

        public static void RegisterBeforeDraw(int dbfId, Action<Game, Controller, IPlayable> handler) =>
            BeforeDrawHandlers[dbfId] = handler ?? throw new ArgumentNullException(nameof(handler));

        public static void RegisterAfterDraw(int dbfId, Action<Game, Controller, IPlayable> handler) =>
            AfterDrawHandlers[dbfId] = handler ?? throw new ArgumentNullException(nameof(handler));

        public static void DeclareTradeDiscover(Card minionCard)
        {
            if (minionCard == null) throw new ArgumentNullException(nameof(minionCard));
            TradeDiscoverMinions.Add(minionCard.AssetId);
        }

        internal static void OnTradedBeforeDraw(Game game, Controller controller, IPlayable source)
        {
            if (source != null && BeforeDrawHandlers.TryGetValue(source.Card.AssetId, out var handler))
                handler(game, controller, source);
        }

        internal static void OnTradedAfterDraw(Game game, Controller controller, IPlayable source)
        {
            if (source != null && AfterDrawHandlers.TryGetValue(source.Card.AssetId, out var handler))
                handler(game, controller, source);
        }

        internal static readonly Action<Game, Controller, IEntity, IPlayable, TaskStack> DiscoverDrawContinuation = DrawChosenFromDeck;
        private static readonly ISimpleTask JaxonDrawChosen = new CustomTask(DiscoverDrawContinuation);

        private static void DrawChosenFromDeck(Game game, Controller controller, IEntity source, IPlayable target, TaskStack stack)
        {
            IPlayable traded = stack?.Playables?.FirstOrDefault();
            if (target != null)
            {
                IPlayable match = controller.DeckZone.FirstOrDefault(p =>
                    (traded == null || p.Id != traded.Id) && p.Card.IsSameCardAs(target.Card))
                    ?? controller.DeckZone.FirstOrDefault(p => p.Card.IsSameCardAs(target.Card));
                if (match != null)
                    Generic.Draw(controller, match);
            }
            OnTradedAfterDraw(game, controller, traded);
            game.DeathProcessingAndAuraUpdate();
        }

        internal static bool TryDiscoverReplacement(Game game, Controller controller, IPlayable source)
        {
            if (TradeDiscoverMinions.Count == 0 || controller.Choice != null) return false;
            var jaxon = controller.BoardZone.Interactable.FirstOrDefault(m =>
                !m.IsSilenced && !m.IsDead && !m.ToBeDestroyed && TradeDiscoverMinions.Contains(m.Card.AssetId));
            if (jaxon == null) return false;

            var distinct = new List<Card>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var card in controller.DeckZone)
            {
                if (card.Id == source.Id) continue;
                if (seen.Add(card.Card.Id)) distinct.Add(card.Card);
            }
            if (distinct.Count == 0 && controller.DeckZone.Count > 0)
                distinct.Add(controller.DeckZone[0].Card);
            if (distinct.Count == 0) return false;

            var offers = new List<Card>(Math.Min(3, distinct.Count));
            while (offers.Count < 3 && distinct.Count > 0)
            {
                int idx = game.Random.Next(distinct.Count);
                offers.Add(distinct[idx]);
                distinct.RemoveAt(idx);
            }

            if (!Generic.CreateChoiceCards(controller, jaxon, new[] { source }, ChoiceType.GENERAL, ChoiceAction.STACK,
                offers.ToArray(), JaxonDrawChosen))
                return false;
            game.Facts.MarkDiscover(controller.Choice);
            return true;
        }
    }
}
