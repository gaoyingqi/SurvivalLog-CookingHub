using System;
using System.Collections.Generic;
using System.Linq;

namespace CookingHub.Core;

/// <summary>
/// The dishes queued for each stove, oldest first, by the stove's furniture id. Kept for the loaded game only: a stove's
/// id means nothing in another save.
/// </summary>
public sealed record CookQueue(IReadOnlyDictionary<long, IReadOnlyList<QueueJob>> ByStove)
{
    public const int Limit = 20;

    public static readonly CookQueue Empty = new(new Dictionary<long, IReadOnlyList<QueueJob>>());

    public IReadOnlyList<QueueJob> For(long stoveId) => ByStove.TryGetValue(stoveId, out var jobs) ? jobs : new List<QueueJob>();

    /// <summary>该灶已占格：各任务 Count 之和。</summary>
    public int Occupied(long stoveId) => For(stoveId).Sum(job => job.Count);

    public bool IsFull(long stoveId) => Occupied(stoveId) >= Limit;

    public bool IsEmpty => ByStove.Values.All(jobs => jobs.Count == 0);

    public CookQueue Add(long stoveId, int recipeId) =>
        IsFull(stoveId) ? this : With(stoveId, For(stoveId).Append(QueueJob.Recipe(recipeId)).ToList());

    /// <summary>钉死任务插到队头；同一钉死则合并 Count，并截到 Limit。</summary>
    public CookQueue Prepend(long stoveId, QueueJob job)
    {
        var jobs = For(stoveId);
        var occupied = Occupied(stoveId);

        if (jobs.Count > 0 && SamePin(jobs[0], job))
        {
            var old = jobs[0];
            var merged = Math.Min(old.Count + job.Count, old.Count + Limit - occupied);

            if (merged == old.Count) return this;

            var next = jobs.ToList();

            next[0] = old with { Count = merged };

            return With(stoveId, next);
        }

        var count = Math.Min(job.Count, Limit - occupied);

        if (count <= 0) return this;

        var inserted = jobs.ToList();

        inserted.Insert(0, job with { Count = count });

        return With(stoveId, inserted);
    }

    /// <summary>任务下标；Count 大于 1 则减 1，否则删行。</summary>
    public CookQueue RemoveAt(long stoveId, int index)
    {
        var jobs = For(stoveId);

        if (index < 0 || index >= jobs.Count) return this;

        var job = jobs[index];
        var next = jobs.ToList();

        if (job.Count > 1) next[index] = job with { Count = job.Count - 1 };
        else next.RemoveAt(index);

        return With(stoveId, next);
    }

    /// <summary>下标从大到小各 RemoveAt 一次。</summary>
    public CookQueue ConsumeAt(long stoveId, IReadOnlyList<int> jobIndexes)
    {
        var queue = this;

        foreach (var index in jobIndexes.OrderByDescending(i => i)) queue = queue.RemoveAt(stoveId, index);

        return queue;
    }

    /// <summary>Removes the first unpinned entry for the recipe; the queue is unchanged when the stove has none.</summary>
    public CookQueue Remove(long stoveId, int recipeId)
    {
        var jobs = For(stoveId);

        for (var index = 0; index < jobs.Count; index++)
        {
            if (!jobs[index].IsPinned && jobs[index].RecipeIds[0] == recipeId) return RemoveAt(stoveId, index);
        }

        return this;
    }

    /// <summary>
    /// Queue presses on the open stove: the queue after the press, and the line shown for it. A dish is queued only when
    /// the food left after every dish already queued, on any stove, covers it.
    /// </summary>
    public (CookQueue Queue, Pressed Pressed) Press(Kitchen kitchen, long stoveId, int recipeId, bool isAdding, bool isSpoilingFirst, bool isChinese)
    {
        if (!kitchen.Book.Recipes.TryGetValue(recipeId, out var recipe)) return (this, new Pressed(false, Texts.NoRecipe.Pick(isChinese)));
        if (isAdding && IsFull(stoveId)) return (this, new Pressed(false, Texts.QueueFull.Pick(isChinese)));
        if (isAdding && kitchen.Stove is { } stove && !stove.Takes(recipeId)) return (this, new Pressed(false, Texts.StoveRefuses.Say(isChinese, recipe.Name)));
        if (isAdding && CookRun.Plan(kitchen, recipe, isSpoilingFirst) == null) return (this, new Pressed(false, Texts.NotEnough.Say(isChinese, recipe.Name)));
        if (isAdding && !Reservation.Of(kitchen, this, isSpoilingFirst, kitchen.Stove?.SlotsByUnit ?? false).Covers(recipe)) return (this, new Pressed(false, Texts.SetAside.Say(isChinese, recipe.Name)));

        return isAdding
            ? (Add(stoveId, recipeId), new Pressed(true, Texts.Queued.Say(isChinese, recipe.Name)))
            : (Remove(stoveId, recipeId), new Pressed(true, Texts.Unqueued.Say(isChinese, recipe.Name)));
    }

    /// <summary>队头是否同一钉死：Pin 序列与 RecipeIds 序列都相等。</summary>
    private static bool SamePin(QueueJob left, QueueJob right) =>
        left.IsPinned && right.IsPinned && left.RecipeIds.SequenceEqual(right.RecipeIds) && left.Pin!.SequenceEqual(right.Pin!);

    private CookQueue With(long stoveId, IReadOnlyList<QueueJob> jobs)
    {
        var byStove = ByStove.ToDictionary(pair => pair.Key, pair => pair.Value);

        if (jobs.Count == 0) byStove.Remove(stoveId);
        else byStove[stoveId] = jobs;

        return new CookQueue(byStove);
    }
}
