using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Loader;
using SabberStoneCore.Model;

internal static class WildLatestWaveAdmissionProof
{
    [GroupProof("wild-latest-wave-admission")]
    internal static void Run()
    {
        int latestVersion = WildCatalog.CurrentPoolVersion;
        Check(latestVersion >= 11 && WildCatalog.Waves.Count == latestVersion,
            "WildCatalog waves are contiguous through CurrentPoolVersion");
        Check(FairPackRules.CurrentWildPoolVersion == latestVersion,
            "FairPackRules.CurrentWildPoolVersion matches WildCatalog.CurrentPoolVersion");

        var latestWave = WildCatalog.Waves.Single(entry => entry.PoolVersion == latestVersion);
        var ids = latestWave.CardIds;
        Check(ids.Count > 0, "Latest wave is non-empty");
        Check(ids.Distinct(StringComparer.Ordinal).Count() == ids.Count, "Latest wave IDs are unique");
        Check(ids.SequenceEqual(ids.OrderBy(id => id, StringComparer.Ordinal)),
            "Latest wave IDs are in ordinal order");

        var priorIds = latestVersion > 1
            ? new HashSet<string>(WildCatalog.IdsAtVersion(latestVersion - 1), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        Check(ids.All(id => !priorIds.Contains(id)),
            "Latest wave introduces only net-new IDs with zero overlap against prior waves");

        var currentIds = WildCatalog.IdsAtVersion(latestVersion);
        Check(currentIds.Count == priorIds.Count + ids.Count,
            "Cumulative pool grows by exactly the latest wave count");

        // Verify every older wave remains replayable with its exact admitted ID set.
        for (int v = 1; v < latestVersion; v++)
        {
            var expected = WildCatalog.IdsAtVersion(v).ToHashSet(StringComparer.Ordinal);
            var actual = FairPackRules.Eligible(FairPackRules.Wild, FairPackRules.RuleVersion, v)
                .Select(card => card.Id).ToHashSet(StringComparer.Ordinal);
            Check(actual.SetEquals(expected), "Historical Wild pool matches exact admitted ID set at version " + v);
        }

        var wildPool = FairPackRules.Eligible(FairPackRules.Wild, FairPackRules.RuleVersion)
            .Select(card => card.Id).ToHashSet(StringComparer.Ordinal);
        var wildCards = LocalDecks.WildCards.Value.Select(card => card.Id).ToHashSet(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            var card = Cards.FromId(id);
            Check(card != null && card.Implemented && card.Collectible && card.Rarity != Rarity.FREE,
                id + " is an implemented collectible pack-eligible rarity");
            Check(WildCatalog.IsAdmitted(id) && wildCards.Contains(id) && LocalDecks.IsAdmittedWildCard(id),
                id + " is admitted in WildCatalog and LocalDecks");
            Check(LocalDecks.IsLegalWildCard(id) && Cards.IsFormatLegal(card, FormatType.FT_WILD),
                id + " is legal in Wild decks");
            Check(FairPackRules.IsWildAdmitted(id) && wildPool.Contains(id),
                id + " is included in current Wild fair packs");
            string hero = LocalDecks.PlayerHeroes.FirstOrDefault(candidate =>
                LocalDecks.IsAllowedInDeck(card, LocalDecks.HeroClass(candidate)));
            Check(hero != null, id + " has an allowed local hero");
            var draft = LocalDecks.WildDraft("Latest wave " + id, hero, new[] { id }, null, complete: false);
            Check(draft.CardIds.SequenceEqual(new[] { id }), id + " drafts cleanly in a Wild deck");
        }
        Console.WriteLine($"PASS wild-latest-wave-admission: v{latestVersion} ({latestWave.Label}) +{ids.Count} total={currentIds.Count}");
    }

    private static void Check(bool condition, string message) =>
        Core2026Proof.Check(condition, "Wild Latest Wave: " + message);
}
