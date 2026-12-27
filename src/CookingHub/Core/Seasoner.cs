using System.Collections.Generic;
using System.Linq;

namespace CookingHub.Core;

/// <summary>
/// Picks the seasonings that go in a pot beside a dish's own food. Every seasoning in the pot raises the quality of
/// every dish in it, each one half as much as the one before (Furniture.RollCookingQuality), and takes a slot of its
/// own. The game cooks whatever recipe fits the pot best (Reducer_Web_Cooking.SelectBestMatchedRecipe), so a seasoning
/// that some other recipe asks for could turn the pot into another dish: those are left out.
/// </summary>
public sealed class Seasoner
{
    private const double LeastGain = 1e-9;

    private readonly Kitchen _kitchen;
    private readonly Stove _stove;
    private readonly System.Lazy<FreshFood> _fresh;
    private readonly List<Stack> _seasonings;
    private readonly Dictionary<int, List<Recipe>> _users = new();

    /// <param name="kitchen">The kitchen without the food set aside for queued dishes.</param>
    public Seasoner(Kitchen kitchen, Stove stove, bool isSpoilingFirst)
    {
        _kitchen = kitchen;
        _stove = stove;
        _fresh = new System.Lazy<FreshFood>(() => CookRun.InOrder(kitchen, isSpoilingFirst));
        _seasonings = kitchen.Stock
            .Where(stack => !stack.IsSpoiled && stack.Count > 0 && IsSeasoning(kitchen.Book, stack.ItemId) && kitchen.Book.Items[stack.ItemId].CanCook)
            .OrderBy(stack => stack.HoursLeft ?? double.MaxValue)
            .ThenBy(stack => stack.InstanceId)
            .ToList();
    }

    /// <summary>
    /// The seasonings to add once the takes are in the pot with what it already holds, closest to spoiling first. It
    /// stops when the pot is full or one more would not make any of the dishes better.
    /// </summary>
    public IReadOnlyList<Take> Pick(IReadOnlyList<Recipe> dishes, IReadOnlyList<Stack> pot, IReadOnlyList<Take> takes)
    {
        var picks = new List<Take>();
        var free = _stove.MaxFood - pot.Count - CookRun.Slots(_stove, takes);

        if (_stove.IsHotPot || free <= 0 || _seasonings.Count == 0) return picks;

        var held = Held(pot, takes);
        var taken = takes.GroupBy(take => take.InstanceId).ToDictionary(group => group.Key, group => group.Sum(UnitsIn));
        var mix = MixOf(pot, takes);
        var score = Score(dishes, mix);

        foreach (var stack in _seasonings)
        {
            var units = 0;

            for (var left = Usable(stack, taken.GetValueOrDefault(stack.InstanceId)); left > 0 && free > 0; left--)
            {
                var next = Score(dishes, mix with { Seasonings = mix.Seasonings + 1 });

                if (next - score < LeastGain) return Added(picks, stack, units);
                if (!KeepsDishes(stack.ItemId, dishes, held)) break;

                mix = mix with { Seasonings = mix.Seasonings + 1 };
                score = next;
                held[stack.ItemId] = held.GetValueOrDefault(stack.ItemId) + 1;
                units++;
                free--;
            }

            Added(picks, stack, units);
        }

        return picks;
    }

    /// <summary>The odds of a dish loaded into an empty pot with the seasonings Pick adds, or of its food alone when the food falls short.</summary>
    public Odds? OddsOf(Recipe recipe)
    {
        if (!recipe.HasOdds) return null;
        if (CookRun.Plan(_fresh.Value, recipe) is not { } takes) return Finder.PlainOdds(_kitchen, recipe, _stove.QualityBonus);

        var none = System.Array.Empty<Stack>();
        var mix = MixOf(none, takes);
        var added = Pick(new[] { recipe }, none, takes).Sum(take => take.Units);

        return Quality.For(_kitchen.Book.Rules, _kitchen.Level, recipe, mix with { Seasonings = mix.Seasonings + added });
    }

