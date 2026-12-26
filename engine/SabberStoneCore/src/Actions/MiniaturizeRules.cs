using System;
using System.Collections.Generic;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Native Miniaturize (tag 3318) and Gigantify (tag 3399) form links.
    /// Uses an explicit table verified against facts/violet-hold-2026-09.json (24 links across 23 parents)
    /// rather than guessing ID suffixes at runtime.
    /// </summary>
    public static class MiniaturizeRules
    {
        public const GameTag MiniaturizeTag = (GameTag)3318;
        public const GameTag MiniTag = (GameTag)3319;
        public const GameTag GigantifyTag = (GameTag)3399;
        public const GameTag GiantTag = (GameTag)3400;

        private static readonly IReadOnlyDictionary<string, string[]> FormLinks =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["MIS_006"] = new[] { "MIS_006t" },
                ["MIS_025"] = new[] { "MIS_025t", "MIS_025t1" }, // Miniaturize + Gigantify
                ["MIS_300"] = new[] { "MIS_300t" },
                ["MIS_307"] = new[] { "MIS_307t1" },
                ["MIS_918"] = new[] { "MIS_918t" },
                ["TOY_307"] = new[] { "TOY_307t" },
                ["TOY_312"] = new[] { "TOY_312t" },
                ["TOY_340"] = new[] { "TOY_340t1" },
                ["TOY_341"] = new[] { "TOY_341t" },
                ["TOY_351"] = new[] { "TOY_351t" },
                ["TOY_375"] = new[] { "TOY_375t" },
                ["TOY_380"] = new[] { "TOY_380t" },
                ["TOY_501"] = new[] { "TOY_501t" },
                ["TOY_513"] = new[] { "TOY_513t" },
                ["TOY_521"] = new[] { "TOY_521t1" },
                ["TOY_601"] = new[] { "TOY_601t" },
                ["TOY_604"] = new[] { "TOY_604t" },
                ["TOY_652"] = new[] { "TOY_652t" },
                ["TOY_801"] = new[] { "TOY_801t" },
                ["TOY_811"] = new[] { "TOY_811t" },
                ["TOY_813"] = new[] { "TOY_813t" },
                ["TOY_828"] = new[] { "TOY_828t" },
                ["TOY_915"] = new[] { "TOY_915t" },
            };

        public static IReadOnlyDictionary<string, string[]> AllLinks => FormLinks;

        public static IReadOnlyList<string> FormsFor(string cardId) =>
            cardId != null && FormLinks.TryGetValue(cardId, out var forms) ? forms : Array.Empty<string>();

        internal static void OnPlayedFromHand(IPlayable played)
        {
            if (played?.Card == null) return;
            if (!FormLinks.TryGetValue(played.Card.Id, out var forms)) return;
            var me = played.Controller;
            for (int i = 0; i < forms.Length; i++)
            {
                if (me.HandZone.IsFull) return;
                if (!Cards.TryFromId(forms[i], out var copy) || copy == null) continue;
                Generic.AddHandPhase.Invoke(me, Entity.FromCard(me, copy,
                    new EntityData { { GameTag.DISPLAYED_CREATOR, played.Id } }));
            }
        }
    }
}
