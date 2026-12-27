using System.Collections.Generic;
using System.Linq;

namespace CookingHub.Core;

/// <summary>What the cooking screen says about the food in the open stove's pot.</summary>
public static class PotLayout
{
    /// <summary>The most other foods offered for one pot stack.</summary>
    public const int MostAlternatives = 12;

    /// <summary>
    /// True when the pot holds food and the screen forecasts no dish but dark food, so the game cooks a Struggle Meal
    /// from all of it (Furniture.SettleCookingResult with nothing matched). A hot pot cooks whatever it holds, so it
    /// never counts.
    /// </summary>
    public static bool IsStruggleMeal(Stove stove) =>
        !stove.IsHotPot && stove.PotCount > 0 && stove.Forecasts.All(forecast => forecast.RecipeId == Recipe.DarkFood);

    /// <summary>
    /// The foods in the pot that none of the forecast dishes uses, by item id, seasonings aside. The game hands these
    /// back to the player when the dishes finish (Furniture.SettleCookingResult: ItemManager.TryMergeIntoOwner, then
    /// QuickMoveItem). Seasonings are left out because the game uses up spare seasonings too while its seasoning
    /// bonus is on. Empty when no real dish is forecast.
    /// </summary>
    public static IReadOnlyList<int> Spare(Kitchen kitchen, Stove stove)
    {
        var dishes = stove.Forecasts
            .Where(forecast => forecast.RecipeId != Recipe.DarkFood)
            .Select(forecast => kitchen.Book.Recipes.TryGetValue(forecast.RecipeId, out var recipe) ? recipe : null)
            .OfType<Recipe>()
            .ToList();

        if (dishes.Count == 0) return System.Array.Empty<int>();

        var items = new HashSet<int>(dishes.SelectMany(dish => dish.Specific));
        var types = new HashSet<int>(dishes.SelectMany(dish => dish.Tags));

        return stove.Pot
            .Select(stack => stack.ItemId)
            .Distinct()
            .Where(id => !items.Contains(id) && kitchen.Book.TypeOf(id) is var type && type != QualityRules.SeasoningType && !types.Contains(type))
            .ToList();
    }

    /// <summary>
    /// Other foods of the same food type that the player has fresh in their bag or storage, by item id, at most
    /// <see cref="MostAlternatives"/>. Empty for an item with no food type.
    /// </summary>
    public static IReadOnlyList<int> Alternatives(Kitchen kitchen, int itemId)
    {
        var type = kitchen.Book.TypeOf(itemId);

        if (type <= 0) return System.Array.Empty<int>();

        return kitchen.Stock
            .Where(stack => !stack.IsSpoiled && stack.Count > 0 && stack.ItemId != itemId && kitchen.Book.Items.TryGetValue(stack.ItemId, out var item) && item.CanCook && item.Type == type)
            .Select(stack => stack.ItemId)
            .Distinct()
            .OrderBy(id => id)
            .Take(MostAlternatives)
            .ToList();
    }
}
