using System;
using System.Text.Json;
using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>
/// The cook time on the stove line is how long the forecast dish will really take. When Machine Speed makes cooking
/// faster, the time shown is the sped up one. A speedup that is not a usable number shows the game's time.
/// </summary>
public class CookSpeedupTests
{
    private static Kitchen PotOfPorkRice()
    {
        var game = new FakeGame { Pot = { S(9, Rice, owner: Workbench), S(8, Pork, owner: Workbench) } };

        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        return game.Kitchen();
    }

    private static double ShownCookSeconds(Kitchen kitchen, float speedup)
    {
        var extras = StationExtras.FromRecipeIds(null, 0, Array.Empty<int>(), cookSpeedup: speedup);

        using var overlay = JsonDocument.Parse(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true, extras));

        return overlay.RootElement.GetProperty("stove").GetProperty("cookSecs").GetDouble();
    }

    [Fact]
    public void A_faster_cook_shows_the_shorter_time()
    {
        var kitchen = PotOfPorkRice();
        var plain = kitchen.Stove!.CookSeconds(kitchen.Book.Recipes[PorkRice]);

        Assert.Equal(plain, ShownCookSeconds(kitchen, 1f));
        Assert.Equal(plain / 2, ShownCookSeconds(kitchen, 2f));
        Assert.Equal(Math.Round(plain / 3), ShownCookSeconds(kitchen, 3f));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-2f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_speedup_that_is_not_a_usable_number_shows_the_games_time(float speedup)
    {
        var kitchen = PotOfPorkRice();

        Assert.Equal(kitchen.Stove!.CookSeconds(kitchen.Book.Recipes[PorkRice]), ShownCookSeconds(kitchen, speedup));
    }

    [Fact]
    public void A_new_speedup_redraws_the_screen()
    {
        var kitchen = PotOfPorkRice();

        Assert.NotEqual(
            OverlayPrint.Of(kitchen, true, true, CookQueue.Empty, null, 0, cookSpeedup: 1f),
            OverlayPrint.Of(kitchen, true, true, CookQueue.Empty, null, 0, cookSpeedup: 2f));
        Assert.Equal(
            OverlayPrint.Of(kitchen, true, true, CookQueue.Empty, null, 0, cookSpeedup: 2f),
            OverlayPrint.Of(kitchen, true, true, CookQueue.Empty, null, 0, cookSpeedup: 2f));
    }

    [Fact]
    public void The_shown_time_follows_the_difficulty_cook_time_multiplier()
    {
        var kitchen = PotOfPorkRice();
        var plain = kitchen.Stove!.CookSeconds(kitchen.Book.Recipes[PorkRice]);
        var slower = kitchen with { Stove = kitchen.Stove with { DurationMul = 2f } };

        Assert.Equal(plain * 2, slower.Stove!.CookSeconds(slower.Book.Recipes[PorkRice]));
        Assert.Equal(Math.Round(plain * 2), ShownCookSeconds(slower, 1f));
    }

    [Fact]
    public void A_hot_pot_time_follows_the_difficulty_cook_time_multiplier()
    {
        var kitchen = PotOfPorkRice();
        var hotPot = kitchen.Stove! with { IsHotPot = true, HotPotSeconds = 1800, DurationMul = 1.5f };

        Assert.Equal(2700, hotPot.CookSeconds(kitchen.Book.Recipes[PorkRice]));
    }

    [Fact]
    public void A_pot_of_several_dishes_shows_all_their_times_added_up()
    {
        // Since game 1.2 a pot cooks for every dish's time, not just the first one's.
        var game = new FakeGame { Pot = { S(9, Rice, owner: Workbench), S(8, Pork, owner: Workbench), S(7, Wheat, owner: Workbench), S(6, Pork, owner: Workbench) } };

        game.Forecasts.Add(new Forecast(PorkRice, true, true));
        game.Forecasts.Add(new Forecast(StirFry, false, true));

        var kitchen = game.Kitchen();
        var oneDish = kitchen.Stove!.CookSeconds(kitchen.Book.Recipes[PorkRice]);

        Assert.Equal(Math.Round(oneDish * 2), ShownCookSeconds(kitchen, 1f));
    }

    [Fact]
    public void A_hot_pot_takes_its_fixed_time_however_many_dishes_it_holds()
    {
        var kitchen = PotOfPorkRice();
        var hotPot = kitchen.Stove! with { IsHotPot = true, HotPotSeconds = 1800 };

        Assert.Equal(1800, hotPot.CookSeconds(new[] { kitchen.Book.Recipes[PorkRice], kitchen.Book.Recipes[StirFry] }));
    }
}
