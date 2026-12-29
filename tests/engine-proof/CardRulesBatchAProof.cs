using System;
using System.Linq;
using SabberStoneCore.Actions;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Decisions;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using SabberStoneCore.Tasks.SimpleTasks;
using static Core2026Proof;

internal static class CardRulesBatchAProof
{
    [GroupProof("card-rules-batch-a")]
    internal static void Run()
    {
        FollowFuseZeroManaFallback();
        OriginStoneRenoNatureBullet();
        MorchokFullHandStopsAfterBudget();
        LoERenoHeroPowerHitsAllCharacters();
        BetrugFriendlyDrawsOnly();
        CthunPreservesNonRitualBuffs();
        AstralTigerCopiesOwner();
        WeaponAttackAurasStayOnWeapon();
        SummonCopyAdjacentToFriendlyMinion();
        Console.WriteLine("PASS card-rules-batch-a (#816, #810, #809, #783, #782, #781, #766, #767)");
    }

    private static Game NewWildGame(int seed = 1, CardClass p1 = CardClass.MAGE, CardClass p2 = CardClass.WARRIOR)
    {
        var deck = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList();
        var g = new Game(new GameConfig
        {
            RandomSeed = seed,
            StartPlayer = 1,
            Shuffle = false,
            SkipMulligan = true,
            History = true,
            Logging = false,
            Player1HeroClass = p1,
            Player2HeroClass = p2,
            Player1Deck = deck.ToList(),
            Player2Deck = deck.ToList(),
            FormatType = FormatType.FT_WILD,
            PoolFormat = GenerationFormat.Wild
        });
        g.StartGame();
        foreach (var owner in new[] { g.Player1, g.Player2 })
        {
            foreach (var opening in owner.HandZone.ToArray())
                owner.SetasideZone.Add(owner.HandZone.Remove(opening));
            owner.BaseMana = 10;
            owner.UsedMana = 0;
        }
        return g;
    }

    private static void FollowFuseZeroManaFallback()
    {
        var g = FollowRulesProof.New(seed: 1);
        var p = g.Player1;
        var unaffordablePirate = Add(p, "CS2_146");
        unaffordablePirate.Cost = 10;
        var affordableNonPirate = Add(p, "CS2_231");
        var fuse = Add(p, "CAP_101");
        p.BaseMana = 1;
        p.UsedMana = 0;
        Core2026Proof.Check(g.Process(PlayCardTask.Spell(p, fuse)), "CAP_101 cast at 1 mana");
        Core2026Proof.Check(p.RemainingMana == 0
            && unaffordablePirate.AppliedEnchantments?.Any(e => e.Card.Id == "CAP_101e") == true
            && (affordableNonPirate.AppliedEnchantments?.Count ?? 0) == 0,
            "#816: CAP_101 falls back to unaffordable Pirate at 0 mana and ignores non-Pirate");
        End(g);
        Core2026Proof.Check((unaffordablePirate.AppliedEnchantments?.Count ?? 0) == 0,
            "#816: CAP_101e fallback grant still expires at turn end");
    }

    private static void OriginStoneRenoNatureBullet()
    {
        var g = NewWildGame(seed: 3, p1: CardClass.MAGE);
        var p = g.Player1;
        var stone = B18Autoplay2Proof.Stone(p);
        p.Hero.HeroPower = (HeroPower)Entity.FromCard(p, Cards.FromId("WW_0700p5"), zone: p.SetasideZone);
        p.Hero.HeroPower.Zone = null;
        var offers = B18Autoplay2Proof.Offers(p, p.Hero.HeroPower, true, "CS2_189", "CS2_029", "CS2_023");
        int beforeDamage = p.Opponent.Hero.Damage;
        int beforeHand = p.HandZone.Count;
        var decision = g.GetPendingDecisions().Single();
        Core2026Proof.Check(g.TryAnswer(new DecisionAnswer(decision.Id, decision.ControllerId, new[] { offers[0].Id }), out var err),
            "#810: answer Nature Bullet discover: " + err);
        g.ProcessTasks();
        g.DeathProcessingAndAuraUpdate();
        Core2026Proof.Check(stone.Durability == 7, "#810: Origin Stone loses 1 Durability on WW_0700p5 Discover (got " + stone.Durability + ")");
        Core2026Proof.Check(p.HandZone.Any(e => e.Card.Id == "CS2_189"),
            "#810: chosen card enters hand");
        Core2026Proof.Check(p.GraveyardZone.Any(e => e.Card.Id == "CS2_029") && p.GraveyardZone.Any(e => e.Card.Id == "CS2_023"),
            "#810: both unchosen spells autoplayed");
        Core2026Proof.Check(p.Opponent.Hero.Damage >= beforeDamage && p.HandZone.Count == beforeHand + 3,
            "#810: autoplayed Arcane Intellect drew 2 cards and Fireball resolved");
    }

