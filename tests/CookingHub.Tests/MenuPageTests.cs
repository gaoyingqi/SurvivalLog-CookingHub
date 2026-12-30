using System.Globalization;
using CookingHub.Core;
using Xunit;
using static CookingHub.Tests.FakeGame;

namespace CookingHub.Tests;

/// <summary>
/// The menu of dishes on the game's cooking screen, run on the fake page. The fake counts
/// what each draw does (new nodes, writes per element, animation frames, observers and listeners), so these tests check
/// the menu stays cheap as well as what it shows.
/// </summary>
public class MenuPageTests
{
    private const int FirstDish = 1001;
    private const int Dishes = 200;

    /// <summary>The one dish of the 200 that needs Pork; the others need Rice.</summary>
    private const int PorkDish = 1005;

    private const string Tiles = "cookingPage().querySelectorAll('.ch-tile')";
    private const string ShownTiles = Tiles + ".filter(function (t) { return !t.classList.contains('ch-off'); })";
    private const string Screen = "cookingPage().getElementById('cookingSystem')";
    private const string Strip = "cookingPage().querySelector('.ch-strip')";
    private const string PageFits = "cookingFrame.contentWindow.resizes";
    private const string BagPanel = "cookingPage().getElementById('backpackGrid').parentNode";

    private static readonly Cookbook BigBook = Book with { Recipes = WithDishes() };

    private static readonly string BigRows = Rows(Enumerable.Range(FirstDish, Dishes), BigBook);

    private static readonly PlayerStats Needs = new(new[] { 50, 60, 70, 80, 90 }, new[] { 100, 100, 100, 100, 100 });

    private static Dictionary<int, Recipe> WithDishes()
    {
        var recipes = Book.Recipes.ToDictionary(pair => pair.Key, pair => pair.Value);

        for (var id = FirstDish; id < FirstDish + Dishes; id++)
        {
            recipes[id] = R(id, "Dish " + (id - 1000).ToString("000", CultureInfo.InvariantCulture), specific: new[] { id == PorkDish ? Pork : Rice }, craftLevel: 1);
        }

        return recipes;
    }

    private static FakeGame Stocked() => new()
    {
        Stock = { S(1, Rice, count: 50), S(2, Pork, count: 5), S(3, Wheat, count: 3) },
    };

    private static Kitchen BigKitchen(FakeGame game) => game.Kitchen() with { Book = BigBook, Stats = Needs };

    /// <summary>The game's book rows for these recipes, as renderRecipeListFromData is handed them.</summary>
    private static string Rows(IEnumerable<int> ids, Cookbook book) =>
        "[" + string.Join(",", ids.Select(id => $"{{recipeId:{id},name:'{book.Recipes[id].Name}',status:1,variantCount:1,dishId:{id}}}")) + "]";

    private static string Overlay(Kitchen kitchen, StationExtras? extras = null) =>
        CookView.Overlay(kitchen, kitchen.Stove ?? throw new InvalidOperationException(), isShowingOdds: true, extras);

    /// <summary>
    /// The cooking screen open with the book, the bag and the pot, the overlay sent and every asked for frame drawn.
    /// setup runs first, before the screen opens; pot holds the instance ids of the pot's stacks.
    /// </summary>
    private static PageScript Open(Kitchen kitchen, string rows, string setup = "", long[]? pot = null)
    {
        var page = new PageScript();

        if (setup != "") page.Run(setup);

        page.Catalog(CatalogView.Write(kitchen.Book));
        page.OpenCooking();
        page.Run($"stationParts(cookingFrame, {rows}, false, null)");
        page.Run($"menuParts(cookingFrame, [{string.Join(",", pot ?? Array.Empty<long>())}])");
        page.Cooking(Overlay(kitchen));
        page.Poll();
        page.Run("flushFrames()");

        return page;
    }

    private static int Count(PageScript page, string expression) => Number(page, expression + ".length");

    private static int Number(PageScript page, string expression) => (int)double.Parse(page.Text(expression), CultureInfo.InvariantCulture);

    private static string TileOf(int id) => Tiles + $".filter(function (t) {{ return t.__chId === {id}; }})[0]";

    private static string Chip(string choice) => $"cookingPage().querySelectorAll('.ch-chip').filter(function (c) {{ return c.__chChoice === '{choice}'; }})[0]";

    private static string SideTab(string name) => $"cookingPage().querySelectorAll('.ch-tab').filter(function (t) {{ return t.getAttribute('data-side') === '{name}'; }})[0]";

