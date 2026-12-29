using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;

// Validates synergy-aware Duels bot drafting: catalog integrity, brick vetoes, Quel'Delar snap-pick,
// passive->bucket pivots, sharpness scaling, determinism, and a 500-run high-win soak across all 50 archetypes.
internal static class DuelsBotDraftingTests
{
    internal static void Run(
        RunDefinition duels,
        RunEngine engine,
        DuelsOpponentCatalog catalog,
        Action<bool, string> check)
    {
        CatalogIntegrityChecks(duels, catalog, check);
        UnitDecisionChecks(duels, engine, catalog, check);
        HighWinSoakCheck(duels, engine, catalog, check);
        Console.WriteLine("PASS duels bot drafting: catalog integrity, unit intent/pivot/sharpness checks, 500-run high-win soak");
    }

    private static void CatalogIntegrityChecks(RunDefinition duels, DuelsOpponentCatalog catalog, Action<bool, string> check)
    {
        var validPassives = new HashSet<string>(duels.PassiveTreasuresFor("MAGE"), StringComparer.Ordinal);
        foreach (var cls in duels.Classes)
            validPassives.UnionWith(duels.PassiveTreasuresFor(cls.Class));
        var bucketClass = duels.Buckets.ToDictionary(b => b.Id, b => b.Class, StringComparer.Ordinal);

        check(catalog.PassiveBuckets.Count >= 15, "duels-draft: passiveBuckets map populated (" + catalog.PassiveBuckets.Count + ")");
        foreach (var entry in catalog.PassiveBuckets)
        {
            check(validPassives.Contains(entry.Key), "duels-draft: passiveBuckets key exists: " + entry.Key);
            foreach (string bid in entry.Value)
                check(bucketClass.ContainsKey(bid), "duels-draft: passiveBuckets[" + entry.Key + "] valid bucket: " + bid);
        }

        foreach (DuelsOpponentArchetype arch in catalog.Archetypes)
        {
            check(arch.PreferredBuckets.Count >= 2, "duels-draft: " + arch.Id + " has >=2 preferredBuckets");
            check(arch.PreferredPassives.Count >= 4, "duels-draft: " + arch.Id + " has >=4 preferredPassives");
            check(arch.AvoidPassives.Count >= 2, "duels-draft: " + arch.Id + " has >=2 avoidPassives");
            foreach (string bid in arch.PreferredBuckets.Concat(arch.AvoidBuckets))
                check(bucketClass.TryGetValue(bid, out string bc) && bc == arch.Class,
                    "duels-draft: " + arch.Id + " bucket " + bid + " belongs to " + arch.Class);
            foreach (string pid in arch.PreferredPassives.Concat(arch.AvoidPassives))
                check(validPassives.Contains(pid),
                    "duels-draft: " + arch.Id + " passive " + pid + " is in duels-s1 passive pool");
        }
    }

