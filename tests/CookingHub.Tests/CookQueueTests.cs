using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>
/// Queue and Remove on the open stove: each stove keeps its own queue, oldest first, up to the limit, and a dish is
/// queued only when the food left after every dish already queued covers it.
/// </summary>
public class CookQueueTests
{
    private const long Stove = 800;
    private const long OtherStove = 801;

    private static Kitchen Plenty() => new FakeGame { Stock = { S(1, Rice, count: 5), S(2, Pork, count: 5), S(3, Wheat, count: 5) }, SlotsByUnit = true }.Kitchen();

    private static Kitchen JustOnePorkRice() => new FakeGame { Stock = { S(1, Rice), S(2, Pork) } }.Kitchen();

    private static (CookQueue Queue, Pressed Pressed) Add(CookQueue queue, Kitchen kitchen, long stoveId, int recipeId) =>
        queue.Press(kitchen, stoveId, recipeId, isAdding: true, isSpoilingFirst: true, isChinese: false);

    private static IReadOnlyList<int> Ids(CookQueue queue, long stove) =>
        queue.For(stove).Select(job => job.RecipeIds[0]).ToList();

    [Fact]
    public void Queue_adds_to_the_end_of_this_stove_queue_only()
    {
        var (queue, pressed) = Add(CookQueue.Empty.Add(Stove, PorkRice), Plenty(), Stove, StirFry);

        Assert.True(pressed.IsDone);
        Assert.Equal("Queued Stir Fry.", pressed.Message);
        Assert.Equal(new[] { PorkRice, StirFry }, Ids(queue, Stove));
        Assert.Empty(queue.For(OtherStove));
    }

    [Fact]
    public void Remove_takes_off_only_the_first_of_a_dish_queued_twice()
    {
        var queue = CookQueue.Empty.Add(Stove, StirFry).Add(Stove, PorkRice).Add(Stove, StirFry);
        var (after, pressed) = queue.Press(Plenty(), Stove, StirFry, isAdding: false, isSpoilingFirst: true, isChinese: false);

        Assert.Equal("Removed Stir Fry from the queue.", pressed.Message);
        Assert.Equal(new[] { PorkRice, StirFry }, Ids(after, Stove));
    }

    [Fact]
    public void A_full_queue_refuses_one_more()
    {
        var queue = Enumerable.Range(0, CookQueue.Limit).Aggregate(CookQueue.Empty, (q, _) => q.Add(Stove, PorkRice));
        var (after, pressed) = Add(queue, Plenty(), Stove, StirFry);

        Assert.False(pressed.IsDone);
        Assert.Equal("The queue is full.", pressed.Message);
        Assert.Equal(CookQueue.Limit, after.Occupied(Stove));
        Assert.DoesNotContain(StirFry, Ids(after, Stove));
    }

    [Fact]
    public void A_recipe_not_in_the_tables_is_not_queued()
    {
        var (after, pressed) = Add(CookQueue.Empty, Plenty(), Stove, 999);

        Assert.False(pressed.IsDone);
        Assert.True(after.IsEmpty);
    }

    [Fact]
    public void Removing_the_last_dish_leaves_the_queue_empty()
    {
        Assert.True(CookQueue.Empty.Add(Stove, PorkRice).Remove(Stove, PorkRice).IsEmpty);
    }

    [Fact]
    public void A_dish_the_food_does_not_cover_is_not_queued()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice) } }.Kitchen();
        var (after, pressed) = Add(CookQueue.Empty, kitchen, Stove, PorkRice);

        Assert.False(pressed.IsDone);
        Assert.Equal("Not enough fresh food for Pork Rice.", pressed.Message);
        Assert.True(after.IsEmpty);
    }

    [Fact]
    public void Food_set_aside_for_a_dish_queued_on_another_stove_is_not_queued_again()
    {
        var queued = CookQueue.Empty.Add(OtherStove, PorkRice);
        var (after, pressed) = Add(queued, JustOnePorkRice(), Stove, PorkRice);

        Assert.False(pressed.IsDone);
        Assert.Equal("The ingredients for Pork Rice are reserved for queued dishes.", pressed.Message);
        Assert.Empty(after.For(Stove));
    }

    [Fact]
    public void A_dish_queues_as_many_times_as_the_food_covers_it()
    {
        var kitchen = new FakeGame { Stock = { S(1, Rice, count: 2), S(2, Pork, count: 2) }, SlotsByUnit = true }.Kitchen();
        var (once, first) = Add(CookQueue.Empty, kitchen, Stove, PorkRice);
        var (twice, second) = Add(once, kitchen, OtherStove, PorkRice);
        var (_, third) = Add(twice, kitchen, Stove, PorkRice);

        Assert.True(first.IsDone);
        Assert.True(second.IsDone);
        Assert.False(third.IsDone);
    }

    [Fact]
    public void Prepend_puts_a_pinned_job_in_front_of_queued_recipes()
    {
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, count: 2);
        var queue = CookQueue.Empty.Add(Stove, StirFry).Prepend(Stove, pin);

        Assert.Equal(3, queue.Occupied(Stove));
        Assert.True(queue.For(Stove)[0].IsPinned);
        Assert.Equal(2, queue.For(Stove)[0].Count);
        Assert.Equal(StirFry, queue.For(Stove)[1].RecipeIds[0]);
    }

    [Fact]
    public void Prepend_merges_the_same_pin_on_the_front_and_caps_at_the_limit()
    {
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1) }, count: 3);
        var queue = Enumerable.Range(0, 18).Aggregate(CookQueue.Empty, (q, _) => q.Add(Stove, StirFry));
        queue = queue.Prepend(Stove, pin).Prepend(Stove, pin);

        Assert.Equal(CookQueue.Limit, queue.Occupied(Stove));
        Assert.Equal(2, queue.For(Stove)[0].Count); // 18+3 截成 2，再合并加 0
    }

    [Fact]
    public void ConsumeAt_skips_the_front_job_when_its_index_is_omitted()
    {
        var queue = CookQueue.Empty.Add(Stove, StirFry).Add(Stove, PorkRice);
        var after = queue.ConsumeAt(Stove, new[] { 1 });

        Assert.Equal(StirFry, after.For(Stove)[0].RecipeIds[0]);
        Assert.Single(after.For(Stove));
    }

    [Fact]
    public void RemoveAt_decrements_a_pinned_count()
    {
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1) }, count: 3);
        var queue = CookQueue.Empty.Prepend(Stove, pin).RemoveAt(Stove, 0);

        Assert.Equal(2, queue.For(Stove)[0].Count);
    }
}
