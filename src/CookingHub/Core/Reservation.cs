using System.Collections.Generic;
using System.Linq;

namespace CookingHub.Core;

/// <summary>
/// The food set aside for queued dishes. Every stove's queue is walked in order (stoves by id) and each dish is planned
/// from what earlier dishes left, the way a fill would take it. A dish the food left no longer covers sets nothing aside,
/// so it never holds food back from the dishes after it. Left is the kitchen with the set-aside food taken out of
/// its stock: Queue, Load and Repeat last plan from it, so a queued dish never runs short because of another press.
/// A fill moves a whole stack unless units go in one at a time (Stove.SlotsByUnit, or an item used a little at a time),
/// so a whole stack is set aside then.
/// </summary>
public sealed class Reservation
{
    private readonly IReadOnlyDictionary<long, IReadOnlyList<IReadOnlyList<IReadOnlyList<Take>?>>> _pots;
    private readonly bool _isSpoilingFirst;

    private Reservation(Kitchen left, IReadOnlyDictionary<long, IReadOnlyList<IReadOnlyList<IReadOnlyList<Take>?>>> pots, bool isSpoilingFirst)
    {
        Left = left;
        _pots = pots;
        _isSpoilingFirst = isSpoilingFirst;
    }

    /// <summary>The kitchen without the food set aside for queued dishes.</summary>
    public Kitchen Left { get; }

    public static Reservation Of(Kitchen kitchen, CookQueue queue, bool isSpoilingFirst, bool isByUnit)
    {
        var left = kitchen;
        var pots = new Dictionary<long, IReadOnlyList<IReadOnlyList<IReadOnlyList<Take>?>>>();

        foreach (var stoveId in queue.ByStove.Keys.OrderBy(id => id))
        {
            var stoveJobs = new List<IReadOnlyList<IReadOnlyList<Take>?>>();

            foreach (var job in queue.For(stoveId))
            {
                var jobPots = new List<IReadOnlyList<Take>?>();
                var failed = false;

                for (var n = 0; n < job.Count; n++)
                {
                    IReadOnlyList<Take>? plan = null;

                    if (!failed)
                    {
                        plan = job.IsPinned
                            ? CookRun.PlanPinned(left, job.Pin!, isSpoilingFirst)
                            : kitchen.Book.Recipes.TryGetValue(job.RecipeIds[0], out var recipe) && IsCookable(kitchen, recipe)
                                ? CookRun.Plan(left, recipe, isSpoilingFirst)
                                : null;

                        if (plan != null) left = Without(left, plan, isByUnit);
                        else failed = true;
                    }

                    jobPots.Add(plan);
                }

                stoveJobs.Add(jobPots);
            }

            pots[stoveId] = stoveJobs;
        }

        return new Reservation(left, pots, isSpoilingFirst);
    }

    /// <summary>任务下标，该任务下一锅的留料；食物不够则为 null。与 <see cref="NextPot"/> 相同。</summary>
    public IReadOnlyList<Take>? For(long stoveId, int index) => NextPot(stoveId, index);

    /// <summary>该任务尚未做的第一锅留料；任务下标越界或没有锅则为 null。</summary>
    public IReadOnlyList<Take>? NextPot(long stoveId, int jobIndex)
    {
        var pots = Pots(stoveId, jobIndex);

        return pots.Count == 0 ? null : pots[0];
    }

    /// <summary>该任务每锅的留料，长度等于任务 Count；第一次不够则后面全是 null。</summary>
    public IReadOnlyList<IReadOnlyList<Take>?> Pots(long stoveId, int jobIndex) =>
        _pots.TryGetValue(stoveId, out var jobs) && jobIndex >= 0 && jobIndex < jobs.Count ? jobs[jobIndex] : System.Array.Empty<IReadOnlyList<Take>?>();

    /// <summary>True when the food left after every queued dish covers the recipe.</summary>
    public bool Covers(Recipe recipe) => CookRun.Plan(Left, recipe, _isSpoilingFirst) != null;

    /// <summary>A dish the cook cannot make yet is never cooked from the queue, so it holds no food.</summary>
    private static bool IsCookable(Kitchen kitchen, Recipe recipe) => recipe.Id != Recipe.DarkFood && recipe.IsUnlocked(kitchen.Level, kitchen.CraftUnlocked);

    /// <summary>按填锅语义从库存扣掉 takes：无 Stacking 整堆，有 Stacking / IsByUse 按份。</summary>
    internal static Kitchen Without(Kitchen kitchen, IReadOnlyList<Take> takes, bool isByUnit)
    {
        var units = takes.GroupBy(take => take.InstanceId).ToDictionary(group => group.Key, group => group.Sum(take => isByUnit || take.IsByUse ? take.Units : take.Count));
        var stock = kitchen.Stock
            .Select(stack => units.TryGetValue(stack.InstanceId, out var used) ? stack with { Count = stack.Count - used } : stack)
            .Where(stack => stack.Count > 0)
            .ToList();

        return kitchen with { Stock = stock };
    }
}
