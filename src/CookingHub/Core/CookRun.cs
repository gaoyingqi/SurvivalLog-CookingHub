using System.Collections.Generic;
using System.Linq;
using ExiledToolkit.Kit;

namespace CookingHub.Core;

/// <summary>
/// One stack to move into the pot, kept by which owner: Units of its Count are wanted. IsByUse is the stack's own
/// (Stack.IsByUse): its units go in one use at a time, each a pot item of its own.
/// </summary>
public readonly record struct Take(long InstanceId, long OwnerId, int ItemId, int Count, int Units, bool IsByUse = false);

/// <summary>What a press did, as the line shown to the player. IsDone is false when nothing moved.</summary>
public readonly record struct Pressed(bool IsDone, string Message);

/// <summary>连做计划。Remaining 是已入队的额外锅数；Job 仅 Remaining 大于 0 时有。</summary>
public readonly record struct ChainPlan(int Remaining, QueueJob? Job, string Message, bool StartThisPot);

/// <summary>
/// The presses that put food in the open cooking panel's pot: fill it for a dish, add one food,
/// swap a spoiled item for a fresh one, and top the stove's fuel up. Food moves a stack at a time, the way the panel's
/// own recipe click fills a pot (a unit at a time where units never share a slot), and a press stops at the first refusal.
/// </summary>
public static class CookRun
{
    /// <summary>Fills the pot for the dish from food not set aside for the queue.</summary>
    public static Pressed Fill(ICookGame game, int recipeId, bool isSpoilingFirst, bool isChinese, CookQueue? queue = null) => Reach(game, isChinese) switch
    {
        Reached.Open open => Fill(game, open.Kitchen, open.Stove, recipeId, isSpoilingFirst, isChinese, queue ?? CookQueue.Empty),
        Reached.Refused refused => refused.Pressed,
        _ => throw new System.InvalidOperationException("unknown reach"),
    };

    /// <summary>Puts one unit of a food in the pot, off the fresh stack closest to spoiling, from wherever it is kept.</summary>
    public static Pressed Add(ICookGame game, int itemId, bool isChinese) => Reach(game, isChinese) switch
    {
        Reached.Open open => Add(game, open.Kitchen, open.Stove, itemId, isChinese),
        Reached.Refused refused => refused.Pressed,
        _ => throw new System.InvalidOperationException("unknown reach"),
    };

    /// <summary>Fills the empty pot for the dish this stove last started.</summary>
    public static Pressed Repeat(ICookGame game, LastCooked last, bool isSpoilingFirst, bool isChinese, CookQueue? queue = null) => Reach(game, isChinese) switch
    {
        Reached.Open { Stove: var stove } open when last.For(stove.FurnitureId) is { } recipeId => Fill(game, open.Kitchen, stove, recipeId, isSpoilingFirst, isChinese, queue ?? CookQueue.Empty),
        Reached.Open => No(Texts.NoLast, isChinese),
        Reached.Refused refused => refused.Pressed,
        _ => throw new System.InvalidOperationException("unknown reach"),
    };

    public static Pressed TopUp(ICookGame game, bool isChinese) => game.Read() switch
    {
        CookRead.Ready { Kitchen: { Stove: { } stove } } => TopUp(game, stove, isChinese),
        CookRead.Ready => No(Texts.NoStove, isChinese),
        CookRead.NotReady notReady => new Pressed(false, Texts.NotReady.Say(isChinese, notReady.Reason)),
        _ => No(Texts.NoGame, isChinese),
    };

    /// <summary>
    /// Takes every spoiled stack of the item out of the pot into the panel's bag, then puts fresh stacks of the same
    /// item in. The kitchen is read again between the two, since what went out can land on a stack in the bag.
    /// </summary>
    public static Pressed Swap(ICookGame game, int itemId, bool isChinese) => Reach(game, isChinese) switch
    {
        Reached.Open open => SwapOut(game, open.Kitchen, open.Stove, itemId, isChinese),
        Reached.Refused refused => refused.Pressed,
        _ => throw new System.InvalidOperationException("unknown reach"),
    };

