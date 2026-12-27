extern alias TransportFixtures;

using System;
using System.Collections.Generic;
using System.Linq;
using PegasusGame;
using SabberStoneCore.Actions;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using EngineEntity = SabberStoneCore.Model.Entities.Entity;
using EngineZone = SabberStoneCore.Enums.Zone;
using TransportFixtures::TransportInvariants;

internal static partial class Program
{
    [GroupProof("native-harth-stonebrew", ProofKind.Native)]
    private static void HarthStonebrewNativeHistory()
    {
        RunHarthSeat(opponentSeat: false);
        RunHarthSeat(opponentSeat: true);
        Console.WriteLine("PASS native-harth-stonebrew: both seats, R7 drop, NativeAdmission, buff cleanup, hidden opponent identities");
    }

    private static void RunHarthSeat(bool opponentSeat)
    {
        var deck = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList();
        var g = new SabberStoneCore.Model.Game(new GameConfig
        {
            RandomSeed = opponentSeat ? 43 : 42,
            StartPlayer = 1,
            Shuffle = false,
            SkipMulligan = true,
            History = true,
            Logging = false,
            FormatType = FormatType.FT_WILD,
            PoolFormat = GenerationFormat.Wild,
            Player1HeroClass = CardClass.MAGE,
            Player2HeroClass = CardClass.WARRIOR,
            Player1Deck = deck,
            Player2Deck = deck.ToList(),
        });
        g.StartGame();
        var capture = new Capture();
        var match = new NativeMatch(capture.Send) { NativeHumanInputReady = () => true };
        typeof(NativeMatch).GetProperty(nameof(NativeMatch.Game)).SetValue(match, g);
        FlushFieldHistory(match);

        if (opponentSeat)
        {
            InvokeProcess(match, EndTurnTask.Any(g.Player1));
            FlushFieldHistory(match);
        }

        var owner = opponentSeat ? g.Player2 : g.Player1;
        owner.BaseMana = 10;
        owner.UsedMana = 0;

        // Move opening-hand cards to Setaside so captured history carries their exact zone exit.
        foreach (var existing in owner.HandZone.ToArray())
            owner.SetasideZone.Add(owner.HandZone.Remove(existing));
        var oldCards = new List<IPlayable>();
        foreach (string id in new[] { "CORE_DRG_107", "CORE_CS2_029", "CORE_EX1_012", "CORE_BAR_541", "BRM_013", "RLK_057", "EX1_619" })
            oldCards.Add(EngineEntity.FromCard(owner, Cards.FromId(id), zone: owner.HandZone));
        // Attach a persistent hand buff to verify RemoveCardFromHandToGame strips enchantments before retiring.
        Generic.AddEnchantmentBlock(g, Cards.FromId("BT_292e"), oldCards[0], oldCards[0], 0, 0, 0);
        Check(oldCards[0].AppliedEnchantments.Count > 0, "seeded minion has an active hand enchantment");
        var harth = (Minion)EngineEntity.FromCard(owner, Cards.FromId("GIFT_01"), zone: owner.HandZone);
        FlushFieldHistory(match);

        int cursor = capture.Packets.Count;
        if (opponentSeat)
        {
            var play = owner.Options().Single(t => t.PlayerTaskType == PlayerTaskType.PLAY_CARD && t.Source.Id == harth.Id);
            InvokeProcess(match, play);
            FlushFieldHistory(match);
        }
        else
        {
            SendBoardTransportOption(match, capture, harth, 1);
            CheckDroppedBoardActor(capture, cursor, harth, 1);
        }

        var faults = NativeAdmission.ValidatePackets(
            capture.HistorySnapshots().Select(packet => (IReadOnlyList<PowerHistoryData>)packet.List));
        Check(faults.Count == 0, $"{(opponentSeat ? "opponent" : "human")} Harth admission faults: {string.Join("; ", faults)}");

        // Derive client zone state purely from captured history (no synthetic baseline).
        var clientZones = new Dictionary<int, int>();
        var clientControllers = new Dictionary<int, int>();
        var clientNames = new Dictionary<int, string>();
        foreach (var row in NativeHistory(capture))
        {
            if (row.HasFullEntity)
            {
                int eid = row.FullEntity.Entity;
                if (eid == 0) continue;
                var z = row.FullEntity.Tags.LastOrDefault(t => t.Name == (int)GameTag.ZONE);
                var c = row.FullEntity.Tags.LastOrDefault(t => t.Name == (int)GameTag.CONTROLLER);
                if (z != null) clientZones[eid] = z.Value;
                if (c != null) clientControllers[eid] = c.Value;
                clientNames[eid] = row.FullEntity.Name ?? "";
            }
            if (row.HasShowEntity)
            {
                int eid = row.ShowEntity.Entity;
                var z = row.ShowEntity.Tags.LastOrDefault(t => t.Name == (int)GameTag.ZONE);
                var c = row.ShowEntity.Tags.LastOrDefault(t => t.Name == (int)GameTag.CONTROLLER);
                if (z != null) clientZones[eid] = z.Value;
                if (c != null) clientControllers[eid] = c.Value;
                if (!string.IsNullOrEmpty(row.ShowEntity.Name)) clientNames[eid] = row.ShowEntity.Name;
            }
            if (row.HasHideEntity)
            {
                clientZones[row.HideEntity.Entity] = row.HideEntity.Zone;
                clientNames[row.HideEntity.Entity] = "";
            }
            if (row.HasTagChange)
            {
                if (row.TagChange.Tag == (int)GameTag.ZONE)
                    clientZones[row.TagChange.Entity] = row.TagChange.Value;
                else if (row.TagChange.Tag == (int)GameTag.CONTROLLER)
                    clientControllers[row.TagChange.Entity] = row.TagChange.Value;
            }
        }

        var engineHandIds = owner.HandZone.Select(c => c.Id).OrderBy(x => x).ToArray();
        var clientHandIds = clientZones
            .Where(kv => kv.Value == (int)EngineZone.HAND && clientControllers.GetValueOrDefault(kv.Key) == owner.PlayerId)
            .Select(kv => kv.Key)
            .OrderBy(x => x)
            .ToArray();

        Check(engineHandIds.Length == 8, $"{(opponentSeat ? "opponent" : "human")} engine hand has 8 iconic cards (got {engineHandIds.Length})");
        Check(clientHandIds.SequenceEqual(engineHandIds),
            $"{(opponentSeat ? "opponent" : "human")} client hand ({clientHandIds.Length}: [{string.Join(",", clientHandIds)}]) matches engine hand ({engineHandIds.Length}: [{string.Join(",", engineHandIds)}])");

        foreach (var old in oldCards)
        {
            Check(old[GameTag.ZONE] == (int)EngineZone.REMOVEDFROMGAME, $"old card {old.Card.Id}#{old.Id} ZONE is REMOVEDFROMGAME");
            Check(clientZones.GetValueOrDefault(old.Id) == (int)EngineZone.REMOVEDFROMGAME, $"client sees old card {old.Card.Id}#{old.Id} as REMOVEDFROMGAME");
            Check(old.AppliedEnchantments == null || old.AppliedEnchantments.Count == 0,
                $"retired old card {old.Card.Id}#{old.Id} has no lingering enchantments");
        }

        if (opponentSeat)
        {
            foreach (int id in engineHandIds)
                Check(string.IsNullOrEmpty(clientNames.GetValueOrDefault(id)),
                    $"opponent generated hand card #{id} must hide its identity from human client (saw '{clientNames.GetValueOrDefault(id)}')");
        }

        capture.SerializeAll();
    }
}
