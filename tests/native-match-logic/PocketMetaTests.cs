using System;
using System.Collections.Generic;
using System.Linq;

// Verifies PR #3 fair pocket-meta history projection (LocalRematch.BuildPocketMetaSignals and
// LocalProfile.RecentPocketMetaSignals):
//   - Strictly settled Ranked Wild (CasualRules.WildRanked, non-debug, Result != null) matches only.
//   - Returns empty for isWild == false.
//   - Ignores Wild Casual, Standard Ranked/Casual, Classic Ranked/Casual, Arena, pending, and debug records.
//   - Preserves chronological order inside the bounded PocketMetaWindow, caps the reverse scan without mutating history,
//     and maps CardStats.Played through AdaptiveTechSwaps.DetectObservedNeeds.
internal static class PocketMetaTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("PocketMetaTests: " + message);
    }

    private static LocalMatchRecord Record(string id, string mode, string result, bool debug = false, params string[] played)
    {
        return new LocalMatchRecord
        {
            Id = id,
            Mode = mode,
            Result = result,
            DebugScenario = debug,
            Deck = "deck-" + id,
            CardStats = played != null && played.Length > 0
                ? new LocalMatchCardStats { Played = played.ToList() }
                : null
        };
    }

    internal static void Run()
    {
        // Empty / null history => empty signal list in both formats.
        Check(LocalRematch.BuildPocketMetaSignals(null, isWild: true).Count == 0, "null history (Wild)");
        Check(LocalRematch.BuildPocketMetaSignals(null, isWild: false).Count == 0, "null history (Standard)");
        Check(LocalRematch.BuildPocketMetaSignals(Array.Empty<LocalMatchRecord>(), isWild: true).Count == 0, "empty history (Wild)");
        Check(LocalRematch.BuildPocketMetaSignals(Array.Empty<LocalMatchRecord>(), isWild: false).Count == 0, "empty history (Standard)");

        // Mixed history: stale Ranked Wild match, non-Ranked-Wild / pending / debug noise, plus 6 recent Ranked Wild matches.
        // CS2_106 (Fiery War Axe, 3 ATK weapon) reliably triggers TechNeed.Weapon via DetectObservedNeeds if any noise leaks.
        var history = new List<LocalMatchRecord>
        {
            // Older than window (must be evicted once 6 newer Ranked Wild matches follow).
            Record("old-weapon", CasualRules.WildRanked, "Won", played: new[] { "CS2_106" }),
            // Recent Ranked Wild #1: Secret (DetectObservedNeeds requires >= 2 Secrets).
            Record("w1", CasualRules.WildRanked, "Won", played: new[] { "EX1_295", "EX1_289" }),
            // Ignored records: pending, debug, Wild Casual, Standard Ranked/Casual, Classic Ranked/Casual, Arena.
            Record("pending-weapon", CasualRules.WildRanked, null, played: new[] { "CS2_106" }),
            Record("debug-weapon", CasualRules.WildRanked, "Won", debug: true, played: new[] { "CS2_106" }),
            Record("wild-casual-weapon", CasualRules.WildMode, "Won", played: new[] { "CS2_106" }),
            Record("std-weapon", null, "Won", played: new[] { "CS2_106" }),
            Record("std-casual-weapon", CasualRules.Mode, "Won", played: new[] { "CS2_106" }),
            Record("classic-ranked-weapon", CasualRules.ClassicRanked, "Won", played: new[] { "CS2_106" }),
            Record("classic-casual-weapon", CasualRules.ClassicMode, "Won", played: new[] { "CS2_106" }),
            Record("arena-weapon", ArenaRules.Mode, "Won", played: new[] { "CS2_106" }),
            // Recent Ranked Wild #2..#6 (chronological order preserved).
            Record("w2", CasualRules.WildRanked, "Lost"),
            Record("w3", CasualRules.WildRanked, "Won", played: new[] { "EX1_295", "EX1_289" }),
            Record("w4", CasualRules.WildRanked, "Tied", played: new[] { "EX1_295", "EX1_289" }),
            Record("w5", CasualRules.WildRanked, "Abandoned", played: new[] { "CS2_182" }),
            Record("w6", CasualRules.WildRanked, "Won", played: new[] { "CS2_106" }),
        };

        var beforeIds = history.Select(m => m.Id).ToArray();
        var wildSignals = LocalRematch.BuildPocketMetaSignals(history, isWild: true);
        Check(history.Select(m => m.Id).SequenceEqual(beforeIds), "BuildPocketMetaSignals must not mutate history");
        Check(wildSignals.Count == AdaptiveTechSwaps.PocketMetaWindow,
            "Wild window should contain exactly " + AdaptiveTechSwaps.PocketMetaWindow + " matches, got " + wildSignals.Count);
        Check(wildSignals.Select(s => s.ArchetypeId).SequenceEqual(new[] { "deck-w1", "deck-w2", "deck-w3", "deck-w4", "deck-w5", "deck-w6" }),
            "Wild signals kept wrong records or lost chronological order: " + string.Join(",", wildSignals.Select(s => s.ArchetypeId)));
        Check(wildSignals.Count(s => (s.Needs & TechNeed.Secret) != 0) == 3,
            "Expected 3 Secret hits (w1, w3, w4) inside Ranked Wild window");
        Check(wildSignals.Count(s => (s.Needs & TechNeed.Weapon) != 0) == 1 && (wildSignals[5].Needs & TechNeed.Weapon) != 0,
            "Expected only w6 Weapon hit; stale/pending/debug/casual/other-format records must not leak");
        Check(wildSignals[0].PlayerWon && !wildSignals[1].PlayerWon && wildSignals[2].PlayerWon
            && !wildSignals[3].PlayerWon && !wildSignals[4].PlayerWon && wildSignals[5].PlayerWon,
            "PlayerWon mapping mismatch");

        // Non-Wild (isWild == false) strictly returns empty even when Standard and Wild records exist.
        Check(LocalRematch.BuildPocketMetaSignals(history, isWild: false).Count == 0,
            "BuildPocketMetaSignals(isWild: false) must always return empty");

        // Null/empty Deck and CardStats yield safe defaults without throwing.
        var minimal = new[] { new LocalMatchRecord { Id = "min", Mode = CasualRules.WildRanked, Result = "Won", Deck = null, CardStats = null } };
        var minSignals = LocalRematch.BuildPocketMetaSignals(minimal, isWild: true);
        Check(minSignals.Count == 1 && minSignals[0].ArchetypeId == "" && minSignals[0].Needs == TechNeed.None && minSignals[0].PlayerWon,
            "Minimal Ranked Wild record projection mismatch");

        // Bounded reverse scan (maxScan = 128): a Ranked Wild match buried under 128 non-Ranked-Wild records is not scanned;
        // buried under 127 noise records it IS still found.
        var beyondBound = new List<LocalMatchRecord> { Record("deep-wild", CasualRules.WildRanked, "Won", played: new[] { "EX1_295", "EX1_289" }) };
        for (int i = 0; i < 128; i++)
            beyondBound.Add(Record("noise-" + i, CasualRules.WildMode, "Won", played: new[] { "LOOT_542" }));
        Check(LocalRematch.BuildPocketMetaSignals(beyondBound, isWild: true).Count == 0,
            "Reverse scan should stop after 128 records (beyondBound returned non-empty)");
        Check(beyondBound.Count == 129, "Bounded scan must not mutate history length");

        var atBound = new List<LocalMatchRecord> { Record("edge-wild", CasualRules.WildRanked, "Won", played: new[] { "EX1_295", "EX1_289" }) };
        for (int i = 0; i < 127; i++)
            atBound.Add(Record("noise-" + i, CasualRules.WildMode, "Won", played: new[] { "LOOT_542" }));
        var edgeSignals = LocalRematch.BuildPocketMetaSignals(atBound, isWild: true);
        Check(edgeSignals.Count == 1 && edgeSignals[0].ArchetypeId == "deck-edge-wild" && (edgeSignals[0].Needs & TechNeed.Secret) != 0,
            "Reverse scan should include the 128th record from the tail");

        // Verify LocalProfile.RecentPocketMetaSignals reads settled Ranked Wild matches only and ignores Casual/Standard/pending.
        string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "solostone-pm-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            using (var profile = new LocalProfile(tmp))
            {
                var m1 = profile.Begin("player-deck", "npc-1", 1, "npc.1", "npc-1", 1500, CasualRules.WildRanked);
                profile.Settle(m1.Id, "Won", 6, false, cardStats: new LocalMatchCardStats { Played = new List<string> { "EX1_295", "EX1_289" } });
                profile.AcknowledgeRewardPresentation(m1.Id);

                var mCasual = profile.Begin("player-deck", "npc-2", 2, "npc.2", "npc-2", 1500, CasualRules.WildMode);
                profile.Settle(mCasual.Id, "Won", 6, false, cardStats: new LocalMatchCardStats { Played = new List<string> { "CS2_106" } });
                profile.AcknowledgeRewardPresentation(mCasual.Id);

                var mStd = profile.Begin("player-deck", "npc-3", 3, "npc.3", "npc-3", 1500, null);
                profile.Settle(mStd.Id, "Won", 6, false, cardStats: new LocalMatchCardStats { Played = new List<string> { "CS2_106" } });
                profile.AcknowledgeRewardPresentation(mStd.Id);

                var m2 = profile.Begin("player-deck", "npc-4", 4, "npc.4", "npc-4", 1500, CasualRules.WildRanked);
                profile.Settle(m2.Id, "Lost", 6, false, cardStats: new LocalMatchCardStats { Played = new List<string> { "EX1_295", "EX1_289" } });
                profile.AcknowledgeRewardPresentation(m2.Id);

                var m3 = profile.Begin("player-deck", "npc-5", 5, "npc.5", "npc-5", 1500, CasualRules.WildRanked);
                profile.Settle(m3.Id, "Won", 6, false, cardStats: new LocalMatchCardStats { Played = new List<string> { "EX1_295", "EX1_289" } });
                profile.AcknowledgeRewardPresentation(m3.Id);

                // Pending match (unsettled) must be ignored.
                profile.Begin("player-deck", "npc-6", 6, "npc.6", "npc-6", 1500, CasualRules.WildRanked);

                var profileWild = profile.RecentPocketMetaSignals(isWild: true);
                Check(profileWild.Count == 3
                    && profileWild.Count(s => (s.Needs & TechNeed.Secret) != 0) == 3
                    && profileWild.Count(s => (s.Needs & TechNeed.Weapon) != 0) == 0,
                    "LocalProfile.RecentPocketMetaSignals(true) should return 3 settled Ranked Wild Secret signals and ignore Casual/Standard/pending");
                Check(profile.RecentPocketMetaSignals(isWild: false).Count == 0,
                    "LocalProfile.RecentPocketMetaSignals(false) must return empty");
            }
        }
        finally
        {
            if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp);
        }

        Console.WriteLine("PASS pocket-meta history projection: Ranked Wild only, 6-match window, 128-record bounded scan, no mutation, LocalProfile");
    }
}