    /// <summary>
    /// A pot that already holds food keeps it and takes the dish as one more when the pot can cook several dishes at
    /// once (KeepsPot); otherwise its food goes back where it came from first, and the pot is filled from what is left.
    /// Food set aside for queued dishes is left alone.
    /// </summary>
    private static Pressed Fill(ICookGame game, Kitchen kitchen, Stove stove, int recipeId, bool isSpoilingFirst, bool isChinese, CookQueue queue)
    {
        if (!kitchen.Book.Recipes.TryGetValue(recipeId, out var recipe)) return No(Texts.NoRecipe, isChinese);
        if (!stove.Takes(recipeId)) return new Pressed(false, Texts.StoveRefuses.Say(isChinese, recipe.Name));

        var takes = Plan(Reservation.Of(kitchen, queue, isSpoilingFirst, stove.SlotsByUnit).Left, recipe, isSpoilingFirst);

        if (takes == null) return Short(kitchen, recipe, isSpoilingFirst, isChinese);

        var slots = Slots(stove, takes);

        if (slots > stove.MaxFood) return new Pressed(false, Texts.TooBig.Say(isChinese, recipe.Name, slots, stove.MaxFood));
        if (stove.Pot.Count == 0) return Load(game, stove, recipe, takes, Texts.Filled, isChinese);
        if (KeepsPot(kitchen, stove, slots)) return Load(game, stove, recipe, takes, Texts.AddedDish, isChinese);
        if (!EmptyPot(game, stove)) return No(Texts.EmptyRefused, isChinese);

        return Reach(game, isChinese) switch
        {
            Reached.Open { Stove: { Pot: { Count: 0 } } } open => FillEmpty(game, open.Kitchen, open.Stove, recipe, isSpoilingFirst, isChinese, queue),
            Reached.Open => No(Texts.EmptyRefused, isChinese),
            Reached.Refused refused => refused.Pressed,
            _ => throw new System.InvalidOperationException("unknown reach"),
        };
    }

    /// <summary>The fill after the pot was emptied: the food that came out may be what the dish now takes.</summary>
    private static Pressed FillEmpty(ICookGame game, Kitchen kitchen, Stove stove, Recipe recipe, bool isSpoilingFirst, bool isChinese, CookQueue queue)
    {
        var takes = Plan(Reservation.Of(kitchen, queue, isSpoilingFirst, stove.SlotsByUnit).Left, recipe, isSpoilingFirst);

        if (takes == null) return Short(kitchen, recipe, isSpoilingFirst, isChinese);

        return Load(game, stove, recipe, takes, Texts.Filled, isChinese);
    }

    /// <summary>Why a fill found too little food: there is not enough at all, or the rest is set aside for queued dishes.</summary>
    private static Pressed Short(Kitchen kitchen, Recipe recipe, bool isSpoilingFirst, bool isChinese) =>
        new(false, (Plan(kitchen, recipe, isSpoilingFirst) == null ? Texts.NotEnough : Texts.SetAside).Say(isChinese, recipe.Name));

    private static Pressed Load(ICookGame game, Stove stove, Recipe recipe, IReadOnlyList<Take> takes, Phrase done, bool isChinese)
    {
        var moved = MoveIn(game, takes, stove.WorkbenchId);

        return moved == takes.Count
            ? new Pressed(true, done.Say(isChinese, recipe.Name))
            : new Pressed(moved > 0, Texts.MovedSome.Say(isChinese, moved, takes.Count));
    }

