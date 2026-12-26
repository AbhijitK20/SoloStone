using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Actions;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

internal static class BarrensProof
{
    private static readonly string[] AllCollectibleIds =
    {
        "BAR_020", "BAR_021", "BAR_022", "BAR_024", "BAR_025", "BAR_026", "BAR_027", "BAR_030",
        "BAR_031", "BAR_032", "BAR_033", "BAR_034", "BAR_035", "BAR_037", "BAR_038", "BAR_040",
        "BAR_041", "BAR_042", "BAR_043", "BAR_044", "BAR_045", "BAR_048", "BAR_060", "BAR_061",
        "BAR_062", "BAR_063", "BAR_064", "BAR_065", "BAR_069", "BAR_070", "BAR_071", "BAR_072",
        "BAR_073", "BAR_074", "BAR_075", "BAR_076", "BAR_077", "BAR_078", "BAR_079", "BAR_080",
        "BAR_081", "BAR_082", "BAR_305", "BAR_306", "BAR_307", "BAR_308", "BAR_309", "BAR_310",
        "BAR_311", "BAR_312", "BAR_313", "BAR_314", "BAR_315", "BAR_316", "BAR_317", "BAR_318",
        "BAR_319", "BAR_320", "BAR_321", "BAR_322", "BAR_323", "BAR_324", "BAR_334", "BAR_430",
        "BAR_533", "BAR_534", "BAR_535", "BAR_536", "BAR_537", "BAR_538", "BAR_539", "BAR_540",
        "BAR_541", "BAR_542", "BAR_544", "BAR_545", "BAR_546", "BAR_547", "BAR_549", "BAR_550",
        "BAR_551", "BAR_552", "BAR_705", "BAR_720", "BAR_721", "BAR_735", "BAR_743", "BAR_744",
        "BAR_745", "BAR_748", "BAR_750", "BAR_751", "BAR_801", "BAR_812", "BAR_840", "BAR_841",
        "BAR_842", "BAR_843", "BAR_844", "BAR_845", "BAR_846", "BAR_847", "BAR_848", "BAR_854",
        "BAR_860", "BAR_871", "BAR_873", "BAR_875", "BAR_876", "BAR_878", "BAR_879", "BAR_880",
        "BAR_881", "BAR_888", "BAR_890", "BAR_891", "BAR_896", "BAR_902", "BAR_910", "BAR_911",
        "BAR_912", "BAR_913", "BAR_914", "BAR_915", "BAR_916", "BAR_917", "BAR_918", "BAR_919",
        "WC_003", "WC_004", "WC_005", "WC_006", "WC_007", "WC_008", "WC_013", "WC_014",
        "WC_015", "WC_016", "WC_017", "WC_020", "WC_021", "WC_022", "WC_023", "WC_024",
        "WC_025", "WC_026", "WC_027", "WC_028", "WC_029", "WC_032", "WC_033", "WC_034",
        "WC_035", "WC_036", "WC_037", "WC_040", "WC_041", "WC_042", "WC_701", "WC_803",
        "WC_805", "WC_806"
    };

