using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>The cooking screen's tabs, presses and odds as the player uses them, driven through page.js in Jint.</summary>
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

    [Fact]
    public void The_dish_list_keeps_one_height_so_the_window_does_not_grow_off_screen_as_dishes_appear()
    {
        var page = Station(Stocked());
        var css = page.Text("cookingPage().getElementById('ch-station-style').textContent");
        var list = Regex.Match(css, @"\.prediction-list\{height:min\((\d+)px[^}]*max-height:none");
        var suggestions = Regex.Match(css, @"#ch-nudges\{[^}]*max-height:(\d+)px;overflow-y:auto");

        Assert.True(list.Success, css);
        Assert.InRange(int.Parse(list.Groups[1].Value, CultureInfo.InvariantCulture), 180, 320);
        Assert.True(suggestions.Success, css);
    }

    private const string StationBook = "[{recipeId:1,name:'Pork Rice',status:0,variantCount:1},{recipeId:2,name:'Stir Fry',status:1,variantCount:1}]";

    /// <param name="gameShows">The recipes the game's dish filter lets through; null draws a row for every recipe.</param>
    private static PageScript Station(FakeGame game, StationExtras? extras = null, bool isCooking = false, string book = StationBook, bool isShowingUnlearned = false, int[]? gameShows = null, bool isChinese = false)
    {
        var kitchen = game.Kitchen();
        var page = new PageScript(isChinese: isChinese);
        var shown = gameShows == null ? "null" : "[" + string.Join(",", gameShows) + "]";

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {book}, {(isCooking ? "true" : "false")}, {shown})");
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true, extras, isShowingUnlearned));
        page.Poll();

        return page;
    }

    private static string StationTab(string word) => $"cookingPage().querySelectorAll('.ch-tab').filter(function (t) {{ return t.textContent.indexOf('{word}') === 0; }})[0]";

    [Fact]
    public void A_book_row_the_game_calls_short_gets_Load_when_storage_covers_it()
    {
        var page = Station(Stocked());

        Assert.Contains("Chest", page.Text("cookingPage().querySelectorAll('.book-item')[0].textContent"));
        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.book-item')[0].querySelectorAll('.st-fill.ch-st')"));
        Assert.True(page.Is("cookingPage().querySelectorAll('.book-item')[0].classList.contains('ch-storage')"));
        Assert.False(page.Is("cookingPage().querySelectorAll('.book-item')[1].classList.contains('ch-storage')"), "a row the game already fills keeps the game's button");

        page.Click("cookingPage().querySelectorAll('.book-item')[0].querySelector('.st-fill.ch-st')");

        Assert.Equal(new PageCommand.Fill(PorkRice), Assert.Single(page.Sent));
    }

    // The game folds dishes that make the same food into one row; a variant the player cannot cook yet carries a LockText.
    private static readonly string LockedBook =
        $"[{{recipeId:{PorkRice},name:'Pork Rice',status:0,variantCount:1}}," +
        $"{{recipeId:{StirFry},name:'Stir Fry',status:1,variantCount:2,variantsJson:'[{{\"RecipeId\":{StirFry},\"LockText\":\"\"}},{{\"RecipeId\":{FancyStirFry},\"LockText\":\"Unlocked by a recipe book\"}}]'}}," +
        $"{{recipeId:{Feast},name:'Feast',status:0,variantCount:1}}]";

    private const string LockedChip = "cookingPage().querySelectorAll('.ch-chip').filter(function (c) { return c.textContent === 'Locked'; })[0]";

    [Fact]
    public void The_Locked_chip_shows_a_dish_the_cook_cannot_make_yet_and_a_folded_row_holding_one()
    {
        var page = Station(Stocked(), book: LockedBook);

        page.Click(LockedChip);

        Assert.Equal("none", page.Text(BookRow("Pork Rice") + ".style.display"));
        Assert.Equal("", page.Text(BookRow("Stir Fry") + ".style.display"));
        Assert.Equal("", page.Text(BookRow("Feast") + ".style.display"));
    }

    // The game's dish filter (a category, Favorites, Not made) draws rows only for some recipes, so a row is not the
    // recipe at its position in State.lastRecipes.
    [Fact]
    public void A_book_row_shows_its_dish_when_the_game_draws_only_some_recipes()
    {
        var everyRow = Station(Stocked());
        var someRows = Station(Stocked(), gameShows: new[] { StirFry });
        var stirFry = everyRow.Text(Chips(BookRow("Stir Fry")));

        Assert.NotEqual(everyRow.Text(Chips(BookRow("Pork Rice"))), stirFry);
        Assert.Equal(1, Count(someRows, "cookingPage().querySelectorAll('.book-item')"));
        Assert.Equal(stirFry, someRows.Text(Chips(BookRow("Stir Fry"))));
        Assert.Equal(everyRow.Text(BookRow("Stir Fry") + ".querySelector('.ch-where').textContent"), someRows.Text(BookRow("Stir Fry") + ".querySelector('.ch-where').textContent"));
    }

    [Fact]
    public void Searching_still_works_when_the_game_draws_only_some_recipes()
    {
        var page = Station(Stocked(), book: LockedBook, gameShows: new[] { StirFry, Feast });

        page.Run("type(cookingPage().querySelector('.ch-search'), 'feast')");

        Assert.Equal("none", page.Text(BookRow("Stir Fry") + ".style.display"));
        Assert.Equal("", page.Text(BookRow("Feast") + ".style.display"));
    }

    private static string HiddenByBar(string id) => $"cookingPage().getElementById('{id}').classList.contains('ch-hidden')";

    // One set of filters: the bar's search, chips and sorts stand in for the game's search and dish filter row while the
    // bar shows, and the game's come back when it goes.
    [Fact]
    public void The_bar_hides_the_game_search_and_dish_filter_until_it_is_cleared()
    {
        var page = Station(Stocked());

        Assert.Contains("#recipePanelTitle.ch-hidden,#dishFilterBox.ch-hidden{display:none!important}", page.Text("cookingPage().getElementById('ch-station-style').textContent"));
        Assert.True(page.Is(HiddenByBar("recipePanelTitle")));
        Assert.True(page.Is(HiddenByBar("dishFilterBox")));

        page.Cooking(CookView.NoOverlay());
        page.Poll();

        Assert.False(page.Is(HiddenByBar("recipePanelTitle")));
        Assert.False(page.Is(HiddenByBar("dishFilterBox")));
    }

    private static string SortChip(string word) => $"cookingPage().querySelector('.ch-sorts').querySelectorAll('.ch-chip').filter(function (c) {{ return c.textContent === '{word}'; }})[0]";

    [Fact]
    public void A_sort_chip_puts_the_book_row_whose_dish_gives_the_most_first_and_Default_undoes_it()
    {
        var page = Station(Stocked());

        page.Click(SortChip("Satiety"));

        Assert.True(page.Is("cookingPage().getElementById('recipeList').classList.contains('ch-sorted')"));
        Assert.Equal("0", page.Text("cookingPage().querySelectorAll('.book-item')[1].style.order"));
        Assert.Equal("2", page.Text("cookingPage().querySelectorAll('.book-item')[0].style.order"));

        page.Click(SortChip("Default"));

        Assert.False(page.Is("cookingPage().getElementById('recipeList').classList.contains('ch-sorted')"));
        Assert.Equal("", page.Text("cookingPage().querySelectorAll('.book-item')[1].style.order"));
    }

    [Fact]
    public void A_sort_chip_orders_the_cook_now_tab_by_what_the_dish_gives()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));
        page.Click(SortChip("Stamina"));

        Assert.StartsWith("Stir Fry", page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.book-nm')[0].textContent"));
    }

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

        page.Click(StationTab(Texts.Page.Single(word => word.Key == "tabPantry").Phrase.Pick(isChinese)));

        var row = page.Text(ViewRow("Rice") + ".textContent");

        Assert.Contains(amount, row);
        Assert.Contains(places, row);
    }

    [Fact]
    public void Icons_on_the_cooking_screen_load_from_the_game_web_folder()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Pantry"));

        Assert.Contains("https://game.local/Res/Item/rice.png", page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('img').map(function (i) { return i.src; }).join(' ')"));
    }

    private static string ViewRow(string name) =>
        $"cookingPage().querySelector('.ch-view').querySelectorAll('.book-item').filter(function (r) {{ return r.textContent.indexOf('{name}') >= 0; }})[0]";

    private const string Tooltip = "cookingPage().getElementById('recipeTooltip')";

    private static string Chips(string node) =>
        $"{node}.querySelectorAll('.ch-give').map(function (c) {{ return c.getAttribute('title') + ' ' + c.textContent + (c.querySelectorAll('svg').length ? '' : ' (no icon)'); }}).join(', ')";

    [Fact]
    public void A_cook_now_card_shows_what_the_dish_gives_at_its_foot_with_an_icon_per_stat()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));

        Assert.Equal("Satiety +40, Stamina +8, Morale +5, Fitness +2, Life +1", page.Text(Chips(ViewRow("Stir Fry"))));
    }

    [Fact]
    public void Hovering_a_cook_now_card_fills_the_page_tooltip_the_way_a_book_row_does_and_leaving_hides_it()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));
        page.Run($"pointTo({ViewRow("Stir Fry")})");

        Assert.Equal("block", page.Text(Tooltip + ".style.display"));
        Assert.Equal("Stir Fry\nCan cook", page.Text(Tooltip + ".textContent"));

        page.Run("pointTo(null)");

        Assert.Equal("none", page.Text(Tooltip + ".style.display"));
    }

    [Fact]
    public void Hovering_a_pantry_card_shows_the_food_through_the_page_own_item_tooltip_and_its_stats()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Pantry"));
        page.Run($"pointTo({ViewRow("Rice")})");

        Assert.Equal(Rice.ToString(), page.Text("cookingFrame.contentWindow.shownItem.configId"));
        Assert.Equal("Rice", page.Text(Tooltip + ".textContent"));
        Assert.Equal("Satiety +6, Stamina +1", page.Text(Chips(ViewRow("Rice"))));
        Assert.Equal("", page.Text(Chips(ViewRow("Pork"))));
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
        var shown = page.Text(BookRow("Pork Rice") + ".querySelectorAll('.ch-st').filter(function (b) { return b.classList.contains('interactive-btn'); }).map(function (b) { return b.textContent; }).join(',')");

        Assert.Equal(buttons, shown);

        if (fromMultiPot < 0) return;

        page.Click(BookRow("Pork Rice") + ".querySelector('.st-fill.interactive-btn')");

        Assert.Equal(new PageCommand.Fill(PorkRice), Assert.Single(page.Sent));
    }

    private static string BookRow(string name) =>
        $"cookingPage().querySelectorAll('.book-item').filter(function (r) {{ return r.textContent.indexOf('{name}') >= 0; }})[0]";

    [Fact]
    public void A_recipe_book_row_shows_what_the_dish_gives_like_its_cook_now_card()
    {
        var page = Station(Stocked());

        Assert.Equal("Satiety +40, Stamina +8, Morale +5, Fitness +2, Life +1", page.Text(Chips(BookRow("Stir Fry"))));
    }

    [Fact]
    public void Cook_now_and_pantry_cards_name_their_dish_or_food_for_info_pack()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));

        Assert.Equal(FancyBowl.ToString(), page.Text(ViewRow("Stir Fry") + ".getAttribute('data-slip-item')"));

        page.Click(StationTab("Pantry"));

        Assert.Equal(Rice.ToString(), page.Text(ViewRow("Rice") + ".getAttribute('data-slip-item')"));
    }

    [Fact]
    public void With_info_pack_installed_a_card_leaves_the_page_tooltip_to_info_pack()
    {
        var page = Station(Stocked());

        page.Run("cookingFrame.contentWindow.__slipTagged = { configId: 0 }");
        page.Click(StationTab("Cook now"));
        page.Run($"pointTo({ViewRow("Stir Fry")})");

        Assert.Equal("none", page.Text(Tooltip + ".style.display"));

        page.Click(StationTab("Pantry"));
        page.Run($"pointTo({ViewRow("Rice")})");

        Assert.Equal("none", page.Text(Tooltip + ".style.display"));
        Assert.True(page.Is("!cookingFrame.contentWindow.shownItem"));
    }

    [Fact]
    public void Changing_tabs_under_the_cursor_hides_the_tooltip_its_card_opened()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));
        page.Run($"pointTo({ViewRow("Stir Fry")})");
        page.Click(StationTab("Pantry"));
        page.Poll();

        Assert.Equal("none", page.Text(Tooltip + ".style.display"));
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
    public void Searching_the_book_hides_rows_that_do_not_match()
    {
        var page = Station(Stocked());

        page.Run("type(cookingPage().querySelector('.ch-search'), 'stir')");

        Assert.Equal("none", page.Text("cookingPage().querySelectorAll('.book-item')[0].style.display"));
        Assert.Equal("", page.Text("cookingPage().querySelectorAll('.book-item')[1].style.display"));
        Assert.Contains(page.Sent, command => command is PageCommand.Focus { IsTyping: true });
    }

    [Fact]
    public void Repeat_last_shows_on_an_idle_empty_stove_and_asks_for_the_last_dish()
    {
        var page = Station(Stocked(), StationExtras.FromRecipeIds(PorkRice, 0, Array.Empty<int>()));

        Assert.Contains("Pork Rice", page.Text("cookingPage().getElementById('ch-repeat').textContent"));

        page.Click("cookingPage().getElementById('ch-repeat')");

        Assert.IsType<PageCommand.Repeat>(Assert.Single(page.Sent));
    }

    [Fact]
    public void The_game_cook_button_is_pressed_once_per_start_token_and_never_on_a_cooking_stove()
    {
        var game = Stocked();

        game.Pot.Add(S(8, Rice, owner: Workbench));

        var page = Station(game, StationExtras.FromRecipeIds(PorkRice, 7, Array.Empty<int>()));

        page.Poll();

        Assert.Equal("1", page.Text("cookPresses"));

        var busy = Station(game, StationExtras.FromRecipeIds(PorkRice, 9, Array.Empty<int>()), isCooking: true);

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

    [Fact]
    public void The_cooking_screen_has_a_Queued_tab_counting_the_stove_queue()
    {
        var page = Station(Stocked(), StationExtras.FromRecipeIds(null, 0, new[] { StirFry, PorkRice }));

        Assert.Equal("Recipe Book,Cook now,Queued,Pantry", page.Text("cookingPage().querySelectorAll('.ch-tab').map(function (t) { return t.getAttribute('data-label').split('|')[0]; }).join(',')"));
        Assert.Equal("2", page.Text(StationTab("Queued") + ".getAttribute('data-label').split('|')[1]"));
    }

    private const string TabNames = "cookingPage().querySelectorAll('.ch-tab').map(function (t) { return t.getAttribute('data-label').split('|')[0]; }).join(',')";

    // Secret shows from cooking level 9; the cook is level 2, so the game's book does not list it yet.
    [Fact]
    public void With_unlearned_recipes_on_a_Not_learned_tab_lists_them_with_their_level_and_Load()
    {
        var page = Station(Stocked(), isShowingUnlearned: true);

        Assert.Equal("Recipe Book,Cook now,Not learned,Queued,Pantry", page.Text(TabNames));
        Assert.Equal("1", page.Text(StationTab("Not learned") + ".getAttribute('data-label').split('|')[1]"));

        page.Click(StationTab("Not learned"));

        Assert.Contains("cooking level 9", page.Text(ViewRow("Secret") + ".textContent"));
        Assert.False(page.Is(ViewRow("Pork Rice")), "a recipe the book lists stays off the Not learned tab");

        page.Click(ViewRow("Secret") + ".querySelector('.st-fill')");

        Assert.Equal(new PageCommand.Fill(Secret), Assert.Single(page.Sent));
    }

    [Fact]
    public void With_unlearned_recipes_on_a_cook_now_card_says_its_recipe_is_not_learned()
    {
        var page = Station(Stocked(), isShowingUnlearned: true);

        page.Click(StationTab("Cook now"));

        Assert.Contains("not learned", page.Text(ViewRow("Secret") + ".textContent"));
        Assert.DoesNotContain("not learned", page.Text(ViewRow("Pork Rice") + ".textContent"));
    }

    [Fact]
    public void With_unlearned_recipes_off_the_cooking_screen_never_names_one()
    {
        var page = Station(Stocked());

        Assert.Equal("Recipe Book,Cook now,Queued,Pantry", page.Text(TabNames));

        page.Click(StationTab("Cook now"));

        Assert.False(page.Is(ViewRow("Secret")));
    }

    [Fact]
    public void Queue_sits_beside_Load_on_book_rows_and_cook_now_cards_and_asks_for_that_dish()
    {
        var page = Station(Stocked());

        Assert.Equal("Load,Queue", page.Text("cookingPage().querySelectorAll('.book-item')[0].querySelectorAll('.ch-st').filter(function (b) { return b.classList.contains('interactive-btn'); }).map(function (b) { return b.textContent; }).join(',')"));

        page.Click(QueueOnBookRow(1));

        Assert.Equal(new PageCommand.Queue(StirFry), Assert.Single(page.Sent));

        page.Status("Queued Stir Fry.");
        page.Click(StationTab("Cook now"));
        page.Click(ViewRow("Pork Rice") + ".querySelector('.ch-x')");

        Assert.Equal(new PageCommand.Queue(PorkRice), page.Sent[1]);
    }

    [Fact]
    public void A_full_queue_offers_no_Queue_button()
    {
        var page = Station(Stocked(), StationExtras.FromRecipeIds(null, 0, Enumerable.Repeat(StirFry, CookQueue.Limit).ToList()));

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.book-item')[1].querySelectorAll('.ch-x')"));
    }

    [Fact]
    public void The_Queued_tab_lists_the_queue_in_order_and_Remove_takes_one_off()
    {
        var page = Station(Stocked(), StationExtras.FromRecipeIds(null, 0, new[] { StirFry, PorkRice }));

        page.Click(StationTab("Queued"));

        Assert.Equal("1. Stir Fry", page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.book-nm')[0].textContent"));
        Assert.Equal("2. Pork Rice", page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.book-nm')[1].textContent"));

        page.Click(ViewRow("Pork Rice") + ".querySelector('.ch-x')");

        Assert.Equal(new PageCommand.Unqueue(PorkRice), Assert.Single(page.Sent));
    }

    [Fact]
    public void Remove_on_the_head_of_the_queue_sends_unqueue_zero()
    {
        var page = Station(Stocked(), StationExtras.FromRecipeIds(null, 0, new[] { StirFry, PorkRice }));

        page.Click(StationTab("Queued"));
        page.Click("cookingPage().querySelector('.ch-view').querySelectorAll('.book-item')[0].querySelector('.ch-x')");

        Assert.Equal(new PageCommand.Unqueue(0), Assert.Single(page.Sent));
    }

    [Fact]
    public void A_chain_stepper_shows_while_the_pot_has_food_even_when_chainMax_is_one_and_hides_when_empty_or_cooking()
    {
        var filled = Stocked();

        filled.Pot.Add(S(8, Rice, owner: Workbench));

        var shown = Station(filled, StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 1 });

        Assert.True(shown.Is("cookingPage().getElementById('ch-chain')"));
        Assert.Contains("x1", shown.Text("cookingPage().getElementById('ch-chain').textContent"));
        Assert.False(shown.Is("cookingPage().getElementById('ch-chain-n') && cookingPage().getElementById('ch-chain-n').classList.contains('interactive-btn')"), "v1 middle is not clickable");

        shown.Click("cookingPage().getElementById('ch-chain').querySelectorAll('button')[1]");

        Assert.Equal("x1", shown.Text("cookingPage().getElementById('ch-chain-n').textContent"));

        var empty = Station(Stocked(), StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 4 });

        Assert.False(empty.Is("cookingPage().getElementById('ch-chain')"));

        var cookingGame = Stocked();

        cookingGame.Pot.Add(S(8, Rice, owner: Workbench));
        cookingGame.IsCooking = true;

        var cooking = Station(cookingGame, StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 4 }, isCooking: true);

        Assert.False(cooking.Is("cookingPage().getElementById('ch-chain')"));
    }

    [Fact]
    public void The_chain_stepper_stays_drawn_when_chainMax_drops_to_one()
    {
        var game = Stocked();

        game.Pot.Add(S(8, Rice, owner: Workbench));

        var extras = StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 4 };
        var page = Station(game, extras);

        Assert.True(page.Is("cookingPage().getElementById('ch-chain')"));

        var kitchen = game.Kitchen();

        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true, extras with { ChainMax = 1 }));
        page.Poll();

        Assert.True(page.Is("cookingPage().getElementById('ch-chain')"));
        Assert.Equal("x1", page.Text("cookingPage().getElementById('ch-chain-n').textContent"));
    }

    [Fact]
    public void Overlay_names_the_stove_id_and_the_open_pot_pin()
    {
        var game = Stocked();

        game.Pot.Add(S(8, Rice, count: 2, owner: Workbench));
        game.Pot.Add(S(9, Pork, owner: Workbench));

        var kitchen = game.Kitchen();

        using var overlay = JsonDocument.Parse(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true));

        Assert.Equal(StoveId, overlay.RootElement.GetProperty("stove").GetProperty("id").GetInt64());

        var pin = overlay.RootElement.GetProperty("pin");

        Assert.Equal(Rice, pin[0].GetProperty("id").GetInt32());
        Assert.Equal(2, pin[0].GetProperty("n").GetInt32());
        Assert.Equal(Pork, pin[1].GetProperty("id").GetInt32());
        Assert.Equal(1, pin[1].GetProperty("n").GetInt32());
    }

    [Fact]
    public void Changing_the_pot_pin_resets_the_chain_stepper_to_one()
    {
        var game = Stocked();

        game.Pot.Add(S(8, Rice, owner: Workbench));
        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        var extras = StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 4 };
        var page = Station(game, extras);

        page.Click("cookingPage().getElementById('ch-chain').querySelectorAll('button')[1]");

        Assert.Equal("x2", page.Text("cookingPage().getElementById('ch-chain-n').textContent"));

        game.Pot.Clear();
        game.Pot.Add(S(8, Rice, count: 2, owner: Workbench));

        var kitchen = game.Kitchen();

        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true, extras));
        page.Poll();

        Assert.Equal("x1", page.Text("cookingPage().getElementById('ch-chain-n').textContent"));
    }

    private static FakeGame PotForChain()
    {
        var game = Stocked();

        game.Pot.Add(S(8, Rice, owner: Workbench));
        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        return game;
    }

    private static void RaiseChainN(PageScript page, int n)
    {
        for (var i = 1; i < n; i++) page.Click("cookingPage().getElementById('ch-chain').querySelectorAll('button')[1]");
    }

    [Fact]
    public void Clicking_cook_with_chain_five_sends_chain_and_does_not_press_the_game_button()
    {
        var game = PotForChain();
        var extras = StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 5 };
        var page = Station(game, extras);

        RaiseChainN(page, 5);
        Assert.Equal("x5", page.Text("cookingPage().getElementById('ch-chain-n').textContent"));

        page.Click("cookingPage().getElementById('cookBtn')");

        Assert.Equal(new PageCommand.Chain(5), Assert.Single(page.Sent));
        Assert.Equal("0", page.Text("cookPresses"));

        page.Status("Queued 4 more of this pot with the same ingredients.");
        page.Cooking(CookView.Overlay(game.Kitchen(), game.Kitchen().Stove!, isShowingOdds: true, extras with { Start = 7 }));
        page.Poll();

        Assert.Equal("1", page.Text("cookPresses"));

        page.Click("cookingPage().getElementById('cookBtn')");

        Assert.Single(page.Sent);
        Assert.Equal("2", page.Text("cookPresses"));
    }

    [Fact]
    public void A_busy_page_does_not_intercept_the_cook_button()
    {
        var game = PotForChain();
        var page = Station(game, StationExtras.FromRecipeIds(null, 0, Array.Empty<int>()) with { ChainMax = 5 });

        RaiseChainN(page, 5);
        page.Click(StationTab("Cook now"));
        page.Click(LoadOn("Stir Fry"));

        Assert.Equal(new PageCommand.Fill(StirFry), Assert.Single(page.Sent));

        page.Click("cookingPage().getElementById('cookBtn')");

        Assert.Single(page.Sent);
        Assert.Equal("1", page.Text("cookPresses"));
    }

    [Fact]
    public void A_pinned_job_that_occupies_the_limit_hides_the_Queue_button()
    {
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1) }, CookQueue.Limit);
        var page = Station(Stocked(), new StationExtras(null, 0, new[] { pin }));

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.book-item')[1].querySelectorAll('.ch-x')"));
    }

    [Fact]
    public void A_pinned_queue_row_shows_the_pin_items_and_the_same_ingredients_chip()
    {
        var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) });
        var page = Station(Stocked(), new StationExtras(null, 0, new[] { pin }));

        page.Click(StationTab("Queued"));

        var row = page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.book-item')[0].textContent");

        Assert.Contains("Rice x1", row);
        Assert.Contains("Pork x1", row);
        Assert.Contains("same ingredients", row);
    }

    [Fact]
    public void A_new_pin_at_the_head_redraws_the_queued_row()
    {
        var kitchen = Stocked().Kitchen();
        var first = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) });
        var second = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Wheat, 1), new PinNeed(Pork, 1) });
        var queued = CookQueue.Empty.Prepend(StoveId, first).Prepend(StoveId, second);
        var delta = new OverlayDelta();
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {StationBook}, false)");

        var firstPatch = delta.Next(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true, new StationExtras(null, 0, new[] { first })))!;

        page.Cooking(firstPatch.Json);
        delta.Sent(firstPatch);
        page.Poll();
        page.Click(StationTab("Queued"));

        Assert.Contains("Rice x1", page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.book-item')[0].querySelector('.ch-where').textContent"));

        var next = delta.Next(CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true, new StationExtras(null, 0, queued.For(StoveId))))!;

        page.Cooking(next.Json);
        page.Poll();

        var head = page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.book-item')[0].querySelector('.ch-where').textContent");

        Assert.Contains("Wheat x1", head);
        Assert.DoesNotContain("Rice", head);
    }

    private static string QueueOnBookRow(int index) => $"cookingPage().querySelectorAll('.book-item')[{index}].querySelector('.ch-x')";

    [Fact]
    public void Load_sends_one_press_until_the_plugin_answers()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));
        page.Click(LoadOn("Stir Fry"));
        page.Click(LoadOn("Stir Fry"));

        Assert.Equal(new PageCommand.Fill(StirFry), Assert.Single(page.Sent));

        page.Status("The pot is filled for Stir Fry.");
        page.Click(LoadOn("Stir Fry"));

        Assert.Equal(2, page.Sent.Count);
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

    /// <summary>
    /// The tabs and views live in the game's recipe book panel, so that whole panel is what follows Cooking Hub's UI
    /// size, fitted against the whole cooking screen at the page's own size. Each new zoom makes the page fit itself to
    /// the window again, and later page checks do not hand the panel over again.
    /// </summary>
    [Fact]
    public void The_recipe_book_panel_is_handed_to_the_toolkit_once_and_a_new_zoom_refits_the_page()
    {
        var kitchen = Stocked().Kitchen();
        var page = new PageScript();

        page.Run(FakeUi);
        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {StationBook}, false)");
        page.Cooking(CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true, null, false));
        page.Poll();
        page.Poll();

        Assert.Equal("1", page.Text("handed.length"));
        Assert.True(page.Is("handed[0].el === cookingPage().getElementById('recipeSection').parentNode && handed[0].el.className.indexOf('right-panel') >= 0"));
        Assert.True(page.Is("handed[0].options.mod === 'CookingHub' && handed[0].options.pageFits === true"));
        Assert.True(page.Is("handed[0].options.fit === cookingPage().getElementById('cookingSystem')"));
        Assert.Equal("0", page.Text("cookingFrame.contentWindow.resizes"));

        page.Run("handed[0].options.onZoom(1.5)");

        Assert.Equal("1", page.Text("cookingFrame.contentWindow.resizes"));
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

    private static string LoadOn(string name) => ViewRow(name) + ".querySelector('.st-fill')";

    [Fact]
    public void A_dish_only_set_aside_food_covers_is_hidden_since_it_cannot_be_loaded_or_queued()
    {
        var game = Stocked();
        var page = Station(game, StationExtras.FromRecipeIds(null, 0, Array.Empty<int>(), SetAsideForAnotherStove(game)));
        var row = "cookingPage().querySelectorAll('.book-item')[0]";

        Assert.Equal("none", page.Text(row + ".style.display"));
        Assert.Equal("", page.Text(RowButtons(row)));
        Assert.DoesNotContain("set aside", page.Text(row + ".textContent"));

        page.Click(StationTab("Cook now"));

        Assert.Equal(0, Count(page, "cookingPage().querySelector('.ch-view').querySelectorAll('.book-item')"));
    }

    // Queuing a dish can set food aside or fill the queue, which takes buttons off other rows. Each row keeps a fixed
    // column for its buttons either way, so the rows do not change shape under the player's cursor.
    [Fact]
    public void A_book_row_keeps_its_button_column_when_queuing_takes_its_buttons_away()
    {
        var game = Stocked();
        var full = Enumerable.Repeat(StirFry, CookQueue.Limit).ToList();
        var pages = new[]
        {
            (Buttons: "Load,Queue", Page: Station(game)),
            (Buttons: "Load", Page: Station(game, StationExtras.FromRecipeIds(null, 0, full))),
            (Buttons: "", Page: Station(game, StationExtras.FromRecipeIds(null, 0, Array.Empty<int>(), SetAsideForAnotherStove(game)))),
        };

        foreach (var (buttons, page) in pages)
        {
            var row = BookRow("Pork Rice");

            Assert.Equal(buttons, page.Text(RowButtons(row)));
            Assert.Equal("ch-acts", page.Text(row + ".children[" + row + ".children.length - 1].className.split(' ')[0]"));
            Assert.Equal(1, Count(page, row + ".querySelectorAll('.ch-acts')"));
        }
    }

    private static Reservation SetAsideForAnotherStove(FakeGame game) =>
        Reservation.Of(game.Kitchen(), CookQueue.Empty.Add(801, PorkRice), isSpoilingFirst: true, isByUnit: false);

    private static string RowButtons(string row) =>
        row + ".querySelectorAll('.ch-st').filter(function (b) { return b.classList.contains('interactive-btn'); }).map(function (b) { return b.textContent; }).join(',')";

    [Fact]
    public void A_queued_dish_no_food_is_set_aside_for_shows_as_short()
    {
        var game = Stocked();
        var queue = CookQueue.Empty.Add(StoveId, PorkRice).Add(StoveId, StirFry);
        var reserved = Reservation.Of(game.Kitchen(), queue, isSpoilingFirst: true, isByUnit: false);
        var page = Station(game, new StationExtras(null, 0, queue.For(StoveId), reserved));

        page.Click(StationTab("Queued"));

        Assert.Equal("waiting,short of food", page.Text("cookingPage().querySelector('.ch-view').querySelectorAll('.ch-sp').map(function (c) { return c.textContent; }).join(',')"));
    }

    // The plugin sends a book row the page already has as its recipe id alone: the row that changed is drawn again and
    // the others keep what was drawn on them, buttons and all.
    [Fact]
    public void A_changed_book_row_is_drawn_again_and_one_sent_as_its_id_keeps_its_drawing()
    {
        var kitchen = Stocked().Kitchen();
        var overlay = CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true);
        var delta = new OverlayDelta();
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {StationBook}, false)");

        var first = delta.Next(overlay)!;

        page.Cooking(first.Json);
        delta.Sent(first);
        page.Poll();
        page.Run(BookRow("Pork Rice") + ".querySelector('.ch-where').drawnBefore = true");

        var readies = page.Readies;

        page.Cooking(delta.Next(OverlayDeltaTests.StirFryElsewhere(overlay))!.Json);
        page.Poll();

        Assert.Equal("Cellar", page.Text(BookRow("Stir Fry") + ".querySelector('.ch-where').textContent"));
        Assert.True(page.Is(BookRow("Pork Rice") + ".querySelector('.ch-where').drawnBefore"), "a row the page already had is not drawn again");
        Assert.Contains("Chest", page.Text(BookRow("Pork Rice") + ".textContent"));
        Assert.Equal("Load,Queue", page.Text(BookRow("Pork Rice") + ".querySelectorAll('.ch-st').filter(function (b) { return b.classList.contains('interactive-btn'); }).map(function (b) { return b.textContent; }).join(',')"));
        Assert.Equal(readies, page.Readies);
    }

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

    // Every listener sits on the page document, set once; rows drawn again for a new overlay or tab add none, which
    // is what kept the cooking screen's listener count climbing with every refresh.
    [Fact]
    public void Redrawing_rows_for_a_new_overlay_or_tab_adds_no_listeners()
    {
        var kitchen = Stocked().Kitchen();
        var overlay = CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true);
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));

        var listeners = page.Text("listenerCount");

        page.Cooking(OverlayDeltaTests.StirFryElsewhere(overlay));
        page.Poll();
        page.Click(StationTab("Pantry"));
        page.Click(StationTab("Queued"));
        page.Click(StationTab("Cook now"));

        Assert.Equal(listeners, page.Text("listenerCount"));
        Assert.Contains("Cellar", page.Text(ViewRow("Stir Fry") + ".textContent"));
    }

    // A cook now card whose dish did not change keeps its node, and its buttons still answer.
    [Fact]
    public void A_cook_now_card_whose_dish_did_not_change_is_kept_and_still_presses()
    {
        var kitchen = Stocked().Kitchen();
        var overlay = CookView.Overlay(kitchen, kitchen.Stove!, isShowingOdds: true);
        var delta = new OverlayDelta();
        var page = new PageScript();

        page.Catalog(CatalogView.Write(Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {StationBook}, false)");

        var first = delta.Next(overlay)!;

        page.Cooking(first.Json);
        delta.Sent(first);
        page.Poll();
        page.Click(StationTab("Cook now"));
        page.Run(ViewRow("Pork Rice") + ".keptFromBefore = true");
        page.Run(ViewRow("Stir Fry") + ".keptFromBefore = true");
        page.Cooking(delta.Next(OverlayDeltaTests.StirFryElsewhere(overlay))!.Json);
        page.Poll();

        Assert.True(page.Is(ViewRow("Pork Rice") + ".keptFromBefore"), "an unchanged card is not built again");
        Assert.False(page.Is(ViewRow("Stir Fry") + ".keptFromBefore"), "a changed card is built again");
        Assert.Contains("Cellar", page.Text(ViewRow("Stir Fry") + ".textContent"));

        page.Click(LoadOn("Pork Rice"));

        Assert.Equal(new PageCommand.Fill(PorkRice), Assert.Single(page.Sent));
    }

    // A page check that finds nothing new makes nothing on the page.
    [Fact]
    public void A_page_check_with_nothing_new_makes_no_nodes()
    {
        var page = Station(Stocked());

        page.Click(StationTab("Cook now"));
        page.Poll();

        var made = page.Text("cookingPage().made");

        page.Poll();
        page.Poll();

        Assert.Equal(made, page.Text("cookingPage().made"));
    }

    // Once the plugin says no stove is open and what was drawn is cleared, a page check touches no game page at all.
    [Fact]
    public void With_no_stove_open_a_page_check_does_no_work_after_clearing()
    {
        var page = Station(Stocked());

        page.Cooking(CookView.NoOverlay());
        page.Poll();

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-st')"));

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
        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.ch-bar')"));
    }

    // The game's language changed: the words come over again and every drawn row, kept or not, shows the new ones.
    [Fact]
    public void New_words_draw_the_book_rows_again_in_them()
    {
        var page = Station(Stocked());

        page.Run("window.__slcookinghubWords = Object.assign({}, window.__slcookinghubWords, { load: 'Fill it' })");
        page.Poll();

        Assert.Equal("Fill it", page.Text("cookingPage().querySelectorAll('.book-item')[0].querySelector('.st-fill.ch-st').textContent"));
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
