using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace CookingHub.Core;

/// <summary>
/// What the session keeps for the open stove: the dish it last started (null when none this game start), the start
/// token, which counts up once per filled pot that should also start the stove (0 for none), its queued dishes, and the
/// food set aside for every stove's queue (null when nothing is queued anywhere). CookSpeedup is how many times faster
/// another mod (Machine Speed) makes the next cook than the game would, 1 for none. Seasoner picks the seasonings Load
/// adds, null while it adds none.
/// </summary>
public sealed record StationExtras(int? Last, int Start, IReadOnlyList<int> Queue, Reservation? Reserved = null, float CookSpeedup = 1f, Seasoner? Seasoner = null)
{
    public static readonly StationExtras None = new(null, 0, Array.Empty<int>());

    /// <summary>The speedup the cook time is divided by: a speedup that is not a positive number means none.</summary>
    public float SafeCookSpeedup => float.IsFinite(CookSpeedup) && CookSpeedup > 0f ? CookSpeedup : 1f;
}

/// <summary>
/// The JSON page.js draws on the game's cooking screen. Names and icons live in the catalog, sent once (CatalogView).
/// </summary>
public static class CookView
{
    /// <summary>
    /// What page.js draws on the game's cooking screen: the stove line, each recipe book row's food and odds, the
    /// pantry and Repeat last, and the odds of each forecast line, keyed by recipe id so the page can check it
    /// is drawing on the lines C# read, with the nudges. The book lists only recipes the game itself shows, unless
    /// isShowingUnlearned asks for the rest too, each marked unlearned with the cooking level the tables show it at.
    /// The cookers, the needs and the pot's layout come under "layout".
    /// </summary>
    public static string Overlay(Kitchen kitchen, Stove stove, bool isShowingOdds, StationExtras? extras = null, bool isShowingUnlearned = false) => Json.Object(json =>
    {
        var advice = Advice.For(kitchen, stove);
        var station = extras ?? StationExtras.None;
        var fresh = new FreshFood(kitchen.Book, kitchen.Stock);

        json.WriteBoolean("show", true);
        json.WriteBoolean("odds", isShowingOdds);
        json.WriteBoolean("unlearned", isShowingUnlearned);
        json.WriteBoolean("cooking", stove.IsCooking);
        json.WriteBoolean("potEmpty", stove.PotCount == 0);
        json.WriteNumber("level", kitchen.Level);
        json.WriteNumber("floor", kitchen.Book.Rules.Floor(kitchen.Level));
        WriteStation(json, kitchen, stove, station.SafeCookSpeedup);
        json.WriteStartArray("book");

        foreach (var dish in Finder.ForStove(kitchen, stove, fresh, isShowingUnlearned)) WriteBookRow(json, kitchen, stove, fresh, dish, station);

        json.WriteEndArray();
        json.WriteStartArray("pantry");

        foreach (var shelf in Pantry.For(kitchen)) WriteShelf(json, shelf);

        json.WriteEndArray();

        if (station.Last is { } last) json.WriteNumber("last", last);
        else json.WriteNull("last");

        json.WriteNumber("start", station.Start);
        WriteIds(json, "queue", station.Queue);
        WriteQueueCovered(json, stove, station);
        json.WriteBoolean("queueFull", station.Queue.Count >= CookQueue.Limit);
        json.WriteBoolean("addsDish", CookRun.KeepsPot(kitchen, stove, 1, station.Seasoner != null));
        WriteIds(json, "ids", advice.Lines.Select(line => line.RecipeId));
        json.WriteStartArray("lines");

        foreach (var line in advice.Lines) WriteOdds(json, line.Odds);

        json.WriteEndArray();
        json.WriteStartArray("lineGives");

        foreach (var line in advice.Lines)
        {
            if (kitchen.Book.Recipes.TryGetValue(line.RecipeId, out var recipe)) WriteIds(json, null, DishGives.Expected(kitchen.Book, recipe, line.Odds?.Chances));
            else json.WriteNullValue();
        }

        json.WriteEndArray();
        json.WriteStartArray("nudges");

        foreach (var nudge in advice.Nudges)
        {
            json.WriteStartObject();
            json.WriteString("kind", nudge.Kind == NudgeKind.Season ? "season" : "swap");
            json.WriteNumber("item", nudge.ItemId);

            if (nudge.PerfectGain is { } gain) json.WriteNumber("gain", Percent(gain));
            else json.WriteNull("gain");

            json.WriteEndObject();
        }

        json.WriteEndArray();

        WriteLayout(json, kitchen, stove);
    });