    /// <summary>The first seasoning the pot does not hold yet that leaves the dishes it makes as they are, or null.</summary>
    public int? NewKindFor(IReadOnlyList<Recipe> dishes, IReadOnlyList<Stack> pot)
    {
        var held = Held(pot, System.Array.Empty<Take>());

        foreach (var stack in _seasonings)
        {
            if (!held.ContainsKey(stack.ItemId) && KeepsDishes(stack.ItemId, dishes, held)) return stack.ItemId;
        }

        return null;
    }

    /// <summary>The seasonings in the pot that none of its dishes asks for.</summary>
    public static IReadOnlyList<Stack> Spare(Cookbook book, IReadOnlyList<Recipe> dishes, IReadOnlyList<Stack> pot)
    {
        var named = Counts(dishes.SelectMany(dish => dish.Specific));
        var anyKind = dishes.Where(dish => !dish.IsExact).Sum(dish => dish.Tags.Count(tag => tag == QualityRules.SeasoningType));
        var spare = new List<Stack>();

        foreach (var stack in pot.Where(stack => IsSeasoning(book, stack.ItemId)))
        {
            if (named.GetValueOrDefault(stack.ItemId) > 0) named[stack.ItemId]--;
            else if (anyKind > 0) anyKind--;
            else spare.Add(stack);
        }

        return spare;
    }

    /// <summary>The dishes the open screen forecasts for the pot, without dark food.</summary>
    public static IReadOnlyList<Recipe> DishesIn(Cookbook book, Stove stove) => stove.Forecasts
        .Where(forecast => forecast.RecipeId != Recipe.DarkFood)
        .Select(forecast => book.Recipes.TryGetValue(forecast.RecipeId, out var recipe) ? recipe : null)
        .OfType<Recipe>()
        .ToList();

    private static List<Take> Added(List<Take> picks, Stack stack, int units)
    {
        if (units > 0) picks.Add(new Take(stack.InstanceId, stack.OwnerId, stack.ItemId, stack.Count, units, stack.IsByUse));

        return picks;
    }

    /// <summary>
    /// How many units of a stack can go in one by one. A stack that only moves whole counts once however big it is, so
    /// only a single unit is worth its slot.
    /// </summary>
    private int Usable(Stack stack, int taken)
    {
        if (_stove.SlotsByUnit || stack.IsByUse) return stack.Count - taken;

        return stack.Count == 1 && taken == 0 ? 1 : 0;
    }

    private int UnitsIn(Take take) => _stove.SlotsByUnit || take.IsByUse ? take.Units : take.Count;

    private Dictionary<int, int> Held(IReadOnlyList<Stack> pot, IReadOnlyList<Take> takes)
    {
        var held = new Dictionary<int, int>();

        foreach (var stack in pot) held[stack.ItemId] = held.GetValueOrDefault(stack.ItemId) + stack.Count;
        foreach (var take in takes) held[take.ItemId] = held.GetValueOrDefault(take.ItemId) + UnitsIn(take);

        return held;
    }

    private PotMix MixOf(IReadOnlyList<Stack> pot, IReadOnlyList<Take> takes)
    {
        var seasonings = pot.Count(stack => IsSeasoning(_kitchen.Book, stack.ItemId))
            + CookRun.Slots(_stove, takes.Where(take => IsSeasoning(_kitchen.Book, take.ItemId)).ToList());

        return new PotMix(pot.Any(stack => stack.IsSpoiled), seasonings, _stove.QualityBonus, _kitchen.DifficultyQuality);
    }

    /// <summary>How good the dishes come out on average, summed: 0 for a sure Fail, 3 for a sure Perfect.</summary>
    private double Score(IReadOnlyList<Recipe> dishes, PotMix mix)
    {
        var score = 0.0;

        foreach (var dish in dishes)
        {
            if (!dish.HasOdds) continue;

            var chances = Quality.For(_kitchen.Book.Rules, _kitchen.Level, dish, mix).Chances;

            for (var tier = 0; tier < chances.Count; tier++) score += tier * chances[tier];
        }

        return score;
    }

