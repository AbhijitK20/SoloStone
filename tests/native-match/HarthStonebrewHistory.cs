using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PegasusGame;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

using EngineEntity = SabberStoneCore.Model.Entities.Entity;
using EngineZone = SabberStoneCore.Enums.Zone;

internal static partial class Program
{
    [GroupProof("native-harth-stonebrew", ProofKind.Native)]
    private static void HarthStonebrewNativeHistory()
    {
        var deck = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList();
        var g = new SabberStoneCore.Model.Game(new GameConfig
        {
            RandomSeed = 42,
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
        g.Player1.BaseMana = 10;
        g.Player1.UsedMana = 0;

        // Seed 7 existing cards in hand + GIFT_01 (matching the live bug report).
        foreach (var existing in g.Player1.HandZone.ToArray())
            g.Player1.HandZone.Remove(existing);
        var oldCards = new List<IPlayable>();
        foreach (string id in new[] { "CORE_DRG_107", "CORE_CS2_029", "CORE_EX1_012", "CORE_BAR_541", "BRM_013", "RLK_057", "EX1_619" })
            oldCards.Add(EngineEntity.FromCard(g.Player1, Cards.FromId(id), zone: g.Player1.HandZone));
        var harth = EngineEntity.FromCard(g.Player1, Cards.FromId("GIFT_01"), zone: g.Player1.HandZone);

        var capture = new Capture();
        var match = new NativeMatch(capture.Send) { NativeHumanInputReady = () => true };
        typeof(NativeMatch).GetProperty(nameof(NativeMatch.Game)).SetValue(match, g);
        FlushHistory(match);
        g.PowerHistory.Last.Clear();

        // Track client zone map from initial baseline (7 old cards + Harth in HAND for player 1).
        var clientZones = new Dictionary<int, int>();
        var clientControllers = new Dictionary<int, int>();
        foreach (var card in oldCards.Concat(new[] { harth }))
        {
            clientZones[card.Id] = (int)EngineZone.HAND;
            clientControllers[card.Id] = g.Player1.PlayerId;
        }
        int cursor = capture.Packets.Count;

        var play = g.Player1.Options().Single(t => t.PlayerTaskType == PlayerTaskType.PLAY_CARD && t.Source.Id == harth.Id);
        Check(g.Process(play), "play GIFT_01");
        FlushHistory(match);

        foreach (var row in NativeHistory(capture, cursor))
        {
            if (row.HasFullEntity)
            {
                var tags = row.FullEntity.Tags;
                int entityId = row.FullEntity.Entity;
                if (entityId != 0)
                {
                    var zoneTag = tags.LastOrDefault(t => t.Name == (int)GameTag.ZONE);
                    var ctrlTag = tags.LastOrDefault(t => t.Name == (int)GameTag.CONTROLLER);
                    if (zoneTag != null) clientZones[entityId] = zoneTag.Value;
                    if (ctrlTag != null) clientControllers[entityId] = ctrlTag.Value;
                }
            }
            if (row.HasShowEntity)
            {
                var tags = row.ShowEntity.Tags;
                int entityId = row.ShowEntity.Entity;
                var zoneTag = tags.LastOrDefault(t => t.Name == (int)GameTag.ZONE);
                var ctrlTag = tags.LastOrDefault(t => t.Name == (int)GameTag.CONTROLLER);
                if (zoneTag != null) clientZones[entityId] = zoneTag.Value;
                if (ctrlTag != null) clientControllers[entityId] = ctrlTag.Value;
            }
            if (row.HasHideEntity)
                clientZones[row.HideEntity.Entity] = row.HideEntity.Zone;
            if (row.HasTagChange)
            {
                if (row.TagChange.Tag == (int)GameTag.ZONE)
                    clientZones[row.TagChange.Entity] = row.TagChange.Value;
                else if (row.TagChange.Tag == (int)GameTag.CONTROLLER)
                    clientControllers[row.TagChange.Entity] = row.TagChange.Value;
            }
        }

        var engineHandIds = g.Player1.HandZone.Select(c => c.Id).OrderBy(x => x).ToArray();
        var clientHandIds = clientZones
            .Where(kv => kv.Value == (int)EngineZone.HAND && clientControllers.GetValueOrDefault(kv.Key) == g.Player1.PlayerId)
            .Select(kv => kv.Key)
            .OrderBy(x => x)
            .ToArray();

        Check(engineHandIds.Length == 8, $"engine hand has 8 iconic cards (got {engineHandIds.Length})");
        Check(clientHandIds.SequenceEqual(engineHandIds),
            $"client projected hand ({clientHandIds.Length}: [{string.Join(",", clientHandIds)}]) matches engine hand ({engineHandIds.Length}: [{string.Join(",", engineHandIds)}])");
        foreach (var old in oldCards)
        {
            Check(old[GameTag.ZONE] == (int)EngineZone.REMOVEDFROMGAME, $"old card {old.Card.Id}#{old.Id} ZONE tag is REMOVEDFROMGAME");
            Check(clientZones[old.Id] == (int)EngineZone.REMOVEDFROMGAME, $"client sees old card {old.Card.Id}#{old.Id} as REMOVEDFROMGAME");
        }
        capture.SerializeAll();
        Console.WriteLine("PASS native-harth-stonebrew: old 7 hand cards retired cleanly (client hand 8 == engine hand 8)");
    }
}
