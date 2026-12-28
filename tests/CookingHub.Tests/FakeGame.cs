using CookingHub.Core;

namespace CookingHub.Tests;

/// <summary>
/// A small kitchen with the game's quality rules: grain and meat to cook with, two seasonings, and recipes of every kind
/// the finder tells apart. Moving a stack really moves it, so a press can be judged by what ends up in the pot.
/// </summary>
internal sealed class FakeGame : ICookGame
{
    public const int Grain = 1;
    public const int Meat = 2;
    public const int Seasoning = QualityRules.SeasoningType;

    public const int Rice = 10;
    public const int Wheat = 11;
    public const int Pork = 20;
    public const int Salt = 30;
    public const int Pepper = 31;
    public const int Bowl = 900;
    public const int FancyBowl = 901;

    /// <summary>Exact: Rice and Pork. Learned from a book, not by level.</summary>
    public const int PorkRice = 1;

    /// <summary>Tag: any grain and any meat, and always a Fancy Bowl. Its tier 3 sibling wants the same types, so the dish varies.</summary>
    public const int StirFry = 2;

    public const int FancyStirFry = 3;

    /// <summary>Exact: three Pork, unlocked at cooking level 5.</summary>
    public const int Feast = 4;

    /// <summary>Hidden until cooking level 9.</summary>
    public const int Secret = 5;

    public const long Bag = 500;
    public const long Chest = 501;
    public const long Workbench = 600;
    public const long StoveId = 700;
    public const int Firewood = 40;

    public static readonly IReadOnlyList<int> Map = new[] { 0, 30, 60, 90 };

    /// <summary>
    /// The quality bonuses the game had before 1.2: fresh food and an exact recipe each add 10, spoiled food takes 20.
    /// Most tests use them, so every kind of bonus shows up in the odds.
    /// </summary>
    public static readonly QualityRules RulesWithFreshAndExact = QualityRules.Shipped with { Fresh = 10, Rotten = -20, Exact = 10 };

    public static readonly Cookbook Book = new(
        new Dictionary<int, Item>
        {
            [Rice] = new(Rice, "Rice", "Res/Item/rice.png", Grain, 5, true, new[] { 6, 0, 1, 0, 0 }),
            [Wheat] = new(Wheat, "Wheat", null, Grain, 5, true),
            [Pork] = new(Pork, "Pork", null, Meat, 2, true),
            [Salt] = new(Salt, "Salt", null, Seasoning, 0, true),
            [Pepper] = new(Pepper, "Pepper", null, Seasoning, 0, true),
            [Bowl] = new(Bowl, "Rice Bowl", "Res/Item/bowl.png", 0, 1, false, new[] { 10, 1, 2, 0, 0 }),
            [FancyBowl] = new(FancyBowl, "Fancy Bowl", "Res/Item/fancy.png", 0, 1, false, new[] { 40, 5, 8, 2, 1 }),
            [Firewood] = new(Firewood, "Firewood", null, 0, 0, false),
        },
        new Dictionary<int, Recipe>
        {
            [PorkRice] = R(PorkRice, "Pork Rice", specific: new[] { Rice, Pork }, outputs: new[] { Bowl, Bowl, Bowl, FancyBowl }),
            [StirFry] = R(StirFry, "Stir Fry", tags: new[] { Grain, Meat }, tier: 2, craftLevel: 1, outputs: new[] { FancyBowl, FancyBowl, FancyBowl, FancyBowl }),
            [FancyStirFry] = R(FancyStirFry, "Fancy Stir Fry", tags: new[] { Meat, Grain }, tier: 3, craftLevel: 1),
            [Feast] = R(Feast, "Feast", specific: new[] { Pork, Pork, Pork }, craftLevel: 5),
            [Secret] = R(Secret, "Secret", specific: new[] { Rice }, craftLevel: 1, showLevel: 9),
            [Recipe.DarkFood] = R(Recipe.DarkFood, "Dark Food", specific: new[] { Rice }, craftLevel: 1),
        },
        new[] { new FoodType(Grain, "Grain", null), new FoodType(Meat, "Meat", null), new FoodType(Seasoning, "Seasoning", null) },
        RulesWithFreshAndExact);

    public int Level { get; set; } = 2;

    /// <summary>The cooking level from which one pot cooks several dishes.</summary>
    public int MultiPotLevel { get; set; } = Core.Kitchen.ShippedMultiPotLevel;

    /// <summary>Each unit of a stack takes its own pot slot, as with the Stacking mod: a stack goes in a unit at a time.</summary>
    public bool SlotsByUnit { get; set; }