    /// <summary>
    /// True when the pot still makes the same dishes with one more of the seasoning in it. The priciest food decides
    /// which of a food-type dish's versions the game cooks, so a pricier seasoning is out too.
    /// </summary>
    private bool KeepsDishes(int itemId, IReadOnlyList<Recipe> dishes, IReadOnlyDictionary<int, int> held)
    {
        if (dishes.Any(dish => !dish.IsExact) && RankOf(itemId) > PotRank(dishes, held)) return false;

        var after = new Dictionary<int, int>(held);

        after[itemId] = after.GetValueOrDefault(itemId) + 1;

        return !UsersOf(itemId).Any(recipe => Interferes(recipe, dishes, after));
    }

    /// <summary>
    /// The price rank a seasoning may not go above. With several dishes the game ranks what is left after each one, so
    /// the cheapest food in the pot sets it.
    /// </summary>
    private int PotRank(IReadOnlyList<Recipe> dishes, IReadOnlyDictionary<int, int> held)
    {
        var ranks = held.Keys.Select(RankOf).Where(rank => rank > 0).DefaultIfEmpty(0);

        return dishes.Count > 1 ? ranks.Min() : ranks.Max();
    }

    /// <summary>
    /// True when the game could cook this recipe out of the pot in place of a dish, or out of what a dish leaves over.
    /// The bigger recipe wins, and at the same size one that names its items beats one by food type. In Individual
    /// mode naming items comes first.
    /// </summary>
    private bool Interferes(Recipe recipe, IReadOnlyList<Recipe> dishes, IReadOnlyDictionary<int, int> held)
    {
        if (dishes.Any(dish => dish.Id == recipe.Id || IsSameMix(dish, recipe)) || !Fits(recipe, held)) return false;
        if (dishes.Count != 1) return true;

        var dish = dishes[0];
        var isBeaten = dish.IsExact
            ? recipe.IsExact ? recipe.Specific.Count < dish.Specific.Count : recipe.Tags.Count <= dish.Specific.Count
            : !recipe.IsExact && recipe.Tags.Count < dish.Tags.Count;

        return !isBeaten || Fits(recipe, held, dish);
    }

    private static bool IsSameMix(Recipe one, Recipe other) =>
        !one.IsExact && !other.IsExact && one.Tags.OrderBy(tag => tag).SequenceEqual(other.Tags.OrderBy(tag => tag));

    /// <summary>Whether the held food covers the recipe, after the food another dish uses is taken off.</summary>
    private bool Fits(Recipe recipe, IReadOnlyDictionary<int, int> held, Recipe? without = null)
    {
        if (recipe.IsExact)
        {
            var used = Counts(without?.Specific ?? System.Array.Empty<int>());

            return Counts(recipe.Specific).All(want => held.GetValueOrDefault(want.Key) - used.GetValueOrDefault(want.Key) >= want.Value);
        }

        var types = new Dictionary<int, int>();

        foreach (var (itemId, count) in held)
        {
            var type = _kitchen.Book.TypeOf(itemId);

            types[type] = types.GetValueOrDefault(type) + count;
        }

        if (without != null)
        {
            foreach (var type in without.IsExact ? without.Specific.Select(_kitchen.Book.TypeOf) : without.Tags) types[type] = types.GetValueOrDefault(type) - 1;
        }

        return Counts(recipe.Tags).All(want => types.GetValueOrDefault(want.Key) >= want.Value);
    }

    /// <summary>The recipes the player can cook on this stove that ask for the seasoning, by name or as any seasoning.</summary>
    private List<Recipe> UsersOf(int itemId)
    {
        if (_users.TryGetValue(itemId, out var known)) return known;

        return _users[itemId] = _kitchen.Book.Recipes.Values
            .Where(recipe => recipe.Id != Recipe.DarkFood
                && (recipe.IsExact ? recipe.Specific.Contains(itemId) : recipe.Tags.Contains(QualityRules.SeasoningType))
                && _stove.Takes(recipe.Id)
                && recipe.IsUnlocked(_kitchen.Level, _kitchen.CraftUnlocked))
            .ToList();
    }

    private int RankOf(int itemId) => _kitchen.Book.Items.TryGetValue(itemId, out var item) ? item.PriceRank : 0;

    private static bool IsSeasoning(Cookbook book, int itemId) => book.TypeOf(itemId) == QualityRules.SeasoningType;

    private static Dictionary<int, int> Counts(IEnumerable<int> ids) => ids.GroupBy(id => id).ToDictionary(group => group.Key, group => group.Count());
}
