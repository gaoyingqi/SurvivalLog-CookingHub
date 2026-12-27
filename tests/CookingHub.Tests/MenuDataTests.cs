using System.Text.Json;
using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>What C# works out for the picture menu: the overlay's layout, the catalog's extras, the pot and the swap.</summary>
public class MenuDataTests
{
    private static Stove StoveOf(Kitchen kitchen) => kitchen.Stove ?? throw new InvalidOperationException();

    private static List<long> InPot(FakeGame game) => game.Pot.Select(stack => stack.InstanceId).OrderBy(id => id).ToList();

    [Fact]
    public void Without_the_setting_the_overlay_and_the_catalog_are_what_they_were()
    {
        var kitchen = new FakeGame().Kitchen();

        using var overlay = JsonDocument.Parse(CookView.Overlay(kitchen, StoveOf(kitchen), isShowingOdds: true));
        using var catalog = JsonDocument.Parse(CatalogView.Write(Book));

        Assert.False(overlay.RootElement.TryGetProperty("layout", out _));
        Assert.All(catalog.RootElement.GetProperty("recipes").EnumerateArray(), recipe =>
        {
            Assert.False(recipe.TryGetProperty("uses", out _));
            Assert.False(recipe.TryGetProperty("mix", out _));
        });
    }

    [Fact]
    public void With_the_setting_the_catalog_names_what_each_recipe_uses_and_which_are_mixes()
    {
        using var catalog = JsonDocument.Parse(CatalogView.Write(Book, isPictureMenu: true));
        var recipes = catalog.RootElement.GetProperty("recipes").EnumerateArray().ToDictionary(recipe => recipe.GetProperty("id").GetInt32());

        Assert.Equal(new[] { Rice, Pork }, recipes[PorkRice].GetProperty("uses").EnumerateArray().Select(id => id.GetInt32()));
        Assert.False(recipes[PorkRice].GetProperty("mix").GetBoolean());
        Assert.Equal(new[] { Grain, Meat }, recipes[StirFry].GetProperty("tags").EnumerateArray().Select(id => id.GetInt32()));
        Assert.True(recipes[StirFry].GetProperty("mix").GetBoolean());
    }

    [Fact]
    public void With_the_setting_the_overlay_carries_the_pot_rules_and_the_players_needs()
    {
        var game = new FakeGame { Stock = { S(1, Rice), S(2, Wheat) }, Pot = { S(55, Rice, owner: Workbench) } };
        var kitchen = game.Kitchen() with { Stats = new PlayerStats(new[] { 1, 2, 3, 4, 5 }, new[] { 10, 20, 30, 40, 50 }) };

        using var overlay = JsonDocument.Parse(CookView.Overlay(kitchen, StoveOf(kitchen), isShowingOdds: true, isPictureMenu: true));
        var layout = overlay.RootElement.GetProperty("layout");

        Assert.Equal(game.MaxFood, layout.GetProperty("slots").GetInt32());
        Assert.Equal(kitchen.MultiPotLevel, layout.GetProperty("multiAt").GetInt32());
        Assert.Equal(kitchen.PickDishLevel, layout.GetProperty("modeAt").GetInt32());
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, layout.GetProperty("stats").GetProperty("now").EnumerateArray().Select(value => value.GetInt32()));
        Assert.Equal(new[] { 10, 20, 30, 40, 50 }, layout.GetProperty("stats").GetProperty("max").EnumerateArray().Select(value => value.GetInt32()));
        Assert.True(layout.GetProperty("struggle").GetBoolean());

        var stack = Assert.Single(layout.GetProperty("pot").EnumerateArray());