    [GroupProof("wild-barrens")]
    internal static void Run()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("AllCollectibles", TestAllCollectiblesImplemented),
            ("Frenzy", TestFrenzySuite),
            ("Sigils", TestSigils),
            ("Brukan", TestBrukanNatureSpellDamage),
            ("Kazakus", TestKazakusCraftingAndCloneSnapshot),
            ("ExcessDamage", TestExcessDamageSpells),
            ("Mankrik", TestMankrikAndOlgra),
            ("WatchPosts", TestWatchPostsAndKargal),
            ("VoljinScoundrel", TestVoljinSwapAndSouthseaScoundrel),
            ("Celestial", TestCelestialAlignmentAndDruid),
            ("HunterMage", TestHunterAndMage),
            ("PaladinSmythe", TestPaladinSmytheAndSecrets),
            ("PriestSerena", TestPriestHealingAndSerena),
            ("Rogue", TestRogueYoinkAmbusherAndPoisons),
            ("Shaman", TestShamanCards),
            ("Warlock", TestWarlockCards),
            ("Warrior", TestWarriorCards),
            ("Naralex", TestArchdruidNaralex),
            ("CloneSnapshot", TestCloneAndSnapshotRoundTrip),
        };
        var failures = new List<string>();
        foreach (var (name, test) in tests)
        {
            try { test(); }
            catch (Exception ex) { failures.Add($"{name}: {ex.Message}\n{ex.StackTrace?.Split('\n').FirstOrDefault()}"); }
        }
        if (failures.Count > 0)
        {
            foreach (var f in failures) Console.WriteLine("FAIL " + f);
            throw new Exception($"{failures.Count} Barrens proof section(s) failed.");
        }
        Console.WriteLine($"PASS wild-barrens ({AllCollectibleIds.Length}/{AllCollectibleIds.Length} collectibles verified)");
    }

    private static Game NewGame(CardClass p1 = CardClass.WARRIOR, CardClass p2 = CardClass.MAGE,
        string deckCard = "CS2_182", int deckSize = 15, int mana = 10)
    {
        var game = new Game(new GameConfig
        {
            StartPlayer = 1,
            Player1HeroClass = p1,
            Player2HeroClass = p2,
            FillDecks = false,
            Shuffle = false,
            History = true,
            Player1Deck = Enumerable.Repeat(Cards.FromId(deckCard), deckSize).ToList(),
            Player2Deck = Enumerable.Repeat(Cards.FromId(deckCard), deckSize).ToList(),
        });
        game.StartGame();
        game.Process(ChooseTask.Mulligan(game.Player1, new List<int>()));
        game.Process(ChooseTask.Mulligan(game.Player2, new List<int>()));
        game.Player1.BaseMana = mana;
        game.Player1.UsedMana = 0;
        game.Player2.BaseMana = mana;
        game.Player2.UsedMana = 0;
        game.DeathProcessingAndAuraUpdate();
        return game;
    }

    private static IPlayable PutInHand(Controller c, string id)
    {
        var e = Entity.FromCard(c, Cards.FromId(id));
        c.HandZone.Add(e);
        return e;
    }

    private static Minion Summon(Controller c, string id)
    {
        var m = (Minion)Entity.FromCard(c, Cards.FromId(id), null, c.BoardZone);
        if (m.Card.Power?.Aura != null) m.Card.Power.Aura.Activate(m);
        if (m.Card.Power?.Trigger != null && m.ActivatedTrigger == null) m.Card.Power.Trigger.Activate(m);
        return m;
    }

    private static void Play(Game g, IPlayable card, IPlayable target = null, int position = 0)
    {
        g.Process(PlayCardTask.Any(card.Controller, card, target, position));
        g.DeathProcessingAndAuraUpdate();
    }

    private static void PickFirstChoice(Game g, Controller c)
    {
        Check(c.Choice != null && c.Choice.Choices.Count > 0, "expected active choice");
        var decision = g.GetPendingDecisions().FirstOrDefault(d => d.ControllerId == c.Id);
        if (decision != null && decision.Kind == SabberStoneCore.Model.Decisions.DecisionKind.SuspendedEffect)
        {
            Check(g.TryAnswer(new SabberStoneCore.Model.Decisions.DecisionAnswer(
                decision.Id, decision.ControllerId, new[] { c.Choice.Choices[0] }), out var err),
                "decision answer failed: " + err);
        }
        else
        {
            Check(g.Process(ChooseTask.Pick(c, c.Choice.Choices[0])), "ChooseTask.Pick failed");
        }
        g.DeathProcessingAndAuraUpdate();
    }

    private static void Check(bool condition, string message) =>
        Core2026Proof.Check(condition, "Barrens: " + message);

    private static void TestAllCollectiblesImplemented()
    {
        Check(AllCollectibleIds.Length == 162, $"expected 162 collectibles, got {AllCollectibleIds.Length}");
        var missing = AllCollectibleIds.Where(id => !Cards.TryFromId(id, out var c) || !c.Implemented).ToArray();
        Check(missing.Length == 0, "unimplemented collectibles: " + string.Join(", ", missing));
    }

    private static void TestFrenzySuite()
    {
        // BAR_020 Razormane Raider
        {
            var g = NewGame();
            var raider = Summon(g.Player1, "BAR_020");
            var enemy = Summon(g.Player2, "CS2_182");
            int hpBefore = enemy.Health + g.Player2.Hero.Health;
            raider.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(enemy.Health + g.Player2.Hero.Health < hpBefore, "BAR_020 attacks random enemy on Frenzy");
            Check(!FrenzyRules.HasUnspent(raider), "BAR_020 Frenzy spent");
        }
        // BAR_021 Gold Road Grunt
        {
            var g = NewGame();
            var grunt = Summon(g.Player1, "BAR_021");
            grunt.TakeDamage(g.Player2.Hero, 3);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.Hero.Armor == 3, "BAR_021 gains Armor equal to damage taken");
        }
        // BAR_022 Peon
        {
            var g = NewGame(p1: CardClass.MAGE);
            var peon = Summon(g.Player1, "BAR_022");
            int handBefore = g.Player1.HandZone.Count;
            peon.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.HandZone.Count == handBefore + 1, "BAR_022 adds class spell to hand");
            Check(g.Player1.HandZone.Last().Card.Type == CardType.SPELL, "BAR_022 added card is spell");
        }
        // BAR_024 Oasis Thrasher
        {
            var g = NewGame();
            var t = Summon(g.Player1, "BAR_024");
            int hp = g.Player2.Hero.Health;
            t.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player2.Hero.Health == hp - 3, "BAR_024 deals 3 to enemy hero");
        }
        // BAR_025 Sunwell Initiate
        {
            var g = NewGame();
            var m = Summon(g.Player1, "BAR_025");
            m.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(m.HasDivineShield, "BAR_025 gains Divine Shield");
        }
        // BAR_031 Sunscale Raptor
        {
            var g = NewGame();
            var r = Summon(g.Player1, "BAR_031");
            int deckBefore = g.Player1.DeckZone.Count;
            r.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.DeckZone.Count == deckBefore + 1, "BAR_031 shuffles raptor into deck");
            var shuffled = g.Player1.DeckZone.FirstOrDefault(p => p.Card.Id == "BAR_031");
            Check(shuffled != null && shuffled[GameTag.ATK] == 3 && shuffled[GameTag.HEALTH] == 4, "BAR_031 shuffled raptor is 3/4");
        }
        // BAR_070 Gruntled Patron
        {
            var g = NewGame();
            var p = Summon(g.Player1, "BAR_070");
            p.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.BoardZone.Count == 2, "BAR_070 summons another Gruntled Patron");
        }
        // BAR_071 Taurajo Brave
        {
            var g = NewGame();
            var b = Summon(g.Player1, "BAR_071");
            Summon(g.Player2, "CS2_182");
            b.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player2.BoardZone.Count == 0, "BAR_071 destroys random enemy minion");
        }
        // BAR_073 Barrens Blacksmith
        {
            var g = NewGame();
            var b = Summon(g.Player1, "BAR_073");
            var ally = Summon(g.Player1, "CS2_182");
            int atk = ally.AttackDamage, hp = ally.Health;
            b.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(ally.AttackDamage == atk + 2 && ally.Health == hp + 2, "BAR_073 buffs other minions +2/+2");
        }
        // BAR_078 Blademaster Samuro
        {
            var g = NewGame();
            var s = Summon(g.Player1, "BAR_078");
            s.AttackDamage = 3;
            var e = Summon(g.Player2, "CS2_182"); // 4/5
            s.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(e.Health == 2, "BAR_078 deals Attack damage to enemy minions");
        }
        // BAR_320 Efficient Octo-bot
        {
            var g = NewGame();
            var h = PutInHand(g.Player1, "CS2_182");
            int cost = h.Cost;
            var o = Summon(g.Player1, "BAR_320");
            o.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(h.Cost == cost - 1, "BAR_320 reduces hand cost by 1");
        }
        // BAR_538 Druid of the Plains
        {
            var g = NewGame();
            var d = Summon(g.Player1, "BAR_538");
            d.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.BoardZone.Any(m => m.Card.Id == "BAR_538t" && m.HasTaunt), "BAR_538 transforms into 6/7 Kodo with Taunt");
        }
        // BAR_840 Whirling Combatant
        {
            var g = NewGame();
            var e = Summon(g.Player2, "CS2_182");
            var w = PutInHand(g.Player1, "BAR_840");
            Play(g, w);
            Check(e.Health == 4, "BAR_840 Battlecry deals 1 to other minions");
            var wm = g.Player1.BoardZone.First(m => m.Card.Id == "BAR_840");
            wm.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(e.Health == 3, "BAR_840 Frenzy deals 1 to other minions");
        }
        // BAR_843 Warsong Envoy
        {
            var g = NewGame();
            var w = Summon(g.Player1, "BAR_843");
            g.Player2.Hero.TakeDamage(g.Player1.Hero, 2);
            w.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(w.AttackDamage == 3, $"BAR_843 gains +1 Atk per damaged char (got {w.AttackDamage})");
        }
        // BAR_896 Stonemaul Anchorman
        {
            var g = NewGame();
            var s = Summon(g.Player1, "BAR_896");
            int hand = g.Player1.HandZone.Count;
            s.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.HandZone.Count == hand + 1, "BAR_896 draws a card on Frenzy");
        }
        // WC_008 Sin'dorei Scentfinder
        {
            var g = NewGame();
            var s = Summon(g.Player1, "WC_008");
            s.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.BoardZone.Count(m => m.Card.Id == "BAR_035t") == 4, "WC_008 summons four 1/1 Hyenas");
        }
        // WC_026 Kresh, Lord of Turtling
        {
            var g = NewGame();
            var k = Summon(g.Player1, "WC_026");
            k.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.Hero.Armor == 8, "WC_026 gains 8 Armor on Frenzy");
            k.Destroy();
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player1.Hero.Weapon?.Card.Id == "WC_026t", "WC_026 equips Turtle Spike on Deathrattle");
        }
        // Silenced/lethal guard
        {
            var g = NewGame();
            var o = Summon(g.Player1, "BAR_024");
            o.Silence();
            int hp = g.Player2.Hero.Health;
            o.TakeDamage(g.Player2.Hero, 1);
            g.DeathProcessingAndAuraUpdate();
            Check(g.Player2.Hero.Health == hp, "Silenced Frenzy does not fire");
        }
    }

    private static void TestSigils()
    {
        var g = NewGame(p1: CardClass.DEMONHUNTER);
        var e = Summon(g.Player2, "CS2_182"); // 4/5
        var sFlame = PutInHand(g.Player1, "BAR_306");
        var sSilence = PutInHand(g.Player1, "BAR_705");
        var sSummon = PutInHand(g.Player1, "WC_003");
        Play(g, sFlame);
        Play(g, sSilence);
        Play(g, sSummon);
        Check(SigilRules.IsActive(sFlame) && SigilRules.IsActive(sSilence) && SigilRules.IsActive(sSummon),
            "All 3 Sigils wait in SecretZone");
        g.Process(EndTurnTask.Any(g.Player1));
        g.Process(EndTurnTask.Any(g.Player2));
        g.DeathProcessingAndAuraUpdate();
        Check(!SigilRules.IsActive(sFlame) && !SigilRules.IsActive(sSilence) && !SigilRules.IsActive(sSummon),
            "All 3 Sigils retired at start of next turn");
        Check(e.Health == 2, "BAR_306 dealt 3 damage to enemy minion");
        Check(g.Player1.BoardZone.Count(m => m.Card.Id == "WC_003t") == 2, "WC_003 summoned two 2/2 Demons");
    }

    private static void TestBrukanNatureSpellDamage()
    {
        var g = NewGame(p1: CardClass.SHAMAN);
        var brukan = Summon(g.Player1, "BAR_048");
        var e = Summon(g.Player2, "CS2_182"); // 4/5
        var chain = PutInHand(g.Player1, "BAR_044"); // Nature spell, 2 base damage
        Play(g, chain, e);
        Check(e.IsDead || e.Health <= 0, "BAR_048 adds +3 Nature Spell Damage to Chain Lightning");

        // Fire/non-Nature spell unaffected
        var g2 = NewGame(p1: CardClass.SHAMAN);
        Summon(g2.Player1, "BAR_048");
        var e2 = Summon(g2.Player2, "CS2_182"); // 4/5
        var pf = PutInHand(g2.Player1, "WC_020"); // Fire spell, 3 base damage
        Play(g2, pf);
        Check(e2.Health == 2, "BAR_048 does NOT boost Fire spells");

        // Silenced Bru'kan stops boosting (at 10 mana BAR_044 upgraded to Rank 3 = 4 dmg)
        var g3 = NewGame(p1: CardClass.SHAMAN);
        var b3 = Summon(g3.Player1, "BAR_048");
        b3.Silence();
        var e3 = Summon(g3.Player2, "CS2_182"); // 4/5
        Play(g3, PutInHand(g3.Player1, "BAR_044"), e3);
        Check(e3.Health == 1, $"Silenced BAR_048 grants no Nature Spell Damage (got {e3.Health})");
    }

    private static void TestKazakusCraftingAndCloneSnapshot()
    {
        var g = NewGame(deckCard: "CS2_120", deckSize: 10); // 2-cost minions, no 4-cost
        var k = PutInHand(g.Player1, "BAR_079");
        Check(PoweredUp.IsMet(k), "BAR_079 glowing when no 4-cost cards in deck");
        Play(g, k);
        // Step 1: pick golem size
        Check(g.Player1.Choice != null && g.Player1.Choice.Choices.Count == 3, "BAR_079 offers 3 Golem sizes");
        PickFirstChoice(g, g.Player1);
        // Step 2: pick keyword herb (test clone mid-choice!)
        var clonedMid = g.CloneExact();
        Check(clonedMid.Player1.Choice != null && clonedMid.Player1.Choice.Choices.Count == 3, "BAR_079 mid-choice survives CloneExact");
        PickFirstChoice(g, g.Player1);
        // Step 3: pick battlecry herb (test snapshot mid-choice!)
        var loadedMid = Game.LoadSnapshot(g.SaveSnapshot());
        Check(loadedMid.Player1.Choice != null && loadedMid.Player1.Choice.Choices.Count == 3, "BAR_079 mid-choice survives snapshot");
        PickFirstChoice(g, g.Player1);

        var golem = g.Player1.HandZone.LastOrDefault(p => p.Card.Id == "BAR_079_m1");
        Check(golem != null && golem.Card.AssetId == 63666,
            $"BAR_079 crafted Lesser Golem in hand (hand=[{string.Join(",", g.Player1.HandZone.Select(x => x.Card.Id))}])");
        Check(golem.Card[GameTag.MODULAR_ENTITY_PART_1] != 0 && golem.Card[GameTag.MODULAR_ENTITY_PART_2] != 0,
            "BAR_079 crafted Golem preserves modular part tags");

        // Deck WITH a 4-cost card does not trigger
        var gBlocked = NewGame(deckCard: "CS2_182", deckSize: 10); // 4-cost Chillwind Yeti
        var kb = PutInHand(gBlocked.Player1, "BAR_079");
        Check(!PoweredUp.IsMet(kb), "BAR_079 not glowing with 4-cost card in deck");
        Play(gBlocked, kb);
        Check(gBlocked.Player1.Choice == null, "BAR_079 does not open choice with 4-cost card in deck");
    }

    private static void TestExcessDamageSpells()
    {
        var g = NewGame(p1: CardClass.HUNTER);
        var m = Summon(g.Player2, "CS2_189"); // 1/1
        int hp = g.Player2.Hero.Health;
        Play(g, PutInHand(g.Player1, "BAR_032"), m); // 6 dmg
        Check(g.Player2.Hero.Health == hp - 5, "BAR_032 deals 5 excess damage to enemy hero");

        var g2 = NewGame(p1: CardClass.WARLOCK);
        var m2 = Summon(g2.Player2, "CS2_189"); // 1/1
        int ownHp = g2.Player1.Hero.Health;
        Play(g2, PutInHand(g2.Player1, "WC_021"), m2); // 6 dmg
        Check(g2.Player1.Hero.Health == ownHp - 5, "WC_021 deals 5 excess damage to own hero");
    }

    private static void TestMankrikAndOlgra()
    {
        var g = NewGame();
        foreach (var card in g.Player1.DeckZone.ToArray())
            Generic.RemoveFromZone(g.Player1, card);
        Play(g, PutInHand(g.Player1, "BAR_721"));
        Check(g.Player1.DeckZone.Count == 1 && g.Player1.DeckZone.TopCard.Card.Id == "BAR_721t",
            "BAR_721 shuffles Olgra into deck");
        int hpBefore = g.Player2.Hero.Health;
        Generic.Draw(g.Player1);
        g.DeathProcessingAndAuraUpdate();
        Check(g.Player1.BoardZone.Any(m => m.Card.Id == "BAR_721t2"), "BAR_721t summons Mankrik, Consumed by Hatred");
        Check(g.Player2.Hero.Health == hpBefore - 3, "BAR_721t2 immediately attacks enemy hero for 3");
    }

    private static void TestWatchPostsAndKargal()
    {
        var g = NewGame();
        Play(g, PutInHand(g.Player1, "BAR_074"));
        Play(g, PutInHand(g.Player1, "BAR_075"));
        Play(g, PutInHand(g.Player1, "BAR_076"));
        var drawn = Generic.Draw(g.Player2);
        Check(drawn.Cost == drawn.Card.Cost + 1, "BAR_074 increases drawn enemy card cost by 1");
        g.Process(EndTurnTask.Any(g.Player1));
        Play(g, PutInHand(g.Player2, "GAME_005")); // Coin (spell)
        Check(g.Player1.BoardZone.First(m => m.Card.Id == "BAR_075").AttackDamage == 5, "BAR_075 buffs friendly minions on enemy spell");
        Play(g, PutInHand(g.Player2, "CS2_120")); // 2/3 minion without target req
        Check(g.Player1.BoardZone.Any(m => m.Card.Id == "BAR_076t"), "BAR_076 summons 2/2 Grunt on enemy minion play");
        g.Process(EndTurnTask.Any(g.Player2));
        g.Player1.UsedMana = 0;
        Play(g, PutInHand(g.Player1, "BAR_077"));
        Check(g.Player1.BoardZone.Count(m => m.Card.Id == "BAR_077t") >= 2, "BAR_077 summons Lookouts for Watch Posts summoned");
    }

    private static void TestVoljinSwapAndSouthseaScoundrel()
    {
        var g = NewGame();
        var target = Summon(g.Player2, "CS2_182");
        PutInHand(g.Player2, "CS2_120");
        int p2HandBefore = g.Player2.HandZone.Count;
        Play(g, PutInHand(g.Player1, "BAR_080"), target);
        Check(g.Player2.BoardZone.Count == 1 && !g.Player2.BoardZone.Any(m => m.Id == target.Id),
            $"BAR_080 swaps hand minion onto board (p2Board=[{string.Join(",", g.Player2.BoardZone.Select(m => m.Id))}], target={target.Id})");
        Check(g.Player2.HandZone.Count == p2HandBefore && g.Player2.HandZone.Any(p => p.Id == target.Id),
            "BAR_080 returns board minion to hand");

        var g2 = NewGame();
        int p1Hand = g2.Player1.HandZone.Count, p2Hand = g2.Player2.HandZone.Count;
        Play(g2, PutInHand(g2.Player1, "BAR_081"));
        PickFirstChoice(g2, g2.Player1);
        Check(g2.Player1.HandZone.Count == p1Hand + 1 && g2.Player2.HandZone.Count == p2Hand + 1,
            "BAR_081 gives copy to you and opponent draws theirs");
    }

    private static void TestCelestialAlignmentAndDruid()
    {
        var g = NewGame(p1: CardClass.DRUID);
        var h = PutInHand(g.Player1, "CS2_182"); // 4-cost
        Play(g, PutInHand(g.Player1, "BAR_539"));
        Check(g.Player1.BaseMana == 0 && h.Cost == 1, "BAR_539 sets mana to 0 and hand cost to 1");
    }

    private static void TestHunterAndMage()
    {
        var g = NewGame(p1: CardClass.MAGE);
        Play(g, PutInHand(g.Player1, "BAR_546")); // Wildfire
        Check(g.Player1.Hero.HeroPowerDamage == 1, "BAR_546 boosts Hero Power damage by 1");
        var e = Summon(g.Player2, "CS2_182");
        int hp = g.Player2.Hero.Health;
        Play(g, PutInHand(g.Player1, "BAR_544")); // Reckless Apprentice
        Check(g.Player2.Hero.Health < hp && e.Health < 5, "BAR_544 fires Hero Power at all enemies");

        g.Player1.UsedMana = 0;
        g.Player1.NumHeroPowerDamageThisGame = 10;
        int hp2 = g.Player2.Hero.Health;
        Play(g, PutInHand(g.Player1, "BAR_547")); // Mordresh
        Check(g.Player2.Hero.Health == hp2 - 10, "BAR_547 deals 10 to all enemies when ready");

        var g2 = NewGame(p1: CardClass.MAGE);
        var f1 = Summon(g2.Player2, "CS2_182");
        var f2 = Summon(g2.Player2, "CS2_182");
        f2.IsFrozen = true;
        Play(g2, PutInHand(g2.Player1, "BAR_748"));
        Check(f1.IsFrozen && f2.Health == 1, "BAR_748 freezes unfrozen and deals 4 to already Frozen");
        Play(g2, PutInHand(g2.Player1, "WC_041"));
        Check(g2.Player2.BoardZone.Count == 0, "WC_041 destroys all Frozen minions");
    }

    private static void TestPaladinSmytheAndSecrets()
    {
        var g = NewGame(p1: CardClass.PALADIN);
        var sec = (Spell)Entity.FromCard(g.Player1, Cards.FromId("BAR_550"));
        g.Player1.SecretZone.Add(sec);
        Play(g, PutInHand(g.Player1, "BAR_879"));
        Check(g.Player1.SecretZone.Count == 0, "BAR_879 consumes secret");
        var soldier = g.Player1.BoardZone.FirstOrDefault(m => m.Card.Id == "BAR_879t");
        Check(soldier != null, "BAR_879 summons 3/3 Northwatch Soldier");
        soldier.Destroy();
        g.DeathProcessingAndAuraUpdate();
        Check(g.Player1.SecretZone.Any(s => s.Card.Id == "BAR_550"), "BAR_879 soldier restores Secret on death");
    }

    private static void TestPriestHealingAndSerena()
    {
        var g = NewGame(p1: CardClass.PRIEST);
        g.Player1.Hero.TakeDamage(g.Player2.Hero, 6);
        Play(g, PutInHand(g.Player1, "BAR_309")); // Desperate Prayer heals 5
        var e = Summon(g.Player2, "CS2_182"); // 4/5
        Play(g, PutInHand(g.Player1, "BAR_735")); // Xyrella deals 5 to all enemy minions
        Check(g.Player2.BoardZone.Count == 0, "BAR_735 deals restored amount to all enemy minions");

        var g2 = NewGame(p1: CardClass.PRIEST);
        var big = Summon(g2.Player2, "CS2_182"); // 4/5
        Play(g2, PutInHand(g2.Player1, "BAR_315"), big);
        var serena = g2.Player1.BoardZone.First(m => m.Card.Id == "BAR_315");
        Check(serena.AttackDamage > big.AttackDamage && serena.Health > big.Health, "BAR_315 steals stats until higher");
    }

    private static void TestRogueYoinkAmbusherAndPoisons()
    {
        var g = NewGame(p1: CardClass.ROGUE);
        var origHp = g.Player1.Hero.HeroPower.Card.Id;
        Play(g, PutInHand(g.Player1, "BAR_323"));
        PickFirstChoice(g, g.Player1);
        Check(g.Player1.Hero.HeroPower.Card.Id != origHp,
            $"BAR_323 swaps to discovered Hero Power (orig={origHp}, now={g.Player1.Hero.HeroPower.Card.Id})");
        Check(g.Player1.Hero.HeroPower.Cost == 0, "BAR_323 sets discovered Hero Power cost to 0");

        var g2 = NewGame(p1: CardClass.ROGUE);
        Play(g2, PutInHand(g2.Player1, "BAR_322"));
        var weapon = g2.Player1.Hero.Weapon;
        Play(g2, PutInHand(g2.Player1, "BAR_321")); // Paralytic Poison
        Check(weapon.Durability == 3 && weapon.AttackDamage == 3,
            $"BAR_322 gains +1 Durability and BAR_321 gives +1 Atk (dur={weapon.Durability}, atk={weapon.AttackDamage})");

        // Oil Rig Ambusher (drawn this turn deals 4)
        var g3 = NewGame(p1: CardClass.ROGUE, deckCard: "BAR_316", deckSize: 5);
        var drawn = Generic.Draw(g3.Player1);
        int hp = g3.Player2.Hero.Health;
        Play(g3, drawn, g3.Player2.Hero);
        Check(g3.Player2.Hero.Health == hp - 4, "BAR_316 deals 4 when entered hand this turn");
    }

    private static void TestShamanCards()
    {
        var g = NewGame(p1: CardClass.SHAMAN);
        var chieftain = PutInHand(g.Player1, "BAR_040");
        Check(PoweredAim.Dropped(chieftain), "BAR_040 drops target without another Murloc");
        Summon(g.Player1, "BAR_751"); // Murloc
        Check(!PoweredAim.Dropped(chieftain), "BAR_040 aims with another Murloc");
        int hp = g.Player2.Hero.Health;
        Play(g, chieftain, g.Player2.Hero);
        Check(g.Player2.Hero.Health == hp - 2, "BAR_040 deals 2 damage with another Murloc");
    }

    private static void TestWarlockCards()
    {
        var g = NewGame(p1: CardClass.WARLOCK, deckSize: 10);
        int p1Deck = g.Player1.DeckZone.Count, p2Deck = g.Player2.DeckZone.Count;
        Play(g, PutInHand(g.Player1, "BAR_913")); // Altar of Fire
        Check(g.Player1.DeckZone.Count == p1Deck - 3 && g.Player2.DeckZone.Count == p2Deck - 3, "BAR_913 destroys top 3 of each deck");

        var g2 = NewGame(p1: CardClass.WARLOCK, deckSize: 0);
        Play(g2, PutInHand(g2.Player1, "BAR_919")); // Neeru Fireblade
        Check(g2.Player1.BoardZone.Any(m => m.Card.Id == "BAR_919t"), "BAR_919 opens portal on empty deck");
        g2.Process(EndTurnTask.Any(g2.Player1));
        Check(g2.Player1.BoardZone.Count == 7, "BAR_919t fills board with 3/2 Imps at end of turn");

        var g3 = NewGame(p1: CardClass.WARLOCK);
        Summon(g3.Player1, "WC_023"); // Stealer of Souls
        g3.Process(EndTurnTask.Any(g3.Player1));
        g3.Process(EndTurnTask.Any(g3.Player2));
        g3.DeathProcessingAndAuraUpdate();
        var drawn = g3.Player1.HandZone.Last();
        Check(drawn.AppliedEnchantments?.Any(e => e.Card.Id == "WC_023e") == true,
            "WC_023 marks first drawn card to cost Health");
    }

    private static void TestWarriorCards()
    {
        var g = NewGame(p1: CardClass.WARRIOR);
        Summon(g.Player2, "CS2_189"); // 1/1
        Summon(g.Player2, "CS2_189"); // 1/1
        Play(g, PutInHand(g.Player1, "BAR_845")); // Rancor
        Check(g.Player1.Hero.Armor == 4, "BAR_845 grants 2 Armor per killed minion");

        var g2 = NewGame(p1: CardClass.WARRIOR);
        var dead = Summon(g2.Player1, "BAR_024"); // Frenzy minion
        dead.Destroy();
        g2.DeathProcessingAndAuraUpdate();
        Play(g2, PutInHand(g2.Player1, "BAR_334")); // Overlord Saurfang
        Check(g2.Player1.BoardZone.Any(m => m.Card.Id == "BAR_024"), "BAR_334 resurrects friendly Frenzy minion");
    }

    private static void TestArchdruidNaralex()
    {
        var g = NewGame(p1: CardClass.DRUID);
        Play(g, PutInHand(g.Player1, "WC_035"));
        var naralex = g.Player1.BoardZone.First(m => m.Card.Id == "WC_035");
        Check(naralex.IsDormant, "WC_035 starts Dormant");
        int hand = g.Player1.HandZone.Count;
        g.Process(EndTurnTask.Any(g.Player1));
        Check(g.Player1.HandZone.Count >= hand + 1, "WC_035 adds Dream card at end of turn while Dormant");
    }

    private static void TestCloneAndSnapshotRoundTrip()
    {
        var g = NewGame(p1: CardClass.WARRIOR);
        Play(g, PutInHand(g.Player1, "BAR_020"));
        Play(g, PutInHand(g.Player1, "BAR_074"));
        g.Player1.UsedMana = 0;
        Play(g, PutInHand(g.Player1, "BAR_048"));
        var s = g.Player1.BoardZone.First(m => m.Card.Id == "BAR_020");
        var clone = g.CloneExact();
        Check(FrenzyRules.HasUnspent((Minion)clone.IdEntityDic[s.Id]), "Clone preserves BAR_020 Frenzy");
        var loaded = Game.LoadSnapshot(g.SaveSnapshot());
        Check(FrenzyRules.HasUnspent((Minion)loaded.IdEntityDic[s.Id]), "Snapshot preserves BAR_020 Frenzy");
    }
}
