using System.Globalization;
using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>The cooking screen's dishes, presses and odds as the player uses them, driven through page.js in Jint.</summary>
public class PageScriptTests
{
    private static FakeGame Stocked() => new()
    {
        Stock = { S(1, Rice, hours: 10), S(2, Pork, owner: Chest), S(3, Salt) },
    };

    private static int Count(PageScript page, string expression) => (int)double.Parse(page.Text(expression + ".length"));

    [Fact]
    public void The_odds_are_drawn_only_on_the_dishes_they_were_worked_out_for()
    {
        var game = Stocked();

        game.Forecasts.Add(new Forecast(PorkRice, true, true));
        game.Pot.Add(S(8, Rice, owner: Workbench));

        var kitchen = game.Kitchen();
        var overlay = CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true);
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking(PorkRice);
        page.Cooking(overlay);
        page.Poll();

        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.ch-odds')"));
        Assert.Contains("Perfect", page.Text("cookingPage().querySelector('.ch-odds').textContent"));

        page.Forecast(StirFry);
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-odds')"));
    }

    [Theory]
    [InlineData(1, "1 seasoning +15")]
    [InlineData(2, "2 seasonings +27")]
    public void The_seasoning_bonus_names_how_many_seasonings(int count, string says)
    {
        var page = new PageScript();
        var value = count == 1 ? 15 : 27;

        page.OpenCooking(PorkRice);
        page.Cooking("{\"show\":true,\"odds\":true,\"cooking\":false,\"potEmpty\":false,\"ids\":[1],\"lines\":[{\"floor\":25,\"chances\":[0,20,39,41],\"parts\":[{\"kind\":\"season\",\"value\":" + value + ",\"count\":" + count + "}],\"lowest\":45}],\"nudges\":[]}");
        page.Poll();

        Assert.Contains(says, page.Text("cookingPage().querySelector('.ch-why').textContent"));
    }

    [Fact]
    public void Turning_the_odds_off_clears_them_from_the_cooking_screen()
    {
        var page = new PageScript();

        page.OpenCooking(PorkRice);
        page.Cooking("{\"show\":true,\"odds\":true,\"cooking\":false,\"potEmpty\":false,\"ids\":[1],\"lines\":[{\"floor\":25,\"chances\":[0,20,39,41],\"parts\":[{\"kind\":\"fresh\",\"value\":10,\"count\":0}],\"lowest\":45}],\"nudges\":[]}");
        page.Poll();
        page.Cooking(CookView.NoOverlay());
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-odds')"));
    }

    [Fact]
    public void A_suggested_seasoning_is_a_button_that_adds_it()
    {
        var game = Stocked();

        game.Forecasts.Add(new Forecast(PorkRice, true, true));
        game.Pot.Add(S(8, Rice, owner: Workbench));

        var kitchen = game.Kitchen();
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking(PorkRice);
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true));
        page.Poll();

        Assert.Contains("Add Salt", page.Text("cookingPage().querySelector('.ch-nudge').textContent"));

        page.Click("cookingPage().querySelector('.ch-nudge')");

        Assert.Equal(new PageCommand.Add(Salt), Assert.Single(page.Sent));
    }

    [Fact]
    public void Suggestions_go_under_the_dish_row_so_the_dishes_keep_their_width()
    {
        var game = Stocked();

        game.Forecasts.Add(new Forecast(PorkRice, true, true));
        game.Pot.Add(S(8, Rice, owner: Workbench));

        var kitchen = game.Kitchen();
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking(PorkRice);
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true));
        page.Poll();

        // The game's .pot-row lays its children side by side, so a box inside it takes width from the dish list.
        Assert.Equal("potSection", page.Text("cookingPage().getElementById('ch-nudges').parentNode.id"));
        Assert.Equal("pot-row", page.Text("cookingPage().getElementById('ch-nudges').previousSibling.className"));

        page.Poll();

        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('#ch-nudges')"));
    }

    private const string StationBook = "[{recipeId:1,name:'Pork Rice',status:0,variantCount:1},{recipeId:2,name:'Stir Fry',status:1,variantCount:1}]";

    private static PageScript Station(FakeGame game, StationExtras? extras = null, bool isCooking = false, string book = StationBook, bool isShowingUnlearned = false, bool isChinese = false)
    {
        var kitchen = game.Kitchen();
        var page = new PageScript(isChinese: isChinese);

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {book}, {(isCooking ? "true" : "false")}, null)");
        page.Run("menuParts(cookingFrame, [])");
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true, extras, isShowingUnlearned));
        page.Poll();
        page.Run("flushFrames()");

        return page;
    }

    private static void Press(PageScript page, string expression)
    {
        page.Click(expression);
        page.Run("flushFrames()");
    }

    private const string Pantry = "cookingPage().querySelectorAll('.ch-tab').filter(function (t) { return t.getAttribute('data-side') === 'pantry'; })[0]";

    private const string Side = "cookingPage().getElementById('ch-side')";

    private static string Tile(int id) => $"cookingPage().querySelectorAll('.ch-tile').filter(function (t) {{ return t.__chId === {id}; }})[0]";

    private static string Chip(string choice) => $"cookingPage().querySelectorAll('.ch-chip').filter(function (c) {{ return String(c.__chChoice) === '{choice}'; }})[0]";

    private static string SideButtons(string page) => page + ".querySelectorAll('.ch-acts')[0].querySelectorAll('.ch-st').filter(function (b) { return b.classList.contains('interactive-btn'); }).map(function (b) { return b.textContent; }).join(',')";

    /// <summary>
    /// Chinese puts 、 between list items and ， between two parts of a line, so the pantry joins them with the words
    /// for the game's language.
    /// </summary>
    [Theory]
    [InlineData(false, "Rice x3, 1 spoiled", "Bag, Chest")]
    [InlineData(true, "Rice x3\uff0c1 \u4efd\u5df2\u53d8\u8d28", "Bag\u3001Chest")]
    public void The_pantry_joins_its_lists_the_way_the_game_language_does(bool isChinese, string amount, string places)
    {
        var game = new FakeGame { Stock = { S(1, Rice, 2), S(2, Rice, 1, isSpoiled: true, owner: Chest) } };
        var page = Station(game, isChinese: isChinese);

        Press(page, Pantry);

        var row = page.Text(ViewRow("Rice") + ".textContent");

        Assert.Contains(amount, row);
        Assert.Contains(places, row);
    }

    [Fact]
    public void Icons_on_the_cooking_screen_load_from_the_game_web_folder()
    {
        var page = Station(Stocked());

        Press(page, Pantry);

        Assert.Contains("https://game.local/Res/Item/rice.png", page.Text("cookingPage().querySelector('.ch-sbody').querySelectorAll('img').map(function (i) { return i.src; }).join(' ')"));
    }

    private static string ViewRow(string name) =>
        $"cookingPage().querySelector('.ch-sbody').querySelectorAll('.book-item').filter(function (r) {{ return r.textContent.indexOf('{name}') >= 0; }})[0]";

    private const string Tooltip = "cookingPage().getElementById('recipeTooltip')";

    private static string Chips(string node) =>
        $"{node}.querySelectorAll('.ch-give').map(function (c) {{ return c.__chName + ' ' + c.textContent + (c.querySelectorAll('svg').length ? '' : ' (no icon)'); }}).join(', ')";

    [Fact]
    public void Hovering_a_pantry_card_shows_the_food_through_the_page_own_item_tooltip_and_its_stats()
    {
        var page = Station(Stocked());

        Press(page, Pantry);
        page.Run($"pointTo({ViewRow("Rice")})");

        Assert.Equal(Rice.ToString(), page.Text("cookingFrame.contentWindow.shownItem.configId"));
        Assert.Equal("Rice", page.Text(Tooltip + ".textContent"));
        Assert.Equal("Satiety +6, Stamina +1", page.Text(Chips(ViewRow("Rice"))));
        Assert.Equal("", page.Text(Chips(ViewRow("Pork"))));
    }

    [Fact]
    public void A_known_pot_card_shows_what_its_dish_gives_even_with_odds_off_and_an_untried_one_does_not()
    {
        var game = Stocked();

        game.Forecasts.Add(new Forecast(StirFry, true, true));
        game.Pot.Add(S(8, Rice, owner: Workbench));

        var kitchen = game.Kitchen();
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking(StirFry);
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: false));
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-odds')"));
        Assert.Equal("Satiety +40, Stamina +8, Morale +5, Fitness +2, Life +1", page.Text(Chips("cookingPage().querySelector('.pot-card')")));

        page.Run($"forecast(cookingFrame, [{StirFry}], 'mystery')");
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-give')"));
    }

    [Fact]
    public void Repeat_last_shows_on_an_idle_empty_stove_and_asks_for_the_last_dish()
    {
        var page = Station(Stocked(), new StationExtras(PorkRice, 0, Array.Empty<int>()));

        Assert.Contains("Pork Rice", page.Text("cookingPage().getElementById('ch-repeat').textContent"));

        page.Click("cookingPage().getElementById('ch-repeat')");

        Assert.IsType<PageCommand.Repeat>(Assert.Single(page.Sent));
    }

    [Fact]
    public void The_game_cook_button_is_pressed_once_per_start_token_and_never_on_a_cooking_stove()
    {
        var game = Stocked();

        game.Pot.Add(S(8, Rice, owner: Workbench));

        var page = Station(game, new StationExtras(PorkRice, 7, Array.Empty<int>()));

        page.Poll();

        Assert.Equal("1", page.Text("cookPresses"));

        var busy = Station(game, new StationExtras(PorkRice, 9, Array.Empty<int>()), isCooking: true);

        Assert.Equal("0", busy.Text("cookPresses"));
    }

    [Fact]
    public void Top_up_shows_with_fuel_in_storage_and_asks_for_it()
    {
        var game = Stocked();

        game.FuelStock.Add(S(50, Firewood, count: 5, owner: Chest));

        var page = Station(game);

        page.Click("cookingPage().getElementById('ch-topup')");

        Assert.IsType<PageCommand.TopUp>(Assert.Single(page.Sent));
        Assert.False(Station(Stocked()).Is("cookingPage().getElementById('ch-topup')"));
    }

    // Stands in for Exiled's Toolkit's window.ExiledUi and keeps what each call handed it.
    private const string FakeUi = "var handed = []; window.ExiledUi = { size: function (el, options) { handed.push({ el: el, options: options }); } }";

    /// <summary>A press result is the plugin's Toolkit toast, so the page draws no notice of its own and hands nothing to be sized.</summary>
    [Fact]
    public void A_press_result_draws_nothing_on_the_page()
    {
        var page = new PageScript();
        page.Run(FakeUi);

        page.Status("The pot is filled for Stir Fry.");

        Assert.False(page.Is("document.getElementById('ch-toast')"));
        Assert.False(page.Is("document.body.textContent.indexOf('The pot is filled for Stir Fry.') >= 0"));
        Assert.Equal("0", page.Text("handed.length"));
        Assert.False(page.Is("window.__exiledUiWait && window.__exiledUiWait.length"));
    }

    [Fact]
    public void The_hud_gets_no_cooking_hub_button_and_the_script_offers_no_window()
    {
        var page = new PageScript();

        page.OpenHud();
        page.Poll();

        Assert.False(page.Is("hudButton()"));
        Assert.False(page.Is("window.__slcookinghub.open || window.__slcookinghub.live || window.__slcookinghub.badge"));
        Assert.False(page.Is("document.getElementById('ch-root')"));
    }

    private static Reservation SetAsideForAnotherStove(FakeGame game) =>
        Reservation.Of(game.Kitchen(), CookQueue.Empty.Add(801, PorkRice), isSpoilingFirst: true, isByUnit: false);

    // A page loaded afresh before the plugin heard of it has no rows to keep, so it asks for the whole overlay again.
    [Fact]
    public void A_book_row_sent_as_an_id_the_page_never_had_makes_it_ask_for_everything_again()
    {
        var kitchen = Stocked().Kitchen();
        var page = Station(Stocked());
        var readies = page.Readies;
        var overlay = System.Text.Json.Nodes.JsonNode.Parse(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true))!.AsObject();

        overlay["book"]!.AsArray().Add(99);
        page.Cooking(overlay.ToJsonString());

        Assert.Equal(readies + 1, page.Readies);
    }

    // Once the plugin says no stove is open and what was drawn is cleared, a page check touches no game page at all.
    [Fact]
    public void With_no_stove_open_a_page_check_does_no_work_after_clearing()
    {
        var page = Station(Stocked());

        page.Cooking(CookView.NoOverlay());
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-st')"));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-menu')"));

        var lookups = page.Text("cookingPage().lookups");

        page.Poll();
        page.Poll();

        Assert.Equal(lookups, page.Text("cookingPage().lookups"));
    }

    // The root page's iframes are a live list held from the start, never searched for on a page check.
    [Fact]
    public void A_page_check_does_not_search_the_root_page_for_iframes()
    {
        var page = Station(Stocked());

        Assert.True(page.Is("(function () { var before = document.queries; poll(); poll(); return document.queries === before; })()"));
        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.ch-menu')"));
    }

    [Fact]
    public void A_dish_the_game_calls_short_gets_Load_when_storage_covers_it()
    {
        var page = Station(Stocked());

        Press(page, Tile(PorkRice));

        Assert.Contains("Chest", page.Text(Side + ".querySelector('.ch-where').textContent"));
        Assert.Equal("Load,Queue", page.Text(SideButtons(Side)));

        page.Click(Side + ".querySelector('.st-fill')");

        Assert.Equal(new PageCommand.Fill(PorkRice), Assert.Single(page.Sent));
    }

    [Fact]
    public void Load_sends_one_press_until_the_plugin_answers()
    {
        var page = Station(Stocked());

        Press(page, Tile(StirFry));
        page.Click(Side + ".querySelector('.st-fill')");
        page.Click(Side + ".querySelector('.st-fill')");

        Assert.Equal(new PageCommand.Fill(StirFry), Assert.Single(page.Sent));

        page.Status("The pot is filled for Stir Fry.");
        page.Click(Side + ".querySelector('.st-fill')");

        Assert.Equal(2, page.Sent.Count);
    }

    // Load in the normal game adds one more on a left click and fills the pot on a right click.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    public void A_right_click_on_Load_fills_the_pot_once_the_cook_can_make_several_dishes(int fromMultiPot, int fillUps)
    {
        var game = Stocked();

        game.Level = Kitchen.ShippedMultiPotLevel + fromMultiPot;

        var page = Station(game);

        Press(page, Tile(PorkRice));
        page.Run($"dispatch({Side}.querySelector('.st-fill'), 'contextmenu')");

        Assert.Equal(fillUps, page.Sent.Count(command => command == new PageCommand.FillUp(PorkRice)));
        Assert.Equal(fillUps, page.Sent.Count);
    }

    // The game shows Ready and no fill once the pot makes a dish; a cook who can make several dishes in one pot still
    // gets Load there, so three Watermelons go in for three juices.
    [Theory]
    [InlineData(0, "Load,Queue")]
    [InlineData(-1, "Queue")]
    public void A_dish_the_pot_already_makes_can_be_loaded_again_only_at_the_multi_pot_level(int fromMultiPot, string buttons)
    {
        var game = Stocked();

        game.Level = Kitchen.ShippedMultiPotLevel + fromMultiPot;
        game.Pot.Add(S(9, Rice, owner: Workbench));
        game.Pot.Add(S(8, Pork, owner: Workbench));
        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        var page = Station(game, book: $"[{{recipeId:{PorkRice},name:'Pork Rice',status:2,variantCount:1}}]");

        Press(page, Tile(PorkRice));

        Assert.Equal(buttons, page.Text(SideButtons(Side)));
    }

    [Fact]
    public void A_full_queue_offers_no_Queue_button()
    {
        var page = Station(Stocked(), new StationExtras(null, 0, Enumerable.Repeat(StirFry, CookQueue.Limit).ToList()));

        Press(page, Tile(StirFry));

        Assert.Equal("Load", page.Text(SideButtons(Side)));
    }

    [Fact]
    public void Queue_asks_for_the_chosen_dish()
    {
        var page = Station(Stocked());

        Press(page, Tile(StirFry));
        page.Click(Side + ".querySelector('.ch-x')");

        Assert.Equal(new PageCommand.Queue(StirFry), Assert.Single(page.Sent));
    }

    [Fact]
    public void A_dish_only_set_aside_food_covers_cannot_be_loaded_or_queued()
    {
        var game = Stocked();
        var page = Station(game, new StationExtras(null, 0, Array.Empty<int>(), SetAsideForAnotherStove(game)));

        Assert.False(page.Is(Tile(PorkRice) + ".classList.contains('ch-ready')"));

        Press(page, Tile(PorkRice));

        Assert.Equal(0, Count(page, Side + ".querySelectorAll('.st-fill')"));
        Assert.Equal(0, Count(page, Side + ".querySelectorAll('.ch-x')"));
    }

    [Fact]
    public void A_queued_dish_no_food_is_set_aside_for_shows_as_short()
    {
        var game = Stocked();
        var queue = CookQueue.Empty.Add(StoveId, PorkRice).Add(StoveId, StirFry);
        var reserved = Reservation.Of(game.Kitchen(), queue, isSpoilingFirst: true, isByUnit: false);
        var page = Station(game, new StationExtras(null, 0, queue.For(StoveId), reserved));

        Assert.DoesNotContain("short of food", page.Text("cookingPage().querySelectorAll('.ch-qd')[0].textContent"));
        Assert.Contains("short of food", page.Text("cookingPage().querySelectorAll('.ch-qd')[1].textContent"));
    }

    // Secret shows from cooking level 9; the cook is level 2, so the game's book does not list it yet.
    [Fact]
    public void With_unlearned_recipes_on_a_dish_the_book_hides_is_listed_with_its_level_and_Load()
    {
        var page = Station(Stocked(), isShowingUnlearned: true);

        Press(page, Tile(Secret));

        Assert.Contains("not learned", page.Text(Side + ".textContent"));
        Assert.Contains("cooking level 9", page.Text(Side + ".textContent"));

        page.Click(Side + ".querySelector('.st-fill')");

        Assert.Equal(new PageCommand.Fill(Secret), Assert.Single(page.Sent));
    }

    [Fact]
    public void With_unlearned_recipes_off_the_cooking_screen_never_names_one()
    {
        var page = Station(Stocked());

        Assert.False(page.Is(Tile(Secret)));
        Assert.DoesNotContain("Secret", page.Text("cookingPage().body.textContent"));
    }

    [Fact]
    public void Searching_hides_the_dishes_that_do_not_match_and_tells_the_plugin_the_player_types()
    {
        var page = Station(Stocked());

        page.Run("type(cookingPage().querySelector('.ch-search'), 'stir')");
        page.Run("flushFrames()");

        Assert.True(page.Is(Tile(PorkRice) + ".classList.contains('ch-off')"));
        Assert.False(page.Is(Tile(StirFry) + ".classList.contains('ch-off')"));
        Assert.Contains(page.Sent, command => command is PageCommand.Focus { IsTyping: true });
    }

    private const string TileIds = "cookingPage().querySelectorAll('.ch-tile').map(function (t) { return t.__chId; }).join(',')";

    [Fact]
    public void A_sort_puts_the_dish_that_gives_the_most_first_and_Default_undoes_it()
    {
        var page = Station(Stocked());
        var before = page.Text(TileIds);

        Assert.Equal($"{PorkRice},{StirFry}", before);

        Press(page, Chip("0"));

        Assert.Equal($"{StirFry},{PorkRice}", page.Text(TileIds));

        Press(page, Chip("none"));

        Assert.Equal(before, page.Text(TileIds));
    }

    [Fact]
    public void Spoils_first_puts_the_dish_whose_food_goes_bad_soonest_first()
    {
        // Pork Rice comes first in the game's list; the Wheat for Stir Fry has less time left than the Pork and Rice.
        var game = new FakeGame { Stock = { S(1, Rice, hours: 90, count: 3), S(2, Pork, hours: 80, count: 3), S(3, Wheat, hours: 2) } };
        var kitchen = game.Kitchen();
        using var overlay = System.Text.Json.JsonDocument.Parse(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true));
        var soonest = overlay.RootElement.GetProperty("book").EnumerateArray()
            .Where(dish => dish.GetProperty("id").GetInt32() is PorkRice or StirFry && dish.TryGetProperty("hours", out var hours) && hours.ValueKind == System.Text.Json.JsonValueKind.Number)
            .OrderBy(dish => dish.GetProperty("hours").GetDouble())
            .Select(dish => dish.GetProperty("id").GetInt32())
            .ToList();
        var page = Station(game, book: "[" + string.Join(",", Enumerable.Reverse(soonest).Select(id => $"{{recipeId:{id},name:'Dish {id}',status:1,variantCount:1}}")) + "]");

        Assert.Equal(2, soonest.Count);

        Press(page, Chip("spoil"));

        Assert.Equal(string.Join(",", soonest), page.Text(TileIds));
    }

    // ===== A dish with more than one recipe =====

    // The game folds recipes for the same dish into one row; a recipe the player cannot cook yet carries a LockText.
    private static readonly string FoldedBook =
        $"[{{recipeId:{Feast},groupId:7,name:'Stir Fry',status:1,variantCount:2,variantsJson:'[" +
        $"{{\"RecipeId\":{Feast},\"LockText\":\"Unlocked by a recipe book\",\"Status\":0,\"Recommended\":true}}," +
        $"{{\"RecipeId\":{StirFry},\"LockText\":\"\",\"Status\":1}}]'}}]";

    private const string Ways = "cookingPage().querySelectorAll('.ch-way')";

    [Fact]
    public void A_dish_with_two_recipes_is_one_card_that_stands_for_the_one_you_can_cook()
    {
        var page = Station(Stocked(), book: FoldedBook);

        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.ch-tile')"));
        Assert.Contains("ch-ready", page.Text("cookingPage().querySelector('.ch-tile').className"));

        Press(page, "cookingPage().querySelector('.ch-tile')");

        Assert.Equal(2, Count(page, Ways));
        Assert.True(page.Is(Ways + "[1].classList.contains('ch-on')"));

        page.Click(Side + ".querySelector('.st-fill')");

        Assert.Equal(new PageCommand.Fill(StirFry), Assert.Single(page.Sent));
    }

    [Fact]
    public void Picking_another_recipe_of_the_dish_keeps_the_card_chosen_and_names_why_it_is_locked()
    {
        var page = Station(Stocked(), book: FoldedBook);

        Press(page, "cookingPage().querySelector('.ch-tile')");
        Press(page, Ways + "[0]");

        Assert.True(page.Is(Ways + "[0].classList.contains('ch-on')"));
        Assert.False(page.Is(Ways + "[1].classList.contains('ch-on')"));
        Assert.True(page.Is("cookingPage().querySelector('.ch-tile').classList.contains('ch-sel')"));
        Assert.Contains("Unlocked by a recipe book", page.Text(Ways + "[0].textContent"));
    }

    [Fact]
    public void A_dish_whose_second_recipe_uses_the_searched_food_is_found()
    {
        var page = Station(Stocked(), book: FoldedBook.Replace("\"Status\":1}", "\"Status\":1,\"CostText\":\"Leek|Pork\"}"));

        page.Run("type(cookingPage().querySelector('.ch-search'), 'leek')");
        page.Run("flushFrames()");

        Assert.False(page.Is("cookingPage().querySelector('.ch-tile').classList.contains('ch-off')"));
    }

    // ===== Tooltips and Info Pack =====

    [Fact]
    public void Hovering_a_dish_fills_the_page_tooltip_and_leaving_hides_it()
    {
        var page = Station(Stocked());

        page.Run($"pointTo({Tile(StirFry)})");

        Assert.Equal("block", page.Text(Tooltip + ".style.display"));
        Assert.Contains("Stir Fry", page.Text(Tooltip + ".textContent"));

        page.Run("pointTo(null)");

        Assert.Equal("none", page.Text(Tooltip + ".style.display"));
    }

    // The game's pages never use the browser's own tooltip, so a button with only a picture names itself in the page's.
    [Fact]
    public void Hovering_a_sort_drawn_as_a_picture_names_it()
    {
        var page = Station(Stocked());

        page.Run($"pointTo({Chip("0")})");

        Assert.Equal("Sort: Satiety", page.Text(Tooltip + ".textContent"));
    }

    [Fact]
    public void Dishes_and_foods_name_themselves_for_info_pack()
    {
        var page = Station(Stocked());

        Assert.Equal(FancyBowl.ToString(CultureInfo.InvariantCulture), page.Text(Tile(StirFry) + ".getAttribute('data-slip-item')"));

        Press(page, Tile(StirFry));

        Assert.Equal(1, Count(page, Side + $".querySelectorAll('.ch-dhead')[0].querySelectorAll('[data-slip-item]')"));

        Press(page, Pantry);

        Assert.Equal(Rice.ToString(CultureInfo.InvariantCulture), page.Text(ViewRow("Rice") + ".getAttribute('data-slip-item')"));
    }

    [Fact]
    public void With_info_pack_installed_a_food_leaves_the_page_tooltip_to_info_pack()
    {
        var page = Station(Stocked());

        page.Run("cookingFrame.contentWindow.__slipTagged = { configId: 0 }");
        Press(page, Pantry);
        page.Run($"pointTo({ViewRow("Rice")})");

        Assert.NotEqual("block", page.Text(Tooltip + ".style.display"));
        Assert.True(page.Is("!cookingFrame.contentWindow.shownItem"));
    }

    // ===== What an update redraws =====

    // The plugin sends a dish the page already has as its recipe id alone.
    [Fact]
    public void A_changed_dish_is_drawn_again_and_one_sent_as_its_id_keeps_what_it_had()
    {
        var kitchen = Stocked().Kitchen();
        var overlay = CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true);
        var delta = new OverlayDelta();
        var page = Station(Stocked());
        var first = delta.Next(overlay)!;

        page.Cooking(first.Json);
        delta.Sent(first);

        var readies = page.Readies;

        page.Cooking(delta.Next(OverlayDeltaTests.StirFryElsewhere(overlay))!.Json);
        page.Run("flushFrames()");
        Press(page, Tile(StirFry));

        Assert.Contains("Cellar", page.Text(Side + ".querySelector('.ch-where').textContent"));

        Press(page, Tile(PorkRice));

        Assert.Contains("Chest", page.Text(Side + ".querySelector('.ch-where').textContent"));
        Assert.Equal(readies, page.Readies);
    }

    // Every listener sits on the page document, set once, so drawing again never adds one.
    [Fact]
    public void Redrawing_for_a_new_overlay_or_tab_adds_no_listeners()
    {
        var kitchen = Stocked().Kitchen();
        var page = Station(Stocked());
        var listeners = page.Text("listenerCount");

        page.Cooking(OverlayDeltaTests.StirFryElsewhere(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true)));
        page.Run("flushFrames()");
        Press(page, Pantry);
        Press(page, Tile(StirFry));

        Assert.Equal(listeners, page.Text("listenerCount"));
    }

    [Fact]
    public void A_page_check_with_nothing_new_makes_no_nodes()
    {
        var page = Station(Stocked());

        Press(page, Tile(StirFry));
        page.Poll();

        var made = page.Text("cookingPage().made");

        page.Poll();
        page.Poll();

        Assert.Equal(made, page.Text("cookingPage().made"));
    }

    // The game's language changed: the words come over again and the open screen shows them.
    [Fact]
    public void New_words_draw_the_screen_again_in_them()
    {
        var page = Station(Stocked());

        Press(page, Tile(PorkRice));
        page.Run("window.__slcookinghubWords = Object.assign({}, window.__slcookinghubWords, { load: 'Fill it' })");
        page.Poll();
        page.Run("flushFrames()");

        Assert.Equal("Fill it", page.Text(Side + ".querySelector('.st-fill').textContent"));
    }

    // ===== Load order: the game can run Cooking Hub's script before the Toolkit's =====

    /// <summary>
    /// The plugin sends everything again when the page says it is ready, so the page says so only once the Toolkit's
    /// bridge can carry it, and then once.
    /// </summary>
    [Fact]
    public void Before_the_toolkit_loads_the_page_waits_and_says_ready_once_it_does()
    {
        var page = new PageScript(isToolkitFirst: false);

        Assert.Equal(0, page.Readies);

        page.LoadToolkit();

        Assert.Equal(1, page.Readies);
    }

    /// <summary>Odds the plugin sent before the Toolkit's script ran are drawn on the open cooking screen as soon as it runs.</summary>
    [Fact]
    public void Odds_sent_before_the_toolkit_loads_are_drawn_once_it_does()
    {
        var game = Stocked();

        game.Forecasts.Add(new Forecast(PorkRice, true, true));
        game.Pot.Add(S(8, Rice, owner: Workbench));

        var kitchen = game.Kitchen();
        var page = new PageScript(isToolkitFirst: false);

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking(PorkRice);
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true));
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-odds')"));

        page.LoadToolkit();

        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.ch-odds')"));
    }
}
