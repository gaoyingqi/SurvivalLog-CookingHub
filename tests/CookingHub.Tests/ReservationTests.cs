using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>
/// The food set aside for queued dishes: each queued dish holds the food it will cook with, earlier dishes first, so
/// nothing else the player presses can leave a queued dish short.
/// </summary>
public class ReservationTests
{
    private const long Kitchen = 800;
    private const long Porch = 801;

    private static int Units(Kitchen kitchen, int itemId) => kitchen.Stock.Where(stack => stack.ItemId == itemId).Sum(stack => stack.Count);

    [Fact]
    public void A_queued_dish_sets_aside_only_the_units_it_cooks_with_when_units_go_in_one_at_a_time()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 3), S(2, Pork, count: 3) } }.Kitchen();
        var left = Reservation.Of(kitchen, CookQueue.Empty.Add(Kitchen, PorkRice), isSpoilingFirst: true, isByUnit: true).Left;

        Assert.Equal(2, Units(left, Rice));
        Assert.Equal(2, Units(left, Pork));
    }

    [Fact]
    public void A_queued_dish_sets_aside_only_the_uses_it_cooks_with_of_an_item_used_a_little_at_a_time()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 3), Uses(2, Pork, uses: 7) } }.Kitchen();
        var left = Reservation.Of(kitchen, CookQueue.Empty.Add(Kitchen, PorkRice), isSpoilingFirst: true, isByUnit: false).Left;

        Assert.Equal(6, Units(left, Pork));
    }

    [Fact]
    public void A_queued_dish_sets_aside_whole_stacks_when_a_fill_moves_whole_stacks()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 3), S(2, Pork, count: 3) } }.Kitchen();
        var left = Reservation.Of(kitchen, CookQueue.Empty.Add(Kitchen, PorkRice), isSpoilingFirst: true, isByUnit: false).Left;

        Assert.Equal(0, Units(left, Rice));
        Assert.Equal(0, Units(left, Pork));
    }

    [Fact]
    public void The_dish_queued_first_gets_the_food_and_a_later_one_left_short_holds_nothing_back()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice), S(2, Pork), S(3, Wheat) } }.Kitchen();
        var queue = CookQueue.Empty.Add(Kitchen, PorkRice).Add(Kitchen, StirFry).Add(Porch, Feast);
        var reservation = Reservation.Of(kitchen, queue, isSpoilingFirst: true, isByUnit: true);

        Assert.Equal(new long[] { 1, 2 }, reservation.For(Kitchen, 0)?.Select(take => take.InstanceId).OrderBy(id => id));
        Assert.Null(reservation.For(Kitchen, 1));
        Assert.Null(reservation.For(Porch, 0));
        Assert.Equal(1, Units(reservation.Left, Wheat));
    }

    [Fact]
    public void A_dish_is_covered_only_by_food_no_queued_dish_holds()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice), S(2, Pork), S(3, Wheat), S(4, Pork) } }.Kitchen();
        var reservation = Reservation.Of(kitchen, CookQueue.Empty.Add(Porch, PorkRice), isSpoilingFirst: true, isByUnit: true);

        Assert.False(reservation.Covers(Book.Recipes[PorkRice]));
        Assert.True(reservation.Covers(Book.Recipes[StirFry]));
    }

    [Fact]
    public void PlanPinned_takes_only_that_item_not_another_of_the_same_type()
    {
        var kitchen = new FakeGame { Stock = { S(1, Wheat), S(2, Pork), S(3, Rice) } }.Kitchen();
        var takes = CookRun.PlanPinned(kitchen, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, true);

        Assert.Equal(new long[] { 2, 3 }, takes!.Select(t => t.InstanceId).OrderBy(id => id));
    }

    [Fact]
    public void ExtraCopies_is_one_when_a_whole_stack_covers_the_pin_twice_on_paper()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 10), S(2, Pork, count: 10) } }.Kitchen();
        var pin = new[] { new PinNeed(Rice, 5), new PinNeed(Pork, 5) };
        var copies = CookRun.ExtraCopies(kitchen, CookQueue.Empty, 800, pin, true, isByUnit: false, maxFood: 8);

        Assert.Equal(1, copies); // 无 Stacking 第一次把整堆 10 留走
    }

    [Fact]
    public void Queue_covered_uses_job_index_not_expanded_pots()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 4), S(2, Pork, count: 4) }, SlotsByUnit = true }.Kitchen();
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, 4);
        var queue = CookQueue.Empty.Prepend(800, pin).Add(800, StirFry);
        var reservation = Reservation.Of(kitchen, queue, true, isByUnit: true);

        Assert.NotNull(reservation.NextPot(800, 0));
        Assert.Null(reservation.NextPot(800, 1)); // StirFry 没有小麦；不要读成钉死第 2 锅
        Assert.Equal(4, reservation.Pots(800, 0).Count);
    }

    [Fact]
    public void ExtraCopies_ignores_food_another_stove_already_reserved()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice), S(2, Pork) }, SlotsByUnit = true }.Kitchen();
        var queue = CookQueue.Empty.Add(801, PorkRice);
        var pin = new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) };

        Assert.Equal(0, CookRun.ExtraCopies(kitchen, queue, 800, pin, true, true, 8));
    }

    [Fact(Timeout = 2000)]
    public async Task ExtraCopies_is_zero_when_the_pin_is_empty()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice), S(2, Pork) } }.Kitchen();

        Assert.Equal(0, await Task.Run(() => CookRun.ExtraCopies(kitchen, CookQueue.Empty, 800, Array.Empty<PinNeed>(), true, true, 8)));
    }

    [Fact]
    public void ExtraCopies_adds_back_food_this_stove_already_reserved()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice), S(2, Pork) }, SlotsByUnit = true }.Kitchen();
        var queue = CookQueue.Empty.Add(800, PorkRice);
        var pin = new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) };

        Assert.Equal(1, CookRun.ExtraCopies(kitchen, queue, 800, pin, true, true, 8));
    }

    [Fact]
    public void ExtraCopies_is_zero_when_the_queue_is_full()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 40), S(2, Pork, count: 40) }, SlotsByUnit = true }.Kitchen();
        var queue = Enumerable.Range(0, CookQueue.Limit).Aggregate(CookQueue.Empty, (q, _) => q.Add(800, PorkRice));
        var pin = new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) };

        Assert.Equal(0, CookRun.ExtraCopies(kitchen, queue, 800, pin, true, true, 8));
        Assert.Equal(1, CookRun.ChainMax(kitchen, queue, 800, pin, true, true, 8));
    }

    [Fact]
    public void ExtraCopies_caps_at_queue_limit_when_stacking_stock_is_huge()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 100), S(2, Pork, count: 100) }, SlotsByUnit = true }.Kitchen();
        var pin = new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) };

        Assert.Equal(CookQueue.Limit, CookRun.ExtraCopies(kitchen, CookQueue.Empty, 800, pin, true, isByUnit: true, maxFood: 8));
    }
}