    /// <summary>
    /// True when the food already in the pot stays and the dish goes in beside it: the cook's level unlocks cooking
    /// several dishes in one pot, what is in it now forecasts real dishes (no dark food), and the free slots hold the
    /// new dish's food.
    /// </summary>
    public static bool KeepsPot(Kitchen kitchen, Stove stove, int slots) =>
        kitchen.IsMultiPot
        && stove.Forecasts.Count > 0
        && stove.Forecasts.All(forecast => forecast.RecipeId != Recipe.DarkFood)
        && stove.Room >= slots;

    /// <summary>The pot slots a fill takes: a slot per unit when units never share one (or go in one use at a time), else a slot per stack.</summary>
    public static int Slots(Stove stove, IReadOnlyList<Take> takes) => takes.Sum(take => stove.SlotsByUnit || take.IsByUse ? take.Units : 1);

    /// <summary>Puts every stack in the pot back where this mod took it from, or in the panel's bag. False when one stayed.</summary>
    private static bool EmptyPot(ICookGame game, Stove stove)
    {
        foreach (var stack in stove.Pot)
        {
            var origin = game.OriginOf(stack.InstanceId);
            var isBack = origin is { } from && from != stove.BagId && game.MoveStack(stack.InstanceId, stove.WorkbenchId, from);

            if (!isBack && !game.MoveStack(stack.InstanceId, stove.WorkbenchId, stove.BagId)) return false;
        }

        return true;
    }

    private static Pressed TopUp(ICookGame game, Stove stove, bool isChinese)
    {
        if (stove.Fuel is not { } fuel) return No(Texts.NoFuelStove, isChinese);
        if (fuel.Free == 0) return No(Texts.FuelFull, isChinese);
        if (fuel.Preferred.Count == 0) return No(Texts.FuelByHand, isChinese);
        if (fuel.Have == 0) return No(Texts.NoFuelLeft, isChinese);

        var added = 0;

        foreach (var stack in fuel.Stock)
        {
            for (var unit = 0; unit < stack.Count && added < fuel.Free; unit++)
            {
                if (!game.AddFuel(stove.FurnitureId, stack.InstanceId)) return Topped(added, isChinese);

                added++;
            }
        }

        return Topped(added, isChinese);
    }

    private static Pressed Topped(int added, bool isChinese) => added == 0 ? No(Texts.FuelRefused, isChinese) : new Pressed(true, Texts.FuelAdded.Say(isChinese, added));

    private static Pressed Add(ICookGame game, Kitchen kitchen, Stove stove, int itemId, bool isChinese)
    {
        if (stove.Room == 0) return No(Texts.PotFull, isChinese);

        var stack = Advice.FreshFor(kitchen, itemId);

        if (stack == null) return new Pressed(false, Texts.NoneLeft.Say(isChinese, kitchen.Book.ItemName(itemId)));

        return game.MoveUnits(stack.InstanceId, stack.OwnerId, stove.WorkbenchId, 1) > 0
            ? new Pressed(true, Texts.Added.Say(isChinese, kitchen.Book.ItemName(itemId)))
            : No(Texts.MoveRefused, isChinese);
    }

    private static Pressed SwapOut(ICookGame game, Kitchen kitchen, Stove stove, int itemId, bool isChinese)
    {
        var name = kitchen.Book.ItemName(itemId);
        var spoiled = stove.Pot.Where(stack => stack.ItemId == itemId && stack.IsSpoiled).ToList();
        var count = spoiled.Sum(stack => stack.Count);

        if (count == 0) return new Pressed(false, Texts.NothingSpoiled.Say(isChinese, name));
        if (Cover(Ordered(kitchen.Stock.Where(stack => stack.ItemId == itemId), isSpoilingFirst: true), count) == null) return new Pressed(false, Texts.NoneLeft.Say(isChinese, name));

        foreach (var stack in spoiled)
        {
            if (!game.MoveStack(stack.InstanceId, stove.WorkbenchId, stove.BagId)) return No(Texts.MoveRefused, isChinese);
        }

        return Reach(game, isChinese) switch
        {
            Reached.Open open => SwapIn(game, open.Kitchen, open.Stove, itemId, count, isChinese),
            Reached.Refused refused => refused.Pressed,
            _ => throw new System.InvalidOperationException("unknown reach"),
        };
    }

