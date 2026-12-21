using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>
/// Cooking the queue once a stove's dishes are cleared out: the first queued dish the fresh food covers goes into the
/// idle stove's pot and the stove is started; a dish short of food waits while the next one cooks.
/// </summary>
public class QueueCookTests
{
    private const long Kitchen = 800;
    private const long Porch = 801;

    private static FakeGame Stocked() => new()
    {
        IsStoveOpen = false,
        Stock = { S(1, Rice, hours: 30), S(2, Pork, hours: 40, owner: Chest) },
    };

    private static IReadOnlyList<QueueTurn> Run(FakeGame game, CookQueue queue) =>
        QueueCook.Run(game, game.IdleStoves(), queue, isSpoilingFirst: true, isChinese: false);

    private static List<long> InPot(FakeGame game, long stoveId) => game.IdlePots[stoveId].Select(stack => stack.InstanceId).OrderBy(id => id).ToList();

    [Fact]
    public void An_idle_empty_stove_gets_the_first_queued_dish_and_is_started()
    {
        var game = Stocked();

        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice).Add(Kitchen, StirFry)));
        var started = Assert.Single(game.Started);

        Assert.Equal(QueueStep.Started, turn.Step);
        Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
        Assert.Equal("Started Pork Rice from the queue on Kitchen Stove.", turn.Message);
        Assert.Equal(new long[] { 1, 2 }, InPot(game, Kitchen));
        Assert.Equal(Kitchen, started.StoveId);
        Assert.Equal(new[] { PorkRice }, started.RecipeIds);
    }

    [Fact]
    public void A_dish_short_of_food_waits_while_the_next_one_cooks()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Wheat), S(2, Pork) } };

        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice).Add(Kitchen, StirFry)));

        Assert.Equal(new[] { StirFry }, turn.RecipeIds);
        Assert.Equal(new long[] { 1, 2 }, InPot(game, Kitchen));
    }

    [Fact]
    public void A_dish_not_yet_learned_or_one_the_stove_cannot_cook_is_passed_over()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Rice), S(2, Pork, count: 3), S(3, Wheat), S(4, Pork) } };

        game.AddIdle(Kitchen, "Kitchen Stove", allowed: new[] { StirFry, FancyStirFry, Feast });

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, Feast).Add(Kitchen, PorkRice).Add(Kitchen, StirFry)));

        Assert.Equal(new[] { StirFry }, turn.RecipeIds);
    }

    [Fact]
    public void A_tag_dish_is_started_with_every_tier_of_its_food_types_so_the_game_finds_the_one_the_pot_makes()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Wheat), S(2, Pork) } };

        game.AddIdle(Kitchen, "Kitchen Stove");
        Run(game, CookQueue.Empty.Add(Kitchen, StirFry));

        Assert.Equal(new[] { StirFry, FancyStirFry }, Assert.Single(game.Started).RecipeIds);
    }

    [Fact]
    public void A_stove_with_no_fuel_or_power_waits_and_keeps_its_food_out()
    {
        var game = Stocked();

        game.AddIdle(Kitchen, "Kitchen Stove", hasHeat: false);

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice)));

        Assert.Equal(QueueStep.Waiting, turn.Step);
        Assert.Empty(turn.RecipeIds);
        Assert.Equal("Kitchen Stove has dishes queued but no fuel or power.", turn.Message);
        Assert.Empty(game.IdlePots[Kitchen]);
        Assert.Empty(game.Started);
    }

    [Fact]
    public void With_no_queued_dish_covered_the_stove_waits()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Rice) } };

        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice)));

        Assert.Equal(QueueStep.Waiting, turn.Step);
        Assert.Equal("Kitchen Stove has dishes queued but not enough fresh food for any of them.", turn.Message);
        Assert.Empty(game.Started);
    }

    [Fact]
    public void The_stove_whose_screen_is_open_is_filled_and_left_for_the_page_to_start()
    {
        var game = Stocked();

        game.AddIdle(Kitchen, "Kitchen Stove", isOpen: true);

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice)));

        Assert.Equal(QueueStep.Loaded, turn.Step);
        Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
        Assert.Equal(new long[] { 1, 2 }, InPot(game, Kitchen));
        Assert.Empty(game.Started);
    }

    [Fact]
    public void A_start_the_game_refuses_is_told_and_the_dish_still_leaves_the_queue()
    {
        var game = Stocked();

        game.RefusesStart = true;
        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice)));

        Assert.Equal(QueueStep.NotStarted, turn.Step);
        Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
    }

    [Fact]
    public void Food_one_stove_used_is_not_planned_again_for_the_next()
    {
        var game = Stocked();

        game.AddIdle(Kitchen, "Kitchen Stove");
        game.AddIdle(Porch, "Porch Stove");

        var turns = Run(game, CookQueue.Empty.Add(Kitchen, PorkRice).Add(Porch, PorkRice));

        Assert.Equal(new[] { QueueStep.Started, QueueStep.Waiting }, turns.Select(turn => turn.Step));
        Assert.Empty(game.IdlePots[Porch]);
    }

    [Fact]
    public void A_stove_with_nothing_queued_is_left_alone()
    {
        var game = Stocked();

        game.AddIdle(Kitchen, "Kitchen Stove");
        game.AddIdle(Porch, "Porch Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Porch, PorkRice)));

        Assert.Equal(Porch, turn.StoveId);
        Assert.Empty(game.IdlePots[Kitchen]);
    }

    [Fact]
    public void A_stove_never_cooks_food_set_aside_for_another_stove_queue()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Rice), S(2, Pork), S(3, Wheat) } };

        game.AddIdle(Porch, "Porch Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice).Add(Porch, StirFry)));

        Assert.Equal(QueueStep.Waiting, turn.Step);
        Assert.Empty(game.IdlePots[Porch]);
        Assert.Contains(game.Stock, stack => stack.InstanceId == 2);
    }

    [Fact]
    public void A_stove_cooks_with_the_food_set_aside_for_its_own_dish()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Rice, hours: 10), S(2, Rice, hours: 50), S(3, Pork), S(4, Pork) } };

        game.AddIdle(Porch, "Porch Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice).Add(Porch, PorkRice)));

        Assert.Equal(QueueStep.Started, turn.Step);
        Assert.Equal(new long[] { 2, 4 }, InPot(game, Porch));
        Assert.Contains(game.Stock, stack => stack.InstanceId == 1);
    }

    private static FakeGame ThreePorkRice() => new()
    {
        IsStoveOpen = false,
        Level = Core.Kitchen.ShippedMultiPotLevel,
        Stock = { S(1, Rice), S(2, Pork), S(3, Rice), S(4, Pork), S(5, Rice), S(6, Pork) },
    };

    private static CookQueue PorkRiceTimes(int times)
    {
        var queue = CookQueue.Empty;

        for (var i = 0; i < times; i++) queue = queue.Add(Kitchen, PorkRice);

        return queue;
    }

    // Three Watermelons in a juicer make three Watermelon Juices: one pot cooks every queued dish its slots hold.
    [Fact]
    public void At_the_multi_pot_level_one_pot_cooks_every_queued_dish_that_fits()
    {
        var game = ThreePorkRice();

        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, PorkRiceTimes(3)));

        Assert.Equal(QueueStep.Started, turn.Step);
        Assert.Equal(new[] { PorkRice, PorkRice, PorkRice }, turn.RecipeIds);
        Assert.Equal("Started Pork Rice x3 from the queue on Kitchen Stove.", turn.Message);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, InPot(game, Kitchen));
        Assert.Equal(new[] { PorkRice, PorkRice, PorkRice }, Assert.Single(game.Started).RecipeIds);
    }

    [Fact]
    public void A_queued_dish_whose_food_no_longer_fits_the_pot_waits_for_the_next_one()
    {
        var game = ThreePorkRice();

        game.AddIdle(Kitchen, "Kitchen Stove", maxFood: 5);

        var turn = Assert.Single(Run(game, PorkRiceTimes(3)));

        Assert.Equal(new[] { PorkRice, PorkRice }, turn.RecipeIds);
        Assert.Equal(4, game.IdlePots[Kitchen].Count);
    }

    [Fact]
    public void Below_the_multi_pot_level_the_pot_cooks_one_dish()
    {
        var game = ThreePorkRice();

        game.Level = Core.Kitchen.ShippedMultiPotLevel - 1;
        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, PorkRiceTimes(3)));

        Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
        Assert.Equal(2, game.IdlePots[Kitchen].Count);
    }

    // The game matches the ids in order and each match uses up its food, so each dish's ids go in turn.
    [Fact]
    public void Different_dishes_share_the_pot_and_start_with_each_one_ids_in_queue_order()
    {
        var game = new FakeGame { IsStoveOpen = false, Level = Core.Kitchen.ShippedMultiPotLevel, Stock = { S(1, Rice), S(2, Pork), S(3, Wheat), S(4, Pork) } };

        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, PorkRice).Add(Kitchen, StirFry)));

        Assert.Equal(new[] { PorkRice, StirFry }, turn.RecipeIds);
        Assert.Equal("Started Pork Rice, Stir Fry from the queue on Kitchen Stove.", turn.Message);
        Assert.Equal(new[] { PorkRice, StirFry, FancyStirFry }, Assert.Single(game.Started).RecipeIds);
    }

    // Stir Fry takes the first grain and meat it finds, which could be Pork Rice's own Rice; started first, Pork Rice
    // would find its food gone and the game would drop it.
    [Fact]
    public void An_exact_dish_is_started_before_a_food_type_dish_queued_ahead_of_it()
    {
        // The Wheat spoils first, so Stir Fry is planned with it and the Rice is left for Pork Rice.
        var game = new FakeGame { IsStoveOpen = false, Level = Core.Kitchen.ShippedMultiPotLevel, Stock = { S(1, Rice, hours: 90), S(2, Pork, hours: 40), S(3, Wheat, hours: 10), S(4, Pork, hours: 40) } };

        game.AddIdle(Kitchen, "Kitchen Stove");

        var turn = Assert.Single(Run(game, CookQueue.Empty.Add(Kitchen, StirFry).Add(Kitchen, PorkRice)));

        Assert.Equal(new[] { StirFry, PorkRice }, turn.RecipeIds);
        Assert.Equal(new[] { PorkRice, StirFry, FancyStirFry }, Assert.Single(game.Started).RecipeIds);
    }

    [Fact]
    public void The_open_stove_is_filled_with_every_dish_that_fits_for_the_page_to_start()
    {
        var game = ThreePorkRice();

        game.AddIdle(Kitchen, "Kitchen Stove", isOpen: true);

        var turn = Assert.Single(Run(game, PorkRiceTimes(2)));

        Assert.Equal(QueueStep.Loaded, turn.Step);
        Assert.Equal(new[] { PorkRice, PorkRice }, turn.RecipeIds);
        Assert.Equal(4, game.IdlePots[Kitchen].Count);
    }

    [Fact]
    public void A_pinned_pot_moves_in_once_and_does_not_pack_the_next_recipe()
    {
        var game = new FakeGame { IsStoveOpen = false, Level = Core.Kitchen.ShippedMultiPotLevel,
            Stock = { S(1, Rice), S(2, Pork), S(3, Wheat), S(4, Pork) } };
        game.AddIdle(Kitchen, "Kitchen Stove");
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) });
        var queue = CookQueue.Empty.Prepend(Kitchen, pin).Add(Kitchen, StirFry);

        var turn = Assert.Single(Run(game, queue));

        Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
        Assert.Equal(new[] { 0 }, turn.ConsumeAt);
        Assert.Equal(2, game.IdlePots[Kitchen].Count);
    }

    [Fact]
    public void A_short_pinned_job_stays_and_the_next_recipe_cooks()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Wheat), S(2, Pork) } };
        game.AddIdle(Kitchen, "Kitchen Stove");
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, 4);
        var queue = CookQueue.Empty.Prepend(Kitchen, pin).Add(Kitchen, StirFry);

        var turn = Assert.Single(Run(game, queue));

        Assert.Equal(new[] { StirFry }, turn.RecipeIds);
        Assert.Equal(new[] { 1 }, turn.ConsumeAt);
    }

    [Fact]
    public void A_pinned_tag_dish_starts_with_every_tier()
    {
        var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Wheat), S(2, Pork) } };
        game.AddIdle(Kitchen, "Kitchen Stove");
        var pin = QueueJob.Pinned(new[] { StirFry }, new[] { new PinNeed(Wheat, 1), new PinNeed(Pork, 1) });
        Run(game, CookQueue.Empty.Prepend(Kitchen, pin));

        Assert.Equal(new[] { StirFry, FancyStirFry }, Assert.Single(game.Started).RecipeIds);
    }

    [Fact]
    public void A_pinned_job_is_not_packed_after_a_skipped_recipe()
    {
        var game = new FakeGame { IsStoveOpen = false, Level = Core.Kitchen.ShippedMultiPotLevel,
            Stock = { S(1, Rice), S(2, Pork), S(3, Wheat), S(4, Pork) } };
        game.AddIdle(Kitchen, "Kitchen Stove");
        var pin = QueueJob.Pinned(new[] { StirFry }, new[] { new PinNeed(Wheat, 1), new PinNeed(Pork, 1) });
        var queue = new CookQueue(new Dictionary<long, IReadOnlyList<QueueJob>>
        {
            [Kitchen] = new[] { QueueJob.Recipe(PorkRice), QueueJob.Recipe(PorkRice), pin }
        });

        var turn = Assert.Single(Run(game, queue));

        Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
        Assert.Equal(new[] { 0 }, turn.ConsumeAt);
        Assert.Equal(2, game.IdlePots[Kitchen].Count);
        Assert.True(queue.For(Kitchen)[2].IsPinned);
    }
}