        Assert.Equal(55, stack.GetProperty("inst").GetInt64());
        Assert.Equal(new[] { Wheat }, stack.GetProperty("alts").EnumerateArray().Select(id => id.GetInt32()));
    }

    [Fact]
    public void Needs_the_game_did_not_give_are_sent_as_null()
    {
        var kitchen = new FakeGame().Kitchen();

        using var overlay = JsonDocument.Parse(CookView.Overlay(kitchen, StoveOf(kitchen), isShowingOdds: true, isPictureMenu: true));

        Assert.Equal(JsonValueKind.Null, overlay.RootElement.GetProperty("layout").GetProperty("stats").ValueKind);
    }

    [Fact]
    public void A_pot_cooks_a_Struggle_Meal_only_when_it_holds_food_and_no_dish_is_forecast()
    {
        var game = new FakeGame();

        Assert.False(PotLayout.IsStruggleMeal(StoveOf(game.Kitchen())), "an empty pot cooks nothing");

        game.Pot.Add(S(55, Rice, owner: Workbench));

        Assert.True(PotLayout.IsStruggleMeal(StoveOf(game.Kitchen())));

        game.Forecasts.Add(new Forecast(Recipe.DarkFood, true, true));

        Assert.True(PotLayout.IsStruggleMeal(StoveOf(game.Kitchen())), "the forecast of dark food is the Struggle Meal");

        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        Assert.False(PotLayout.IsStruggleMeal(StoveOf(game.Kitchen())));
        Assert.False(PotLayout.IsStruggleMeal(StoveOf(new FakeGame { Pot = { S(55, Rice, owner: Workbench) } }.Kitchen()) with { IsHotPot = true }), "a hot pot cooks whatever it holds");
    }

    [Fact]
    public void Spare_food_is_what_no_forecast_dish_uses_seasonings_aside()
    {
        var game = new FakeGame { Pot = { S(55, Rice, owner: Workbench), S(56, Wheat, owner: Workbench), S(57, Salt, owner: Workbench) } };

        Assert.Empty(PotLayout.Spare(game.Kitchen(), StoveOf(game.Kitchen())));

        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        Assert.Equal(new[] { Wheat }, PotLayout.Spare(game.Kitchen(), StoveOf(game.Kitchen())));

        game.Forecasts.Clear();
        game.Forecasts.Add(new Forecast(StirFry, false, true));

        Assert.Empty(PotLayout.Spare(game.Kitchen(), StoveOf(game.Kitchen())));
    }

    [Fact]
    public void Alternatives_are_other_fresh_food_of_the_same_type()
    {
        var game = new FakeGame { Stock = { S(1, Rice), S(2, Wheat), S(3, Wheat), S(4, Pork, isSpoiled: true) } };
        var kitchen = game.Kitchen();

        Assert.Equal(new[] { Wheat }, PotLayout.Alternatives(kitchen, Rice));
        Assert.Equal(new[] { Rice }, PotLayout.Alternatives(kitchen, Wheat));
        Assert.Empty(PotLayout.Alternatives(kitchen, Pork));
        Assert.Empty(PotLayout.Alternatives(kitchen, Bowl));
    }

    [Fact]
    public void Recipes_this_stove_cannot_cook_name_every_cooker_that_can()
    {
        var game = new FakeGame { Allowed = new[] { PorkRice, StirFry } };
        var kitchen = game.Kitchen() with { Cookers = new[] { new Cooker("Grill", new[] { Feast }), new Cooker("Oven", null), new Cooker("Juicer", new[] { PorkRice }) } };
        var others = Finder.ForOtherStoves(kitchen, StoveOf(kitchen));

        Assert.Equal(new[] { FancyStirFry, Feast }, others.Select(other => other.Recipe.Id));
        Assert.Equal(new[] { "Oven" }, others[0].Cookers);
        Assert.Equal(new[] { "Grill", "Oven" }, others[1].Cookers);
        Assert.Empty(Finder.ForOtherStoves(new FakeGame().Kitchen(), StoveOf(new FakeGame().Kitchen())));
    }

    [Fact]
    public void The_pot_swap_parses_to_a_trade()
    {
        Assert.Equal(new PageCommand.Trade(55, Wheat), PageCommand.Parse("slmod|cookinghub|trade|55|11"));
        Assert.Null(PageCommand.Parse("slmod|cookinghub|trade|0|11"));
        Assert.Null(PageCommand.Parse("slmod|cookinghub|trade|55"));
        Assert.Null(PageCommand.Parse("slmod|cookinghub|trade|55|x"));
    }

    [Fact]
    public void A_trade_puts_the_pot_food_back_and_the_chosen_food_in()
    {
        var game = new FakeGame { Stock = { S(3, Wheat, hours: 20, owner: Chest) }, Pot = { S(55, Rice, owner: Workbench) } };
        var pressed = CookRun.Trade(game, 55, Wheat, false);

        Assert.Equal("Swapped Rice for Wheat.", pressed.Message);
        Assert.Equal(new long[] { 3 }, InPot(game));
        Assert.Contains(game.Stock, stack => stack.InstanceId == 55 && stack.OwnerId == Bag);
    }

    [Fact]
    public void A_trade_takes_nothing_out_when_the_chosen_food_ran_out_or_the_pot_food_is_gone()
    {
        var game = new FakeGame { Pot = { S(55, Rice, owner: Workbench) } };

        Assert.Equal("No fresh Wheat left.", CookRun.Trade(game, 55, Wheat, false).Message);
        Assert.Equal("That food is no longer in the pot.", CookRun.Trade(game, 99, Wheat, false).Message);
        Assert.Equal(new long[] { 55 }, InPot(game));
    }
}
