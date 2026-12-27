using System;
using System.Collections.Concurrent;
using SabberStoneCore.Enums;
using SabberStoneCore.Kettle;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Native Overheal (tag 2821): fires whenever healing attempts to restore more Health than a minion is missing,
    /// including healing a full-Health minion for a positive amount.
    /// Recipes live in a static registry so SnapshotSchema and Power layouts remain unchanged.
    /// </summary>
    public static class OverhealRules
    {
        public const GameTag OverhealTag = (GameTag)2821;
        internal const GameTag OverhealCount = (GameTag)33348;

        public static bool IsInternalTag(GameTag tag) => tag == OverhealCount;

        private static readonly ConcurrentDictionary<string, Action<Game, Controller, Minion, int>> Effects =
            new ConcurrentDictionary<string, Action<Game, Controller, Minion, int>>(StringComparer.Ordinal);

        public static void Register(Card card, Action<Game, Controller, Minion, int> effect)
        {
            if (card == null) throw new ArgumentNullException(nameof(card));
            Register(card.Id, effect);
        }

        public static void Register(string cardId, Action<Game, Controller, Minion, int> effect)
        {
            if (string.IsNullOrEmpty(cardId)) throw new ArgumentException("Card ID is required.", nameof(cardId));
            if (effect == null) throw new ArgumentNullException(nameof(effect));
            if (effect.Target != null)
                throw new ArgumentException("Overheal effects must be pure static methods.", nameof(effect));
            Effects[cardId] = effect;
        }

        internal static IDisposable RegisterScopedForTest(Card card, Action<Game, Controller, Minion, int> effect)
        {
            string id = card.Id;
            bool had = Effects.TryGetValue(id, out var prev);
            Effects[id] = effect;
            return new RestoreScope(() => { if (had) Effects[id] = prev; else Effects.TryRemove(id, out _); });
        }

        private sealed class RestoreScope : IDisposable
        {
            private Action _restore;
            internal RestoreScope(Action restore) => _restore = restore;
            public void Dispose() { _restore?.Invoke(); _restore = null; }
        }

        /// <summary>Counts how many minions were Overhealed by healing performed by <paramref name="owner"/> during <paramref name="action"/>.</summary>
        public static int CountDuring(Controller owner, Action action)
        {
            if (owner == null || action == null) return 0;
            int before = owner[OverhealCount];
            action();
            return Math.Max(0, owner[OverhealCount] - before);
        }

        /// <summary>Invoked by HealingRules after a minion receives healing exceeding its missing Health.</summary>
        internal static void OnOverhealed(IPlayable source, Minion target, int excess)
        {
            if (target == null || excess <= 0) return;
            var game = target.Game;
            if (game.State == State.COMPLETE || target.Zone != target.Controller.BoardZone || target.IsDead || target.Untouchable)
                return;

            if (source?.Controller != null)
                source.Controller[OverhealCount]++;

            if (target.IsSilenced || !Effects.TryGetValue(target.Card.Id, out var effect))
                return;

            var controller = target.Controller;
            bool opened = game.History && game.PowerHistory?.Enabled == true;
            if (opened)
                game.PowerHistory.Add(PowerHistoryBuilder.BlockStart(BlockType.TRIGGER, target.Id, "", 0, source?.Id ?? 0,
                    triggerKeyword: (int)OverhealTag));
            var previous = game.CurrentEventData;
            game.TaskQueue.StartEvent();
            try
            {
                game.CurrentEventData = new EventMetaData(source, target, excess);
                effect(game, controller, target, excess);
                game.ProcessTasks();
            }
            finally
            {
                game.TaskQueue.EndEvent();
                game.CurrentEventData = previous;
                if (opened)
                    game.PowerHistory.Add(PowerHistoryBuilder.BlockEnd());
            }
        }
    }
}
