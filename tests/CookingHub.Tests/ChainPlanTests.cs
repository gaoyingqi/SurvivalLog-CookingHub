using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>连做计划：按锅内 ItemId 钉死、算 remaining 与是否开第 1 锅。</summary>
public class ChainPlanTests
{
    private static Kitchen OpenPorkRice(int stockCopies, int forecastId = PorkRice)
    {
        var game = new FakeGame
        {
            Stock = { S(1, Rice, count: stockCopies), S(2, Pork, count: stockCopies) },
            SlotsByUnit = true,
        };

        game.Pot.Add(S(8, Rice, owner: Workbench));
        game.Pot.Add(S(9, Pork, owner: Workbench));
        game.Forecasts.Add(new Forecast(forecastId, true, true));

        return game.Kitchen();
    }

    private static ChainPlan Plan(Kitchen kitchen, CookQueue? queue = null, int n = 3) =>
        CookRun.PlanChain(kitchen, queue ?? CookQueue.Empty, kitchen.Stove!.FurnitureId, n, true, false);

    [Fact]
    public void PlanChain_queues_two_more_when_stock_covers_two_copies_by_unit()
    {
        var kitchen = OpenPorkRice(stockCopies: 2);
        var plan = Plan(kitchen, n: 3);

        Assert.Equal(2, plan.Remaining);
        Assert.True(plan.StartThisPot);
        Assert.NotNull(plan.Job);
        Assert.Equal(2, plan.Job!.Count);
        Assert.Equal(new[] { PorkRice }, plan.Job.RecipeIds);
        Assert.Equal(new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, plan.Job.Pin);
        Assert.Equal(Texts.Chained.Say(false, 2), plan.Message);
    }

    [Fact]
    public void PlanChain_still_starts_this_pot_when_another_stove_holds_the_last_copy()
    {
        var kitchen = OpenPorkRice(stockCopies: 1);
        var queue = CookQueue.Empty.Add(801, PorkRice);
        var plan = Plan(kitchen, queue, n: 3);

        Assert.Equal(0, plan.Remaining);
        Assert.True(plan.StartThisPot);
        Assert.Null(plan.Job);
        Assert.Equal(Texts.ChainOnlyThisFood.Pick(false), plan.Message);
    }

    [Fact]
    public void PlanChain_refuses_dark_food()
    {
        var kitchen = OpenPorkRice(stockCopies: 2, forecastId: Recipe.DarkFood);
        var plan = Plan(kitchen, n: 3);

        Assert.False(plan.StartThisPot);
        Assert.Null(plan.Job);
        Assert.Equal(0, plan.Remaining);
        Assert.Equal(Texts.ChainFailed.Pick(false), plan.Message);
    }

    [Fact]
    public void PlanChain_caps_by_queue_slots_and_says_full()
    {
        var kitchen = OpenPorkRice(stockCopies: 4);
        var queue = Enumerable.Range(0, 18).Aggregate(CookQueue.Empty, (q, _) => q.Add(kitchen.Stove!.FurnitureId, PorkRice));
        var plan = Plan(kitchen, queue, n: 5);

        Assert.Equal(2, plan.Remaining);
        Assert.True(plan.StartThisPot);
        Assert.Equal(2, plan.Job!.Count);
        Assert.Equal(Texts.ChainCappedFull.Say(false, 2), plan.Message);
    }

    [Fact]
    public void PlanChain_caps_by_food_and_says_not_enough()
    {
        var kitchen = OpenPorkRice(stockCopies: 2);
        var plan = Plan(kitchen, n: 5);

        Assert.Equal(2, plan.Remaining);
        Assert.True(plan.StartThisPot);
        Assert.Equal(Texts.ChainCappedFood.Say(false, 2), plan.Message);
    }

    [Fact]
    public void PlanChain_starts_only_this_pot_when_the_queue_is_full()
    {
        var kitchen = OpenPorkRice(stockCopies: 2);
        var queue = Enumerable.Range(0, CookQueue.Limit).Aggregate(CookQueue.Empty, (q, _) => q.Add(kitchen.Stove!.FurnitureId, PorkRice));
        var plan = Plan(kitchen, queue, n: 3);

        Assert.Equal(0, plan.Remaining);
        Assert.True(plan.StartThisPot);
        Assert.Null(plan.Job);
        Assert.Equal(Texts.ChainOnlyThisFull.Pick(false), plan.Message);
    }

    [Fact]
    public void PlanChain_refuses_a_hot_pot()
    {
        var kitchen = OpenPorkRice(stockCopies: 2);
        kitchen = kitchen with { Stove = kitchen.Stove! with { IsHotPot = true } };
        var plan = Plan(kitchen, n: 3);

        Assert.False(plan.StartThisPot);
        Assert.Null(plan.Job);
        Assert.Equal(Texts.ChainFailed.Pick(false), plan.Message);
    }

    [Fact]
    public void PlanChain_refuses_when_the_stove_is_missing()
    {
        var kitchen = new FakeGame { IsStoveOpen = false, Stock = { S(1, Rice), S(2, Pork) } }.Kitchen();
        var plan = CookRun.PlanChain(kitchen, CookQueue.Empty, StoveId, 3, true, false);

        Assert.False(plan.StartThisPot);
        Assert.Null(plan.Job);
        Assert.Equal(Texts.ChainFailed.Pick(false), plan.Message);
    }

    [Fact]
    public void PlanChain_job_prepending_goes_to_the_head_of_this_stove_queue()
    {
        var kitchen = OpenPorkRice(stockCopies: 2);
        var plan = Plan(kitchen, n: 3);
        var queue = CookQueue.Empty.Add(kitchen.Stove!.FurnitureId, StirFry).Prepend(kitchen.Stove.FurnitureId, plan.Job!);

        Assert.True(queue.For(kitchen.Stove.FurnitureId)[0].IsPinned);
        Assert.Equal(2, queue.For(kitchen.Stove.FurnitureId)[0].Count);
        Assert.Equal(StirFry, queue.For(kitchen.Stove.FurnitureId)[1].RecipeIds[0]);
    }
}
