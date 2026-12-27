using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Kettle;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Model.Events;
using SabberStoneCore.Tasks;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Shared Secret predicate (glow, targeting, and effect share one check) and reentrancy guard.
    /// Kept in Actions so no SnapshotSchema namespace-discovered type ID shifts.
    /// </summary>
    public static class SecretRules
    {
        private const GameTag CounteredMinionTag = (GameTag)33202;

        public static bool IsInternalTag(GameTag tag) => tag == CounteredMinionTag;

        public static bool Controls(Controller me) => me != null && me.SecretZone.Count > 0;

        public static bool ControlsSecret(IPlayable card) => Controls(card?.Controller);

        public static void GlowsWithSecret(Card card) => card.PoweredUpWhen(ControlsSecret);

        /// <summary>True while either player controls an active Tight-Lipped Witness (MAW_032): Secrets can't be revealed.</summary>
        internal static bool Suppressed(Game game) => game != null && (HasWitness(game.Player1) || HasWitness(game.Player2));

        private static bool HasWitness(Controller c) => c?.BoardZone.Interactable.Any(m =>
            !m.IsSilenced && !m.IsDead && !m.ToBeDestroyed && m.Card.Id == "MAW_032") == true;

        public static void CounterMinion(Minion minion)
        {
            if (minion != null) minion[CounteredMinionTag] = 1;
        }

        internal static bool IsCounteredMinion(Minion minion) => minion != null && minion[CounteredMinionTag] != 0;

        internal static void ClearCounteredMinion(Minion minion)
        {
            if (minion != null && minion[CounteredMinionTag] != 0) minion[CounteredMinionTag] = 0;
        }

        /// <summary>
        /// Resolves minion-countering Secrets (MAW_006 Objection!) before board entry, auras,
        /// EitherSideRules placement, or Colossal appendage summons, while preserving the client's
        /// predicted PLAY transit in PowerHistory.
        /// </summary>
        internal static bool TryCounterMinion(Controller c, Game game, Minion minion, int zonePosition)
        {
            if (c == null || game == null || minion == null || game.CurrentPlayer != c || Suppressed(game))
                return false;
            var objection = c.Opponent.SecretZone.OfType<Spell>().FirstOrDefault(s =>
                s.Card.Id == "MAW_006" && !s.IsExhausted && !Firing(s)
                && s.ActivatedTrigger?.IsActive == true && s.Power?.Trigger?.SingleTask != null);
            if (objection == null) return false;

            // Preserve the client's predicted drop transit (same pattern as Magnetic plays).
            if (game.History)
            {
                int slot = zonePosition < 0 || zonePosition > c.BoardZone.SlotCount ? c.BoardZone.SlotCount : zonePosition;
                game.PowerHistory.Add(PowerHistoryBuilder.TagChange(minion.Id, GameTag.ZONE, (int)Zone.PLAY));
                game.PowerHistory.Add(PowerHistoryBuilder.TagChange(minion.Id, GameTag.ZONE_POSITION, slot + 1));
            }

            using (game.Resolution.Enter(ResolutionKind.OnPlay))
            {
                game.TaskQueue.StartEvent();
                var task = ComplexTask.SecretResolution(objection.Power.Trigger.SingleTask);
                objection.ActivatedTrigger?.Remove();
                game.TaskQueue.Enqueue(in task, objection.Controller, objection, minion,
                    historyTrigger: true, triggerKeyword: (int)GameTag.SECRET);
                game.ProcessTasks();
                game.TaskQueue.EndEvent();
            }

            return IsCounteredMinion(minion);
        }

        internal static bool Firing(IEntity secret) => secret?.Game?.FiringSecrets?.Contains(secret.Id) == true;

        /// <summary>Wraps a Secret effect with the firing guard (idempotent if already guarded by SecretResolution).</summary>
        public static ISimpleTask Once(ISimpleTask effect) => new OnceTask(effect);

        internal static ISimpleTask Unwrap(ISimpleTask task) => task is OnceTask once ? once.Effect : task;

        internal sealed class OnceTask : SimpleTask
        {
            private readonly ISimpleTask _effect;
            internal ISimpleTask Effect => _effect;

            internal OnceTask(ISimpleTask effect)
            {
                _effect = effect;
                IsTrigger = effect.IsTrigger;
            }

            public override TaskState Process(in Game game, in Controller controller, in IEntity source, in IPlayable target,
                in TaskStack stack = null)
            {
                var firing = game.FiringSecrets ??= new HashSet<int>();
                if (!firing.Add(source.Id)) return TaskState.COMPLETE;
                try { return _effect.Process(in game, in controller, in source, in target, in stack); }
                finally { firing.Remove(source.Id); }
            }

            public override string ToString() => $"[SecretOnce][{_effect}]";
        }
    }
}