    private static Pressed SwapIn(ICookGame game, Kitchen kitchen, Stove stove, int itemId, int count, bool isChinese)
    {
        var name = kitchen.Book.ItemName(itemId);
        var takes = Cover(Ordered(kitchen.Stock.Where(stack => stack.ItemId == itemId), isSpoilingFirst: true), count);

        if (takes == null) return new Pressed(true, Texts.NoneLeft.Say(isChinese, name));

        var moved = MoveIn(game, takes, stove.WorkbenchId);

        return new Pressed(true, moved == takes.Count ? Texts.Swapped.Say(isChinese, name) : Texts.MovedSome.Say(isChinese, moved, takes.Count));
    }

    /// <summary>
    /// The stacks that fill a pot for the recipe, or null when fresh food runs short. An exact recipe takes its own items;
    /// a tag recipe takes any cookable food of each type. Each want takes stacks until it has enough, so a stack bigger
    /// than the want goes in whole, as it does when the player clicks the recipe in the game's panel. Spoiling first
    /// uses up what goes off soonest; otherwise the freshest goes first.
    /// </summary>
    public static IReadOnlyList<Take>? Plan(Kitchen kitchen, Recipe recipe, bool isSpoilingFirst)
    {
        var used = new HashSet<long>();
        var takes = new List<Take>();
        var fresh = kitchen.Stock.Where(stack => !stack.IsSpoiled && stack.Count > 0).ToList();

        foreach (var (id, want) in Finder.Wants(recipe))
        {
            var free = Finder.Matching(kitchen.Book, fresh, recipe.IsExact, id).Where(stack => !used.Contains(stack.InstanceId));
            var cover = Cover(Ordered(free, isSpoilingFirst), want);

            if (cover == null) return null;

            foreach (var take in cover) used.Add(take.InstanceId);

            takes.AddRange(cover);
        }

        return takes;
    }

    /// <summary>按 PinNeed 的 ItemId 精确留料；同类型其他物品不顶替。空 Pin 或不够则 null。</summary>
    public static IReadOnlyList<Take>? PlanPinned(Kitchen kitchen, IReadOnlyList<PinNeed> pin, bool isSpoilingFirst)
    {
        if (pin is not { Count: > 0 }) return null;

        var used = new HashSet<long>();
        var takes = new List<Take>();
        var fresh = kitchen.Stock.Where(stack => !stack.IsSpoiled && stack.Count > 0).ToList();

        foreach (var need in pin)
        {
            var free = fresh.Where(stack => stack.ItemId == need.ItemId && !used.Contains(stack.InstanceId));
            var cover = Cover(Ordered(free, isSpoilingFirst), need.Count);

            if (cover == null) return null;

            foreach (var take in cover) used.Add(take.InstanceId);

            takes.AddRange(cover);
        }

        return takes;
    }

    /// <summary>
    /// 扣掉其他灶已留的料、加回本灶队列后，还能再钉死几锅（不含眼前这一锅）。
    /// 连续 PlanPinned + Without，不用件数相除；无 Stacking 一次会整堆留走。空/null Pin 立即返回 0。
    /// 上限是 Limit - Occupied：队列满则 0，免得次数器出现后再 toast 只能做这一锅。
    /// </summary>
    public static int ExtraCopies(Kitchen kitchen, CookQueue queue, long stoveId, IReadOnlyList<PinNeed> pin, bool isSpoilingFirst, bool isByUnit, int maxFood)
    {
        if (pin is not { Count: > 0 }) return 0;

        var room = CookQueue.Limit - queue.Occupied(stoveId);

        if (room <= 0) return 0;

        var reservation = Reservation.Of(kitchen, queue, isSpoilingFirst, isByUnit);
        var left = reservation.Left;
        var jobs = queue.For(stoveId);

        for (var index = 0; index < jobs.Count; index++)
        {
            foreach (var pot in reservation.Pots(stoveId, index))
            {
                if (pot != null) left = PutBack(left, pot, isByUnit, kitchen.Stock);
            }
        }

        var copies = 0;

        while (copies < room)
        {
            var takes = PlanPinned(left, pin, isSpoilingFirst);

            if (takes == null) break;

            var slots = takes.Sum(take => isByUnit || take.IsByUse ? take.Units : 1);

            if (slots > maxFood) break;

            left = Reservation.Without(left, takes, isByUnit);
            copies++;
        }

        return copies;
    }

