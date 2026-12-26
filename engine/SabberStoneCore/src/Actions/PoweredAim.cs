using System;
using System.Collections.Concurrent;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Cards that take a target only while their PoweredUp condition holds (or only while it does not).
    /// Glow (<see cref="PoweredUp"/>), targeting arrow, and effect share one static predicate.
    /// </summary>
    public static class PoweredAim
    {
        private static readonly ConcurrentDictionary<string, bool> Rules = new ConcurrentDictionary<string, bool>();

        public static void Register(Card card, bool whilePowered = true) => Rules[card.Id] = whilePowered;

        internal static IDisposable RegisterScopedForTest(Card card, bool whilePowered = true)
        {
            string id = card.Id;
            bool had = Rules.TryGetValue(id, out bool prev);
            Rules[id] = whilePowered;
            return new RestoreScope(() => { if (had) Rules[id] = prev; else Rules.TryRemove(id, out _); });
        }

        private sealed class RestoreScope : IDisposable
        {
            private Action _restore;
            internal RestoreScope(Action restore) => _restore = restore;
            public void Dispose() { _restore?.Invoke(); _restore = null; }
        }

        /// <summary>Whether this card asks for no target in its current hand state.</summary>
        public static bool Dropped(IPlayable entity)
        {
            if (entity?.Card == null) return false;
            return Rules.TryGetValue(entity.Card.Id, out bool whilePowered) && PoweredUp.IsMet(entity) != whilePowered;
        }
    }
}
