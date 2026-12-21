using System;
using System.Collections.Generic;
using System.Linq;

namespace CookingHub.Core;

/// <summary>钉死锅需要的一份食材：物品 id 与数量。</summary>
public sealed record PinNeed(int ItemId, int Count);

/// <summary>灶上的一条队列任务：普通菜谱，或钉死的一锅（占 Count 格）。</summary>
public sealed record QueueJob(IReadOnlyList<int> RecipeIds, IReadOnlyList<PinNeed>? Pin = null, int Count = 1)
{
    /// <summary>是否钉死；Pin.Count 是食材条数，不是锅数。</summary>
    public bool IsPinned => Pin is { Count: > 0 };

    /// <summary>这条任务占的格数。</summary>
    public int Slots => Count;

    /// <summary>一条 Count=1、未钉死的菜谱任务。</summary>
    public static QueueJob Recipe(int recipeId) => new(new[] { recipeId });

    /// <summary>钉死任务：Pin 按 ItemId 升序合并；非法参数抛 ArgumentException。</summary>
    public static QueueJob Pinned(IReadOnlyList<int> recipeIds, IReadOnlyList<PinNeed> pin, int count = 1)
    {
        if (recipeIds is not { Count: > 0 } || recipeIds.Any(id => id <= 0 || id == global::CookingHub.Core.Recipe.DarkFood))
            throw new ArgumentException(nameof(recipeIds));
        if (pin is not { Count: > 0 } || pin.Any(need => need.ItemId <= 0 || need.Count <= 0))
            throw new ArgumentException(nameof(pin));
        if (count < 1) throw new ArgumentException(nameof(count));

        var merged = pin
            .GroupBy(need => need.ItemId)
            .OrderBy(group => group.Key)
            .Select(group => new PinNeed(group.Key, group.Sum(need => need.Count)))
            .ToList();

        return new QueueJob(recipeIds.ToList(), merged, count);
    }
}