    private static void Draw(PageScript page) => page.Run("flushFrames()");

    [Fact]
    public void Opening_with_200_dishes_builds_one_batch_of_tiles_and_the_next_as_the_grid_scrolls()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        Assert.True(page.Is(Screen + ".classList.contains('ch-menu-on')"));
        Assert.Equal(40, Count(page, Tiles));
        Assert.True(Number(page, $"1 + descendantsOf([{Tiles}[0]]).length") <= 6, "a tile is at most six elements");
        Assert.Equal(1, Number(page, "activeObservers()"));

        page.Run("scrollToEnd()");
        Draw(page);

        Assert.Equal(80, Count(page, Tiles));
    }

    [Fact]
    public void The_same_overlay_again_draws_once_and_writes_nothing()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows);

        page.Run("clearWrites(cookingPage().body)");
        page.Cooking(Overlay(kitchen));

        Assert.Equal(1, Number(page, "flushFrames()"));
        Assert.Equal(0, Number(page, $"writesUnder({Screen})"));
    }

    [Fact]
    public void One_dish_running_short_touches_only_its_tile()
    {
        var game = Stocked();
        var page = Open(BigKitchen(game), BigRows);

        Assert.True(page.Is(TileOf(PorkDish) + ".classList.contains('ch-ready')"));

        game.Stock.RemoveAll(stack => stack.ItemId == Pork);
        page.Run("clearWrites(cookingPage().body)");
        page.Cooking(Overlay(BigKitchen(game)));
        Draw(page);

        Assert.Equal(1, Count(page, "touchedTiles(cookingPage())"));
        Assert.Equal(PorkDish, Number(page, "touchedTiles(cookingPage())[0].__chId"));
        Assert.False(page.Is(TileOf(PorkDish) + ".classList.contains('ch-ready')"));
    }

    [Fact]
    public void Choosing_another_dish_touches_two_tiles()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        page.Click(TileOf(FirstDish));
        Draw(page);

        Assert.True(page.Is(TileOf(FirstDish) + ".classList.contains('ch-sel')"));

        page.Run("clearWrites(cookingPage().body)");
        page.Click(TileOf(FirstDish + 1));
        Draw(page);

        Assert.Equal(2, Count(page, "touchedTiles(cookingPage())"));
        Assert.False(page.Is(TileOf(FirstDish) + ".classList.contains('ch-sel')"));
        Assert.True(page.Is(TileOf(FirstDish + 1) + ".classList.contains('ch-sel')"));
    }

    [Fact]
    public void A_search_only_hides_and_shows_tiles()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);
        var made = page.Text("cookingPage().made");

        page.Run("type(cookingPage().querySelector('.ch-search'), 'Dish 00')");
        Draw(page);

        Assert.Equal(9, Count(page, ShownTiles));
        Assert.Equal(made, page.Text("cookingPage().made"));

        page.Run("type(cookingPage().querySelector('.ch-search'), '')");
        Draw(page);

        Assert.Equal(40, Count(page, ShownTiles));
        Assert.Equal(made, page.Text("cookingPage().made"));
    }

    [Fact]
    public void Twenty_overlays_in_one_frame_draw_once()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows);
        var asked = Number(page, "frameRequests");

        for (var i = 0; i < 20; i++) page.Cooking(Overlay(kitchen));

        Assert.Equal(asked + 1, Number(page, "frameRequests"));
        Assert.Equal(1, Number(page, "flushFrames()"));
    }

    [Fact]
    public void An_idle_menu_has_no_frame_or_timer_waiting_and_page_checks_ask_for_none()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);
        var asked = Number(page, "frameRequests");

        Assert.Equal(0, Number(page, "pendingFrames()"));
        Assert.Equal(0, Number(page, "pendingTimers()"));

        page.Poll();
        page.Poll();

        Assert.Equal(asked, Number(page, "frameRequests"));
        Assert.Equal(0, Number(page, "pendingFrames()"));
        Assert.Equal(0, Number(page, "pendingTimers()"));
    }

    [Fact]
    public void Closing_the_screen_leaves_the_games_page_as_it_was()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows);

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.book-item')"));

        page.Cooking(CookView.NoOverlay());
        Draw(page);

        Assert.Equal(0, Count(page, Tiles));
        Assert.False(page.Is("cookingPage().getElementById('ch-side')"));
        Assert.False(page.Is(Screen + ".classList.contains('ch-menu-on')"));
        Assert.Equal(1, Number(page, "cookingFrame.contentWindow.renderCalls"));
        Assert.Equal(Dishes, Count(page, "cookingPage().querySelectorAll('.book-item')"));
    }

    [Fact]
    public void Closing_the_screen_cancels_the_waiting_frame_and_takes_every_listener_off()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows);

        page.Cooking(Overlay(kitchen));

        Assert.Equal(1, Number(page, "pendingFrames()"));

        page.Cooking(CookView.NoOverlay());

        Assert.Equal(0, Number(page, "pendingFrames()"));
        Assert.Equal(0, Number(page, "activeObservers()"));
        Assert.Equal(0, Count(page, "(windowListeners.slbagcolumn || [])"));

        foreach (var type in new[] { "input", "focusin", "focusout", "mousedown" })
        {
            Assert.Equal(0, Count(page, $"(cookingPage().captures.{type} || [])"));
        }

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-menu')"));
    }

    [Fact]
    public void While_the_menu_shows_the_game_list_is_kept_but_not_drawn_and_the_star_marks_a_favourite()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        page.Run("cookingFrame.contentWindow.renderRecipeListFromData(cookingFrame.contentWindow.State.lastRecipes)");
        Draw(page);

        Assert.Equal(0, Number(page, "cookingFrame.contentWindow.renderCalls"));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.book-item')"));
        Assert.Equal(40, Count(page, Tiles));

        page.Click(TileOf(FirstDish));
        Draw(page);
        page.Click("cookingPage().querySelector('.ch-star')");
        Draw(page);

        Assert.Equal(FirstDish.ToString(CultureInfo.InvariantCulture), page.Text("cookingFrame.contentWindow.favs"));
        Assert.True(page.Is(TileOf(FirstDish) + ".classList.contains('ch-fav')"));
    }

    [Fact]
    public void The_needs_show_what_the_player_has_and_what_the_chosen_dish_adds()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);
        const string Numbers = "cookingPage().querySelectorAll('.ch-nnum')";

        Assert.Equal(5, Count(page, Numbers));
        Assert.Equal("50/100", page.Text(Numbers + "[0].children[0].textContent"));
        Assert.Equal("", page.Text(Numbers + "[0].children[1].textContent"));
        Assert.Equal("scaleX(0.5)", page.Text("cookingPage().querySelectorAll('.ch-nfill')[0].style.transform"));

        page.Click(TileOf(FirstDish));
        Draw(page);

        Assert.StartsWith("+", page.Text(Numbers + "[0].children[1].textContent"));
    }

    [Fact]
    public void Without_the_players_needs_the_bars_stay_hidden()
    {
        var game = Stocked();
        var page = Open(game.Kitchen() with { Book = BigBook }, BigRows);

        Assert.Equal("none", page.Text("cookingPage().querySelector('.ch-needs').style.display"));
    }

    [Fact]
    public void The_bag_column_mounts_late_takes_the_bag_panels_place_and_leaves_when_turned_off()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-bagcol')"));
        Assert.False(page.Is(BagPanel + ".classList.contains('ch-gamebag')"));

        page.Run("setBagColumn(fakeBagColumn())");

        Assert.Equal(1, Number(page, "bagColumn.mounts"));
        Assert.Equal("cooking", page.Text("bagColumn.options.kind"));
        Assert.True(page.Is("bagColumn.host.isConnected && bagColumn.host.classList.contains('ch-bagcol')"));
        Assert.True(page.Is($"bagColumn.host.nextSibling === {BagPanel}"));
        Assert.True(page.Is(BagPanel + ".classList.contains('ch-gamebag')"));
        Assert.True(page.Is(Screen + ".classList.contains('ch-bagcol-on')"));
        Assert.Equal("mainPotGrid", page.Text("bagColumn.options.dropTarget().id"));

        page.Run("setBagColumn(null)");

        Assert.Equal(1, Number(page, "bagColumn.unmounts"));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-bagcol')"));
        Assert.False(page.Is(BagPanel + ".classList.contains('ch-gamebag')"));
        Assert.False(page.Is(Screen + ".classList.contains('ch-bagcol-on')"));
    }

    [Fact]
    public void The_bag_column_hears_what_the_chosen_dish_needs_only_when_that_changes()
    {
        var page = Open(BigKitchen(Stocked()), BigRows, setup: "setBagColumn(fakeBagColumn())");

        Assert.Equal(1, Number(page, "bagColumn.mounts"));

        page.Click(TileOf(FirstDish));
        Draw(page);
        page.Click(TileOf(FirstDish + 1));
        Draw(page);

        Assert.Equal(1, Count(page, "bagColumn.needs"));
        Assert.Equal(Rice.ToString(CultureInfo.InvariantCulture), page.Text("bagColumn.needs[0]"));

        page.Click(TileOf(PorkDish));
        Draw(page);

        Assert.Equal(2, Count(page, "bagColumn.needs"));
        Assert.Equal(Pork.ToString(CultureInfo.InvariantCulture), page.Text("bagColumn.needs[1]"));
    }

    [Fact]
    public void An_item_picked_in_the_bag_column_shows_only_the_dishes_that_use_it_until_cleared()
    {
        var page = Open(BigKitchen(Stocked()), BigRows, setup: "setBagColumn(fakeBagColumn())");

        page.Run("bagColumn.options.onPick(" + Pork + ", 'Pork')");
        Draw(page);

        Assert.Equal(1, Count(page, ShownTiles));
        Assert.Equal(PorkDish, Number(page, ShownTiles + "[0].__chId"));
        Assert.Contains("Pork", page.Text("cookingPage().querySelector('.ch-pick').textContent"));

        page.Click("cookingPage().querySelector('.ch-pick')");
        Draw(page);

        Assert.Equal(40, Count(page, ShownTiles));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-pick')"));
    }

    [Fact]
    public void A_bag_column_that_refuses_is_not_asked_again_until_a_new_one_comes()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        page.Run("bagColumn.refuse = true; setBagColumn(fakeBagColumn())");
        page.Poll();
        page.Poll();

        Assert.Equal(1, Number(page, "bagColumn.mounts"));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-bagcol')"));
        Assert.False(page.Is(BagPanel + ".classList.contains('ch-gamebag')"));

        page.Run("bagColumn.refuse = false; setBagColumn(fakeBagColumn())");

        Assert.Equal(2, Number(page, "bagColumn.mounts"));
        Assert.Equal(1, Count(page, "cookingPage().querySelectorAll('.ch-bagcol')"));
    }

    [Fact]
    public void A_bag_column_whose_host_was_removed_mounts_again()
    {
        var page = Open(BigKitchen(Stocked()), BigRows, setup: "setBagColumn(fakeBagColumn())");

        page.Run("bagColumn.host.remove()");
        page.Poll();

        Assert.Equal(2, Number(page, "bagColumn.mounts"));
        Assert.Equal(1, Number(page, "bagColumn.unmounts"));
        Assert.True(page.Is("bagColumn.host.isConnected"));
    }

    [Fact]
    public void Closing_the_screen_unmounts_the_bag_column()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows, setup: "setBagColumn(fakeBagColumn())");

        page.Cooking(CookView.NoOverlay());

        Assert.Equal(1, Number(page, "bagColumn.unmounts"));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-bagcol')"));
        Assert.False(page.Is(BagPanel + ".classList.contains('ch-gamebag')"));
    }

    [Fact]
    public void Clicking_pot_food_offers_other_food_of_its_type_and_sends_the_swap()
    {
        var game = Stocked();

        game.Pot.Add(S(55, Rice, owner: Workbench));

        var page = Open(BigKitchen(game), BigRows, pot: new long[] { 55 });
        const string Item = "cookingPage().getElementById('55')";

        page.Run($"var itemClicks = 0; {Item}.addEventListener('click', function () {{ itemClicks++; }})");
        page.Run($"dispatch({Item}.children[0], 'mousedown', {{ clientX: 10, clientY: 10 }})");
        page.Run($"dispatch({Item}.children[0], 'click', {{ clientX: 11, clientY: 10 }})");

        Assert.Equal(0, Number(page, "itemClicks"));
        Assert.Contains("Wheat", page.Text("cookingPage().getElementById('ch-swap').textContent"));

        page.Click("cookingPage().getElementById('ch-swap').querySelectorAll('.ch-chip')[0]");

        Assert.Equal(new PageCommand.Trade(55, Wheat), Assert.Single(page.Sent.OfType<PageCommand.Trade>()));
        Assert.False(page.Is("cookingPage().getElementById('ch-swap')"));
    }

    [Fact]
    public void Dragging_pot_food_is_left_to_the_game()
    {
        var game = Stocked();

        game.Pot.Add(S(55, Rice, owner: Workbench));

        var page = Open(BigKitchen(game), BigRows, pot: new long[] { 55 });
        const string Item = "cookingPage().getElementById('55')";

        page.Run($"var itemClicks = 0; {Item}.addEventListener('click', function () {{ itemClicks++; }})");
        page.Run($"dispatch({Item}.children[0], 'mousedown', {{ clientX: 10, clientY: 10 }})");
        page.Run($"dispatch({Item}.children[0], 'click', {{ clientX: 40, clientY: 10 }})");

        Assert.Equal(1, Number(page, "itemClicks"));
        Assert.False(page.Is("cookingPage().getElementById('ch-swap')"));
    }

    [Fact]
    public void A_pot_that_makes_no_dish_warns_of_a_Struggle_Meal()
    {
        var game = Stocked();

        game.Pot.Add(S(55, Rice, owner: Workbench));

        var page = Open(BigKitchen(game), BigRows, pot: new long[] { 55 });

        Assert.Equal("Nothing in the pot makes a dish, so it will cook Dark Food.", page.Text("cookingPage().getElementById('ch-potnote').querySelector('.ch-warn').textContent"));
    }

    [Fact]
    public void Food_no_forecast_dish_uses_is_named_as_going_back_to_the_bag()
    {
        var game = Stocked();

        game.Pot.Add(S(55, Rice, owner: Workbench));
        game.Pot.Add(S(56, Pork, owner: Workbench));
        game.Pot.Add(S(57, Wheat, owner: Workbench));
        game.Forecasts.Add(new Forecast(PorkRice, true, true));

        var page = Open(BigKitchen(game), BigRows, pot: new long[] { 55, 56, 57 });

        Assert.Equal(0, Count(page, "cookingPage().getElementById('ch-potnote').querySelectorAll('.ch-warn')"));
        Assert.Equal("No dish uses Wheat, so it goes back to your bag.", page.Text("cookingPage().getElementById('ch-potnote').querySelector('.ch-info').textContent"));
    }

    [Fact]
    public void Dishes_for_other_cookers_are_folded_away_and_name_the_cooker_they_need()
    {
        var game = Stocked();

        game.Allowed = new[] { PorkRice, StirFry };

        var kitchen = game.Kitchen() with { Cookers = new[] { new Cooker("Grill", new[] { FancyStirFry, Feast }) } };
        var page = Open(kitchen, Rows(new[] { PorkRice, StirFry, Feast }, Book));

        Assert.Equal(2, Count(page, Tiles));
        Assert.Contains("Dishes for other cookers", page.Text("cookingPage().querySelector('.ch-ohead').textContent"));
        Assert.Equal("2", page.Text("cookingPage().querySelector('.ch-count').textContent"));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-orow')"));

        page.Click("cookingPage().querySelector('.ch-ohead')");
        Draw(page);

        Assert.Equal(2, Count(page, "cookingPage().querySelectorAll('.ch-orow')"));
        Assert.Contains("Fancy Stir Fry", page.Text("cookingPage().querySelectorAll('.ch-orow')[0].textContent"));
        Assert.Contains("Cook this on: Grill", page.Text("cookingPage().querySelectorAll('.ch-orow')[1].textContent"));

        page.Click("cookingPage().querySelectorAll('.ch-orow')[1]");
        Draw(page);

        Assert.Equal("Cook this on: Grill", page.Text("cookingPage().getElementById('ch-side').querySelector('.ch-warn').textContent"));
    }

    [Fact]
    public void The_mixes_filter_shows_the_dishes_that_ask_for_food_types()
    {
        var page = Open(Stocked().Kitchen(), Rows(new[] { PorkRice, StirFry }, Book));

        Assert.Equal(2, Count(page, ShownTiles));

        page.Click(Chip("mix"));
        Draw(page);

        Assert.Equal(1, Count(page, ShownTiles));
        Assert.Equal(StirFry, Number(page, ShownTiles + "[0].__chId"));

        page.Click(Chip("type:" + Meat));
        Draw(page);

        Assert.Equal(2, Count(page, ShownTiles));
    }

    // The game restyles its whole page twice each time it fits itself to the window, so the menu may ask only when the
    // frame has a new size.
    [Fact]
    public void Opening_asks_the_page_to_fit_once_and_later_draws_never_ask_again()
    {
        var game = Stocked();
        var page = Open(BigKitchen(game), BigRows, setup: "setBagColumn(fakeBagColumn())");

        Assert.Equal(1, Number(page, PageFits));

        page.Click(TileOf(FirstDish));
        Draw(page);
        page.Click(SideTab("pot"));
        Draw(page);
        game.Stock.RemoveAll(stack => stack.ItemId == Pork);
        page.Cooking(Overlay(BigKitchen(game)));
        Draw(page);

        Assert.Equal(1, Number(page, PageFits));

        page.Run("setBagColumn(null)");
        Draw(page);

        Assert.Equal(2, Number(page, PageFits));
    }

    [Fact]
    public void The_pot_and_the_chosen_dish_share_one_place()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        Assert.False(page.Is(Screen + ".classList.contains('ch-potside')"));

        page.Click(SideTab("pot"));
        Draw(page);

        Assert.True(page.Is(Screen + ".classList.contains('ch-potside')"));

        page.Click(SideTab("dish"));
        Draw(page);

        Assert.False(page.Is(Screen + ".classList.contains('ch-potside')"));
    }

    [Fact]
    public void Dragging_food_out_of_the_games_bag_brings_the_pot_up()
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        PressBagFood(page, button: 0);
        MoveMouse(page, 103);
        Assert.False(page.Is(Screen + ".classList.contains('ch-potside')"));

        MoveMouse(page, 120);
        Assert.True(page.Is(Screen + ".classList.contains('ch-potside')"));
    }

    // The game starts a drag past 5 px, measured on the page before it was shrunk to fit the window.
    [Theory]
    [InlineData("", 105, false)]
    [InlineData("", 106, true)]
    [InlineData("0.5", 102, false)]
    [InlineData("0.5", 103, true)]
    public void The_pot_comes_up_when_the_game_starts_the_drag(string zoom, int x, bool isPotUp)
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        page.Run($"cookingPage().body.style.zoom = '{zoom}'");
        PressBagFood(page, button: 0);
        MoveMouse(page, x);

        Assert.Equal(isPotUp, page.Is(Screen + ".classList.contains('ch-potside')"));
    }

    [Fact]
    public void Closing_the_screen_while_food_is_held_leaves_the_dish_up_next_time()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows);

        PressBagFood(page, button: 0);
        page.Cooking(CookView.NoOverlay());
        MoveMouse(page, 300);

        Assert.Equal(0, Count(page, "(cookingPage().captures.mousemove || [])"));

        page.Cooking(Overlay(kitchen));
        Draw(page);

        Assert.False(page.Is(Screen + ".classList.contains('ch-potside')"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public void Clicking_food_in_the_games_bag_leaves_the_dish_up(int button, bool isLetGo)
    {
        var page = Open(BigKitchen(Stocked()), BigRows);

        PressBagFood(page, button);
        if (isLetGo) page.Run("fire(cookingPage().getElementById('cookingSystem'), 'mouseup', { clientX: 100, clientY: 100 })");
        MoveMouse(page, 200);

        Assert.False(page.Is(Screen + ".classList.contains('ch-potside')"));
    }

    private static void PressBagFood(PageScript page, int button) => page.Run(
        "var food = new FakeElement('div'); food.className = 'item'; cookingPage().getElementById('backpackGrid').appendChild(food); " +
        $"fire(food, 'mousedown', {{ button: {button}, clientX: 100, clientY: 100 }})");

    private static void MoveMouse(PageScript page, int x) =>
        page.Run($"fire(cookingPage().getElementById('cookingSystem'), 'mousemove', {{ clientX: {x}, clientY: 100 }})");

    [Fact]
    public void Each_filter_counts_its_dishes_and_a_second_press_shows_them_all_again()
    {
        var game = Stocked();

        game.Stock.RemoveAll(stack => stack.ItemId == Pork);

        var page = Open(BigKitchen(game), BigRows);

        Assert.Equal((Dishes - 1).ToString(CultureInfo.InvariantCulture), page.Text(Chip("cook") + ".__chCount.textContent"));
        Assert.Equal(Dishes.ToString(CultureInfo.InvariantCulture), page.Text(Chip("notmade") + ".__chCount.textContent"));
        Assert.Equal("0", page.Text(Chip("fav") + ".__chCount.textContent"));

        page.Click(Chip("fav"));
        Draw(page);

        Assert.Equal(0, Count(page, ShownTiles));

        page.Click(Chip("fav"));
        Draw(page);

        Assert.Equal(40, Count(page, ShownTiles));
    }

    [Fact]
    public void The_strip_lists_the_queue_takes_one_dish_out_and_clears_it()
    {
        var kitchen = BigKitchen(Stocked());
        var page = Open(kitchen, BigRows);

        Assert.Equal("Dishes you queue show up here.", page.Text(Strip + ".querySelector('.ch-next').textContent"));
        Assert.Equal(0, Count(page, Strip + ".querySelectorAll('.ch-x')"));

        page.Cooking(Overlay(kitchen, extras: new StationExtras(null, 0, new[] { FirstDish, PorkDish })));
        Draw(page);

        Assert.Equal(2, Count(page, Strip + ".querySelectorAll('.ch-qd')"));
        Assert.Contains("Dish 005", page.Text(Strip + ".querySelectorAll('.ch-qd')[1].textContent"));

        page.Click(Strip + ".querySelectorAll('.ch-qd')[1].querySelector('.interactive-btn')");

        Assert.Equal(new PageCommand.Unqueue(PorkDish), Assert.Single(page.Sent.OfType<PageCommand.Unqueue>()));

        // The page sends nothing more until the plugin answers the press.
        page.Status("Removed from the queue.");
        page.Cooking(Overlay(kitchen, extras: new StationExtras(null, 0, new[] { FirstDish })));
        Draw(page);
        page.Click(Strip + ".querySelector('.ch-x')");

        Assert.Single(page.Sent.OfType<PageCommand.ClearQueue>());

        page.Cooking(Overlay(kitchen));
        Draw(page);

        Assert.Equal(0, Count(page, Strip + ".querySelectorAll('.ch-x')"));
    }

    [Fact]
    public void The_strip_names_the_dish_that_cooks_and_Stop_presses_the_games_button()
    {
        var kitchen = BigKitchen(Stocked());
        var stove = kitchen.Stove ?? throw new InvalidOperationException();
        var page = Open(kitchen, BigRows);

        Assert.Equal("Not cooking", page.Text(Strip + ".querySelector('.ch-run').textContent"));
        Assert.Equal(0, Count(page, Strip + ".querySelectorAll('.ch-stopbtn')"));

        page.Run("cookingFrame.contentWindow.State.isCooking = true");
        page.Cooking(Overlay(kitchen with { Stove = stove with { IsCooking = true } }, extras: new StationExtras(FirstDish, 0, Array.Empty<int>())));
        Draw(page);

        Assert.Contains("Dish 001", page.Text(Strip + ".querySelector('.ch-run').textContent"));
        Assert.Equal(0, Number(page, "cookPresses"));

        page.Click(Strip + ".querySelector('.ch-stopbtn')");

        Assert.Equal(1, Number(page, "cookPresses"));
    }

    [Fact]
    public void A_hot_pot_shows_the_pot_without_drawing_a_dish()
    {
        var kitchen = BigKitchen(Stocked());
        var stove = kitchen.Stove ?? throw new InvalidOperationException();
        var page = Open(kitchen with { Stove = stove with { IsHotPot = true } }, BigRows);

        Assert.True(page.Is(Screen + ".classList.contains('ch-menu-on')"));
        Assert.True(page.Is(Screen + ".classList.contains('ch-hotpot')"));
        Assert.Equal(0, Count(page, Tiles));
        Assert.Equal(0, Count(page, "cookingPage().querySelectorAll('.ch-cat')"));
    }

    [Fact]
    public void Switching_between_a_hot_pot_and_a_stove_switches_the_screen()
    {
        var kitchen = BigKitchen(Stocked());
        var stove = kitchen.Stove ?? throw new InvalidOperationException();
        var hotPot = Overlay(kitchen with { Stove = stove with { IsHotPot = true } });
        var page = Open(kitchen with { Stove = stove with { IsHotPot = true } }, BigRows);

        page.Cooking(Overlay(kitchen));
        Draw(page);

        Assert.False(page.Is(Screen + ".classList.contains('ch-hotpot')"));
        Assert.True(Count(page, Tiles) > 0);

        page.Cooking(hotPot);
        Draw(page);

        Assert.True(page.Is(Screen + ".classList.contains('ch-hotpot')"));

        page.Cooking(CookView.NoOverlay());
        Draw(page);

        Assert.False(page.Is(Screen + ".classList.contains('ch-hotpot')"));
    }
}
