using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>
/// Seasonings go in beside a dish's own food to raise its quality, without ever turning the pot into another dish,
/// using food a queued dish needs, or keeping a dish out of the pot.
/// </summary>
public class SeasonerTests
{
    private const int Broth = 50;
    private const int Platter = 51;
    private const long Kitchen = 800;

    private static FakeGame Stocked(params Stack[] seasonings)
    {
        var game = new FakeGame { Stock = { S(1, Rice), S(2, Pork) } };

        game.Stock.AddRange(seasonings);

        return game;
    }

    private static List<long> InPot(FakeGame game) => game.Pot.Select(stack => stack.InstanceId).OrderBy(id => id).ToList();

    private static Pressed Load(FakeGame game, int recipeId, CookQueue? queue = null) =>
        CookRun.Fill(game, recipeId, isSpoilingFirst: true, isChinese: false, queue, isSeasoning: true);

    private static List<int> Picked(Kitchen kitchen, int recipeId, params Take[] takes) =>
        new Seasoner(kitchen, kitchen.Stove!, true).Pick(new[] { kitchen.Book.Recipes[recipeId] }, kitchen.Stove!.Pot, takes).Select(take => take.ItemId).ToList();

    private static Take One(long id, int itemId) => new(id, Bag, itemId, 1, 1);

    private static Kitchen With(Kitchen kitchen, params Recipe[] recipes)
    {
        var all = kitchen.Book.Recipes.ToDictionary(pair => pair.Key, pair => pair.Value);

        foreach (var recipe in recipes) all[recipe.Id] = recipe;

        return kitchen with { Book = new Cookbook(kitchen.Book.Items, all, kitchen.Book.Types, kitchen.Book.Rules) };
    }

    [Fact]
    public void Load_adds_the_seasonings_closest_to_spoiling_until_the_pot_is_full()
    {
        var game = Stocked(S(3, Salt, hours: 90), S(4, Pepper, hours: 10), S(5, Salt, hours: 20, owner: Chest));

        game.MaxFood = 4;

        Assert.True(Load(game, PorkRice).IsDone);
        Assert.Equal(new long[] { 1, 2, 4, 5 }, InPot(game));
    }

    [Fact]
    public void Load_seasons_on_an_oven_and_a_hot_pot_gets_none()
    {
        var oven = Stocked(S(3, Salt));
        var hotPot = Stocked(S(3, Salt));

        oven.BurnsFuel = false;
        hotPot.IsHotPot = true;

        Assert.True(Load(oven, PorkRice).IsDone);
        Assert.Equal(new long[] { 1, 2, 3 }, InPot(oven));
        Assert.Empty(Picked(hotPot.Kitchen(), PorkRice, One(1, Rice), One(2, Pork)));
    }

    [Fact]
    public void Load_leaves_seasonings_alone_when_the_setting_is_off()
    {
        var game = Stocked(S(3, Salt));

        CookRun.Fill(game, PorkRice, true, false);

        Assert.Equal(new long[] { 1, 2 }, InPot(game));
    }

    [Fact]
    public void Spoiled_seasonings_stay_out()
    {
        var game = Stocked(S(3, Salt, hours: 0, isSpoiled: true));

        Load(game, PorkRice);

        Assert.Equal(new long[] { 1, 2 }, InPot(game));
    }

    [Fact]
    public void No_seasoning_is_used_once_the_dish_cannot_get_better()
    {
        var kitchen = Stocked(S(3, Salt), S(4, Pepper)).Kitchen();
        var sure = new QualityRules(100, 0, 18, 0.5f, 100, QualityRules.Shipped.Floors);
        var easy = kitchen with { Book = new Cookbook(kitchen.Book.Items, kitchen.Book.Recipes, kitchen.Book.Types, sure) };

        Assert.Empty(Picked(easy, PorkRice, One(1, Rice), One(2, Pork)));
    }

    [Fact]
    public void A_seasoning_that_makes_the_pot_another_dish_is_skipped()
    {
        var kitchen = With(
            Stocked(S(3, Salt, hours: 1), S(4, Pepper)).Kitchen(),
            R(Broth, "Broth", specific: new[] { Rice, Pork, Salt }, craftLevel: 1));

        Assert.Equal(new[] { Pepper }, Picked(kitchen, PorkRice, One(1, Rice), One(2, Pork)));
    }

    [Fact]
    public void A_recipe_the_player_has_not_unlocked_does_not_block_a_seasoning()
    {
        var kitchen = With(
            Stocked(S(3, Salt)).Kitchen(),
            R(Broth, "Broth", specific: new[] { Rice, Pork, Salt }, craftLevel: 9));

        Assert.Equal(new[] { Salt }, Picked(kitchen, PorkRice, One(1, Rice), One(2, Pork)));
    }