    /// <summary>连做上限：眼前一锅加上 ExtraCopies。</summary>
    public static int ChainMax(Kitchen kitchen, CookQueue queue, long stoveId, IReadOnlyList<PinNeed> pin, bool isSpoilingFirst, bool isByUnit, int maxFood) =>
        1 + ExtraCopies(kitchen, queue, stoveId, pin, isSpoilingFirst, isByUnit, maxFood);

    /// <summary>
    /// 按当前锅钉死食材计划连做。remaining = min(n-1, ExtraCopies, Limit-Occupied)；
    /// remaining 大于 0 才带 Job。QueuedPot 且非火锅才开第 1 锅。
    /// </summary>
    public static ChainPlan PlanChain(Kitchen kitchen, CookQueue queue, long stoveId, int n, bool isSpoilingFirst, bool isChinese)
    {
        var failed = new ChainPlan(0, null, Texts.ChainFailed.Pick(isChinese), false);

        if (kitchen.Stove is not { } stove) return failed;
        if (stove.IsHotPot) return failed;
        if (!new StartWant.QueuedPot().IsMetBy(stove, pending: null)) return failed;

        var recipeIds = stove.Forecasts
            .Where(forecast => forecast.RecipeId != 0 && forecast.RecipeId != Recipe.DarkFood)
            .Select(forecast => forecast.RecipeId)
            .Where(id => kitchen.Book.Recipes.ContainsKey(id))
            .ToList();
        var pin = PinFromPot(stove);

        if (recipeIds.Count == 0 || pin.Count == 0) return failed;

        var extra = ExtraCopies(kitchen, queue, stoveId, pin, isSpoilingFirst, stove.SlotsByUnit, stove.MaxFood);
        var slots = CookQueue.Limit - queue.Occupied(stoveId);
        var wanted = System.Math.Max(0, n - 1);
        var remaining = System.Math.Min(wanted, System.Math.Min(extra, slots));
        var job = remaining > 0 ? QueueJob.Pinned(recipeIds, pin, remaining) : null;

        return new ChainPlan(remaining, job, ChainMessage(remaining, wanted, extra, slots, isChinese), true);
    }

    /// <summary>remaining 大于 0 用 Chained/Capped；为 0 用只做这一锅。并列时优先队列满。</summary>
    private static string ChainMessage(int remaining, int wanted, int extra, int slots, bool isChinese)
    {
        if (remaining > 0)
        {
            if (remaining == wanted) return Texts.Chained.Say(isChinese, remaining);
            if (extra < slots) return Texts.ChainCappedFood.Say(isChinese, remaining);

            return Texts.ChainCappedFull.Say(isChinese, remaining);
        }

        return slots <= extra ? Texts.ChainOnlyThisFull.Pick(isChinese) : Texts.ChainOnlyThisFood.Pick(isChinese);
    }

    /// <summary>锅内按 ItemId 升序合并的钉死需求；Count=0 的堆不计。</summary>
    public static IReadOnlyList<PinNeed> PinFromPot(Stove stove) =>
        stove.Pot
            .Where(stack => stack.Count > 0)
            .GroupBy(stack => stack.ItemId)
            .OrderBy(group => group.Key)
            .Select(group => new PinNeed(group.Key, group.Sum(stack => stack.Count)))
            .ToList();