    /// <summary>Where each stack in the pot was moved in from.</summary>
    public Dictionary<long, long> Origins { get; } = new();

    private long _nextId = 10_000;

    public List<int> Cooked { get; } = new();

    public List<int> CraftUnlocked { get; } = new() { PorkRice };

    /// <summary>The player's food outside the pot, in the bag and the chest.</summary>
    public List<Stack> Stock { get; } = new();

    public List<Stack> Pot { get; } = new();

    /// <summary>The dishes the open cooking screen forecasts for the pot, main dish first.</summary>
    public List<Forecast> Forecasts { get; } = new();

    public bool IsStoveOpen { get; set; } = true;

    public bool IsCooking { get; set; }

    public bool IsHotPot { get; set; }

    public int MaxFood { get; set; } = 6;

    public IReadOnlyCollection<int>? Allowed { get; set; }

    /// <summary>False for a cooker with no fire, like a juicer.</summary>
    public bool BurnsFuel { get; set; } = true;

    /// <summary>True for a power station whose fuel is only a backup, like Kitchen Expanded's Professional Stove.</summary>
    public bool IsFuelBackup { get; set; }

    public int FuelSlots { get; set; } = 4;

    public int FuelUsed { get; set; } = 1;

    /// <summary>The fuel kinds the stove burns now; empty means none was ever put in.</summary>
    public List<int> FuelPreferred { get; } = new() { Firewood };

    /// <summary>The player's fuel of the preferred kinds, in the bag and the chest.</summary>
    public List<Stack> FuelStock { get; } = new();

    /// <summary>Fuel stacks the game refuses to burn.</summary>
    public HashSet<long> FuelStuck { get; } = new();

    public CookRead? Override { get; set; }

    /// <summary>Home stoves that are not cooking and hold nothing, for the queue. Each one's pot is in IdlePots.</summary>
    public List<IdleStove> Idle { get; } = new();

    /// <summary>What went into each idle stove's pot, by its workbench id.</summary>
    public Dictionary<long, List<Stack>> IdlePots { get; } = new();

    /// <summary>Each start the queue asked for: the stove, and the recipe ids it passed.</summary>
    public List<(long StoveId, IReadOnlyList<int> RecipeIds)> Started { get; } = new();

    /// <summary>The game does not start a stove, as when the pot turns out to be no recipe.</summary>
    public bool RefusesStart { get; set; }

    /// <summary>An idle home stove with an empty pot, its workbench id the same as its own as in the game.</summary>
    public IdleStove AddIdle(long stoveId, string name, bool isOpen = false, bool hasHeat = true, IReadOnlyCollection<int>? allowed = null, int maxFood = 6)
    {
        var idle = new IdleStove(new Stove(stoveId, stoveId, 0, maxFood, false, false, 0, allowed, Array.Empty<Stack>(), Array.Empty<Forecast>(), name), isOpen, hasHeat);

        Idle.Add(idle);
        IdlePots[stoveId] = new List<Stack>();

        return idle;
    }

    public IReadOnlyList<IdleStove> IdleStoves() => Idle.ToList();

    public bool Start(long furnitureId, IReadOnlyList<int> recipeIds)
    {
        Started.Add((furnitureId, recipeIds));

        return !RefusesStart;
    }

    /// <summary>Stacks the game refuses to move.</summary>
    public HashSet<long> Stuck { get; } = new();

    /// <summary>A recipe the game lists from cooking level 1 unless showLevel says otherwise; 0 lists it only once learned.</summary>
    public static Recipe R(int id, string name, int[]? specific = null, int[]? tags = null, int tier = 2, int craftLevel = 0, int showLevel = 1, int[]? outputs = null, int group = 0) =>
        new(id, name, specific ?? Array.Empty<int>(), tags ?? Array.Empty<int>(), tier, Map, craftLevel, showLevel, 60, outputs ?? new[] { Bowl, Bowl, Bowl, Bowl }, group);

    public static Stack S(long instanceId, int itemId, int count = 1, double? hours = 48, bool isSpoiled = false, long owner = Bag) =>
        new(instanceId, itemId, count, owner, owner == Bag ? "Bag" : "Chest", hours, isSpoiled);

    /// <summary>One item used a little at a time, with that many uses left: each use goes in the pot as an item of its own.</summary>
    public static Stack Uses(long instanceId, int itemId, int uses, long owner = Bag) => S(instanceId, itemId, uses, owner: owner) with { IsByUse = true };