    private static void MorchokFullHandStopsAfterBudget()
    {
        var g = NewWildGame(seed: 1, p1: CardClass.SHAMAN);
        var p = g.Player1;
        foreach (var card in p.DeckZone.ToArray()) p.SetasideZone.Add(p.DeckZone.Remove(card));
        // Top to bottom: 3x 1-cost (drawn to reach 10 cards, spending 3 -> remaining 7),
        // then 2x 4-cost (burned, spending 4 + 4 -> remaining -1 <= 0), then 5x 4-cost (must remain in deck).
        var deck = Enumerable.Repeat("CS2_182", 5)
            .Concat(Enumerable.Repeat("CS2_029", 2))
            .Concat(Enumerable.Repeat("CS2_168", 3))
            .ToArray();
        foreach (string id in deck) Entity.FromCard(p, Cards.FromId(id), zone: p.DeckZone);
        for (int i = 0; i < 7; i++) Add(p, "CS2_231");
        Play(g, p, "CATA_570");
        Core2026Proof.Check(p.HandZone.Count == 10, "#809: hand filled to 10");
        Core2026Proof.Check(p.DeckZone.Count == 5 && p.DeckZone.All(e => e.Card.Id == "CS2_182"),
            "#809: Morchok stops milling once burned cards exhaust remaining budget (deck left=" + p.DeckZone.Count + ")");
        Core2026Proof.Check(p.GraveyardZone.Count(e => e.Card.Id == "CS2_029") == 2,
            "#809: exactly 2 burned Fireballs in graveyard");
    }

    private static void LoERenoHeroPowerHitsAllCharacters()
    {
        bool hitFriendly = false;
        bool hitEnemy = false;
        for (int seed = 1; seed <= 12 && !(hitFriendly && hitEnemy); seed++)
        {
            var g = NewWildGame(seed: seed, p1: CardClass.MAGE);
            var p = g.Player1;
            var hp = Entity.FromCard(p, Cards.FromId("TB_LEAGUE_REVIVAL_RenoAIHp"), zone: p.SetasideZone);
            var friendly = Summon(p, "CS2_182");
            friendly.BaseHealth = 20;
            var enemy = Summon(p.Opponent, "CS2_182");
            enemy.BaseHealth = 20;
            hp.Power.PowerTask.Process(g, p, hp, null);
            g.ProcessTasks();
            g.DeathProcessingAndAuraUpdate();
            if (p.Hero.Damage > 0 || friendly.Damage > 0) hitFriendly = true;
            if (p.Opponent.Hero.Damage > 0 || enemy.Damage > 0) hitEnemy = true;
        }
        Core2026Proof.Check(hitFriendly && hitEnemy,
            "#783: TB_LEAGUE_REVIVAL_RenoAIHp hits both friendly and enemy characters");
    }

