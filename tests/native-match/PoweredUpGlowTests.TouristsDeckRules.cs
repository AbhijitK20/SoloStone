using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using HarmonyLib;
using PegasusShared;
using SabberStoneCore.Model;

internal static partial class PoweredUpGlowTests
{
    private static EntityDef TouristRuleEntityDef(string cardId)
    {
        var card = Cards.FromId(cardId);
        var def = new EntityDef();
        def.SetCardId(cardId);
        foreach (var tag in card.Tags)
            def.SetTag((int)tag.Key, tag.Value);
        def.SetTag((int)GAME_TAG.CARD_SET, (int)card.Set);
        return def;
    }

    [GroupProof("native-wild-tourists-deck-rules", ProofKind.Native)]
    private static void NativeWildTouristsDeckRules()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wild-tourists-deck-rules-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        var harmony = new Harmony("offline.tests.wild.tourists.deckrules");
        try
        {
            // Verify every Tourist rule Harmony prefix/postfix binds cleanly to the pinned 37.0 method parameters.
            foreach (var check in new[] {
                (typeof(DeckRule_IsClassCardOrNeutral), nameof(DeckRule_IsClassCardOrNeutral.Filter),
                    new[] { typeof(EntityDef), typeof(CollectionDeck), typeof(List<DeckRule.RuleType>) }, "LocalClassRuleFilter"),
                (typeof(DeckRule_IsClassCardOrNeutral), nameof(DeckRule_IsClassCardOrNeutral.CanAddToDeck),
                    new[] { typeof(EntityDef), typeof(TAG_PREMIUM), typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalClassRuleCanAdd"),
                (typeof(DeckRule_IsClassCardOrNeutral), nameof(DeckRule_IsClassCardOrNeutral.IsDeckValid),
                    new[] { typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalClassRuleDeckValid"),
                (typeof(DeckRule_TouristLimit), nameof(DeckRule_TouristLimit.CanAddToDeck),
                    new[] { typeof(EntityDef), typeof(TAG_PREMIUM), typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalTouristLimitCanAdd"),
                (typeof(DeckRule_TouristLimit), nameof(DeckRule_TouristLimit.IsDeckValid),
                    new[] { typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalTouristLimitDeckValid"),
                (typeof(DeckRuleset), nameof(DeckRuleset.Filter),
                    new[] { typeof(EntityDef), typeof(CollectionDeck), typeof(DeckRule).MakeByRefType(), typeof(DeckRule.RuleType[]) }, "LocalRulesetFilter"),
                (typeof(CollectionManager), nameof(CollectionManager.StartEditingDeck),
                    new[] { typeof(CollectionDeck), typeof(object) }, "LogEditingDeckRuleset")
            })
            {
                var target = AccessTools.Method(check.Item1, check.Item2, check.Item3);
                var hook = AccessTools.Method(typeof(NativeTouristDeckRules), check.Item4);
                Check(target != null && hook != null, "tourist rule hook target/method found: " + check.Item1.Name + "." + check.Item2);
                var names = target.GetParameters().Select(p => p.Name).ToArray();
                Check(hook.GetParameters().All(p => p.Name.StartsWith("__") || names.Contains(p.Name)),
                    "tourist rule hook parameter names bind: " + check.Item4 + " -> " + string.Join(",", names));
            }

            using var profile = new LocalProfile(Path.Combine(dir, "profile.xml"));
            NativeUIProbe.Profile = profile;
            var priestDraft = profile.CreateDraft("Wild Priest Voljin", "HERO_09", LocalProfile.WildFormat);
            var mageDraft = profile.CreateDraft("Wild Mage Tourists", "HERO_08", LocalProfile.WildFormat);

            // Pick a real ISLAND_VACATION (1905) non-Tourist Hunter card from facts for filter/add/orphan checks.
            var vacationHunterCard = Cards.All.First(c => c.Collectible && (int)c.Set == 1905
                && c.Class == SabberStoneCore.Enums.CardClass.HUNTER && !LocalDecks.IsTourist(c));
            var defArcaneShot = TouristRuleEntityDef("CORE_DS1_185");       // Hunter Core (1637 != 1905)
            var defVacationHunter = TouristRuleEntityDef(vacationHunterCard.Id); // Hunter ISLAND_VACATION (1905)
            var defRangerGilly = TouristRuleEntityDef("VAC_413");           // Hunter Tourist (1905, tag 3228)
            var defVoljin = TouristRuleEntityDef("VAC_957");                // Priest Hunter Tourist
            var defPriest = TouristRuleEntityDef("CS1_112");                // Priest card
            var defNeutral = TouristRuleEntityDef("CS2_189");               // Neutral card
            var defSkyla = TouristRuleEntityDef("WORK_063");                // Mage Rogue Tourist
            var defDualMageRogue = TouristRuleEntityDef("END_001");         // Dual-class (verify hero match works)

            // Construct real DeckRule_IsClassCardOrNeutral with an empty m_appliesToSubset (simulating offline missing SUBSET_CARD).
            var classRule = (DeckRule_IsClassCardOrNeutral)FormatterServices.GetUninitializedObject(typeof(DeckRule_IsClassCardOrNeutral));
            AccessTools.Field(typeof(DeckRule), "m_ruleType").SetValue(classRule, DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubsetId").SetValue(classRule, 99999);
            AccessTools.Field(typeof(DeckRule), "m_appliesToIsNot").SetValue(classRule, false);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubset").SetValue(classRule, new HashSet<string>());

            var touristLimit = (DeckRule_TouristLimit)FormatterServices.GetUninitializedObject(typeof(DeckRule_TouristLimit));
            AccessTools.Field(typeof(DeckRule), "m_ruleType").SetValue(touristLimit, DeckRule.RuleType.TOURIST_LIMIT);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubsetId").SetValue(touristLimit, 99998);
            AccessTools.Field(typeof(DeckRule), "m_appliesToIsNot").SetValue(touristLimit, false);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubset").SetValue(touristLimit, new HashSet<string>());
            touristLimit.MaxTourists = 1;

            var priestWithVoljin = B18Deck(priestDraft, new[] { "VAC_957" });
            priestWithVoljin.FormatType = FormatType.FT_WILD;

            // Prove the unpatched empty-subset bug reproduces on real 37.0 DeckRule_IsClassCardOrNeutral:
            NativeUIProbe.active = false;
            Check(classRule.Filter(defArcaneShot, priestWithVoljin, null), "unpatched empty AppliesToSubset leaks CORE_DS1_185 in Filter");
            Check(classRule.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "unpatched empty AppliesToSubset leaks CORE_DS1_185 in CanAddToDeck");

            // Install our Tourist class + limit + ruleset Filter hooks and activate local session.
            NativeTouristDeckRules.Initialize(harmony, () => NativeUIProbe.active, id => NativeUIProbe.Profile?.GetDraft(id) != null);
            NativeUIProbe.active = true;

            // 1. DeckRule_IsClassCardOrNeutral: Priest + VAC_957 (Hunter Tourist)
            Check(!classRule.Filter(defArcaneShot, priestWithVoljin, null), "Filter hides non-1905 Hunter card CORE_DS1_185");
            Check(!classRule.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out var invalidReason) && invalidReason != null,
                "CanAddToDeck blocks non-1905 Hunter card CORE_DS1_185 with reason");
            Check(classRule.Filter(defVacationHunter, priestWithVoljin, null), "Filter shows 1905 Hunter card on unlocked Hunter tab");
            Check(classRule.CanAddToDeck(defVacationHunter, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "CanAddToDeck allows 1905 Hunter card");
            Check(classRule.Filter(defRangerGilly, priestWithVoljin, null), "Filter keeps 1905 Hunter Tourist visible so native UI can ghost it");
            Check(!classRule.CanAddToDeck(defRangerGilly, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "CanAddToDeck blocks off-class Tourist VAC_413");
            Check(classRule.Filter(defPriest, priestWithVoljin, null) && classRule.CanAddToDeck(defPriest, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "Priest hero card remains allowed");
            Check(classRule.Filter(defNeutral, priestWithVoljin, null) && classRule.CanAddToDeck(defNeutral, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "Neutral card remains allowed");

            // 2. DeckRule_IsClassCardOrNeutral.IsDeckValid: valid Tourist combo, non-1905 Hunter invalid, orphaned Hunter invalid after Tourist removal
            var validCombo = B18Deck(priestDraft, new[] { "VAC_957", vacationHunterCard.Id, "CS1_112", "CS2_189" });
            validCombo.FormatType = FormatType.FT_WILD;
            Check(classRule.IsDeckValid(validCombo, new List<DeckRule.RuleType>(), out _), "IsDeckValid accepts Priest + VAC_957 + 1905 Hunter");

            var illegalCoreHunter = B18Deck(priestDraft, new[] { "VAC_957", "CORE_DS1_185" });
            illegalCoreHunter.FormatType = FormatType.FT_WILD;
            Check(!classRule.IsDeckValid(illegalCoreHunter, new List<DeckRule.RuleType>(), out var coreReason) && coreReason != null,
                "IsDeckValid rejects Priest + VAC_957 + CORE_DS1_185");

            var orphanedHunter = B18Deck(priestDraft, new[] { vacationHunterCard.Id });
            orphanedHunter.FormatType = FormatType.FT_WILD;
            Check(!classRule.IsDeckValid(orphanedHunter, new List<DeckRule.RuleType>(), out var orphanReason) && orphanReason != null,
                "IsDeckValid rejects orphaned 1905 Hunter card after removing VAC_957");
            Check(!classRule.Filter(defVacationHunter, orphanedHunter, null), "Filter hides 1905 Hunter card once Tourist is removed");

            // 3. Dual-class hero-matching card in Mage deck remains allowed
            var mageWithRaylla = B18Deck(mageDraft, new[] { "VAC_424" });
            mageWithRaylla.FormatType = FormatType.FT_WILD;
            bool end001AllowsMage = LocalDecks.IsAllowedInDeck(Cards.FromId("END_001"), SabberStoneCore.Enums.CardClass.MAGE);
            Check(classRule.Filter(defDualMageRogue, mageWithRaylla, null) == end001AllowsMage,
                "dual-class card obeys hero class matching");

            // 4. DeckRule_TouristLimit: blocks 2nd same-class Tourist (VAC_424 + WORK_063 in Mage) and off-class Tourist (VAC_413 in Priest)
            Check(!touristLimit.CanAddToDeck(defSkyla, TAG_PREMIUM.NORMAL, mageWithRaylla, null, out var limitReason) && limitReason != null,
                "TouristLimit.CanAddToDeck blocks 2nd same-class Tourist WORK_063 in Mage with VAC_424");
            Check(!touristLimit.CanAddToDeck(defRangerGilly, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _),
                "TouristLimit.CanAddToDeck blocks 2nd Tourist VAC_413 in Priest with VAC_957");
            Check(touristLimit.CanAddToDeck(defVoljin, TAG_PREMIUM.NORMAL, orphanedHunter, null, out _),
                "TouristLimit.CanAddToDeck allows 1st Tourist when deck has none");
            Check(NativeTouristDeckRules.ExceedsTouristLimit(defSkyla, mageWithRaylla),
                "EnforcePersonalCopyLimit tourist helper blocks 2nd Tourist before Done");
            var twoTourists = B18Deck(mageDraft, new[] { "VAC_424", "WORK_063" });
            twoTourists.FormatType = FormatType.FT_WILD;
            Check(!touristLimit.IsDeckValid(twoTourists, new List<DeckRule.RuleType>(), out var twoReason) && twoReason != null,
                "TouristLimit.IsDeckValid rejects 2 Tourists");

            // 5. DeckRuleset.Filter defense-in-depth when m_rules lacks DeckRule_IsClassCardOrNeutral (Cause 2 fallback)
            var emptyRuleset = new DeckRuleset();
            AccessTools.Field(typeof(DeckRuleset), "m_rules").SetValue(emptyRuleset, new List<DeckRule>());
            Check(!emptyRuleset.Filter(defArcaneShot, priestWithVoljin, out _, null),
                "DeckRuleset.Filter hides CORE_DS1_185 even if ruleset has no IS_CLASS_CARD_OR_NEUTRAL rule");
            Check(emptyRuleset.Filter(defVacationHunter, priestWithVoljin, out _, null),
                "DeckRuleset.Filter allows 1905 Hunter card with VAC_957");
            Check(emptyRuleset.Filter(defArcaneShot, priestWithVoljin, out _, new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }),
                "DeckRuleset.Filter respects explicit IS_CLASS_CARD_OR_NEUTRAL ignoreRules");

            // 6. Narrow guard: non-personal decks (loaners / Arena / Brawl) and SideboardDeck pass through untouched
            var nonPersonal = new CollectionDeck { ID = 42, HeroCardID = "HERO_09", FormatType = FormatType.FT_WILD };
            Check(classRule.Filter(defArcaneShot, nonPersonal, null), "non-personal deck passes through untouched");
            var side = (SideboardDeck)FormatterServices.GetUninitializedObject(typeof(SideboardDeck));
            side.ID = priestWithVoljin.ID;
            Check(classRule.Filter(defArcaneShot, side, null), "SideboardDeck passes through untouched");

            Console.WriteLine("PASS native Wild Tourist deck rules: Filter, CanAddToDeck, IsDeckValid, TouristLimit, and Ruleset fallback");
        }
        finally
        {
            NativeUIProbe.active = false;
            NativeUIProbe.Profile = null;
            harmony.UnpatchAll(harmony.Id);
            Directory.Delete(dir, true);
        }
    }
}