    /// <summary>把本灶已留的 takes 加回库存；堆已从 Left 消失时按原库存补回元数据。</summary>
    private static Kitchen PutBack(Kitchen left, IReadOnlyList<Take> takes, bool isByUnit, IReadOnlyList<Stack> original)
    {
        var units = takes.GroupBy(take => take.InstanceId).ToDictionary(group => group.Key, group => group.Sum(take => isByUnit || take.IsByUse ? take.Units : take.Count));
        var stock = left.Stock.ToList();

        foreach (var (id, used) in units)
        {
            var index = stock.FindIndex(stack => stack.InstanceId == id);

            if (index >= 0) stock[index] = stock[index] with { Count = stock[index].Count + used };
            else stock.Add(original.First(stack => stack.InstanceId == id) with { Count = used });
        }

        return left with { Stock = stock };
    }

    /// <summary>Fresh stacks in the order a fill uses them; food that keeps comes last when spoiling first, first otherwise.</summary>
    private static IEnumerable<Stack> Ordered(IEnumerable<Stack> stacks, bool isSpoilingFirst)
    {
        var fresh = stacks.Where(stack => !stack.IsSpoiled && stack.Count > 0);
        var ordered = isSpoilingFirst
            ? fresh.OrderBy(stack => stack.HoursLeft ?? double.MaxValue)
            : fresh.OrderByDescending(stack => stack.HoursLeft ?? double.MaxValue);

        return ordered.ThenBy(stack => stack.InstanceId);
    }

    /// <summary>
    /// The first stacks, in order, whose units reach the want, or null when they all together fall short. Each take
    /// wants only the units still missing, so the last stack gives part of itself when units go in one at a time.
    /// </summary>
    private static List<Take>? Cover(IEnumerable<Stack> ordered, int want)
    {
        var takes = new List<Take>();
        var units = 0;

        foreach (var stack in ordered)
        {
            if (units >= want) break;

            var wanted = System.Math.Min(stack.Count, want - units);

            takes.Add(new Take(stack.InstanceId, stack.OwnerId, stack.ItemId, stack.Count, wanted, stack.IsByUse));
            units += wanted;
        }

        return units >= want ? takes : null;
    }

    /// <summary>How many takes went in in full; it stops at the first the game refused, or gave short.</summary>
    internal static int MoveIn(ICookGame game, IReadOnlyList<Take> takes, long workbenchId)
    {
        var moved = 0;

        foreach (var take in takes)
        {
            if (game.MoveUnits(take.InstanceId, take.OwnerId, workbenchId, take.Units) < take.Units) break;

            moved++;
        }

        return moved;
    }

    /// <summary>A press needs a loaded game with a stove's cooking panel open and not cooking.</summary>
    private static Reached Reach(ICookGame game, bool isChinese) => game.Read() switch
    {
        CookRead.Ready { Kitchen: { Stove: { IsCooking: true } } } => new Reached.Refused(No(Texts.Cooking, isChinese)),
        CookRead.Ready { Kitchen: { Stove: { } stove } kitchen } => new Reached.Open(kitchen, stove),
        CookRead.Ready => new Reached.Refused(No(Texts.NoStove, isChinese)),
        CookRead.NotReady notReady => new Reached.Refused(new Pressed(false, Texts.NotReady.Say(isChinese, notReady.Reason))),
        _ => new Reached.Refused(No(Texts.NoGame, isChinese)),
    };

    private static Pressed No(Phrase phrase, bool isChinese) => new(false, phrase.Pick(isChinese));

    private abstract record Reached
    {
        private Reached()
        {
        }

        public sealed record Open(Kitchen Kitchen, Stove Stove) : Reached;

        public sealed record Refused(Pressed Pressed) : Reached;
    }
}
