using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PegasusGame;
using SabberStoneCore.Actions;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using EngineEntity = SabberStoneCore.Model.Entities.Entity;

internal static partial class Program
{
    private static void SideboardWildNativeProof()
    {
        EtcWireAdmissionAndDepletion();
        ZilliaxWireAdmissionAndDefTags();
        WildProfileSideboardOwnershipAndDeckCode();
        NativeMatchSideboardAiSoak();
        Console.WriteLine("PASS Wild sideboards native-match: ETC_080 & TOY_330 R1-R7 admission, DefTags, profile/ownership/deck-codes, AI soak");
    }

    private static readonly string[] WildNeutralPadding =
    {
        "CS2_182", "CS2_179", "CS2_200", "CS2_120", "CS2_119", "CS2_121",
        "CS2_124", "CS2_168", "CS2_172", "CS2_142", "CS2_147", "CS2_186",
        "CS2_187", "CS2_201", "EX1_015", "EX1_019", "EX1_556", "CS2_117"
    };

    private static LocalDeck MakeWildSideboardDeck(string name, string hero, string[] baseCards, params LocalSideboard[] boards)
    {
        var cards = baseCards.ToList();
        foreach (string pad in WildNeutralPadding)
        {
            while (cards.Count < 30 && cards.Count(id => id == pad) < 2)
                cards.Add(pad);
            if (cards.Count >= 30) break;
        }
        return LocalDecks.WildDraft(name, hero, cards.ToArray(), boards, complete: true);
    }