    /// <summary>The overlay when no cooking panel is open, so the page clears what it drew.</summary>
    public static string NoOverlay() => Json.Object(json => json.WriteBoolean("show", false));

    /// <summary>
    /// The open stove's name, speed and quality bonus, how long the forecast dishes take on it once a speedup from
    /// another mod is counted (since game 1.2 a pot of several dishes cooks for all their times added up), and its fuel:
    /// free slots, total slots, how many units of its fuel the player has, and whether it has burned any yet (known),
    /// since a top up only adds kinds it already burns.
    /// </summary>
    private static void WriteStation(Utf8JsonWriter json, Kitchen kitchen, Stove stove, float cookSpeedup)
    {
        var dishes = stove.Forecasts
            .Where(forecast => forecast.RecipeId != Recipe.DarkFood)
            .Select(forecast => kitchen.Book.Recipes.TryGetValue(forecast.RecipeId, out var found) ? found : null)
            .OfType<Recipe>()
            .ToList();

        json.WriteStartObject("stove");
        json.WriteString("name", stove.Name);
        json.WriteNumber("speed", Math.Round(stove.SpeedRate, 2));
        json.WriteNumber("bonus", stove.QualityBonus);
        json.WriteBoolean("hotPot", stove.IsHotPot);

        if (dishes.Count > 0) json.WriteNumber("cookSecs", Math.Round(stove.CookSeconds(dishes) / cookSpeedup));
        else json.WriteNull("cookSecs");

        if (stove.Fuel is { } fuel)
        {
            json.WriteStartObject("fuel");
            json.WriteNumber("free", fuel.Free);
            json.WriteNumber("slots", fuel.Slots);
            json.WriteNumber("have", fuel.Have);
            json.WriteBoolean("known", fuel.Preferred.Count > 0);
            json.WriteEndObject();
        }
        else
        {
            json.WriteNull("fuel");
        }

        json.WriteEndObject();
    }