    private static void UnitDecisionChecks(
        RunDefinition duels,
        RunEngine engine,
        DuelsOpponentCatalog catalog,
        Action<bool, string> check)
    {
        DuelsOpponentArchetype ById(string id) => catalog.Archetypes.Single(a => a.Id == id);
        RunState Fresh(DuelsOpponentArchetype a) =>
            engine.StartDuels(a.Class, a.HeroPower, a.SignatureTreasure, a.Deck, 12345);
        RunOffer Offer(RunRewardKind kind, params RunOption[] opts) =>
            new RunOffer { Kind = kind, Options = opts.ToList() };
        RunOption CardOpt(string id) => new RunOption { Cards = new List<string> { id } };
        RunOption BucketOpt(string bucketId)
        {
            RunBucket b = duels.Buckets.Single(x => x.Id == bucketId);
            return new RunOption { BucketId = b.Id, Title = b.Title, Cards = b.Cards.Take(3).ToList() };
        }

        // 1. Quel'Delar completion is snap-picked 100% of the time even at 0 wins Easy.
        var palAggro = ById("paladin-divine-aggro");
        var qState = Fresh(palAggro);
        qState.AddCard(DuelsBotDrafter.QuelDelarBlade, passive: false);
        var qOffer = Offer(RunRewardKind.ActiveTreasure, CardOpt("PVPDR_SCH_Active54"), CardOpt(DuelsBotDrafter.QuelDelarHilt), CardOpt("LOOTA_843"));
        for (int seed = 0; seed < 25; seed++)
            check(DuelsBotDrafter.ChooseOptionIndex(catalog, palAggro, qState, qOffer, 0, false, "easy", seed) == 1,
                "duels-draft: Quel'Delar hilt snap-picked at 0-0 Easy (seed " + seed + ")");

        // 2. s1-mage-darkmoon-secrets strongly prefers duels-mage-secrets over duels-mage-big-spells.
        var secretMage = ById("s1-mage-darkmoon-secrets");
        var smState = Fresh(secretMage);
        var smOffer = Offer(RunRewardKind.Loot, BucketOpt("duels-mage-big-spells"), BucketOpt("duels-mage-secrets"), BucketOpt("duels-mage-group-learning"));
        check(DuelsBotDrafter.ChooseOptionIndex(catalog, secretMage, smState, smOffer, 7, true, "hard", 1) == 1,
            "duels-draft: secret mage picks duels-mage-secrets over big spells");

        // 3. paladin-divine-aggro rejects Manastorm and Floor is Lava in favor of Captured Flag.
        var palState = Fresh(palAggro);
        var palOffer = Offer(RunRewardKind.PassiveTreasure, CardOpt("PVPDR_SCH_Passive28"), CardOpt("PVPDR_SCH_Passive39"), CardOpt("LOOTA_828"));
        check(DuelsBotDrafter.ChooseOptionIndex(catalog, palAggro, palState, palOffer, 6, true, "hard", 7) == 2,
            "duels-draft: divine aggro paladin picks Captured Flag over Manastorm and Floor is Lava");

        // 4. s1-hunter-darkmoon-deathrattle picks Totem of the Dead over Dragonblood.
        var drHunter = ById("s1-hunter-darkmoon-deathrattle");
        var drState = Fresh(drHunter);
        var drOffer = Offer(RunRewardKind.PassiveTreasure, CardOpt("PVPDR_SCH_Passive21"), CardOpt("LOOTA_845"), CardOpt("PVPDR_SCH_Passive18"));
        check(DuelsBotDrafter.ChooseOptionIndex(catalog, drHunter, drState, drOffer, 6, true, "hard", 3) == 1,
            "duels-draft: deathrattle hunter picks Totem of the Dead over Dragonblood and All Shall Serve");

        // 5. Passive->bucket pivot: owning Robe of the Apprentice flips Mage toward spell-damage; Lunar Band flips Hunter toward deathrattle.
        var neutralMage = ById("mage-spell-tempo");
        var pivotMageState = Fresh(neutralMage);
        pivotMageState.AddCard("PVPDR_SCH_Passive09", passive: true);
        double sdWithPassive = DuelsBotDrafter.ScoreOption(catalog, neutralMage, pivotMageState, RunRewardKind.Loot, BucketOpt("duels-mage-spell-damage"), 3);
        double sdWithoutPassive = DuelsBotDrafter.ScoreOption(catalog, neutralMage, Fresh(neutralMage), RunRewardKind.Loot, BucketOpt("duels-mage-spell-damage"), 3);
        check(sdWithPassive > sdWithoutPassive + 25.0,
            "duels-draft: Robe of the Apprentice strongly boosts duels-mage-spell-damage (" + sdWithoutPassive + " -> " + sdWithPassive + ")");

        var midHunter = ById("hunter-beast-midrange");
        var pivotHunterState = Fresh(midHunter);
        double drBefore = DuelsBotDrafter.ScoreOption(catalog, midHunter, pivotHunterState, RunRewardKind.Loot, BucketOpt("duels-hunter-deathrattle"), 3);
        pivotHunterState.AddCard("PVPDR_SCH_Passive10", passive: true);
        double drAfter = DuelsBotDrafter.ScoreOption(catalog, midHunter, pivotHunterState, RunRewardKind.Loot, BucketOpt("duels-hunter-deathrattle"), 3);
        check(drAfter > drBefore + 30.0,
            "duels-draft: Lunar Band pivots Hunter strongly toward duels-hunter-deathrattle (" + drBefore + " -> " + drAfter + ")");

        // 6. Sharpness scaling: 8-1 Heroic Hard scores strictly higher on average than 0-0 Casual Easy.
        var testOffer = Offer(RunRewardKind.PassiveTreasure, CardOpt("PVPDR_SCH_Passive15a1"), CardOpt("PVPDR_SCH_Passive08"), CardOpt("LOOTA_828"));
        double easySum = 0, hardSum = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            int pe = DuelsBotDrafter.ChooseOptionIndex(catalog, palAggro, palState, testOffer, 0, false, "easy", seed);
            int ph = DuelsBotDrafter.ChooseOptionIndex(catalog, palAggro, palState, testOffer, 8, true, "hard", seed);
            easySum += DuelsBotDrafter.ScoreOption(catalog, palAggro, palState, testOffer.Kind, testOffer.Options[pe], 0);
            hardSum += DuelsBotDrafter.ScoreOption(catalog, palAggro, palState, testOffer.Kind, testOffer.Options[ph], 8);
        }
        check(hardSum / 200.0 > easySum / 200.0 + 3.0,
            "duels-draft: 8-1 Heroic Hard drafts sharper than 0-0 Casual Easy (" + (easySum / 200.0).ToString("0.0") + " vs " + (hardSum / 200.0).ToString("0.0") + ")");