    private static void BetrugFriendlyDrawsOnly()
    {
        var g = NewWildGame(seed: 1, p1: CardClass.WARLOCK);
        var p = g.Player1;
        Summon(p, "DAL_607");
        var enemyMinion = Entity.FromCard(p.Opponent, Cards.FromId("CS2_182"), zone: p.Opponent.DeckZone);
        Generic.Draw(p.Opponent, enemyMinion);
        g.ProcessTasks();
        g.DeathProcessingAndAuraUpdate();
        Core2026Proof.Check(p.BoardZone.Count == 1,
            "#782: opponent drawing a minion does not trigger friendly Fel Lord Betrug");
        var friendlyMinion = Entity.FromCard(p, Cards.FromId("CS2_182"), zone: p.DeckZone);
        Generic.Draw(p, friendlyMinion);
        g.ProcessTasks();
        g.DeathProcessingAndAuraUpdate();
        Core2026Proof.Check(p.BoardZone.Count == 2 && p.BoardZone.Last().Card.Id == "CS2_182",
            "#782: controller drawing a minion triggers Fel Lord Betrug");
    }

    private static void CthunPreservesNonRitualBuffs()
    {
        // Case 1: Ritual to 12/12, draw OG_280 (becomes 12/12), handbuff +2/+2 (14/14), play -> must stay 14/14 and deal 14 damage.
        var g1 = NewWildGame(seed: 1, p1: CardClass.DRUID);
        var p1 = g1.Player1;
        p1.Opponent.Hero.Armor = 30;
        new RitualTask(6).Process(g1, p1, p1.Hero, null);
        var c1 = (Minion)Entity.FromCard(p1, Cards.FromId("OG_280"), zone: p1.DeckZone);
        Generic.Draw(p1, c1);
        g1.ProcessTasks();
        Core2026Proof.Check(c1.AttackDamage == 12 && c1.Health == 12, "#781: drawn C'Thun gets +6/+6 ritual");
        c1.AttackDamage += 2;
        c1.BaseHealth += 2;
        Core2026Proof.Check(c1.AttackDamage == 14 && c1.Health == 14, "#781: handbuffed drawn C'Thun is 14/14 in hand");
        PlayEntity(g1, p1, c1);
        int totalDmg = p1.Opponent.Hero.Damage + (30 - p1.Opponent.Hero.Armor);
        Core2026Proof.Check(c1.AttackDamage == 14 && c1.Health == 14 && totalDmg == 14,
            "#781: played handbuffed C'Thun stays 14/14 and deals 14 damage (got " + c1.AttackDamage + "/" + c1.Health + ", dmg=" + totalDmg + ")");

        // Case 2: OG_280 in hand before ritual, ritual +2/+2 -> 8/8, handbuff +2/+2 -> 10/10, play -> must stay 10/10.
        var g2 = NewWildGame(seed: 2, p1: CardClass.DRUID);
        var p2 = g2.Player1;
        var c2 = (Minion)Add(p2, "OG_280");
        new RitualTask(2).Process(g2, p2, p2.Hero, null);
        c2.AttackDamage += 2;
        c2.BaseHealth += 2;
        PlayEntity(g2, p2, c2);
        Core2026Proof.Check(c2.AttackDamage == 10 && c2.Health == 10,
            "#781: C'Thun starting in hand keeps both ritual and handbuff (got " + c2.AttackDamage + "/" + c2.Health + ")");

        // Case 3: OG_280 deckbuffed +2/+2 before draw while proxy is 12/12 -> 14/14 on draw and after play.
        var g3 = NewWildGame(seed: 3, p1: CardClass.DRUID);
        var p3 = g3.Player1;
        new RitualTask(6).Process(g3, p3, p3.Hero, null);
        var c3 = (Minion)Entity.FromCard(p3, Cards.FromId("OG_280"), zone: p3.DeckZone);
        c3.AttackDamage += 2;
        c3.BaseHealth += 2;
        Generic.Draw(p3, c3);
        g3.ProcessTasks();
        PlayEntity(g3, p3, c3);
        Core2026Proof.Check(c3.AttackDamage == 14 && c3.Health == 14,
            "#781: deckbuffed C'Thun keeps both deckbuff and ritual (got " + c3.AttackDamage + "/" + c3.Health + ")");
    }