    [Fact]
    public void A_smaller_recipe_that_uses_the_seasoning_loses_to_the_dish_and_does_not_block_it()
    {
        var kitchen = With(
            Stocked(S(3, Salt), S(4, Wheat)).Kitchen(),
            R(Broth, "Salt Tea", specific: new[] { Rice, Salt }, craftLevel: 1),
            R(Platter, "Platter", specific: new[] { Rice, Pork, Wheat }, craftLevel: 1));

        Assert.Equal(new[] { Salt }, Picked(kitchen, Platter, One(1, Rice), One(2, Pork), One(4, Wheat)));
    }

    [Fact]
    public void A_seasoning_pricier_than_a_mixs_food_is_skipped_since_the_priciest_food_picks_the_version()
    {
        var kitchen = Stocked(S(3, Salt, hours: 1), S(4, Pepper)).Kitchen();
        var items = kitchen.Book.Items.ToDictionary(pair => pair.Key, pair => pair.Value);

        items[Pork] = items[Pork] with { PriceRank = 2 };
        items[Salt] = items[Salt] with { PriceRank = 3 };
        items[Pepper] = items[Pepper] with { PriceRank = 1 };

        var priced = kitchen with { Book = new Cookbook(items, kitchen.Book.Recipes, kitchen.Book.Types, kitchen.Book.Rules) };

        Assert.Equal(new[] { Pepper }, Picked(priced, StirFry, One(1, Rice), One(2, Pork)));
        Assert.Equal(new[] { Salt, Pepper }, Picked(priced, PorkRice, One(1, Rice), One(2, Pork)));
    }

    [Fact]
    public void A_seasoning_the_game_refuses_to_move_still_leaves_the_dish_loaded()
    {
        var game = Stocked(S(3, Salt));

        game.Stuck.Add(3);

        Assert.True(Load(game, PorkRice).IsDone);
        Assert.Equal(new long[] { 1, 2 }, InPot(game));
    }

    [Fact]
    public void A_second_dish_takes_the_slots_spare_seasonings_hold()
    {
        var game = Stocked(S(5, Salt));

        game.Level = Core.Kitchen.ShippedMultiPotLevel;
        game.MaxFood = 5;
        game.Pot.AddRange(new[] { S(9, Wheat, owner: Workbench), S(8, Pork, owner: Workbench), S(7, Salt, owner: Workbench), S(6, Pepper, owner: Workbench) });
        game.Forecasts.Add(new Forecast(StirFry, false, true));

        var pressed = Load(game, PorkRice);

        Assert.True(pressed.IsDone);
        Assert.Equal("Added Pork Rice to the pot as one more dish.", pressed.Message);
        Assert.Subset(InPot(game).ToHashSet(), new HashSet<long> { 1, 2, 8, 9 });
        Assert.Equal(5, game.Pot.Count);
    }

    [Fact]
    public void Repeat_last_seasons_the_dish_too()
    {
        var game = Stocked(S(3, Salt));
        var last = new LastCooked(new Dictionary<long, int> { [StoveId] = PorkRice }, null, null, false);

        CookRun.Repeat(game, last, true, false, isSeasoning: true);

        Assert.Contains(3L, InPot(game));
    }

    [Fact]
    public void A_queued_dish_is_seasoned_and_started_as_itself()
    {
        var game = Stocked(S(3, Salt));

        game.IsStoveOpen = false;
        game.AddIdle(Kitchen, "Kitchen Stove");
        QueueCook.Run(game, game.IdleStoves(), CookQueue.Empty.Add(Kitchen, PorkRice), true, false, isSeasoning: true);

        Assert.Equal(new long[] { 1, 2, 3 }, game.IdlePots[Kitchen].Select(stack => stack.InstanceId).OrderBy(id => id));
        Assert.Equal(new[] { PorkRice }, Assert.Single(game.Started).RecipeIds);
    }

    [Fact]
    public void The_odds_on_a_card_are_the_odds_Load_gives()
    {
        var game = Stocked(S(3, Salt), S(4, Pepper));
        var kitchen = game.Kitchen();
        var recipe = kitchen.Book.Recipes[PorkRice];
        var shown = new Seasoner(kitchen, kitchen.Stove!, true).OddsOf(recipe)!;

        Load(game, PorkRice);

        var after = game.Kitchen();
        var cooked = Quality.For(after.Book.Rules, after.Level, recipe, Advice.MixOf(after, after.Stove!));

        Assert.Equal(cooked.Chances, shown.Chances);
        Assert.True(shown.Of(Tier.Perfect) > Finder.PlainOdds(kitchen, recipe, 0)!.Of(Tier.Perfect));
    }
}