    /// <summary>
    /// What the cooking screen draws besides the dishes: the pot's slots and the levels where several dishes and the dish
    /// mode open up, the player's needs, whether the pot will cook a Struggle Meal, the food no forecast dish uses (it
    /// goes back to the bag), each pot stack with the other foods of its type the player could put in instead, and the
    /// listed recipes this stove can't cook with the cookers that can.
    /// </summary>
    private static void WriteLayout(Utf8JsonWriter json, Kitchen kitchen, Stove stove)
    {
        json.WriteStartObject("layout");
        json.WriteNumber("slots", stove.MaxFood);
        json.WriteNumber("multiAt", kitchen.MultiPotLevel);
        json.WriteNumber("modeAt", kitchen.PickDishLevel);
        WriteStats(json, kitchen.Stats);
        json.WriteBoolean("struggle", PotLayout.IsStruggleMeal(stove));
        WriteIds(json, "spare", PotLayout.Spare(kitchen, stove));
        json.WriteStartArray("pot");

        foreach (var stack in stove.Pot)
        {
            json.WriteStartObject();
            json.WriteNumber("inst", stack.InstanceId);
            json.WriteNumber("item", stack.ItemId);
            WriteIds(json, "alts", PotLayout.Alternatives(kitchen, stack.ItemId));
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("others");

        // A hot pot's screen lists no dishes.
        foreach (var (recipe, cookers) in stove.IsHotPot ? System.Array.Empty<(Recipe, IReadOnlyList<string>)>() : Finder.ForOtherStoves(kitchen, stove))
        {
            json.WriteStartObject();
            json.WriteNumber("id", recipe.Id);
            json.WriteStartArray("cookers");

            foreach (var cooker in cookers) json.WriteStringValue(cooker);

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteStats(Utf8JsonWriter json, PlayerStats? stats)
    {
        if (stats == null)
        {
            json.WriteNull("stats");

            return;
        }

        json.WriteStartObject("stats");
        WriteIds(json, "now", stats.Now);
        WriteIds(json, "max", stats.Max);
        json.WriteEndObject();
    }

    /// <summary>
    /// One recipe book row: whether the player's food covers it, where that food is, what is missing, the soonest any
    /// of it spoils, and the odds of cooking it fresh on this stove with the seasonings Load adds (null while locked).
    /// </summary>
    private static void WriteBookRow(Utf8JsonWriter json, Kitchen kitchen, Stove stove, FreshFood fresh, Dish dish, StationExtras station)
    {
        var (soonest, places) = Spread(fresh, dish);
        var reserved = station.Reserved;
        var odds = OddsOf(kitchen, stove, dish, station.Seasoner);

        json.WriteStartObject();
        json.WriteNumber("id", dish.Recipe.Id);
        json.WriteString("state", StateName(dish.State));
        json.WriteBoolean("isNew", dish.IsNew);
        json.WriteBoolean("setAside", dish.State == Readiness.Ready && reserved != null && !reserved.Covers(dish.Recipe));

        if (dish.IsUnlearned)
        {
            json.WriteBoolean("unlearned", true);
            json.WriteNumber("showLevel", dish.Recipe.ShowLevel);
        }

        if (odds != null) WriteChances(json, odds);
        else json.WriteNull("chances");

        WriteIds(json, "gives", DishGives.Expected(kitchen.Book, dish.Recipe, odds?.Chances));
        json.WriteStartArray("places");

        foreach (var place in places) json.WriteStringValue(place);

        json.WriteEndArray();
        json.WriteStartArray("missing");

        foreach (var need in dish.Needs.Where(need => need.Missing > 0))
        {
            json.WriteStartObject();
            json.WriteNumber("id", need.Id);
            json.WriteBoolean("type", need.IsType);
            json.WriteEndObject();
        }

        json.WriteEndArray();

        if (soonest is { } hours) json.WriteNumber("hours", Math.Round(Math.Max(0, hours), 1));
        else json.WriteNull("hours");

        json.WriteEndObject();
    }

    private static Odds? OddsOf(Kitchen kitchen, Stove stove, Dish dish, Seasoner? seasoner) => dish.State switch
    {
        Readiness.Locked => null,
        Readiness.Ready when seasoner != null => seasoner.OddsOf(dish.Recipe),
        _ => Finder.PlainOdds(kitchen, dish.Recipe, stove.QualityBonus),
    };

    /// <summary>
    /// Where the fresh food a dish could draw on is kept, in order, and the soonest any of it spoils: one pass over each
    /// want's stacks, with no list of them built, as every book row asks.
    /// </summary>
    private static (double? Soonest, List<string> Places) Spread(FreshFood fresh, Dish dish)
    {
        double? soonest = null;
        var places = new HashSet<string>(StringComparer.Ordinal);

        foreach (var need in dish.Needs)
        {
            foreach (var stack in fresh.Matching(dish.Recipe.IsExact, need.Id))
            {
                if (stack.HoursLeft is { } hours && (soonest == null || hours < soonest)) soonest = hours;

                places.Add(stack.Place);
            }
        }

        var sorted = places.ToList();

        sorted.Sort(StringComparer.Ordinal);

        return (soonest, sorted);
    }

    /// <summary>For each dish queued on this stove, whether food is set aside for it; false means it waits for more food.</summary>
    private static void WriteQueueCovered(Utf8JsonWriter json, Stove stove, StationExtras station)
    {
        json.WriteStartArray("queueCovered");

        for (var index = 0; index < station.Queue.Count; index++) json.WriteBooleanValue(station.Reserved is not { } reserved || reserved.For(stove.FurnitureId, index) != null);

        json.WriteEndArray();
    }

    /// <summary>An array of numbers, named, or unnamed when it is a value inside another array.</summary>
    private static void WriteIds(Utf8JsonWriter json, string? name, IEnumerable<int> ids)
    {
        if (name == null) json.WriteStartArray();
        else json.WriteStartArray(name);

        foreach (var id in ids) json.WriteNumberValue(id);

        json.WriteEndArray();
    }

    private static void WriteChances(Utf8JsonWriter json, Odds odds)
    {
        json.WriteStartArray("chances");

        foreach (var chance in odds.Chances) json.WriteNumberValue(Percent(chance));

        json.WriteEndArray();
    }

    private static void WriteShelf(Utf8JsonWriter json, Shelf shelf)
    {
        json.WriteStartObject();
        json.WriteNumber("item", shelf.ItemId);
        json.WriteNumber("count", shelf.Count);
        json.WriteNumber("spoiled", shelf.Spoiled);

        if (shelf.SoonestHours is { } hours) json.WriteNumber("hours", Math.Round(Math.Max(0, hours), 1));
        else json.WriteNull("hours");

        json.WriteStartArray("places");

        foreach (var place in shelf.Places) json.WriteStringValue(place);

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteOdds(Utf8JsonWriter json, Odds? odds)
    {
        if (odds == null)
        {
            json.WriteNullValue();

            return;
        }

        json.WriteStartObject();
        json.WriteNumber("floor", odds.Floor);
        WriteChances(json, odds);
        json.WriteStartArray("parts");

        foreach (var part in odds.Parts)
        {
            json.WriteStartObject();
            json.WriteString("kind", PartName(part.Kind));
            json.WriteNumber("value", part.Value);
            json.WriteNumber("count", part.Count);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteNumber("lowest", odds.Lowest);
        json.WriteEndObject();
    }

    /// <summary>A chance as a whole percent, rounded half away from zero, the way a player reads "33%".</summary>
    private static int Percent(double chance) => (int)Math.Round(chance * 100, MidpointRounding.AwayFromZero);

    private static string StateName(Readiness state) => state switch
    {
        Readiness.Ready => "ready",
        Readiness.MissingOne => "one",
        Readiness.Short => "short",
        Readiness.Locked => "locked",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "unknown readiness"),
    };

    private static string PartName(PartKind kind) => kind switch
    {
        PartKind.Fresh => "fresh",
        PartKind.Rotten => "rotten",
        PartKind.Seasoning => "season",
        PartKind.Exact => "exact",
        PartKind.Stove => "stove",
        PartKind.Difficulty => "difficulty",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown part"),
    };
}

/// <summary>
/// The catalog as the window needs it, sent once per game and language: food types, the items a pot takes or a recipe
/// names, and recipe names with the icon of their best dish. The page names only food (the pantry, a recipe's missing
/// food, a nudge), so the two thousand dishes recipes make stay out of it; a recipe's dish icon is written on the recipe.
/// </summary>
public static class CatalogView
{
    /// <summary>
    /// Each recipe also lists the items it names ("uses") and the food types it asks for ("tags"), which the screen
    /// shows as type icons and filters by. A recipe that asks for food types is a mix ("mix").
    /// </summary>
    public static string Write(Cookbook book) => Json.Object(json =>
    {
        json.WriteStartArray("types");

        foreach (var type in book.Types.OrderBy(type => type.Id))
        {
            json.WriteStartObject();
            json.WriteNumber("id", type.Id);
            json.WriteString("name", type.Name);
            json.WriteString("icon", type.Icon);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("items");

        var named = new HashSet<int>(book.Recipes.Values.SelectMany(recipe => recipe.Specific));

        foreach (var item in book.Items.Values.Where(item => item.CanCook || named.Contains(item.Id)).OrderBy(item => item.Id))
        {
            json.WriteStartObject();
            json.WriteNumber("id", item.Id);
            json.WriteString("name", item.Name);
            json.WriteString("icon", item.Icon);
            json.WriteNumber("type", item.Type);
            json.WriteBoolean("season", item.Type == QualityRules.SeasoningType);

            if (item.Gives != null)
            {
                json.WriteStartArray("gives");

                foreach (var value in item.Gives) json.WriteNumberValue(value);

                json.WriteEndArray();
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("recipes");

        foreach (var recipe in book.Recipes.Values.OrderBy(recipe => recipe.Id))
        {
            json.WriteStartObject();
            json.WriteNumber("id", recipe.Id);
            json.WriteString("name", recipe.Name);
            json.WriteString("icon", DishIcon(book, recipe));
            json.WriteNumber("dish", NamedDish(recipe));
            WriteDistinct(json, "uses", recipe.Specific);
            WriteDistinct(json, "tags", recipe.Tags);
            json.WriteBoolean("mix", !recipe.IsExact && recipe.Tags.Count > 0);

            json.WriteEndObject();
        }

        json.WriteEndArray();
    });

    private static void WriteDistinct(Utf8JsonWriter json, string name, IEnumerable<int> ids)
    {
        json.WriteStartArray(name);

        foreach (var id in ids.Distinct()) json.WriteNumberValue(id);

        json.WriteEndArray();
    }

    /// <summary>
    /// The dish item a recipe is named for: its Normal dish, else Good, Perfect, then Fail; 0 for none. Info Pack picks
    /// a recipe's dish the same way, so a row tagged with it shows the same tooltip as the book's row.
    /// </summary>
    private static int NamedDish(Recipe recipe) =>
        new[] { 1, 2, 3, 0 }.Where(tier => tier < recipe.Outputs.Count).Select(tier => recipe.Outputs[tier]).FirstOrDefault(id => id > 0);

    /// <summary>The picture of the best dish the recipe makes that has one.</summary>
    private static string? DishIcon(Cookbook book, Recipe recipe) =>
        recipe.Outputs.Reverse().Select(id => book.Items.TryGetValue(id, out var item) ? item.Icon : null).FirstOrDefault(icon => icon != null);
}

/// <summary>Writes one JSON object to a string.</summary>
internal static class Json
{
    public static string Object(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();

        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            body(json);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