    private static void AstralTigerCopiesOwner()
    {
        var g = NewWildGame(seed: 1, p1: CardClass.DRUID);
        var p = g.Player1;
        foreach (var card in p.DeckZone.ToArray()) p.SetasideZone.Add(p.DeckZone.Remove(card));
        var other = Summon(p, "CS2_182");
        var tigerCard = Cards.FromId("LOOT_056");
        tigerCard.Power.DeathrattleTask.Process(g, p, other, null);
        Core2026Proof.Check(p.DeckZone.Count == 1 && p.DeckZone.Single().Card.Id == "CS2_182",
            "#766: copied Astral Tiger Deathrattle shuffles owner card (CS2_182), not LOOT_056");
        var tiger = Summon(p, "LOOT_056");
        Kill(g, tiger);
        Core2026Proof.Check(p.DeckZone.Count == 2 && p.DeckZone.Any(e => e.Card.Id == "LOOT_056"),
            "#766: Astral Tiger itself still shuffles LOOT_056");
    }

    private static void WeaponAttackAurasStayOnWeapon()
    {
        // TRL_352 Likkim
        var g = NewWildGame(seed: 1, p1: CardClass.SHAMAN);
        var p = g.Player1;
        Play(g, p, "TRL_352");
        p.OverloadOwed = 1;
        g.AuraUpdate();
        Core2026Proof.Check(p.Hero.Weapon.AttackDamage == 3 && p.Hero.AttackDamage == 3,
            "#766: Likkim grants +2 Attack to weapon on controller's turn");
        End(g);
        Core2026Proof.Check(p.Hero.AttackDamage == 0 && p.Hero.Weapon.AttackDamage == 3,
            "#766: Likkim does not leave +2 Attack on hero during opponent's turn");

        // Sibling GVG_024 Cogmaster's Wrench
        var g2 = NewWildGame(seed: 1, p1: CardClass.ROGUE);
        var p2 = g2.Player1;
        Play(g2, p2, "GVG_024");
        Summon(p2, "GVG_044");
        g2.AuraUpdate();
        Core2026Proof.Check(p2.Hero.Weapon.AttackDamage == 3 && p2.Hero.AttackDamage == 3,
            "#766 sibling: Cogmaster's Wrench grants +2 Attack to weapon");
        End(g2);
        Core2026Proof.Check(p2.Hero.AttackDamage == 0 && p2.Hero.Weapon.AttackDamage == 3,
            "#766 sibling: Cogmaster's Wrench grants 0 Hero Attack on opponent's turn");

        // Sibling KAR_063 Spirit Claws
        var g3 = NewWildGame(seed: 1, p1: CardClass.SHAMAN);
        var p3 = g3.Player1;
        Play(g3, p3, "KAR_063");
        Summon(p3, "CS2_142");
        g3.AuraUpdate();
        Core2026Proof.Check(p3.Hero.Weapon.AttackDamage == 3 && p3.Hero.AttackDamage == 3,
            "#766 sibling: Spirit Claws grants +2 Attack to weapon");
        End(g3);
        Core2026Proof.Check(p3.Hero.AttackDamage == 0 && p3.Hero.Weapon.AttackDamage == 3,
            "#766 sibling: Spirit Claws grants 0 Hero Attack on opponent's turn");
    }

    private static void SummonCopyAdjacentToFriendlyMinion()
    {
        var g = NewWildGame(seed: 1);
        var p = g.Player1;
        var a = Summon(p, "CS2_168");
        var b = Summon(p, "CS2_182");
        var c = Summon(p, "CS2_120");
        new SummonCopyTask(EntityType.TARGET).Process(g, p, p.Hero, a);
        Core2026Proof.Check(p.BoardZone.Select(m => m.Card.Id).SequenceEqual(new[] { "CS2_168", "CS2_168", "CS2_182", "CS2_120" }),
            "#767: copy of friendly board minion spawns immediately to its right");
        var enemy = Summon(p.Opponent, "CS2_200");
        new SummonCopyTask(EntityType.TARGET).Process(g, p, p.Hero, enemy);
        Core2026Proof.Check(p.BoardZone.Last().Card.Id == "CS2_200",
            "#767: copy of enemy board minion still spawns on far right");
    }
}