    public Kitchen Kitchen() =>
        new(Book, Level, Cooked, CraftUnlocked, Stock.ToList(), IsStoveOpen ? OpenStove() : null, MultiPotLevel);

    private Stove OpenStove() =>
        new(StoveId, Workbench, Bag, MaxFood, IsHotPot, IsCooking, 0, Allowed, Pot.ToList(), Forecasts.ToList(), "Stove", 1f, 0, BurnsFuel ? new Fuel(FuelSlots, FuelUsed, FuelPreferred.ToList(), FuelStock.ToList(), IsFuelBackup) : null, SlotsByUnit);

    public bool IsLoaded() => Override is not CookRead.NoGame;

    public CookRead Read() => Override ?? new CookRead.Ready(Kitchen());

    public bool MoveStack(long instanceId, long fromOwnerId, long toOwnerId)
    {
        if (Stuck.Contains(instanceId)) return false;

        var from = fromOwnerId == Workbench ? Pot : Stock;
        var stack = from.FirstOrDefault(s => s.InstanceId == instanceId && s.OwnerId == fromOwnerId);

        if (stack == null) return false;

        from.Remove(stack);

        if (toOwnerId == Workbench) Pot.Add(stack with { OwnerId = Workbench, Place = "Pot" });
        else if (IdlePots.TryGetValue(toOwnerId, out var idlePot)) idlePot.Add(stack with { OwnerId = toOwnerId, Place = "Pot" });
        else Stock.Add(stack with { OwnerId = toOwnerId, Place = toOwnerId == Bag ? "Bag" : "Chest" });

        if (toOwnerId == Workbench) Origins[instanceId] = fromOwnerId;

        return true;
    }

    /// <summary>
    /// Moves units into the pot. With SlotsByUnit each unit goes in alone: it keeps the stack's id, and the rest stays
    /// behind under a new id, the way Stacking splits a stack. Otherwise the stack goes in whole.
    /// </summary>
    public int MoveUnits(long instanceId, long fromOwnerId, long toOwnerId, int units)
    {
        var stack = Stock.FirstOrDefault(s => s.InstanceId == instanceId && s.OwnerId == fromOwnerId);

        if (stack == null || Stuck.Contains(instanceId)) return 0;
        if (stack.IsByUse && toOwnerId == Workbench) return MoveUses(stack, fromOwnerId, units);
        if (!SlotsByUnit || toOwnerId != Workbench) return MoveStack(instanceId, fromOwnerId, toOwnerId) ? stack.Count : 0;

        var moved = 0;

        while (moved < units && stack != null)
        {
            Stock.Remove(stack);
            Pot.Add(stack with { Count = 1, OwnerId = Workbench, Place = "Pot" });
            Origins[stack.InstanceId] = fromOwnerId;
            moved++;

            if (stack.Count == 1) break;

            stack = stack with { InstanceId = _nextId++, Count = stack.Count - 1 };
            Stock.Add(stack);
        }

        return moved;
    }

    /// <summary>
    /// The game's split for cooking: each use leaves as a new one-use item, and the item keeps its id until its last use
    /// goes in. Each lands in the pot as an item of its own, never merged into one already there.
    /// </summary>
    private int MoveUses(Stack stack, long fromOwnerId, int units)
    {
        var moved = 0;

        while (moved < units && stack.Count > 0)
        {
            var pieceId = stack.Count == 1 ? stack.InstanceId : _nextId++;

            Stock.Remove(stack);
            Pot.Add(stack with { InstanceId = pieceId, Count = 1, OwnerId = Workbench, Place = "Pot", IsByUse = false });
            Origins[pieceId] = fromOwnerId;
            moved++;
            stack = stack with { Count = stack.Count - 1 };

            if (stack.Count > 0) Stock.Add(stack);
        }

        return moved;
    }

    public long? OriginOf(long instanceId) => Origins.TryGetValue(instanceId, out var origin) ? origin : null;

    /// <summary>Burns one unit of the stack into a new fuel slot, the way Furniture.OnCookingFuelAdd does.</summary>
    public bool AddFuel(long furnitureId, long instanceId)
    {
        var stack = FuelStock.FirstOrDefault(s => s.InstanceId == instanceId);

        if (furnitureId != StoveId || stack == null || FuelStuck.Contains(instanceId) || FuelUsed >= FuelSlots) return false;

        FuelStock.Remove(stack);

        if (stack.Count > 1) FuelStock.Add(stack with { Count = stack.Count - 1 });

        FuelUsed++;

        return true;
    }
}
