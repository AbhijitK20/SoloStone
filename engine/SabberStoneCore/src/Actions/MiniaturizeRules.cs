using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>
    /// Native Miniaturize (tag 3318) and Gigantify (tag 3399) form links.
    /// Uses an immutable table verified against facts/violet-hold-2026-09.json (24 links across 23 parents)
    /// rather than guessing ID suffixes at runtime.
    /// </summary>
    public static class MiniaturizeRules
    {
        public const GameTag MiniaturizeTag = (GameTag)3318;
        public const GameTag MiniTag = (GameTag)3319;
        public const GameTag GigantifyTag = (GameTag)3399;
        public const GameTag GiantTag = (GameTag)3400;
        internal const GameTag PendingFormsTag = (GameTag)33347;
        public static bool IsInternalTag(GameTag tag) => tag == PendingFormsTag;

        private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> FormLinks =
            new ReadOnlyDictionary<string, IReadOnlyList<string>>(
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
                {
                    ["MIS_006"] = Array.AsReadOnly(new[] { "MIS_006t" }),
                    ["MIS_025"] = Array.AsReadOnly(new[] { "MIS_025t", "MIS_025t1" }), // Miniaturize + Gigantify
                    ["MIS_300"] = Array.AsReadOnly(new[] { "MIS_300t" }),
                    ["MIS_307"] = Array.AsReadOnly(new[] { "MIS_307t1" }),
                    ["MIS_918"] = Array.AsReadOnly(new[] { "MIS_918t" }),
                    ["TOY_307"] = Array.AsReadOnly(new[] { "TOY_307t" }),
                    ["TOY_312"] = Array.AsReadOnly(new[] { "TOY_312t" }),
                    ["TOY_340"] = Array.AsReadOnly(new[] { "TOY_340t1" }),
                    ["TOY_341"] = Array.AsReadOnly(new[] { "TOY_341t" }),
                    ["TOY_351"] = Array.AsReadOnly(new[] { "TOY_351t" }),
                    ["TOY_375"] = Array.AsReadOnly(new[] { "TOY_375t" }),
                    ["TOY_380"] = Array.AsReadOnly(new[] { "TOY_380t" }),
                    ["TOY_501"] = Array.AsReadOnly(new[] { "TOY_501t" }),
                    ["TOY_513"] = Array.AsReadOnly(new[] { "TOY_513t" }),
                    ["TOY_521"] = Array.AsReadOnly(new[] { "TOY_521t1" }),
                    ["TOY_601"] = Array.AsReadOnly(new[] { "TOY_601t" }),
                    ["TOY_604"] = Array.AsReadOnly(new[] { "TOY_604t" }),
                    ["TOY_652"] = Array.AsReadOnly(new[] { "TOY_652t" }),
                    ["TOY_801"] = Array.AsReadOnly(new[] { "TOY_801t" }),
                    ["TOY_811"] = Array.AsReadOnly(new[] { "TOY_811t" }),
                    ["TOY_813"] = Array.AsReadOnly(new[] { "TOY_813t" }),
                    ["TOY_828"] = Array.AsReadOnly(new[] { "TOY_828t" }),
                    ["TOY_915"] = Array.AsReadOnly(new[] { "TOY_915t" }),
                });

        public static IReadOnlyDictionary<string, IReadOnlyList<string>> AllLinks => FormLinks;

        public static IReadOnlyList<string> FormsFor(string cardId) =>
            cardId != null && FormLinks.TryGetValue(cardId, out var forms) ? forms : Array.Empty<string>();

        internal static void GiveForms(Controller owner, int creatorId, IReadOnlyList<string> forms)
        {
            if (owner == null || forms == null || forms.Count == 0) return;
            for (int i = 0; i < forms.Count; i++)
            {
                if (owner.HandZone.IsFull) return;
                if (!Cards.TryFromId(forms[i], out var copy) || copy == null) continue;
                Generic.AddHandPhase.Invoke(owner, Entity.FromCard(owner, copy,
                    new EntityData { { GameTag.DISPLAYED_CREATOR, creatorId } }));
            }
        }
    }
}