        // 7. Determinism.
        int detA = DuelsBotDrafter.ChooseOptionIndex(catalog, palAggro, palState, testOffer, 2, false, "medium", 4242);
        int detB = DuelsBotDrafter.ChooseOptionIndex(catalog, palAggro, palState, testOffer, 2, false, "medium", 4242);
        check(detA == detB, "duels-draft: deterministic for identical inputs");
    }

    private static void HighWinSoakCheck(
        RunDefinition duels,
        RunEngine engine,
        DuelsOpponentCatalog catalog,
        Action<bool, string> check)
    {
        int deadDragons = 0, avoidableBricks = 0, totalPassivePicks = 0;
        string[] dragonPassives = { "PVPDR_SCH_Passive20", "PVPDR_SCH_Passive21", "PVPDR_SCH_Passive22" };

        for (int i = 0; i < 500; i++)
        {
            DuelsOpponentArchetype arch = catalog.Archetypes[i % catalog.Archetypes.Count];
            RunState state = engine.StartDuels(arch.Class, arch.HeroPower, arch.SignatureTreasure, arch.Deck, 50000 + i);
            int wins = 7, losses = 1;
            int winsLeft = wins, lossesLeft = losses, step = 0;
            for (int m = 0; m < wins + losses && state.Status == RunStatus.Active; m++)
            {
                bool winMatch = lossesLeft == 0 || (winsLeft > 0 && StableSeed.Index(StableSeed.Derive(50000 + i, m), winsLeft + lossesLeft) < winsLeft);
                if (winMatch) winsLeft--; else lossesLeft--;
                engine.ResolveFight(state, winMatch ? RunFightResult.Won : RunFightResult.Lost);
                while (state.Offer != null && state.Status == RunStatus.Active)
                {
                    var offer = state.Offer;
                    int pick = DuelsBotDrafter.ChooseOptionIndex(catalog, arch, state, offer, wins, true, "hard",
                        StableSeed.Derive(50000 + i, 999, step++));
                    if (offer.Kind == RunRewardKind.PassiveTreasure)
                    {
                        totalPassivePicks++;
                        string chosenId = offer.Options[pick].Cards[0];
                        int dragons = state.Deck.Count(id => {
                            try { var c = Cards.FromId(id); return c != null && c.IsRace(Race.DRAGON); }
                            catch { return false; }
                        });
                        bool anyNonBrick = offer.Options.Any(o => DuelsBotDrafter.ScoreOption(catalog, arch, state, offer.Kind, o, wins) > DuelsBotDrafter.HardBrickScore);
                        double chosenScore = DuelsBotDrafter.ScoreOption(catalog, arch, state, offer.Kind, offer.Options[pick], wins);
                        if (anyNonBrick && chosenScore <= DuelsBotDrafter.HardBrickScore)
                            avoidableBricks++;
                        if (anyNonBrick && dragonPassives.Contains(chosenId) && dragons < 3)
                            deadDragons++;
                    }
                    engine.Choose(state, pick);
                }
            }
        }
        check(totalPassivePicks >= 900, "duels-draft soak: observed " + totalPassivePicks + " passive picks across 500 runs");
        check(deadDragons == 0, "duels-draft soak: 0 dead Dragon passives picked when alternatives exist (got " + deadDragons + ")");
        check(avoidableBricks == 0, "duels-draft soak: 0 avoidable hard-brick passives picked (got " + avoidableBricks + ")");
    }
}