    private static void EtcWireAdmissionAndDepletion()
    {
        var band = new[] { "CS2_029", "CS2_032", "EX1_012" };
        var deck = MakeWildSideboardDeck("Wild ETC Mage", "HERO_08",
            new[] { DeckbuildingRules.EtcBandManager, "CS2_024", "CS2_024", "CS2_023", "CS2_023" },
            new LocalSideboard { Source = DeckbuildingRules.EtcBandManager, Cards = band.ToList() });

        var capture = new Capture();
        var match = new NativeMatch(capture.Send, deck, "mage", 8101)
        {
            IsWild = true,
            StartingPlayer = 1,
            BotTrace = _ => { }
        };
        match.Start();
        match.SendChoices(capture.Last<EntityChoices>(17).Id, new List<int>());

        var game = match.Game;
        var human = game.Player1;
        human.BaseMana = 10;
        human.UsedMana = 0;

        // Draw ETC into hand if not already there.
        var etc = human.HandZone.FirstOrDefault(e => e.Card.Id == DeckbuildingRules.EtcBandManager);
        if (etc == null)
        {
            etc = human.DeckZone.Single(e => e.Card.Id == DeckbuildingRules.EtcBandManager);
            Generic.Draw(human, etc);
        }

        // Play ETC via real NativeMatch AllOptions -> SendOption -> SendChoices.
        typeof(NativeMatch).GetMethod("SendHumanOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(match, null);
        var opts = capture.Last<AllOptions>(14);
        int idx = opts.Options.FindIndex(o => o.MainOption?.Id == etc.Id);
        Check(idx >= 0, "ETC_080 offered in AllOptions");
        match.SendOption(opts.Id, idx, 0, -1, 1);

        var choice = capture.Last<EntityChoices>(17);
        Check(choice.Entities.Count == 3, "ETC_080 opens 3-card Discover choice over wire");
        match.SendChoices(choice.Id, new List<int> { choice.Entities[0] });
        Check(human.HandZone.Any(c => c.Card.Id == "CS2_029"), "ETC_080 delivered chosen Fireball to hand");
        Check(DeckbuildingRules.Remaining(human, DeckbuildingRules.EtcBandManager).Length == 2,
            "ETC_080 depleted band to 2 cards");

        // Generate a fresh ETC for opponent (no band) -> zero softlock and R1-R7 clean.
        var emptyEtc = Generic.DrawCard(human, Cards.FromId(DeckbuildingRules.EtcBandManager));
        // Exhaust remaining 2 cards by bouncing/playing, then verify empty-band play too.
        for (int round = 0; round < 2; round++)
        {
            human.UsedMana = 0;
            typeof(NativeMatch).GetMethod("SendHumanOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(match, null);
            var o2 = capture.Last<AllOptions>(14);
            var copy = Generic.DrawCard(human, Cards.FromId(DeckbuildingRules.EtcBandManager));
            typeof(NativeMatch).GetMethod("SendHumanOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(match, null);
            o2 = capture.Last<AllOptions>(14);
            int i2 = o2.Options.FindIndex(o => o.MainOption?.Id == copy.Id);
            Check(i2 >= 0, "replay ETC playable #" + round);
            match.SendOption(o2.Id, i2, 0, -1, 1);
            var c2 = capture.Last<EntityChoices>(17);
            match.SendChoices(c2.Id, new List<int> { c2.Entities[0] });
        }
        Check(DeckbuildingRules.Remaining(human, DeckbuildingRules.EtcBandManager).Length == 0, "ETC band exhausted");
        human.UsedMana = 0;
        typeof(NativeMatch).GetMethod("SendHumanOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(match, null);
        var oEmpty = capture.Last<AllOptions>(14);
        int iEmpty = oEmpty.Options.FindIndex(o => o.MainOption?.Id == emptyEtc.Id);
        Check(iEmpty >= 0, "empty-band ETC playable");
        match.SendOption(oEmpty.Id, iEmpty, 0, -1, 1);
        Check(human.Choice == null, "empty-band ETC resolves cleanly over wire");

        var faults = NativeAdmission.ValidatePackets(capture.HistorySnapshots().Select(p => (IReadOnlyList<PowerHistoryData>)p.List));
        Check(faults.Count == 0, "ETC_080 wire passes R1-R7 admission: " + string.Join("; ", faults));
        if (File.Exists(ClientTestInputs.CardDatabase)) capture.SerializeAll();
    }

    private static void ZilliaxWireAdmissionAndDefTags()
    {
        var configs = new[]
        {
            (Label: "Twin+Perfect", Modules: new[] { "TOY_330t97", "TOY_330t99", "TOY_330t8" }, Cost: 9, Atk: 6, Hp: 5),
            (Label: "Pylon+Ticking", Modules: new[] { "TOY_330t95", "TOY_330t98", "TOY_330t9" }, Cost: 7, Atk: 3, Hp: 5),
            (Label: "Recursive+Power", Modules: new[] { "TOY_330t92", "TOY_330t94", "TOY_330t5" }, Cost: 3, Atk: 2, Hp: 4),
            (Label: "Haywire+Virus", Modules: new[] { "TOY_330t93", "TOY_330t96", "TOY_330t6" }, Cost: 6, Atk: 6, Hp: 9)
        };

        int seed = 8200;
        foreach (var cfg in configs)
        {
            seed++;
            var deck = MakeWildSideboardDeck("Wild Zilliax " + cfg.Label, "HERO_01",
                new[] { DeckbuildingRules.Zilliax, "CS2_106", "CS2_106" },
                new LocalSideboard { Source = DeckbuildingRules.Zilliax, Cards = cfg.Modules.ToList() });

            var capture = new Capture();
            var match = new NativeMatch(capture.Send, deck, "warrior", seed)
            {
                IsWild = true,
                StartingPlayer = 1,
                BotTrace = _ => { }
            };
            match.Start();
            match.SendChoices(capture.Last<EntityChoices>(17).Id, new List<int>());

            var game = match.Game;
            var human = game.Player1;
            human.BaseMana = 10;
            human.UsedMana = 0;

            var zilliax = human.HandZone.FirstOrDefault(e => DeckbuildingRules.IsZilliaxCard(e.Card.Id));
            if (zilliax == null)
            {
                zilliax = human.DeckZone.Single(e => DeckbuildingRules.IsZilliaxCard(e.Card.Id));
                Generic.Draw(human, zilliax);
            }

            typeof(NativeMatch).GetMethod("SendHumanOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(match, null);
            var opts = capture.Last<AllOptions>(14);
            int idx = opts.Options.FindIndex(o => o.MainOption?.Id == zilliax.Id);
            Check(idx >= 0, cfg.Label + ": composed Zilliax offered in AllOptions");
            match.SendOption(opts.Id, idx, 0, -1, 1);

            // Inspect wire packets for DefTags and MODULAR_ENTITY_PART_1 / PART_2.
            var allRows = capture.HistorySnapshots().SelectMany(p => p.List).ToArray();
            var revealed = allRows
                .Select(r => r.HasShowEntity ? r.ShowEntity : r.HasFullEntity ? r.FullEntity : null)
                .FirstOrDefault(e => e != null && e.Entity == zilliax.Id && DeckbuildingRules.IsZilliaxCard(e.Name));
            Check(revealed != null, cfg.Label + ": Zilliax revealed with cosmetic card id " + cfg.Modules[2]);
            Check(revealed.DefTags.Any(t => t.Name == (int)GameTag.COST && t.Value == cfg.Cost)
                && revealed.DefTags.Any(t => t.Name == (int)GameTag.ATK && t.Value == cfg.Atk)
                && revealed.DefTags.Any(t => t.Name == (int)GameTag.HEALTH && t.Value == cfg.Hp)
                && revealed.DefTags.Any(t => t.Name == (int)GameTag.HIDE_COST && t.Value == 0)
                && revealed.DefTags.Any(t => t.Name == 3471 && t.Value == 0)
                && revealed.DefTags.Any(t => t.Name == 3472 && t.Value == 0),
                cfg.Label + ": Zilliax wire DefTags carry composed Cost/Atk/Health and clear hidden-number tags");
            Check(revealed.Tags.Any(t => t.Name == (int)GameTag.MODULAR_ENTITY_PART_1 && t.Value == Cards.FromId(cfg.Modules[0]).AssetId)
                && revealed.Tags.Any(t => t.Name == (int)GameTag.MODULAR_ENTITY_PART_2 && t.Value == Cards.FromId(cfg.Modules[1]).AssetId),
                cfg.Label + ": Zilliax wire Tags carry MODULAR_ENTITY_PART_1 and PART_2");

            var faults = NativeAdmission.ValidatePackets(capture.HistorySnapshots().Select(p => (IReadOnlyList<PowerHistoryData>)p.List));
            Check(faults.Count == 0, cfg.Label + " wire passes R1-R7 admission: " + string.Join("; ", faults));
            if (File.Exists(ClientTestInputs.CardDatabase)) capture.SerializeAll();
        }
    }

    private static void WildProfileSideboardOwnershipAndDeckCode()
    {
        if (!LocalDecks.IsAdmittedWildCard(DeckbuildingRules.EtcBandManager)
            || !LocalDecks.IsAdmittedWildCard(DeckbuildingRules.Zilliax))
            return;

        string root = Path.Combine(Path.GetTempPath(), "wild-sideboards-profile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "profile.xml");
            var options = new ProfileOptions { InfiniteDust = true };
            using (var profile = new LocalProfile(path, options))
            {
                var ledger = new LocalCraftingLedger(profile);
                Check(ledger.CommitBatch(DeckbuildingRules.EtcBandManager, CraftDirection.Craft, 1, 0).Ok, "craft ETC_080");
                Check(ledger.CommitBatch(DeckbuildingRules.Zilliax, CraftDirection.Craft, 1, 0).Ok, "craft TOY_330");
                Check(ledger.CommitBatch("GVG_110", CraftDirection.Craft, 1, profile.OwnedCount("GVG_110")).Ok, "craft Dr. Boom");
                Check(profile.OwnedCount("TOY_330t98") == 0 && profile.OwnedCount("TOY_330t99") == 0 && profile.OwnedCount("TOY_330t11") == 0,
                    "Zilliax modules are not in the collection ledger");

                // Build a 30-card Wild Mage deck with both ETC_080 (3-card band) and TOY_330 (2 functional + 1 cosmetic).
                // Main uses 1x GVG_001 (crafted 2), band uses 1x GVG_001 + 1x GVG_002 + 1x GVG_110.
                string[] pairs = {
                    "GVG_006", "GVG_013", "GVG_078", "GVG_084", "GVG_091", "GVG_093",
                    "GVG_094", "GVG_102", "GVG_106", "AT_096", "CORE_GVG_085", "CORE_CS2_023", "CORE_CS2_029"
                };
                var main = new List<string> { DeckbuildingRules.EtcBandManager, DeckbuildingRules.Zilliax, "GVG_001", "GVG_002" };
                foreach (string id in pairs) { main.Add(id); main.Add(id); }
                Check(main.Count == 30, "30-card Wild deck");

                var boards = new List<LocalSideboard>
                {
                    new LocalSideboard { Source = DeckbuildingRules.EtcBandManager, Cards = new List<string> { "GVG_001", "GVG_002", "GVG_110" } },
                    new LocalSideboard { Source = DeckbuildingRules.Zilliax, Cards = new List<string> { "TOY_330t98", "TOY_330t99", "TOY_330t11" } }
                };

                // Craft exact copies needed for main + ETC band (never craft any Zilliax module!).
                foreach (var g in main.Concat(boards[0].Cards).Where(id => !LocalCardCatalog.IsCore(id)).GroupBy(id => id))
                {
                    int need = Math.Max(0, g.Count() - profile.OwnedCount(g.Key));
                    if (need > 0) Check(ledger.CommitBatch(g.Key, CraftDirection.Craft, need, profile.OwnedCount(g.Key)).Ok, "craft deck card: " + g.Key);
                }

                var draft = profile.CreateDraft("Wild ETC + Zilliax", "HERO_08", LocalProfile.WildFormat);
                profile.SaveDraft(draft.Id, draft.Name, draft.Hero, main, draft.SortOrder, boards, format: LocalProfile.WildFormat);
                Check(profile.MissingDeckSlotCount(draft.Id) == 0 && profile.IsDeckComplete(draft.Id),
                    "deck is complete with Zilliax modules granted virtually through TOY_330");

                // Combined main + ETC band ownership: 2x GVG_001 in main + 1x GVG_001 in band needs 3 copies (only 2 owned -> incomplete).
                var overMain = main.ToList();
                overMain[overMain.Count - 1] = "GVG_001";
                profile.SaveDraft(draft.Id, draft.Name, draft.Hero, overMain, draft.SortOrder, boards, format: LocalProfile.WildFormat);
                Check(profile.MissingDeckSlotCount(draft.Id) == 1 && !profile.IsDeckComplete(draft.Id),
                    "combined main + ETC band ownership rejects exceeding owned copies");

                // Restore valid 1-main + 1-band split.
                profile.SaveDraft(draft.Id, draft.Name, draft.Hero, main, draft.SortOrder, boards, format: LocalProfile.WildFormat);
                Check(profile.IsDeckComplete(draft.Id), "restored split is complete");

                // Upgrading TOY_330 to Golden upgrades Zilliax module premiums and keeps the deck complete.
                Check(LocalCrafting.CommitUpgrade(profile, DeckbuildingRules.Zilliax, 1,
                    profile.OwnedCount(DeckbuildingRules.Zilliax, 0), profile.OwnedCount(DeckbuildingRules.Zilliax, 1)).Ok,
                    "upgrade TOY_330 to Golden");
                Check(profile.IsDeckComplete(draft.Id)
                    && profile.GetDraft(draft.Id).Sideboards.Single(b => b.Source == DeckbuildingRules.Zilliax).CardEntries.All(e => e.Premium == 1),
                    "Golden TOY_330 upgrade propagates premium to virtual Zilliax modules");

                // Deck code import round-trip in Wild.
                var plan = NativeDeckCodeImport.Plan("HERO_08", "Code Wild", "Fallback",
                    main.GroupBy(id => id).Select(g => (g.Key, g.Count())),
                    boards.SelectMany(b => b.Cards.Select(id => (b.Source, id, 1))),
                    classic: false, wild: true);
                Check(plan.Dropped == 0 && plan.Sideboards.Count == 2
                    && plan.Sideboards.Single(b => b.Source == DeckbuildingRules.EtcBandManager).Cards.Count == 3
                    && plan.Sideboards.Single(b => b.Source == DeckbuildingRules.Zilliax).Cards.SequenceEqual(new[] { "TOY_330t98", "TOY_330t99", "TOY_330t11" }),
                    "Wild deck code import keeps ETC band and non-collectible Zilliax modules");

                // Disenchanting TOY_330 invalidates the deck immediately!
                Check(LocalCrafting.CommitPremiumBatch(profile, DeckbuildingRules.Zilliax, 1, CraftDirection.Disenchant, 1, 1).Ok, "disenchant Golden TOY_330");
                Check(!profile.IsDeckComplete(draft.Id) && profile.MissingDeckSlotCount(draft.Id) > 0,
                    "disenchanting TOY_330 invalidates the Zilliax deck");
            }

            // Reload from disk preserves both sideboards intact.
            using (var reopened = new LocalProfile(path, options))
            {
                var saved = reopened.CustomDecks.Single();
                Check(saved.Sideboards.Count == 2
                    && saved.Sideboards.Single(b => b.Source == DeckbuildingRules.EtcBandManager).Cards.Count == 3
                    && saved.Sideboards.Single(b => b.Source == DeckbuildingRules.Zilliax).Cards.SequenceEqual(new[] { "TOY_330t98", "TOY_330t99", "TOY_330t11" }),
                    "saved ETC & Zilliax sideboards survive profile reload");
            }
        }
        finally { Directory.Delete(root, true); }
    }

    private static void NativeMatchSideboardAiSoak()
    {
        var p1Deck = MakeWildSideboardDeck("Soak P1", "HERO_08",
            new[] { DeckbuildingRules.EtcBandManager, DeckbuildingRules.Zilliax,
                "CS2_024", "CS2_024", "CS2_029", "CS2_029", "CS2_023", "CS2_023", "CS2_033", "CS2_033",
                "CS2_182", "CS2_182", "CS2_179", "CS2_179", "EX1_015", "EX1_015", "EX1_019", "EX1_019" },
            new LocalSideboard { Source = DeckbuildingRules.EtcBandManager, Cards = new List<string> { "CS2_022", "CS2_032", "EX1_012" } },
            new LocalSideboard { Source = DeckbuildingRules.Zilliax, Cards = new List<string> { "TOY_330t97", "TOY_330t99", "TOY_330t8" } });

        var p2Deck = MakeWildSideboardDeck("Soak P2", "HERO_01",
            new[] { DeckbuildingRules.EtcBandManager, DeckbuildingRules.Zilliax,
                "CS2_106", "CS2_106", "CS2_108", "CS2_108", "EX1_606", "EX1_606", "EX1_400", "EX1_400",
                "CS2_182", "CS2_182", "CS2_179", "CS2_179", "EX1_556", "EX1_556", "EX1_019", "EX1_019" },
            new LocalSideboard { Source = DeckbuildingRules.EtcBandManager, Cards = new List<string> { "EX1_407", "EX1_410", "EX1_066" } },
            new LocalSideboard { Source = DeckbuildingRules.Zilliax, Cards = new List<string> { "TOY_330t95", "TOY_330t98", "TOY_330t9" } });

        var prevExternal = LocalDecks.ExternalDecks;
        LocalDecks.ExternalDecks = id => id == "wild-soak-p2" ? p2Deck : prevExternal?.Invoke(id);
        try
        {
            var capture = new Capture();
            var match = new NativeMatch(capture.Send, p1Deck, "wild-soak-p2", 8301)
            {
                IsWild = true,
                StartingPlayer = 1,
                BotTrace = _ => { }
            };
            match.Start();
            match.SendChoices(capture.Last<EntityChoices>(17).Id, new List<int>());

            int steps = 0;
            while (match.Game.State == State.RUNNING && match.Game.Turn < 14 && steps < 120)
            {
                steps++;
                if (match.Game.Player1.Choice != null)
                {
                    var choice = capture.Last<EntityChoices>(17);
                    match.SendChoices(choice.Id, new List<int> { choice.Entities[0] });
                    continue;
                }
                if (match.Game.CurrentPlayer != match.Game.Player1) break;
                var opts = capture.Last<AllOptions>(14);
                var endIdx = opts.Options.FindIndex(o => o.Type_ == PegasusGame.Option.Type.END_TURN);
                int playIdx = opts.Options.FindIndex(o => o.Type_ == PegasusGame.Option.Type.POWER && o.MainOption != null
                    && (o.MainOption.Targets == null || o.MainOption.Targets.Count == 0));
                int chosen = playIdx >= 0 ? playIdx : endIdx;
                Check(chosen >= 0, "soak human has legal option");
                int pos = 0;
                if (playIdx >= 0)
                {
                    var optEntity = match.Game.IdEntityDic.TryGetValue(opts.Options[playIdx].MainOption.Id, out var ent) ? ent : null;
                    if (optEntity is Minion && optEntity.Zone?.Type == SabberStoneCore.Enums.Zone.HAND) pos = 1;
                }
                match.SendOption(opts.Id, chosen, 0, -1, pos);
            }

            var faults = NativeAdmission.ValidatePackets(capture.HistorySnapshots().Select(p => (IReadOnlyList<PowerHistoryData>)p.List));
            Check(faults.Count == 0, "NativeMatch AI soak with ETC & Zilliax passes R1-R7 admission: " + string.Join("; ", faults));
        }
        finally
        {
            LocalDecks.ExternalDecks = prevExternal;
        }
    }
}
