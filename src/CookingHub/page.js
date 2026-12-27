// Cooking Hub's web half. Runs in Root.html, the document every game page iframe sits in. Adds tabs, food and odds to
// the game's cooking screen. Talks to the plugin through Exiled's Toolkit's page API
// (etk.send("slmod|cookinghub|", "<verb>")) and is driven by window.__slcookinghub.
(function () {
  if (window.__slcookinghub) return;

  var PREFIX = 'slmod|cookinghub|';
  // The name the plugin's own UI size setting is set under in the Toolkit.
  var UI_SIZE_NAME = 'CookingHub';
  // The game's cooking screen, by its iframe's address.
  var COOKING_PAGE = /Cooking\.html/;
  var STATION_STYLE_ID = 'ch-station-style';
  var NUDGES_ID = 'ch-nudges';
  var BUSY_TIMEOUT_MS = 5000;
  var SVG_NS = 'http://www.w3.org/2000/svg';
  // Fail, Normal, Good, Perfect: the order the odds arrive in.
  var TIER_WORD = ['tFail', 'tNormal', 'tGood', 'tPerfect'];
  var PART_WORD = { fresh: 'partFresh', rotten: 'partRotten', exact: 'partExact', stove: 'partStove', difficulty: 'partDifficulty' };
  var SPOILING_HOURS = 24;

  var cat = { types: {}, items: {}, recipes: {} };
  var overlay = { show: false };
  var overlayVersion = 0;
  // Counts up with each catalog, so rows naming food redraw in the new names.
  var catVersion = 0;
  // The version each recipe book row last arrived with, from one count shared by all rows; a row the plugin sends as
  // its id alone keeps its version, so the game's recipe row drawn for it is left as it is.
  var dishVersion = {};
  var dishCount = 0;
  var byIdMemo = { version: -1, map: {} };
  var countsMemo = { key: '', counts: null };
  var isBusy = false;
  var busyTimer = 0;
  var hasReportedOddsDrawn = false;
  // The Toolkit's page API (window.ExiledToolkit). The game can run its script after this one, so this stays null
  // until it has; the cooking screen check and the messages to the plugin start then.
  var etk = null;
  // The Toolkit's check of the game's cooking screen, which hands each one shown to patchPage.
  var cookingWatch = null;
  // The words the plugin last handed over; new ones (the game's language changed) draw everything again.
  var wordsSeen = window.__slcookinghubWords;
  var wordsVersion = 0;

  // The plugin hands the words over before its first call, so a missing one only shows its key.
  function say(key) {
    var words = window.__slcookinghubWords || {};

    // A count (PageCounts) takes the line for its number, which goes first.
    if (words[key + '.one'] !== undefined && window.ExiledText) {
      var args = Array.prototype.slice.call(arguments, 1);

      return window.ExiledText.countNamed.apply(null, [words, key, Number(args[0])].concat(args.slice(1)));
    }

    var text = words[key] || key;

    for (var i = 1; i < arguments.length; i++) text = text.split('{' + (i - 1) + '}').join(String(arguments[i]));

    return text;
  }

  // Through the Toolkit's bridge. Nothing goes before its page API is there; the page says it is ready once it is.
  function send(message) {
    if (etk) etk.send(PREFIX, message);
  }

  // One press at a time: a double click would otherwise move food twice. Every press is answered by a status line,
  // which frees the buttons; the timer frees them anyway if that answer never comes.
  function sendAction(message) {
    if (isBusy) return;

    isBusy = true;
    clearTimeout(busyTimer);
    busyTimer = setTimeout(clearBusy, BUSY_TIMEOUT_MS);
    send(message);
  }

  function clearBusy() {
    isBusy = false;
    clearTimeout(busyTimer);
  }

  // ---------- DOM helpers ----------

  function make(doc, tag, className, content) {
    var node = doc.createElement(tag);

    if (className) node.className = className;
    if (content != null) node.textContent = content;

    return node;
  }

  // The recipe book panel, which holds the tabs and every view, is drawn at the UI size as far as the whole cooking
  // screen still fits the window at the page's own size, so the game never draws its own panels smaller for it. The
  // page fits itself to the window on resize, so it is told after each new zoom. Handed over once per panel.
  function sizeBook(doc, win, panel) {
    if (!panel || panel.__chSized) return;

    var screen = doc.getElementById('cookingSystem');

    if (!screen) return;

    panel.__chSized = true;
    etk.size(panel, {
      mod: UI_SIZE_NAME,
      fit: screen,
      pageFits: true,
      onZoom: function () { win.dispatchEvent(new win.Event('resize')); }
    });
  }

  // ---------- data ----------

  function catalog(data) {
    cat = { types: {}, items: {}, recipes: {} };

    ((data && data.types) || []).forEach(function (t) { cat.types[t.id] = t; });
    ((data && data.items) || []).forEach(function (i) { cat.items[i.id] = i; });
    ((data && data.recipes) || []).forEach(function (r) { cat.recipes[r.id] = r; });
    catVersion++;
    overlayVersion++;
  }

  function typeOf(id) { return cat.types[id] || { id: id, name: '#' + id }; }

  function itemOf(id) { return cat.items[id] || { id: id, name: '#' + id }; }

  function recipeOf(id) { return cat.recipes[id] || { id: id, name: '#' + id }; }

  // Hours as the pantry shows them: one decimal under ten hours, whole hours to two days, then days.
  function timeLeft(h) {
    if (h >= 48) return say('days', Math.round(h / 24));

    return say('hours', h < 10 ? Math.round(h * 10) / 10 : Math.round(h));
  }

  // ---------- API ----------

  // A press is done: the plugin shows what it did as an Exiled's Toolkit toast, so the page only frees its buttons.
  function status() {
    clearBusy();
  }

  // The odds for the game's cooking screen; drawn at once and kept up by the page check.
  function setCooking(data) {
    var next = data || { show: false };

    if (next.book) next.book = keepRows(next.book);

    overlay = next;
    overlayVersion++;
    refreshPages();
  }

  // A book row the plugin sends as its recipe id alone is the row this page already has. Should the page not have it
  // (a page loaded afresh before the plugin heard so), it asks for everything again.
  function keepRows(book) {
    var before = bookById();
    var isMissing = false;
    var rows = book.map(function (row) {
      if (typeof row !== 'number') {
        dishVersion[row.id] = ++dishCount;

        return row;
      }

      if (before[row]) return before[row];

      isMissing = true;

      return { id: row };
    });

    if (isMissing) send('ready');

    return rows;
  }

  // ---------- game pages ----------

  // The cooking screen is a same-origin iframe, so its document can be reached from here. The Toolkit hands it over at
  // every check because the game creates and drops that iframe whenever it likes, and redraws the forecast cards on
  // its own. Once a screen has nothing to show and was cleared, a check does nothing at all on it.
  function patchPage(doc, frame) {
    noticeWords();

    if (!overlay.show && !doc.__chDrawn) return;

    drawStation(doc, frame.contentWindow);
    drawOdds(doc, frame.contentWindow);
    doc.__chDrawn = overlay.show;
  }

  // What the page draws from changed: every cooking screen shown is drawn now rather than at the next check.
  function refreshPages() {
    if (cookingWatch) cookingWatch.refresh();
  }

  // The words come over again whenever the game's language changes, and everything drawn in the old ones is drawn again.
  function noticeWords() {
    var words = window.__slcookinghubWords;

    if (words === wordsSeen) return;

    wordsSeen = words;
    wordsVersion++;
    catVersion++;
    overlayVersion++;
  }

  // ---------- the game's cooking screen ----------

  // Classes the game's stylesheet already gives these pages (Cooking.html): its colours, its recipe rows.
  var STATION_CSS = [
    '.right-panel{width:400px!important}',
    // The game fits the screen to the window only when it opens, and its dish list grows with each dish (to 180px,
    // less than one dish with its odds), so the window changed height with every ingredient. Without a cap it pushed
    // Start cooking off the bottom. One height, 300px or less on a short screen, shows one and a half dishes and
    // scrolls past that. The suggestions scroll past three.
    '.cooking-system{min-height:780px!important}.recipe-section{min-height:300px!important}.prediction-list{height:min(300px,max(120px,calc(100vh - 740px)))!important;max-height:none!important}',
    '.action-buttons>button{flex:1 1 0;min-width:0}.action-buttons>.ch-btn2{flex:0 0 auto}',
    '.ch-bar{flex-shrink:0}',
    '#recipePanelTitle.ch-hidden,#dishFilterBox.ch-hidden{display:none!important}',
    '.ch-tabs{display:flex;gap:6px;margin-bottom:8px}',
    '.ch-tab{flex:1 1 auto;text-align:center;padding:6px 4px;font-size:13px;border-radius:6px;cursor:pointer;color:var(--text-dark);background:rgba(25,20,18,.85);border:1px solid rgba(255,255,255,.1);white-space:nowrap;min-width:0;overflow:hidden;text-overflow:ellipsis}',
    '.ch-tab:hover{color:var(--text-main);border-color:rgba(251,176,52,.4)}',
    '.ch-tab.ch-on{color:var(--warm-gold);border-color:rgba(251,176,52,.6);background:rgba(251,176,52,.12);font-weight:bold}',
    '.ch-tab .ch-n{display:inline-block;min-width:16px;padding:0 4px;margin-left:4px;border-radius:8px;font-size:10px;line-height:16px;background:rgba(251,176,52,.25);color:var(--warm-gold)}',
    '.ch-tab .ch-n.ch-red{background:rgba(224,85,85,.35);color:#ffb4b4}',
    '.ch-tools{display:flex;gap:6px;margin-bottom:8px;align-items:center}',
    '.ch-search{flex:1;min-width:0;padding:6px 9px;border-radius:5px;border:1px solid rgba(255,255,255,.15);background:rgba(0,0,0,.35);color:var(--text-main);font-size:12px;font-family:inherit}',
    '.ch-chip{font-size:11px;padding:4px 8px;border-radius:10px;cursor:pointer;color:var(--text-dark);border:1px solid rgba(255,255,255,.14);white-space:nowrap}',
    '.ch-chip.ch-on{color:var(--warm-gold);border-color:rgba(251,176,52,.55);background:rgba(251,176,52,.1)}',
    '.ch-where{font-size:11px;margin-top:2px;color:#9fc88a;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}',
    '.ch-where.ch-miss{color:rgba(255,255,255,.4)}',
    '.ch-mini{display:flex;height:5px;border-radius:3px;overflow:hidden;margin-top:4px;background:rgba(0,0,0,.5);width:100%}.ch-mini i{display:block;height:100%}',
    '.ch-sorted>*{flex-shrink:0}',
    '.ch-sorts{flex-wrap:wrap}.ch-sorts>.ch-sub{margin:0}',
    '.ch-pp{font-size:11px;color:var(--q-perfect);flex-shrink:0;width:34px;text-align:right}',
    '.book-item.ch-storage .st-fill{color:#111;background:var(--warm-gold);border-color:var(--warm-gold)}',
    '.ch-view{overflow-y:auto;height:0;min-height:0;flex-grow:1;display:flex;flex-direction:column;gap:6px;padding-right:5px}',
    '.ch-view::-webkit-scrollbar{width:4px}.ch-view::-webkit-scrollbar-thumb{background:rgba(255,255,255,.2);border-radius:2px}',
    '.ch-sub{font-size:11px;color:var(--text-dark);opacity:.8;padding:2px 2px 0}',
    '.ch-sp{font-size:11px;padding:2px 6px;border-radius:4px;flex-shrink:0}',
    '.ch-sp.ch-red{background:rgba(224,85,85,.25);color:#ffb4b4}.ch-sp.ch-amber{background:rgba(251,176,52,.18);color:var(--warm-gold)}',
    '.ch-sp.ch-dim{background:rgba(255,255,255,.06);color:var(--text-dark)}.ch-sp.ch-bad{background:rgba(224,85,85,.5);color:#fff}',
    '.ch-x{font-size:11px;padding:2px 6px;border-radius:4px;cursor:pointer;color:var(--text-dark);border:1px solid rgba(255,255,255,.14);flex-shrink:0}',
    // Load on top and Queue under it, each in its own slot of a column that keeps its size, so a row's name and food
    // keep their room whichever of the two the row offers.
    '.ch-acts{display:grid;grid-template-rows:22px 22px;row-gap:3px;width:58px;flex-shrink:0;align-content:center}',
    '.ch-acts>*{grid-column:1;text-align:center;line-height:12px;box-sizing:border-box}.ch-acts>.st-fill{grid-row:1}.ch-acts>.ch-x{grid-row:2;padding:4px 6px}',
    '.ch-odds{width:100%;margin-top:8px;display:grid;grid-template-columns:62px 1fr 38px;gap:3px 8px;align-items:center;font-size:11px}',
    '.ch-odds .ch-ot{color:var(--text-dark)}.ch-odds .ch-op{text-align:right;color:var(--text-main)}.ch-odds .ch-zero{opacity:.35}',
    '.ch-odds .ch-bar7{height:7px;border-radius:4px;background:rgba(0,0,0,.5);overflow:hidden}.ch-odds .ch-bar7 i{display:block;height:100%}',
    '.ch-why{width:100%;margin-top:6px;font-size:11px;color:var(--text-dark);display:flex;flex-wrap:wrap;gap:4px}',
    '.ch-why span{padding:1px 6px;border-radius:4px;background:rgba(255,255,255,.06)}',
    '.ch-why span.ch-up{color:#9fc88a}.ch-why span.ch-down{color:#ff9a9a;background:rgba(224,85,85,.15)}',
    '#ch-nudges{display:flex;flex-direction:column;gap:6px;margin-top:8px;max-height:110px;overflow-y:auto}',
    '.ch-nudge{display:flex;flex-shrink:0;align-items:center;gap:8px;padding:6px 9px;border-radius:6px;cursor:pointer;font-size:12px;color:var(--text-main);background:rgba(251,176,52,.1);border:1px dashed rgba(251,176,52,.55);font-family:inherit;text-align:left}',
    '.ch-nudge:hover{background:rgba(251,176,52,.22)}.ch-nudge .ch-gain{margin-left:auto;color:var(--q-perfect);font-weight:bold;white-space:nowrap}',
    '.ch-stoveline{font-size:12px;color:var(--text-dark);margin:0 0 8px;display:flex;justify-content:space-between;gap:8px}',
    '.ch-stoveline b{color:var(--text-main);font-weight:600}',
    '.ch-btn2{background:rgba(251,176,52,.12);color:var(--warm-gold);border:1px solid rgba(251,176,52,.55);padding:10px;border-radius:6px;font-size:13px;font-weight:bold;cursor:pointer;font-family:inherit;white-space:nowrap}',
    '.ch-btn2:hover{background:rgba(251,176,52,.25)}',
    '.ch-gives{display:flex;flex-wrap:wrap;gap:4px;margin-top:5px}',
    '.ch-give{display:inline-flex;align-items:center;gap:3px;padding:0 6px 0 4px;border:1px solid;border-radius:9px;font-size:11px;font-weight:700;line-height:16px;font-variant-numeric:tabular-nums}',
    '.ch-give svg{width:11px;height:11px;flex:none}',
    '.ch-give.ch-gain{color:#7fd67a;background:rgba(102,187,106,.13);border-color:rgba(102,187,106,.35)}',
    '.ch-give.ch-loss{color:#f07a76;background:rgba(239,83,80,.13);border-color:rgba(239,83,80,.35)}',
    '.ch-fuelbtn{font-size:11px;padding:3px 8px;border-radius:4px;cursor:pointer;color:var(--warm-gold);background:rgba(251,176,52,.12);border:1px solid rgba(251,176,52,.45);margin-left:8px}'
  ].join('\n');

  // Best first, the order the odds are drawn in, with the colours the game gives each quality.
  var TIER_ORDER = [3, 2, 1, 0];
  var TIER_COLOR = ['#8a8a8a', 'rgba(255,255,255,.6)', 'var(--q-good)', 'var(--q-perfect)'];
  // Not learned shows only while the plugin sends the recipes the game's book does not list yet.
  var STATION_TABS = [['book', 'tabBook'], ['now', 'tabNow'], ['unlearned', 'tabUnlearned'], ['queue', 'tabQueue'], ['pantry', 'tabPantry']];
  var STATION_FILTERS = [['all', 'fAll'], ['load', 'fCanLoad'], ['new', 'fNew'], ['locked', 'fLocked']];
  // Sort keys: an index into a dish's gives (satiety, morale, stamina, health, vitality), or the Perfect chance.
  var STATION_SORTS = [['none', 'sNone'], [0, 'sSatiety'], [2, 'sStamina'], [1, 'sMorale'], [3, 'sHealth'], [4, 'sVitality'], ['quality', 'sQuality']];
  // Marks everything drawn on the cooking screen, so it can all be taken off again.
  var OURS = 'ch-st';
  // The game's book title, which holds its search, and its dish filter row: hidden with HIDDEN while the bar shows.
  // A class apart from OURS, so clearing the screen never removes them.
  var GAME_FILTER_IDS = ['recipePanelTitle', 'dishFilterBox'];
  var HIDDEN = 'ch-hidden';
  // The stats a card shows, in the sort chips' order: an index into gives, its name and a 12px icon (a bowl, a bolt,
  // a face, a cross, a heart).
  var GIVES_SHOWN = [
    [0, 'sSatiety', [['path', { d: 'M1 6.2h10c-.2 2.6-2.3 4.6-5 4.6S1.2 8.8 1 6.2z', fill: 'currentColor' }], ['path', { d: 'M4.4 1.2c-.7.9.7 1.5 0 2.8M7.6 1.2c-.7.9.7 1.5 0 2.8', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.1', 'stroke-linecap': 'round' }]]],
    [2, 'sStamina', [['path', { d: 'M7.2.6 2 7h3.3l-.6 4.4L10 4.9H6.6z', fill: 'currentColor' }]]],
    [1, 'sMorale', [['circle', { cx: '6', cy: '6', r: '4.9', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.2' }], ['circle', { cx: '4.3', cy: '4.9', r: '.85', fill: 'currentColor' }], ['circle', { cx: '7.7', cy: '4.9', r: '.85', fill: 'currentColor' }], ['path', { d: 'M3.7 7.1c1.2 1.6 3.4 1.6 4.6 0', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.2', 'stroke-linecap': 'round' }]]],
    [3, 'sHealth', [['path', { d: 'M4.4 1h3.2v3.4H11v3.2H7.6V11H4.4V7.6H1V4.4h3.4z', fill: 'currentColor' }]]],
    [4, 'sVitality', [['path', { d: 'M6 10.8C2.4 8.3 1 6.5 1 4.4 1 2.9 2.2 1.7 3.6 1.7c1 0 1.9.5 2.4 1.3.5-.8 1.4-1.3 2.4-1.3 1.4 0 2.6 1.2 2.6 2.7 0 2.1-1.4 3.9-5 6.4z', fill: 'currentColor' }]]]
  ];

  // What the player chose on the cooking screen; the version counts up with each choice so the views redraw.
  var station = { tab: 'book', filter: 'all', sort: 'none', search: '', version: 0, started: 0 };

  function drawStation(doc, win) {
    if (!overlay.show || !overlay.book) {
      clearStation(doc);

      return;
    }

    etk.addStyle(doc, STATION_STYLE_ID, STATION_CSS);
    delegate(doc);
    doc.__chStation = true;

    var section = doc.getElementById('recipeSection');
    var list = doc.getElementById('recipeList');

    if (station.tab === 'unlearned' && !overlay.unlearned) station.tab = 'book';

    if (isMenuShown()) {
      if (section) sizeBook(doc, win, section.parentNode);

      openMenu(doc, win);
    } else {
      closeMenu(doc);

      if (section && list) {
        sizeBook(doc, win, section.parentNode);
        hideGameFilters(doc, true);
        drawBar(doc, section, list);
        drawBookRows(doc, win, list);
        drawView(doc, section, win);
      }
    }

    drawStoveLine(doc);
    drawRepeat(doc);
    drawTopUp(doc);
    pressStart(doc, win);
  }

  // Runs once after the station was drawn, not on every page check while there is nothing to draw.
  function clearStation(doc) {
    if (!doc.__chStation) return;

    doc.__chStation = false;
    closeMenu(doc);
    bookDrawn.list = null;
    doc.querySelectorAll('.' + OURS).forEach(function (node) { node.remove(); });
    doc.__chHover = null;
    hideOwnTip(doc);
    hideGameFilters(doc, false);

    var list = doc.getElementById('recipeList');

    if (!list) return;

    list.style.display = '';
    list.querySelectorAll('.book-item').forEach(function (row) {
      row.style.display = '';

      // Its decoration went with the rest, so the row is drawn again when the station comes back.
      if (row.hasAttribute('data-ch')) row.setAttribute('data-ch', '');
    });
  }

  // The bar stands where the book's title and the game's dish filter were. Its search, chips and sorts work on every
  // tab and its search also finds where the food is kept, while the game's search, categories and favorites only work
  // on the game's list, so showing both would give the player two filter rows. The game sets their display on
  // every redraw, so a class whose rule wins over it hides them, and taking the class off gives them back.
  function hideGameFilters(doc, isHidden) {
    GAME_FILTER_IDS.forEach(function (id) {
      var node = doc.getElementById(id);

      if (node) node.classList.toggle(HIDDEN, isHidden);
    });
  }

  function stationKey() {
    return overlayVersion + ':' + station.version;
  }

  // A button on a game page: the page tells the game where its interactive parts are, so a click on it reaches it.
  // The press is marked on the node and heard by the one listener on its document, so no node carries its own.
  function pageButton(doc, tag, className, content, onPress) {
    var node = make(doc, tag, className + ' interactive-btn ' + OURS, content);

    node.setAttribute('data-interactive', '');
    node.__chPress = onPress;

    return node;
  }

  // One listener per kind on each game page document, set once. Clicks are heard while they travel down, so a click on
  // one of our buttons stops before the row under it, and the game's handlers there, can take it too. Tooltips
  // follow the cursor from one marked row to the next.
  function delegate(doc) {
    if (doc.__chDelegated) return;

    doc.__chDelegated = true;
    doc.addEventListener('click', function (e) {
      var node = marked(e.target, '__chPress');

      if (!node) return;

      e.stopPropagation();

      if (!node.disabled) node.__chPress();
    }, true);
    doc.addEventListener('mouseover', function (e) { pointAt(doc, marked(e.target, '__chTip')); }, true);
    doc.addEventListener('mouseout', function (e) { pointAt(doc, marked(e.relatedTarget, '__chTip')); }, true);
  }

  // The nearest node from here up that carries the mark.
  function marked(node, mark) {
    for (; node; node = node.parentNode) {
      if (node[mark]) return node;
    }

    return null;
  }

  // The cursor is now over row, or over none of ours: the tooltip the last one opened goes, and row's own shows.
  function pointAt(doc, row) {
    if (row === doc.__chHover) return;
    if (doc.__chHover) hideOwnTip(doc);

    doc.__chHover = row;

    if (row) row.__chTip();
  }

  function choose(change) {
    change();
    station.version++;
    refreshPages();
  }

  // ---------- tabs and filters ----------

  // Built once per screen so the search box keeps its cursor; only the labels and the lit choice change after that.
  function drawBar(doc, section, list) {
    var bar = firstChildWithClass(section, 'ch-bar');
    var drawnKey = stationKey();

    // Everything the bar shows comes from the overlay, the choices and the words, which the key counts.
    if (bar && bar.__chDrawn === drawnKey) return;

    var tabs = stationTabs();
    var tabIds = tabs.map(function (t) { return t[0]; }).join(',') + '|' + wordsVersion;

    // A new set of tabs builds the bar again; that only happens when the setting changes.
    if (bar && bar.getAttribute('data-tabs') !== tabIds) {
      bar.remove();
      bar = null;
    }

    if (!bar) {
      bar = buildBar(doc, tabs);
      bar.setAttribute('data-tabs', tabIds);
      section.insertBefore(bar, list);
    }

    var counts = tabCounts();

    kids(bar.children[0]).forEach(function (tab, i) {
      var id = tabs[i][0];
      var label = say(tabs[i][1]) + '|' + counts[id];

      setClass(tab, 'ch-tab interactive-btn' + (station.tab === id ? ' ch-on' : ''));

      if (tab.getAttribute('data-label') === label) return;

      tab.setAttribute('data-label', label);
      tab.textContent = say(tabs[i][1]);

      if (counts[id]) tab.appendChild(make(doc, 'span', 'ch-n' + (id === 'pantry' ? ' ch-red' : ''), String(counts[id])));
    });

    var tools = bar.children[1];

    var toolsShown = station.tab === 'book' || station.tab === 'now' || station.tab === 'unlearned' ? '' : 'none';

    setStyle(tools, 'display', toolsShown);
    kids(tools).slice(1, 1 + STATION_FILTERS.length).forEach(function (chip, i) {
      setClass(chip, 'ch-chip interactive-btn' + (station.filter === STATION_FILTERS[i][0] ? ' ch-on' : ''));
    });

    var sorts = bar.children[2];

    setStyle(sorts, 'display', toolsShown);
    kids(sorts).slice(1).forEach(function (chip, i) {
      setClass(chip, 'ch-chip interactive-btn' + (station.sort === STATION_SORTS[i][0] ? ' ch-on' : ''));
    });

    bar.__chDrawn = drawnKey;
  }

  // Writes only what differs, so a page check that finds nothing new changes nothing on the page.
  function setClass(node, value) {
    if (node.className !== value) node.className = value;
  }

  function setStyle(node, name, value) {
    if (node.style[name] !== value) node.style[name] = value;
  }

  function stationTabs() {
    return STATION_TABS.filter(function (t) { return t[0] !== 'unlearned' || !!overlay.unlearned; });
  }

  function buildBar(doc, shownTabs) {
    var bar = make(doc, 'div', 'ch-bar ' + OURS);
    var tabs = make(doc, 'div', 'ch-tabs');
    var tools = make(doc, 'div', 'ch-tools');
    var search = make(doc, 'input', 'ch-search');

    shownTabs.forEach(function (t) {
      tabs.appendChild(pageButton(doc, 'div', 'ch-tab', say(t[1]), function () { choose(function () { station.tab = t[0]; }); }));
    });

    search.setAttribute('placeholder', say('searchFood'));
    search.value = station.search;
    // Typing must not walk the player around, so the game's keys pause while the box has focus.
    search.addEventListener('focusin', function () { send('focus|1'); });
    search.addEventListener('focusout', function () { send('focus|0'); });
    search.addEventListener('input', function () { choose(function () { station.search = search.value; }); });
    tools.appendChild(search);

    STATION_FILTERS.forEach(function (f) {
      tools.appendChild(pageButton(doc, 'span', 'ch-chip', say(f[1]), function () { choose(function () { station.filter = f[0]; }); }));
    });

    var sorts = make(doc, 'div', 'ch-tools ch-sorts');

    sorts.appendChild(make(doc, 'span', 'ch-sub', say('sortBy')));
    STATION_SORTS.forEach(function (o) {
      sorts.appendChild(pageButton(doc, 'span', 'ch-chip', say(o[1]), function () { choose(function () { station.sort = o[0]; }); }));
    });

    bar.appendChild(tabs);
    bar.appendChild(tools);
    bar.appendChild(sorts);

    return bar;
  }

  // Worked out once per overlay and choice, not on every page check.
  function tabCounts() {
    var key = stationKey();

    if (countsMemo.key === key) return countsMemo.counts;

    countsMemo = {
      key: key,
      counts: {
        book: 0,
        now: (overlay.book || []).filter(isFree).length,
        unlearned: (overlay.book || []).filter(function (dish) { return dish.unlearned && isFree(dish); }).length,
        queue: (overlay.queue || []).length,
        pantry: (overlay.pantry || []).filter(function (s) { return s.spoiled > 0 || (s.hours != null && s.hours <= SPOILING_HOURS); }).length
      }
    };

    return countsMemo.counts;
  }

  // ---------- the game's recipe book rows ----------

  // The game draws a row for each entry of State.lastRecipes its dish filter lets through, in order, with an open
  // group's variants between rows. So each row is matched to its recipe by what the row shows, never by position.
  // The book is drawn again only when the overlay, a choice, the catalog, the game's recipes or its rows changed.
  var bookDrawn = { list: null, recipes: null, key: '', children: [] };
  var NO_RECIPES = [];

  function drawBookRows(doc, win, list) {
    var recipes = (win && win.State && win.State.lastRecipes) || NO_RECIPES;
    var key = stationKey() + ':' + catVersion;

    if (bookDrawn.list === list && bookDrawn.recipes === recipes && bookDrawn.key === key && sameChildren(list, bookDrawn.children)) return;

    bookDrawn = { list: list, recipes: recipes, key: key, children: kids(list) };

    var rows = bookDrawn.children.filter(function (child) { return child.classList.contains('book-item'); });
    var byId = bookById();

    var isSorted = station.sort !== 'none';

    setStyle(list, 'display', station.tab === 'book' ? (isSorted ? 'flex' : '') : 'none');
    setStyle(list, 'flexDirection', isSorted ? 'column' : '');
    list.classList.toggle('ch-sorted', isSorted);

    var rowRecipes = recipesOfRows(rows, recipes);

    if (!rowRecipes) return;

    // Sorting moves rows by flex order, never in the page, so the game's row order still holds.
    var order = rows.map(function (row, i) { return i; });

    if (isSorted) {
      order.sort(function (a, b) {
        return sortValue(byId[rowRecipes[b].recipeId]) - sortValue(byId[rowRecipes[a].recipeId]) || a - b;
      });
    }

    var place = {};

    order.forEach(function (rowIndex, n) { place[rowIndex] = n; });

    rows.forEach(function (row, i) {
      var recipe = rowRecipes[i];
      var dish = byId[recipe.recipeId];
      var isShown = matchesFilter(recipe, dish) && matchesSearch(recipe.name + ' ' + (recipe.costText || ''), dish);
      var variants = row.nextSibling;
      var hasVariants = variants && variants.classList.contains('recipe-variants');

      decorateRow(doc, row, recipe, dish);
      setStyle(row, 'display', isShown ? '' : 'none');
      setStyle(row, 'order', isSorted ? String(2 * place[i]) : '');

      if (hasVariants) {
        setStyle(variants, 'display', isShown ? '' : 'none');
        setStyle(variants, 'order', isSorted ? String(2 * place[i] + 1) : '');
      }
    });
  }

  // The recipe each row was drawn for: the next one in order with the row's name and lock. Null when a row matches
  // none, as while the page and State.lastRecipes disagree, and the rows are then left as the game drew them.
  function recipesOfRows(rows, recipes) {
    var matched = [];
    var next = 0;

    for (var i = 0; i < rows.length; i++) {
      while (next < recipes.length && !isRowOf(rows[i], recipes[next])) next++;

      if (next === recipes.length) return null;

      matched.push(recipes[next++]);
    }

    return matched;
  }

  // The game writes a recipe's name in the row's .book-nm, plus a lock badge when the cook can't make it yet.
  function isRowOf(row, recipe) {
    var name = row.querySelector('.book-nm');
    var isLocked = !!row.querySelector('.recipe-lock-badge');

    return !!name && name.textContent === String(recipe.name) && isLocked === !!recipe.craftLocked;
  }

  function sameChildren(node, before) {
    var children = node.children;

    if (children.length !== before.length) return false;

    for (var i = 0; i < children.length; i++) {
      if (children[i] !== before[i]) return false;
    }

    return true;
  }

  // Higher is better; a dish with nothing known sorts last.
  function sortValue(dish) {
    if (!dish) return -Infinity;
    if (station.sort === 'quality') return dish.chances ? dish.chances[3] : -1;

    return dish.gives ? dish.gives[station.sort] : -1;
  }

  function bookById() {
    if (byIdMemo.version === overlayVersion) return byIdMemo.map;

    var byId = {};

    (overlay.book || []).forEach(function (dish) { byId[dish.id] = dish; });
    byIdMemo = { version: overlayVersion, map: byId };

    return byId;
  }

  // The player's food covers the dish once the food set aside for queued dishes is left alone.
  function isFree(dish) {
    return !!dish && dish.state === 'ready' && !dish.setAside;
  }

  // A dish whose food is all set aside for the queue is hidden: it can't be loaded or queued until the queue uses it.
  function matchesFilter(recipe, dish) {
    if (dish && dish.setAside) return false;
    if (station.filter === 'load') return isFree(dish);
    if (station.filter === 'new') return !!dish && dish.isNew;
    if (station.filter === 'locked') return !!recipe.craftLocked || (!!dish && dish.state === 'locked') || hasLockedVariant(recipe);

    return true;
  }

  // A row the game folds from several dishes that make the same food: a variant the cook cannot make yet has a LockText.
  function hasLockedVariant(recipe) {
    return /"LockText":"[^"]/.test(recipe.variantsJson || '');
  }

  function matchesSearch(words, dish) {
    var needle = station.search.trim().toLowerCase();

    if (!needle) return true;

    var food = dish ? (dish.places || []).concat((dish.missing || []).map(needName)) : [];

    return (words + ' ' + food.join(' ')).toLowerCase().indexOf(needle) >= 0;
  }

  // Where the food is or what is missing, a bar of the odds, the Perfect chance, Load when the game's fill would
  // refuse (its rows only count the bag) but the player's storages cover the dish, or the pot can take the dish once
  // more, and Queue under it. Food set aside for queued dishes does not count, so a dish only it covers offers neither.
  // Keyed by what the row is drawn from, so a row whose dish did not change keeps its drawing through a new overlay.
  function decorateRow(doc, row, recipe, dish) {
    var key = [recipe.recipeId, dish ? dishVersion[dish.id] : '-', recipe.status, recipe.craftLocked ? 1 : 0, recipe.variantCount, overlay.queueFull ? 1 : 0, overlay.addsDish ? 1 : 0, catVersion].join(':');

    if (row.getAttribute('data-ch') === key) return;

    if (!row.hasAttribute('data-ch-class')) row.setAttribute('data-ch-class', row.className);

    var isGroup = !recipe.craftLocked && recipe.variantCount > 1;
    var isOpen = !!dish && !recipe.craftLocked && !isGroup && dish.state !== 'locked' && !dish.setAside;
    var gameClass = row.getAttribute('data-ch-class');

    row.setAttribute('data-ch', key);
    // The row's class is written once, and only when it differs, so the page restyles it only on a real change.
    setClass(row, isOpen && recipe.status === 0 && dish.state === 'ready'
      ? gameClass.split(' ').filter(function (name) { return name !== 'insuff'; }).join(' ') + ' fillable ch-storage'
      : gameClass);
    removeOurs(row);

    if (!dish) return;

    var body = firstChildWithClass(row, 'book-bd') || row;
    var gameButton = firstChildWithClass(row, 'st-fill') || firstChildWithClass(row, 'st-ready');

    removeOurs(body);
    body.appendChild(whereLine(doc, dish));
    addGives(doc, body, dish.gives);

    if (dish.chances) {
      body.appendChild(miniBar(doc, dish.chances));
      row.insertBefore(make(doc, 'span', 'ch-pp ' + OURS, dish.chances[3] + '%'), gameButton);
    }

    if (recipe.craftLocked || isGroup || dish.state === 'locked') return;

    // The game offers no fill once the pot already makes the dish, but a cook who can make several dishes in one pot
    // can load it again: three Watermelons in a juicer make three Watermelon Juices.
    var isLoadable = isFree(dish) && (recipe.status === 0 || (recipe.status === 2 && overlay.addsDish));

    row.appendChild(actions(doc, dish, isLoadable));
  }

  // Load and Queue in their column. The column is there even with neither, so a row keeps its shape while the queue
  // sets food aside or fills up. Queue cooks the dish on this stove once its finished dishes are taken out.
  function actions(doc, dish, isLoadable) {
    var column = make(doc, 'div', 'ch-acts ' + OURS);

    if (isLoadable) column.appendChild(pageButton(doc, 'span', 'st-fill', say('load'), function () {
      sendAction('fill|' + dish.id);

      if (menu) showPot();
    }));
    if (isFree(dish) && !overlay.queueFull) column.appendChild(pageButton(doc, 'span', 'ch-x', say('queue'), function () { sendAction('queue|' + dish.id); }));

    return column;
  }

  // A live HTMLCollection has no array methods.
  function kids(node) {
    return Array.prototype.slice.call(node.children);
  }

  function removeOurs(node) {
    kids(node).forEach(function (child) {
      if (child.classList.contains(OURS)) child.remove();
    });
  }

  function whereLine(doc, dish) {
    var missing = dish.missing || [];

    if (missing.length) return make(doc, 'div', 'ch-where ch-miss ' + OURS, say('missing', missing.map(needName).join(say('listComma'))));

    return make(doc, 'div', 'ch-where ' + OURS, (dish.places || []).join(say('listComma')));
  }

  function needName(need) {
    return need.type ? say('anyType', typeOf(need.id).name) : itemOf(need.id).name;
  }

  function miniBar(doc, chances) {
    var bar = make(doc, 'span', 'ch-mini ' + OURS);

    TIER_ORDER.forEach(function (tier) {
      var part = make(doc, 'i');

      part.style.width = chances[tier] + '%';
      part.style.background = TIER_COLOR[tier];
      bar.appendChild(part);
    });

    return bar;
  }

  // ---------- Cook now and Pantry ----------

  function drawView(doc, section, win) {
    var view = firstChildWithClass(section, 'ch-view');
    var key = station.tab + ':' + stationKey();

    if (station.tab === 'book') {
      if (view) {
        view.remove();
        doc.__chHover = null;
        hideOwnTip(doc);
      }

      return;
    }

    if (view && view.getAttribute('data-key') === key) return;

    // The view stays and keeps its scroll; only the rows whose drawing changed are made again.
    if (!view) view = section.appendChild(make(doc, 'div', 'ch-view ' + OURS));

    view.setAttribute('data-key', key);

    var rows = [];
    var add = function (rowKey, build) { rows.push([rowKey, build]); };

    if (station.tab === 'now') fillNow(doc, add, win);
    else if (station.tab === 'unlearned') fillUnlearned(doc, add, win);
    else if (station.tab === 'queue') fillQueue(doc, add, win);
    else fillPantry(doc, add, win);

    placeRows(doc, view, rows);
  }

  // Puts the rows in the view in order, keeping each node whose key it had last time and making only the new ones.
  // A key is everything the row is drawn from, so a kept row is already right.
  function placeRows(doc, view, rows, tab) {
    var before = view.__chRows || {};
    var now = {};
    var prefix = (tab || station.tab) + ':' + catVersion + ':' + (overlay.queueFull ? 1 : 0) + ':' + (overlay.cooking ? 1 : 0) + ':';

    rows.forEach(function (row, at) {
      var key = prefix + row[0];

      while (now[key]) key += '+';

      var node = before[key];

      if (node) delete before[key];
      else node = row[1]();

      now[key] = node;

      if (view.children[at] !== node) view.insertBefore(node, view.children[at] || null);
    });

    Object.keys(before).forEach(function (key) {
      var node = before[key];

      // A removed row never hears the cursor leave.
      if (node === doc.__chHover) pointAt(doc, null);

      node.remove();
    });

    view.__chRows = now;
  }

  // What this stove can make from the bag and every storage, the dish whose food spoils soonest first.
  // With a sort chosen, the dish that gives the most of it first.
  function cookNowDishes() {
    return (overlay.book || []).filter(isFree).sort(function (a, b) {
      if (station.sort !== 'none') {
        var by = sortValue(b) - sortValue(a);

        if (by) return by;
      }

      return (a.hours == null ? Infinity : a.hours) - (b.hours == null ? Infinity : b.hours);
    });
  }

  // Each fill hands add a key and a way to build every row it shows, in order; drawView keeps the rows it already has.
  function fillNow(doc, add, win) {
    var shown = cookNowDishes().filter(function (dish) {
      return matchesFilter({}, dish) && matchesSearch(recipeOf(dish.id).name, dish);
    });

    add('note', function () { return make(doc, 'div', 'ch-sub', say('nowNote')); });

    if (!shown.length) add('none', function () { return make(doc, 'div', 'ch-sub', say('nowNone')); });

    shown.forEach(function (dish) {
      add('d' + dish.id + ':' + dishVersion[dish.id], function () {
        var row = viewRow(doc, recipeOf(dish.id), recipeOf(dish.id).name, whereLine(doc, dish), 'fillable');

        if (dish.chances) row.children[1].appendChild(miniBar(doc, dish.chances));

        addGives(doc, row.children[1], dish.gives);
        tagForInfoPack(row, recipeOf(dish.id).dish);
        recipeTip(doc, win, row, dish.id);

        if (dish.unlearned) row.appendChild(make(doc, 'span', 'ch-sp ch-dim', say('unlearnedChip')));
        if (dish.hours != null) row.appendChild(spoilChip(doc, dish.hours));
        if (dish.chances) row.appendChild(make(doc, 'span', 'ch-pp', dish.chances[3] + '%'));

        row.appendChild(actions(doc, dish, true));

        return row;
      });
    });
  }

  // The recipes this stove cooks that the game's book does not list yet, the ones the player's food covers first.
  function fillUnlearned(doc, add, win) {
    var shown = (overlay.book || []).filter(function (dish) {
      return dish.unlearned && matchesFilter({}, dish) && matchesSearch(recipeOf(dish.id).name, dish);
    }).sort(function (a, b) {
      return (isFree(b) ? 1 : 0) - (isFree(a) ? 1 : 0) || (station.sort !== 'none' ? sortValue(b) - sortValue(a) : 0) || a.id - b.id;
    });

    add('note', function () { return make(doc, 'div', 'ch-sub', say('unlearnedNote')); });

    if (!shown.length) add('none', function () { return make(doc, 'div', 'ch-sub', say('unlearnedNone')); });

    shown.forEach(function (dish) {
      add('d' + dish.id + ':' + dishVersion[dish.id], function () {
        var recipe = recipeOf(dish.id);
        var row = viewRow(doc, recipe, recipe.name, whereLine(doc, dish), isFree(dish) ? 'fillable' : 'insuff');

        if (dish.chances) row.children[1].appendChild(miniBar(doc, dish.chances));

        addGives(doc, row.children[1], dish.gives);
        tagForInfoPack(row, recipe.dish);
        recipeTip(doc, win, row, dish.id);

        if (dish.showLevel > 0) row.appendChild(make(doc, 'span', 'ch-sp ch-dim', say('showsAt', dish.showLevel)));
        if (dish.chances) row.appendChild(make(doc, 'span', 'ch-pp', dish.chances[3] + '%'));

        row.appendChild(actions(doc, dish, isFree(dish)));

        return row;
      });
    });
  }

  // This stove's queue in the order it cooks, each with what its food needs and a button to take it off. A dish with
  // no food set aside is short and waits.
  function fillQueue(doc, add, win) {
    var queue = overlay.queue || [];
    var covered = overlay.queueCovered || [];
    var byId = bookById();

    add(queue.length ? 'note' : 'none', function () { return make(doc, 'div', 'ch-sub', queue.length ? say('queueNote') : say('queueNone')); });

    queue.forEach(function (id, i) {
      var dish = byId[id];
      var isCovered = covered[i] !== false;

      add('q' + i + ':' + id + ':' + (dish ? dishVersion[id] : '-') + ':' + (isCovered ? 1 : 0), function () {
        var recipe = recipeOf(id);
        var row = viewRow(doc, recipe, (i + 1) + '. ' + recipe.name, dish ? whereLine(doc, dish) : null, isCovered ? 'fillable' : 'insuff');

        if (dish) addGives(doc, row.children[1], dish.gives);

        recipeTip(doc, win, row, id);
        row.appendChild(make(doc, 'span', 'ch-sp ch-dim', say(isCovered ? 'waiting' : 'queueShortChip')));
        row.appendChild(pageButton(doc, 'span', 'ch-x', say('unqueue'), function () { sendAction('unqueue|' + id); }));

        return row;
      });
    });
  }

  // Every food the player has, soonest to spoil first; a click puts one in the pot from wherever it is kept.
  function fillPantry(doc, add, win) {
    var shelves = overlay.pantry || [];

    add(shelves.length ? 'note' : 'none', function () { return make(doc, 'div', 'ch-sub', shelves.length ? say('pantryNote') : say('pEmpty')); });

    shelves.forEach(function (s) {
      add('s' + JSON.stringify(s), function () {
        var item = itemOf(s.item);
        var amount = item.name + ' x' + s.count;
        var name = s.spoiled > 0 ? say('clause', amount, say('pSpoiled', s.spoiled)) : amount;
        var row = viewRow(doc, item, name, make(doc, 'div', 'book-cost', (s.places || []).join(say('listComma'))), s.count > 0 ? 'fillable' : 'insuff');

        addGives(doc, row.children[1], item.gives);
        tagForInfoPack(row, item.id);
        itemTip(doc, win, row, item);
        row.appendChild(s.spoiled > 0 && s.count === 0 ? make(doc, 'span', 'ch-sp ch-bad', say('spoiledWord')) : spoilChip(doc, s.hours));

        if (s.count > 0 && !overlay.cooking) {
          row.className += ' interactive-btn';
          row.setAttribute('data-interactive', '');
          row.__chPress = function () { sendAction('add|' + s.item); };
        }

        return row;
      });
    });
  }

  // A row in the game's recipe row style: icon, then name over a second line.
  function viewRow(doc, thing, name, second, stateClass) {
    var row = make(doc, 'div', 'book-item' + (stateClass ? ' ' + stateClass : ''));
    var iconBox = make(doc, 'div', 'book-ico');
    var body = make(doc, 'div', 'book-bd');

    if (thing.icon) {
      var img = make(doc, 'img');
      img.src = fromRoot(thing.icon);
      iconBox.appendChild(img);
    }

    body.appendChild(make(doc, 'div', 'book-nm', name));

    if (second) body.appendChild(second);

    row.appendChild(iconBox);
    row.appendChild(body);

    return row;
  }

  // Icon paths are relative to Root.html's folder (WebUI), and an image made by a game page would look for them below
  // that page's own folder instead.
  function fromRoot(path) {
    var href = String(location.href || '');

    if (/^[a-z]+:|^\//i.test(path) || href.indexOf('/') < 0) return path;

    return href.slice(0, href.lastIndexOf('/') + 1) + path;
  }

  // What a dish or food restores, at the foot of its card: one chip per stat it changes, with that stat's icon.
  function addGives(doc, parent, gives) {
    var row = givesRow(doc, gives);

    if (row) parent.appendChild(row);
  }

  function givesRow(doc, gives) {
    var row = make(doc, 'div', 'ch-gives ' + OURS);

    GIVES_SHOWN.forEach(function (stat) {
      var value = gives && gives[stat[0]];

      if (!value) return;

      var chip = make(doc, 'span', 'ch-give ' + (value > 0 ? 'ch-gain' : 'ch-loss'));

      chip.setAttribute('title', say(stat[1]));
      chip.appendChild(statIcon(doc, stat[2]));
      chip.appendChild(make(doc, 'span', '', (value > 0 ? '+' : '') + value));
      row.appendChild(chip);
    });

    return row.children.length ? row : null;
  }

  function statIcon(doc, shapes) {
    var svg = doc.createElementNS(SVG_NS, 'svg');

    svg.setAttribute('viewBox', '0 0 12 12');
    svg.setAttribute('aria-hidden', 'true');
    shapes.forEach(function (shape) {
      var part = doc.createElementNS(SVG_NS, shape[0]);

      Object.keys(shape[1]).forEach(function (name) { part.setAttribute(name, shape[1][name]); });
      svg.appendChild(part);
    });

    return svg;
  }

  // Info Pack draws its own tooltip over any element tagged with an item id; the tag does nothing without it.
  function tagForInfoPack(row, itemId) {
    if (itemId > 0) row.setAttribute('data-slip-item', String(itemId));
  }

  // With Info Pack installed it marks the page (__slipTagged) and draws a tagged row's tooltip itself; the page's
  // tooltip as well would say the same things twice.
  function hasInfoPack(win) {
    return !!(win && win.__slipTagged);
  }

  // Without Info Pack: the cooking page's own tooltip, written the way its recipe rows write it (name first).
  // The tooltip is marked on the row and shown by the page document's one cursor listener (delegate).
  function recipeTip(doc, win, row, id) {
    row.__chTip = function () {
      if (!hasInfoPack(win)) showOwnTip(doc, recipeTipText(win, id));
    };
  }

  function recipeTipText(win, id) {
    var words = (win && win.i18nText) || {};
    var recipes = (win && win.State && win.State.lastRecipes) || [];

    for (var i = 0; i < recipes.length; i++) {
      var r = recipes[i];

      if (!r || r.recipeId !== id) continue;

      var status = r.status === 2 ? words.recipeReady : r.status === 1 ? words.recipeCraftable : words.recipeInsufficient;

      return [r.name, r.effectText, String(r.costText || '').replace(/\|/g, '\n'), status].filter(function (line) { return !!line; }).join('\n');
    }

    return recipeOf(id).name;
  }

  // Without Info Pack: a food row shows the tooltip through the page's own showItemTip, as its bag slots do.
  function itemTip(doc, win, row, item) {
    row.__chTip = function () {
      var tip = doc.getElementById('recipeTooltip');

      if (hasInfoPack(win)) return;

      if (win && typeof win.showItemTip === 'function') win.showItemTip({ name: item.name, configId: item.id, itemId: 0 });
      else showOwnTip(doc, item.name);

      if (tip) tip.__chOwned = true;
    };
  }

  function showOwnTip(doc, content) {
    var tip = doc.getElementById('recipeTooltip');

    if (!tip) return;

    tip.textContent = content;
    tip.style.whiteSpace = 'pre-line';
    tip.style.display = 'block';
    tip.__chOwned = true;
  }

  // Only a tooltip one of our rows opened; the page's own stay as the page left them.
  function hideOwnTip(doc) {
    var tip = doc.getElementById('recipeTooltip');

    if (!tip || !tip.__chOwned) return;

    tip.__chOwned = false;
    tip.style.display = 'none';
  }

  function spoilChip(doc, hours) {
    if (hours == null) return make(doc, 'span', 'ch-sp ch-dim', say('pKeeps'));

    var tone = hours <= SPOILING_HOURS ? 'ch-red' : hours <= 3 * SPOILING_HOURS ? 'ch-amber' : 'ch-dim';

    return make(doc, 'span', 'ch-sp ' + tone, timeLeft(hours));
  }

  // ---------- the stove line, Repeat last, fuel ----------

  // A part of the game's page found once and held on its document while it is still on the page.
  function heldPart(doc, slot, selector) {
    var node = doc[slot];

    if (node && node.isConnected) return node;

    return (doc[slot] = doc.querySelector(selector));
  }

  // Puts the node build makes under parent, before `before`, unless the one already there was drawn for the same key.
  function keepDrawn(doc, id, key, parent, before, build) {
    var existing = doc.getElementById(id);

    if (existing && existing.getAttribute('data-key') === key && existing.parentNode === parent) return;
    if (existing) existing.remove();
    if (!parent || !build) return;

    var node = build();

    node.id = id;
    node.setAttribute('data-key', key);
    parent.insertBefore(node, before);
  }

  function drawStoveLine(doc) {
    var actions = heldPart(doc, '__chActions', '.action-buttons');
    var stove = overlay.stove;

    var key = stove ? [stove.name, stove.speed, stove.bonus, stove.cookSecs, catVersion].join('|') : '';

    keepDrawn(doc, 'ch-stoveline', key, actions && actions.parentNode, actions, stove && function () {
      var line = make(doc, 'div', 'ch-stoveline ' + OURS);
      var left = make(doc, 'span', '', stove.name + ': ');

      left.appendChild(make(doc, 'b', '', say('speed', stove.speed)));
      left.appendChild(doc.createTextNode(', '));
      left.appendChild(make(doc, 'b', '', say('quality', stove.bonus)));
      line.appendChild(left);

      if (stove.cookSecs != null) line.appendChild(make(doc, 'span', '', say('cookTime', cookTime(stove.cookSecs))));

      return line;
    });
  }

  function cookTime(seconds) {
    var minutes = Math.max(1, Math.round(seconds / 60));
    var hours = Math.floor(minutes / 60);

    return hours > 0 ? say('hm', hours, minutes % 60) : say('mins', minutes);
  }

  // Refills the pot with the dish this stove last started and starts it again: only while it stands empty and idle.
  function drawRepeat(doc) {
    var actions = menu ? menu.strip.children[2] : heldPart(doc, '__chActions', '.action-buttons');
    var isShown = overlay.last != null && !overlay.cooking && overlay.potEmpty;

    keepDrawn(doc, 'ch-repeat', isShown + ':' + catVersion + ':' + overlay.last, actions, null, isShown && function () {
      return pageButton(doc, 'button', 'ch-btn2', say('repeat', recipeOf(overlay.last).name), function () { sendAction('repeat'); });
    });
  }

  // Fuel of the kinds this stove already burns, from the bag and every storage.
  function drawTopUp(doc) {
    var header = heldPart(doc, '__chFuelHeader', '.fuel-section-header');
    var fuel = overlay.stove && overlay.stove.fuel;
    var isShown = !!fuel && fuel.known && fuel.have > 0;

    keepDrawn(doc, 'ch-topup', isShown + ':' + catVersion + ':' + (fuel ? fuel.have : 0), header, null, isShown && function () {
      return pageButton(doc, 'span', 'ch-fuelbtn', say('topUp', fuel.have), function () { sendAction('topup'); });
    });
  }

  // Repeat last and the queue ask for the game's Cook button once they filled the pot: the plugin raises the start
  // token for a few seconds, and only while the pot forecasts a dish it can start. The button also stops a cooking
  // stove, so it is pressed only while nothing cooks, and once per token.
  function pressStart(doc, win) {
    var token = overlay.start || 0;
    var cook = doc.getElementById('cookBtn');
    var isIdle = !!win && !!win.State && !win.State.isCooking;

    if (!token || token === station.started || overlay.cooking || overlay.potEmpty) return;
    if (!cook || cook.disabled || !isIdle) return;

    station.started = token;
    cook.click();
  }

  // ---------- odds on the cooking screen ----------

  // Draws only when the screen forecasts exactly the dishes the plugin read, in the same order, so odds never sit
  // under the wrong dish while one side catches up with the other.
  function drawOdds(doc, win) {
    var list = doc.getElementById('predictionList');
    var cards = list ? potCards(list) : NO_RECIPES;
    var isMatch = overlay.show && !!list && sameDishes(win, cards.length);

    if (!isMatch) {
      clearOdds(doc);

      return;
    }

    etk.addStyle(doc, STATION_STYLE_ID, STATION_CSS);
    delegate(doc);
    doc.__chOdds = true;

    var drawn = oddsDrawnFrom();

    for (var i = 0; i < cards.length; i++) {
      var odds = overlay.odds ? (overlay.lines || [])[i] : null;
      // Under the dish's name and hint, in the card's text column.
      var holder = firstChildWithClass(cards[i], 'pot-bd') || cards[i];

      if (holder.getAttribute('data-ch-version') === drawn.odds) continue;

      holder.setAttribute('data-ch-version', drawn.odds);
      ['ch-odds', 'ch-why', 'ch-potgives'].forEach(function (name) {
        var drawn = firstChildWithClass(holder, name);

        if (drawn) drawn.remove();
      });

      if (odds) {
        holder.appendChild(oddsBlock(doc, odds));
        holder.appendChild(whyBlock(doc, odds));
      }

      // A dish the player has not learned keeps its secret, as the card's own name and picture do.
      var gives = cards[i].classList.contains('known') ? givesRow(doc, (overlay.lineGives || [])[i]) : null;

      if (gives) {
        gives.className += ' ch-potgives';
        holder.appendChild(gives);
      }
    }

    if (overlay.odds) drawNudges(doc, list, drawn.nudges);
    else clearNudges(doc);

    if (!hasReportedOddsDrawn) send('diag|odds drawn on the cooking screen');
    hasReportedOddsDrawn = true;
  }

  // Keys for what the odds and the nudges are drawn from, counting up only when that changed, so an overlay that
  // changed elsewhere (the pantry, the book) leaves the forecast cards as they are. Worked out once per overlay.
  var oddsMemo = { version: -1, odds: { text: '', count: 0 }, nudges: { text: '', count: 0 }, keys: null };

  function oddsDrawnFrom() {
    if (oddsMemo.version === overlayVersion) return oddsMemo.keys;

    oddsMemo.version = overlayVersion;
    oddsMemo.keys = {
      odds: countUp(oddsMemo.odds, JSON.stringify([overlay.odds, overlay.level, overlay.ids, overlay.lines, overlay.lineGives, catVersion])),
      nudges: countUp(oddsMemo.nudges, JSON.stringify([overlay.cooking, overlay.nudges, catVersion]))
    };

    return oddsMemo.keys;
  }

  function countUp(seen, text) {
    if (seen.text !== text) {
      seen.text = text;
      seen.count++;
    }

    return String(seen.count);
  }

  // The forecast list's cards as a live list, held on the list, so a page check does not search for them again.
  function potCards(list) {
    return list.__chCards || (list.__chCards = list.getElementsByClassName('pot-card'));
  }

  function sameDishes(win, cardCount) {
    var entries = win && win.State && win.State.lastPredictionEntries;
    var ids = overlay.ids || [];

    if (!entries || entries.length !== ids.length || cardCount !== ids.length) return false;

    for (var i = 0; i < ids.length; i++) {
      if (entries[i].RecipeId !== ids[i]) return false;
    }

    return true;
  }

  // Runs once after odds were drawn, not on every page check while the forecast does not match.
  function clearOdds(doc) {
    if (!doc.__chOdds) return;

    doc.__chOdds = false;
    doc.querySelectorAll('.ch-odds').forEach(function (node) { node.remove(); });
    doc.querySelectorAll('.ch-why').forEach(function (node) { node.remove(); });
    doc.querySelectorAll('.ch-potgives').forEach(function (node) { node.remove(); });
    doc.querySelectorAll('[data-ch-version]').forEach(function (node) { node.setAttribute('data-ch-version', ''); });
    clearNudges(doc);
  }

  function clearNudges(doc) {
    var nudges = doc.getElementById(NUDGES_ID);

    if (nudges) nudges.remove();
  }

  // Runs on every page check, so it walks the live children instead of copying them.
  function firstChildWithClass(node, name) {
    var children = node.children;

    for (var i = 0; i < children.length; i++) {
      if (children[i].classList.contains(name)) return children[i];
    }

    return null;
  }

  // One line per quality, best first: its name, a bar, and the chance.
  function oddsBlock(doc, odds) {
    var box = make(doc, 'div', 'ch-odds');

    box.setAttribute('data-version', String(overlayVersion));

    TIER_ORDER.forEach(function (tier) {
      var chance = odds.chances[tier] || 0;
      var dim = chance ? '' : ' ch-zero';
      var bar = make(doc, 'span', 'ch-bar7' + dim);
      var fill = make(doc, 'i');

      fill.style.width = chance + '%';
      fill.style.background = TIER_COLOR[tier];
      bar.appendChild(fill);
      box.appendChild(make(doc, 'span', 'ch-ot' + dim, say(TIER_WORD[tier])));
      box.appendChild(bar);
      box.appendChild(make(doc, 'span', 'ch-op' + dim, chance + '%'));
    });

    return box;
  }

  // Why: the level's roll range, then each bonus and penalty.
  function whyBlock(doc, odds) {
    var why = make(doc, 'div', 'ch-why');

    why.appendChild(make(doc, 'span', '', say('whyLevel', overlay.level, odds.floor)));
    (odds.parts || []).forEach(function (p) {
      why.appendChild(make(doc, 'span', p.value < 0 ? 'ch-down' : 'ch-up', partName(p) + ' ' + (p.value > 0 ? '+' : '') + p.value));
    });

    return why;
  }

  function partName(p) {
    if (p.kind === 'season') return say('partSeason', p.count);

    return say(PART_WORD[p.kind] || p.kind);
  }

  // The changes that would raise the odds, as buttons under the forecast; only while the pot can still change.
  function drawNudges(doc, list, key) {
    var existing = doc.getElementById(NUDGES_ID);
    var nudges = overlay.cooking ? [] : overlay.nudges || [];

    if (!nudges.length) {
      if (existing) existing.remove();

      return;
    }

    // Under the whole pot row: the game puts the list between its arrow buttons in a side-by-side row, and a block
    // inside that row takes the list's width, which squeezes every dish card into a tall narrow strip.
    var row = (list.closest && list.closest('.pot-row')) || list;

    if (existing && existing.getAttribute('data-version') === key && existing.previousSibling === row) return;
    if (existing) existing.remove();

    var box = make(doc, 'div');

    box.id = NUDGES_ID;
    box.setAttribute('data-version', key);
    nudges.forEach(function (n) { box.appendChild(nudgeButton(doc, n)); });
    row.parentNode.insertBefore(box, row.nextSibling);
  }

  // A seasoning goes in as one more of it; a swap trades a spoiled ingredient for a fresh one of the same.
  function nudgeButton(doc, n) {
    var name = itemOf(n.item).name;
    var node = make(doc, 'button', 'ch-nudge interactive-btn', n.kind === 'season' ? say('nSeason', name) : say('nSwap', name));

    node.setAttribute('data-interactive', '');

    if (n.gain != null) node.appendChild(make(doc, 'span', 'ch-gain', say('nGain', n.gain + '%')));

    node.__chPress = function () { sendAction((n.kind === 'season' ? 'add' : 'swap') + '|' + n.item); };

    return node;
  }

  // ---------- the picture menu ----------

  // With [Screen] NewLayout on, the plugin adds "layout" to the overlay and the cooking screen gets a grid of dish
  // tiles, one column on its right for the chosen dish or the pot, a strip along the bottom for what cooks now and
  // next, and the bag column from Storage Hub on the left when it offers one.
  // Everything is drawn once per animation frame at most, and only the parts whose data changed.
  var MENU_STYLE_ID = 'ch-menu-style';
  var MENU_ON = 'ch-menu-on';
  var BAG_COLUMN_ON = 'ch-bagcol-on';
  var GAME_BAG = 'ch-gamebag';
  // The game's bag and pot panels, which have no class to place them by, and the screen while the pot tab is up.
  var BAG_BOX = 'ch-bag';
  var POT_BOX = 'ch-potbox';
  var POT_SIDE = 'ch-potside';
  var POT_NOTE_ID = 'ch-potnote';
  var SWAP_ID = 'ch-swap';
  // Tiles built before the grid is scrolled; the marker under the grid asks for the next batch as it comes into view.
  var MENU_BATCH = 40;
  // The chips next to the search, each with how many dishes it shows and, for the first four, the mark its tiles wear.
  var MENU_FILTERS = [['cook', 'fCanCook', 'ready'], ['near', 'fNear', 'near'], ['short', 'fShort', 'short'], ['locked', 'fLocked', 'locked'], ['fav', 'fFav', 'fav'], ['new', 'fNew', ''], ['notmade', 'fNotMade', '']];
  var SIDE_TABS = [['dish', 'tabDish'], ['pot', 'tabPot'], ['pantry', 'tabPantry']];
  // The most food type icons a mix shows on its tile, and the stats a tile has room for.
  var TILE_TYPES = 3;
  var TILE_STATS = 3;
  // Food that spoils within this many hours puts a clock on its dish; within the first number it is red.
  var SPOILS_NOW = 24;
  var SPOILS_SOON = 72;
  // The colour of each stat, by its index into gives. The colour of each food type, by its id, and the dark mix of it
  // behind a picture.
  var STAT_COLOR = ['#ff9d3c', '#c792f5', '#ffd94a', '#48cfb4', '#ff6470'];
  var TYPE_COLOR = { 1: '#e0ad4f', 2: '#e0694f', 3: '#ead9a0', 4: '#4fa8dc', 5: '#73bd55', 6: '#e8699b', 7: '#c58be0', 8: '#cbb58f', 9: '#3fbfae', 10: '#c9793f', 11: '#b98f6a' };
  var TYPE_TINT = { 1: '#6a5230', 2: '#6a3930', 3: '#6e664c', 4: '#335467', 5: '#405b30', 6: '#693a4c', 7: '#5c4862', 8: '#62583f', 9: '#2d5b52', 10: '#614029', 11: '#5b4939' };
  var MARKS = {
    ready: ['#74d162', [['path', { d: 'M3 6.4 5.2 8.6 9.2 3.8', fill: 'none', stroke: '#10240b', 'stroke-width': '1.8' }]]],
    short: ['#ff6b57', [['path', { d: 'M3.6 3.6 8.4 8.4M8.4 3.6 3.6 8.4', fill: 'none', stroke: '#3a0f08', 'stroke-width': '1.7' }]]],
    near: ['#ffb02e', [['path', { d: 'M4.6 4.2 6.3 3V9.2', fill: 'none', stroke: '#3a2405', 'stroke-width': '1.6' }]]],
    locked: ['#7f858d', [['path', { d: 'M3.6 5.6h4.8v3.4H3.6zM4.6 5.6V4.4a1.4 1.4 0 0 1 2.8 0v1.2', fill: 'none', stroke: '#17130f', 'stroke-width': '1.2' }]]],
    fav: ['#ffc933', [['path', { d: 'M6 2.4 7.1 4.8 9.7 5.1 7.8 6.9 8.3 9.5 6 8.2 3.7 9.5 4.2 6.9 2.3 5.1 4.9 4.8z', fill: '#4a3405' }]]]
  };
  // A press that moved further than this was a drag.
  var DRAG_PX = 4;

  // A small drawing as a CSS picture, so a tile needs no element for it. circle puts a disc of that colour behind it.
  function cssIcon(shapes, color, circle) {
    var parts = shapes.map(function (shape) {
      var names = Object.keys(shape[1]);

      return '<' + shape[0] + names.map(function (name) { return ' ' + name + '="' + String(shape[1][name]).replace('currentColor', color) + '"'; }).join('') + '/>';
    });

    return 'url("data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 12 12">' + (circle ? '<circle cx="6" cy="6" r="6" fill="' + circle + '"/>' : '') + parts.join('') + '</svg>') + '")';
  }

  // The frame: the bag, 672 of dishes, 400 for the dish or the pot (the widest pot the game has fits in 400). --chz is
  // the zoom of [Screen] size, which grows the menu's own parts, so the frame grows with it.
  var MENU_CSS = [
    '.cooking-system.ch-menu-on{--chz:1;display:grid;grid-template-columns:auto calc(672px*var(--chz)) max(400px,calc(400px*var(--chz)));grid-template-rows:auto auto minmax(0,1fr) auto;gap:0;padding:0;width:max-content;height:max(814px,calc(814px*var(--chz)))!important;min-height:0!important;box-sizing:border-box;overflow:hidden;background:#17130f;border:1px solid #ffffff1c;border-radius:14px;box-shadow:none;color:#f4efe6}',
    '.cooking-system.ch-menu-on::before{display:none}',
    '.cooking-system.ch-menu-on #recipePanelTitle,.cooking-system.ch-menu-on #dishFilterBox,.cooking-system.ch-menu-on #recipeSection{display:none!important}',
    '.cooking-system.ch-menu-on>.panel{border:0;border-radius:0;box-shadow:none;box-sizing:border-box;min-height:0}',
    '.cooking-system.ch-menu-on>.ch-bag{grid-column:1;grid-row:1/5;background:#1b2024}',
    '.cooking-system.ch-bagcol-on>.ch-gamebag{display:none!important}',
    '.cooking-system.ch-menu-on>.ch-bagcol{grid-column:1;grid-row:1/5;width:410px;box-sizing:border-box;padding:12px 10px;overflow:hidden;contain:content;background:#1b2024;border-right:1px solid #ffffff1c}',
    '.cooking-system.ch-menu-on>.ch-potbox{grid-column:3;grid-row:2;width:auto!important;padding:10px 8px 0;background:#211b16;border-left:1px solid #ffffff1c}',
    '.cooking-system.ch-menu-on>.right-panel{grid-column:3;grid-row:3;width:auto!important;padding:8px 8px 12px;background:#211b16;border-left:1px solid #ffffff1c;overflow:hidden}',
    // The pot with its fuel, what it makes and the Cook button share one column, so the game's gaps are smaller here and
    // the list of what it makes takes the height that is left.
    '.ch-potbox .panel-title{font-size:14px;letter-spacing:0;margin-bottom:8px;padding-right:30px;box-sizing:border-box;white-space:nowrap;overflow:hidden;text-shadow:none}.ch-potbox .panel-title #workbenchNameDisplay{min-width:0;overflow:hidden;text-overflow:ellipsis;font-size:13px!important;text-shadow:none!important}',
    '.ch-potbox .pot-capacity-bar{margin-bottom:8px}.ch-potbox .fuel-section{margin-top:8px;padding-top:8px}.ch-potbox .fuel-queue{padding:5px 8px;min-height:0}',
    '.ch-menu-on .bottom-controls{flex:1 1 0;min-height:0;margin:0;gap:6px}.ch-menu-on .pot-sec{flex:1 1 0;min-height:0;display:flex;flex-direction:column}.ch-menu-on .pot-head{margin-bottom:4px}',
    '.cooking-system.ch-menu-on .prediction-list{height:auto!important;flex:1 1 0;min-height:0}',
    '.ch-menu-on .warning-box{min-height:0}.ch-menu-on .warning-box:empty,.ch-menu-on .progress-container{display:none!important}.ch-menu-on .cook-btn{padding:10px}',
    '.cooking-system.ch-menu-on:not(.ch-potside)>.ch-potbox,.cooking-system.ch-menu-on:not(.ch-potside)>.right-panel{visibility:hidden;pointer-events:none}',
    '.ch-menu{grid-column:2;grid-row:1/4;min-width:0;min-height:0;display:flex;flex-direction:column;gap:8px;padding:12px 12px 0;overflow:hidden;contain:content;background:#17130f}',
    '.ch-tabs{grid-column:3;grid-row:1;display:flex;gap:4px;padding:10px 14px 0;background:#211b16;border-left:1px solid #ffffff1c;zoom:var(--chz)}',
    '.ch-tabs .ch-tab{flex:1 1 0;height:36px;line-height:36px;text-align:center;font-size:13px;color:#a9a196;border-bottom:2px solid #ffffff1c;cursor:pointer}',
    '.ch-tabs .ch-tab:hover{color:#f4efe6}.ch-tabs .ch-tab.ch-on{color:#ffc933;border-color:#ffc933;font-weight:bold}',
    '.ch-mrow{display:flex;flex-wrap:wrap;gap:6px;align-items:center}.ch-mrow.ch-cats{flex-wrap:nowrap;gap:4px}',
    '.ch-menu .ch-search{flex:1 1 150px;min-width:0;width:auto;height:30px;box-sizing:border-box;margin:0;padding:0 10px;border-radius:8px;background:#0e0b09;border:1px solid #ffffff1c;color:#f4efe6;font-size:13px}',
    '.ch-menu .ch-chip{display:inline-flex;align-items:center;gap:5px;height:30px;box-sizing:border-box;margin:0;padding:0 10px;border:0;border-radius:15px;background:#2c251e;color:#d9cfc0;font-size:12px;cursor:pointer}',
    '.ch-menu .ch-chip:hover,.ch-menu .ch-chip.ch-cat:hover{background:#40372d}',
    '.ch-menu .ch-chip.ch-on{background:#ffc933;color:#17110a}.ch-menu .ch-chip em{font-style:normal;font-weight:bold}',
    '.ch-menu .ch-chip.ch-cat{flex:1 1 0;min-width:0;height:46px;flex-direction:column;justify-content:center;gap:2px;padding:0 2px;border-bottom:2px solid #ffc933;border-radius:8px;font-size:11px}',
    '.ch-cat img{width:20px;height:20px}.ch-cat span{max-width:100%;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}',
    '.ch-menu .ch-chip.ch-cat.ch-on{background:#51442f;color:#fff}',
    '.ch-mark{width:14px;height:14px;background-size:14px 14px}',
    '.ch-menu .ch-chip.ch-sort{width:30px;padding:0;justify-content:center}.ch-menu .ch-chip.ch-word{width:auto;padding:0 10px}.ch-sort svg{width:14px;height:14px}',
    '.ch-pick{background:#ffc933;color:#17110a;border-radius:8px;padding:5px 9px;font-size:12px;font-weight:bold;cursor:pointer}',
    '.ch-mscroll{flex:1 1 0;min-height:0;overflow-y:auto;contain:strict;padding-bottom:10px}',
    '.ch-mscroll::-webkit-scrollbar,.ch-sbody::-webkit-scrollbar{width:6px}.ch-mscroll::-webkit-scrollbar-thumb,.ch-sbody::-webkit-scrollbar-thumb,.ch-next::-webkit-scrollbar-thumb{background:#5a4d3e;border-radius:3px}.ch-next::-webkit-scrollbar{height:5px}',
    '.ch-grid{display:grid;grid-template-columns:repeat(5,1fr);gap:8px;margin-right:6px}',
    '.ch-more{height:1px}',
    '.ch-tile{position:relative;height:172px;box-sizing:border-box;border-radius:10px;border:2px solid #3a3128;background:#2c251e;cursor:pointer;contain:strict;color:#f4efe6;display:flex;flex-wrap:wrap;justify-content:center;align-content:flex-start;gap:0 7px}',
    '.ch-tile:hover{border-color:#6b5c49}',
    '.ch-tile.ch-ready{border-color:#4d7f41}.ch-tile.ch-ready:hover{border-color:#74d162}',
    '.ch-tile.ch-locked{color:#a9a196}.ch-tile.ch-locked img,.ch-tile.ch-short img{opacity:.55}',
    '.ch-tile.ch-sel,.ch-tile.ch-sel:hover{border-color:#fff}',
    '.ch-tile.ch-off{display:none}',
    '.ch-tile img{flex:none;width:100%;height:98px;box-sizing:border-box;padding:12px 0;object-fit:contain;background:#40372d}',
    Object.keys(TYPE_TINT).map(function (id) { return '.ch-tile.ch-k' + id + ' img{background:' + TYPE_TINT[id] + '}'; }).join(''),
    '.ch-tile b{flex:none;width:100%;height:32px;box-sizing:border-box;margin:7px 0 5px;padding:0 6px;font-size:12px;line-height:16px;text-align:center;overflow:hidden}',
    '.ch-tile i{height:16px;line-height:16px;padding-left:16px;font-style:normal;font-size:12px;font-variant-numeric:tabular-nums;background-repeat:no-repeat;background-position:0 1px;background-size:14px 14px}',
    '.ch-tile i:empty{display:none}.ch-tile i.ch-types{display:block;padding:0;background-size:16px 16px}',
    GIVES_SHOWN.map(function (stat) { return '.ch-tile .ch-s' + stat[0] + '{color:' + STAT_COLOR[stat[0]] + ';background-image:' + cssIcon(stat[2], STAT_COLOR[stat[0]]) + '}'; }).join(''),
    '.ch-tile::after{content:"";position:absolute;top:6px;right:6px;width:18px;height:18px;background-size:18px 18px}',
    ['ready', 'near', 'short', 'locked'].map(function (mark) { return '.ch-tile.ch-' + mark + '::after,.ch-mark.ch-m' + mark + '{background-image:' + cssIcon(MARKS[mark][1], '', MARKS[mark][0]) + '}'; }).join(''),
    '.ch-mark.ch-mfav{background-image:' + cssIcon(MARKS.fav[1], '', MARKS.fav[0]) + '}',
    '.ch-tile[data-time]::before{content:attr(data-time);position:absolute;top:6px;left:6px;padding:0 6px;border-radius:8px;font-size:11px;line-height:16px;font-weight:bold;background:#ffb02e;color:#2a1a04}',
    '.ch-tile.ch-now::before{background:#ff6b57;color:#2d0a05}',
    '.ch-tile b[data-new]::before{content:attr(data-new);position:absolute;top:78px;right:6px;padding:0 6px;border-radius:8px;font-size:11px;line-height:16px;background:#69b7f5;color:#081c2c}',
    '.ch-tile.ch-fav b::after{content:"\\2605";position:absolute;top:76px;left:7px;color:#ffc933;font-size:16px;line-height:18px}',
    '.ch-others{margin-right:6px}.ch-ohead{margin-top:10px!important}',
    '.ch-orow{display:flex;flex-direction:column;gap:2px;margin-top:6px;padding:6px 9px;border-radius:8px;cursor:pointer;background:#2c251e;border:2px solid #3a3128;font-size:12px;color:#f4efe6}',
    '.ch-orow.ch-sel{border-color:#fff}.ch-orow span{color:#a9a196;font-size:11px}',
    '#ch-side{grid-column:3;grid-row:2/4;z-index:1;display:flex;flex-direction:column;gap:10px;min-height:0;padding:12px 14px;overflow:hidden;contain:content;background:#211b16;border-left:1px solid #ffffff1c;zoom:var(--chz)}',
    '.ch-potside>#ch-side{display:none}',
    '.ch-needs{display:grid;grid-template-columns:16px 1fr 78px;gap:6px 8px;align-items:center;font-size:12px;color:#d9cfc0}',
    '.ch-needs svg{width:14px;height:14px}',
    '.ch-nbar{position:relative;height:10px;border-radius:5px;background:#0e0b09;overflow:hidden}',
    '.ch-nbar i{position:absolute;left:0;top:0;width:100%;height:100%;transform-origin:left;transform:scaleX(0)}',
    '.ch-nbar .ch-nfill{background:currentColor}.ch-nbar .ch-ngain{background:#74d162}',
    '.ch-nnum{font-variant-numeric:tabular-nums;white-space:nowrap}.ch-nnum em{font-style:normal;font-weight:bold;color:#74d162;margin-left:5px}',
    '.ch-stop,.ch-sbody{display:flex;flex-direction:column;gap:8px}.ch-stop:empty{display:none}',
    '.ch-sbody{flex:1 1 0;min-height:0;overflow-y:auto;contain:content}',
    '.ch-dhead{display:flex;align-items:center;gap:12px}.ch-dpic{position:relative;flex:none;width:84px;height:84px}.ch-dpic img{position:absolute;left:12px;top:12px;width:60px;height:60px}.ch-dpic svg{width:84px;height:84px;transform:rotate(-90deg)}',
    '.ch-dhead b{flex:1;min-width:0;font-size:17px;line-height:21px;color:#f4efe6}',
    '.ch-star{font-size:22px;cursor:pointer;color:#ffc933;padding:0 4px}',
    '.ch-foods{display:flex;flex-wrap:wrap;gap:6px}.ch-foods span{width:46px;height:46px;box-sizing:border-box;border-radius:8px;border:2px solid #4d7f41;background:#0e0b09;display:flex;align-items:center;justify-content:center}.ch-foods span.ch-want{border-color:#ff6b57}.ch-foods img{width:34px;height:34px}',
    '#ch-side .ch-acts{display:flex;flex-direction:row;gap:8px;margin:2px 0 0}#ch-side .ch-acts>span{flex:1 1 0;height:38px;line-height:38px;margin:0;padding:0 8px;box-sizing:border-box;border:0;border-radius:8px;text-align:center;font-size:13px;font-weight:bold;background:#40372d;color:#f4efe6;cursor:pointer}#ch-side .ch-acts>span.st-fill{background:#ffc933;color:#17110a}',
    '.ch-rule{font-size:12px;line-height:16px;color:#a9a196}',
    '#ch-potnote{display:flex;flex-direction:column;gap:4px;margin:0 0 8px;font-size:12px}',
    '.ch-warn{color:#2a1a04;background:#ffb02e;border-radius:6px;padding:5px 8px;font-weight:bold;font-size:12px}',
    '.ch-info{color:#f4efe6;background:#40372d;border-radius:6px;padding:5px 8px}',
    '#ch-swap{position:absolute;left:0;right:0;top:100%;z-index:30;margin-top:4px;padding:8px;border-radius:10px;background:#2c251e;border:2px solid #ffc933;display:flex;flex-wrap:wrap;gap:6px;font-size:12px;color:#f4efe6}',
    '#ch-swap .ch-sub{width:100%;color:#d9cfc0;opacity:1}',
    '#ch-swap .ch-chip{background:#40372d;color:#f4efe6;border-color:#ffffff1c}#ch-swap .ch-chip img{width:16px;height:16px;vertical-align:middle;margin-right:4px}',
    '.ch-strip{grid-column:2/4;grid-row:4;display:flex;align-items:stretch;gap:12px;height:88px;box-sizing:border-box;padding:12px;overflow:hidden;contain:content;background:#14100d;border-top:1px solid #ffffff1c;font-size:12px;color:#d9cfc0;zoom:var(--chz)}',
    '.ch-run{flex:none;width:272px;box-sizing:border-box;display:flex;align-items:center;gap:10px;padding:0 10px;border-radius:10px;background:#2c251e}.ch-run img,.ch-qd img{width:40px;height:40px;flex:none}',
    '.ch-run>div{flex:1;min-width:0}.ch-run b,.ch-qd b{display:block;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;color:#f4efe6;font-size:13px}',
    '.ch-run .ch-nbar{display:block;height:8px;margin-top:7px}.ch-run .ch-nfill{color:#ffc933}',
    '.ch-stopbtn{flex:none;padding:7px 12px;border-radius:8px;background:#ff6b57;color:#2d0a05;font-weight:bold;cursor:pointer}',
    '.ch-next{flex:1 1 0;min-width:0;display:flex;align-items:center;gap:8px;overflow-x:auto;overflow-y:hidden}',
    '.ch-qd{flex:none;width:172px;height:58px;box-sizing:border-box;display:flex;align-items:center;gap:8px;padding:0 8px;border-radius:10px;background:#2c251e}.ch-qd>div{flex:1;min-width:0}.ch-qd span{color:#a9a196;font-size:11px}.ch-qd.ch-wait span{color:#ffb02e}.ch-qd i{flex:none;width:20px;height:20px;line-height:20px;text-align:center;border-radius:10px;font-style:normal;background:#40372d;cursor:pointer}',
    '.ch-sacts{flex:none;display:flex;flex-direction:column;justify-content:center;gap:6px;width:170px}.ch-sacts:empty{display:none}.ch-sacts .ch-btn2,.ch-sacts .ch-x{margin:0;padding:0 8px;height:28px;line-height:28px;box-sizing:border-box;border:0;border-radius:8px;background:#40372d;color:#f4efe6;font-size:12px;font-weight:normal;text-align:center;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;cursor:pointer}'
  ].join('\n');

  // What the player chose in the menu; the version counts up with each choice. The search and the sort are the
  // station's, so they carry over when the setting is turned off.
  var menuChoice = { category: 'all', filter: 'all', selected: 0, isOthersOpen: false, side: 'dish', pick: 0, pickName: '', version: 0 };
  // The screen the menu is on and everything it drew there, or null while no screen shows it.
  var menu = null;

  // A hot pot keeps the game's hot pot readout, so it gets the usual screen.
  function isMenuShown() {
    return !!overlay.layout && !(overlay.stove && overlay.stove.hotPot);
  }

  // Runs at every page check, so it only checks that the menu is still on this screen and asks for a draw when what
  // it is drawn from changed.
  function openMenu(doc, win) {
    if (menu && (menu.doc !== doc || !menu.panel.isConnected)) closeMenu(menu.doc);

    if (!menu) {
      var screen = doc.getElementById('cookingSystem');

      if (!screen) return;

      menu = mountMenu(doc, win, screen);
    }

    keepBagColumn();
    noticeMenu();
    moveProgress();
  }

  function noticeMenu() {
    var key = overlayVersion + ':' + menuChoice.version + ':' + menu.gameVersion + ':' + menu.limit;

    if (menu.key === key) return;

    menu.key = key;
    askForDraw();
  }

  // Many changes in one frame draw once.
  function askForDraw() {
    if (!menu || menu.frame) return;

    if (typeof window.requestAnimationFrame !== 'function') {
      drawMenu();

      return;
    }

    menu.frame = window.requestAnimationFrame(drawMenu);
  }

  function chooseMenu(change, isNewList) {
    change();
    menuChoice.version++;

    if (isNewList && menu) {
      menu.limit = MENU_BATCH;
      menu.scroll.scrollTop = 0;
    }

    refreshPages();
  }

  function mountMenu(doc, win, screen) {
    var potGrid = doc.getElementById('mainPotGrid');
    var state = {
      doc: doc,
      win: win,
      screen: screen,
      potPanel: childHolding(screen, potGrid),
      bagPanel: childHolding(screen, doc.getElementById('backpackGrid')),
      potGrid: potGrid,
      panel: make(doc, 'div', 'ch-menu'),
      cats: make(doc, 'div', 'ch-mrow ch-cats'),
      find: make(doc, 'div', 'ch-mrow'),
      search: make(doc, 'input', 'ch-search'),
      filters: make(doc, 'div', 'ch-mrow'),
      sorts: make(doc, 'div', 'ch-mrow'),
      pickRow: make(doc, 'div', 'ch-mrow'),
      scroll: make(doc, 'div', 'ch-mscroll'),
      grid: make(doc, 'div', 'ch-grid'),
      marker: make(doc, 'div', 'ch-more'),
      others: make(doc, 'div', 'ch-others'),
      tabs: make(doc, 'div', 'ch-tabs'),
      side: buildSide(doc),
      strip: buildStrip(doc),
      tiles: {},
      keys: {},
      frame: 0,
      key: '',
      limit: MENU_BATCH,
      hasMore: false,
      gameVersion: 0,
      list: [],
      byId: {},
      listKey: '',
      column: null,
      swap: null,
      isTyping: false,
      down: null
    };

    etk.addStyle(doc, MENU_STYLE_ID, MENU_CSS);
    leaveBook(doc);
    screen.classList.add(MENU_ON);
    state.search.setAttribute('placeholder', say('searchFood'));
    state.search.value = station.search;
    state.find.appendChild(state.search);
    state.find.appendChild(state.sorts);
    state.panel.appendChild(state.cats);
    state.panel.appendChild(state.find);
    state.panel.appendChild(state.filters);
    state.panel.appendChild(state.pickRow);
    state.scroll.appendChild(state.grid);
    state.scroll.appendChild(state.marker);
    state.scroll.appendChild(state.others);
    state.panel.appendChild(state.scroll);
    [state.panel, state.tabs, state.side, state.strip].forEach(function (part) { screen.appendChild(part); });

    if (state.potPanel) state.potPanel.classList.add(POT_BOX);
    if (state.bagPanel) state.bagPanel.classList.add(BAG_BOX);

    // Food waiting in the pot, or a dish cooking there, is what the player came back for.
    menuChoice.side = overlay.cooking || !overlay.potEmpty ? 'pot' : 'dish';
    menuChoice.wasCooking = !!overlay.cooking;
    sizeMenu(win, state);
    wrapRenderer(state);
    watchGrid(state);
    listenOnScreen(state);
    window.addEventListener('slbagcolumn', onBagColumnChange);

    return state;
  }

  // The menu is sized like the book, and its zoom is handed to the frame and the parts around it.
  function sizeMenu(win, state) {
    etk.size(state.panel, {
      mod: UI_SIZE_NAME,
      fit: state.screen,
      pageFits: true,
      onZoom: function (zoom) {
        var value = String(zoom || 1);

        if (state.zoom === value) return;

        state.zoom = value;
        state.screen.style.setProperty('--chz', value);
        askForDraw();
      }
    });
  }

  // The game fits its page to the window on resize, and that restyles the whole page twice. So it is asked only when
  // the frame has a new size, and before the dishes are drawn.
  function fitFrame() {
    var key = [menu.zoom, menu.column && menu.column.handle ? 1 : 0].join(':');

    if (menu.fitKey === key) return;

    menu.fitKey = key;
    refit(menu.win);
  }

  function refit(win) {
    if (win && typeof win.Event === 'function') win.dispatchEvent(new win.Event('resize'));
  }

  // The child of the screen that holds node: the game's panels have no ids of their own.
  function childHolding(screen, node) {
    var children = screen.children;

    for (var i = 0; node && i < children.length; i++) {
      if (children[i].contains(node)) return children[i];
    }

    return null;
  }

  // What the station drew in the book goes, and the game's hidden list is emptied; it is drawn again when the menu goes.
  function leaveBook(doc) {
    var section = doc.getElementById('recipeSection');
    var list = doc.getElementById('recipeList');

    bookDrawn.list = null;

    if (section) {
      ['ch-bar', 'ch-view'].forEach(function (name) {
        var node = firstChildWithClass(section, name);

        if (node) node.remove();
      });
    }

    if (list) list.textContent = '';
  }

  // While the menu shows, the game's dish list stays hidden, so its renderer only keeps the recipes it was handed and
  // the menu draws from them. The game calls it by its global name, so changing that one name is enough.
  function wrapRenderer(state) {
    var win = state.win;
    var original = win && win.renderRecipeListFromData;

    if (typeof original !== 'function') return;

    state.renderer = original;
    state.wrapper = function (recipes) {
      if (state.isClosed) return original.apply(this, arguments);

      if (win.State) win.State.lastRecipes = recipes || [];

      state.gameVersion++;

      if (menu === state) noticeMenu();
    };
    win.renderRecipeListFromData = state.wrapper;
  }

  // The game's list is drawn again from the recipes it last had. Should another script have wrapped the renderer
  // after this one, ours is left in place and only passes calls through.
  function restoreRenderer(state) {
    var win = state.win;

    if (!state.renderer) return;

    state.isClosed = true;

    if (win.renderRecipeListFromData === state.wrapper) win.renderRecipeListFromData = state.renderer;

    try {
      win.renderRecipeListFromData((win.State && win.State.lastRecipes) || []);
    } catch (e) {
      // The screen was dropped; the next one draws its own list.
    }
  }

  // More tiles are built as the marker under the grid comes into view. Without an observer every tile is built.
  function watchGrid(state) {
    var Observer = (state.win && state.win.IntersectionObserver) || window.IntersectionObserver;

    if (typeof Observer !== 'function') return;

    state.observer = new Observer(function (entries) {
      var isSeen = entries.some(function (entry) { return entry.isIntersecting; });

      if (!isSeen || !state.hasMore || menu !== state) return;

      state.limit += MENU_BATCH;
      noticeMenu();
    }, { root: state.scroll, rootMargin: '0px 0px 300px 0px' });
    state.observer.observe(state.marker);
  }

  // The search box and the pot's food are heard on the screen's document while the menu is up, and nowhere else.
  function listenOnScreen(state) {
    var doc = state.doc;

    state.onInput = function (e) {
      if (e.target === state.search) chooseMenu(function () { station.search = state.search.value; }, true);
    };
    state.onFocus = function (e) {
      if (e.target !== state.search) return;

      state.isTyping = e.type === 'focusin';
      // Typing must not walk the player around, so the game's keys pause while the box has focus.
      send(state.isTyping ? 'focus|1' : 'focus|0');
    };
    state.onDown = function (e) { state.down = { x: e.clientX, y: e.clientY }; };
    state.onClick = function (e) { clickOnPot(state, e); };
    doc.addEventListener('input', state.onInput, true);
    doc.addEventListener('focusin', state.onFocus, true);
    doc.addEventListener('focusout', state.onFocus, true);
    doc.addEventListener('mousedown', state.onDown, true);
    doc.addEventListener('click', state.onClick, true);
  }

  function closeMenu(doc) {
    if (!menu || menu.doc !== doc) return;

    var state = menu;
    var note = doc.getElementById(POT_NOTE_ID);

    menu = null;

    if (state.frame && typeof window.cancelAnimationFrame === 'function') window.cancelAnimationFrame(state.frame);
    if (state.observer) state.observer.disconnect();
    if (state.isTyping) send('focus|0');
    if (note) note.remove();

    dropBagColumn(state);
    closeSwap(state);
    window.removeEventListener('slbagcolumn', onBagColumnChange);
    doc.removeEventListener('input', state.onInput, true);
    doc.removeEventListener('focusin', state.onFocus, true);
    doc.removeEventListener('focusout', state.onFocus, true);
    doc.removeEventListener('mousedown', state.onDown, true);
    doc.removeEventListener('click', state.onClick, true);
    [state.panel, state.tabs, state.side, state.strip].forEach(function (part) { part.remove(); });
    [MENU_ON, POT_SIDE].forEach(function (name) { state.screen.classList.remove(name); });
    state.screen.style.removeProperty('--chz');

    if (state.potPanel) state.potPanel.classList.remove(POT_BOX);
    if (state.bagPanel) state.bagPanel.classList.remove(BAG_BOX);

    refit(state.win);
    restoreRenderer(state);
  }

  function drawMenu() {
    if (!menu) return;

    menu.frame = 0;
    fitFrame();

    var list = menuList();

    drawMenuBar(list);
    drawGrid(list);
    drawOthers();
    followCooking();
    drawSide();
    drawStrip();
    drawPotNote();
    keepSwap();
    tellColumnNeed();
  }

  // ---------- the menu's dishes ----------

  // A tile for every row of the game's book, in its order, then the recipes the plugin sends that the book does not
  // list yet. A recipe this stove can't cook goes in the folded section under the grid instead.
  function menuList() {
    var key = overlayVersion + ':' + menu.gameVersion;

    if (menu.listKey === key) return menu.list;

    var dishes = bookById();
    var others = otherCookerIds();
    var recipes = (menu.win && menu.win.State && menu.win.State.lastRecipes) || NO_RECIPES;
    var byId = {};
    var list = [];
    var add = function (id, row, dish) {
      if (byId[id] || others[id]) return;

      byId[id] = { id: id, row: row, dish: dish };
      list.push(byId[id]);
    };

    recipes.forEach(function (row) { if (row) add(row.recipeId, row, dishes[row.recipeId]); });

    if (overlay.unlearned) {
      (overlay.book || []).forEach(function (dish) { if (dish.unlearned) add(dish.id, null, dish); });
    }

    menu.listKey = key;
    menu.list = list;
    menu.byId = byId;

    return list;
  }

  function otherCookerIds() {
    var ids = {};

    ((overlay.layout && overlay.layout.others) || []).forEach(function (other) { ids[other.id] = other; });

    return ids;
  }

  // Green when the player's food covers it, amber when one thing is needed first, red when short, grey when locked.
  function tileState(entry) {
    var dish = entry.dish;

    if (!dish || dish.state === 'locked' || (entry.row && entry.row.craftLocked)) return 'locked';
    if (isFree(dish)) return 'ready';
    if (dish.state === 'one' || dish.setAside) return 'near';

    return 'short';
  }

  function isTileShown(entry) {
    return isInCategory(entry) && isMarked(entry, menuChoice.filter) && matchesSearch(tileName(entry) + ' ' + ((entry.row && entry.row.costText) || ''), entry.dish);
  }

  // The category buttons, and the item picked in the bag.
  function isInCategory(entry) {
    var category = menuChoice.category;
    var recipe = recipeOf(entry.id);

    if (category === 'mix' && !recipe.mix) return false;
    if (category.indexOf('type:') === 0 && typesOf(recipe).indexOf(Number(category.slice(5))) < 0) return false;

    return !menuChoice.pick || usesItem(recipe, menuChoice.pick);
  }

  function isMarked(entry, filter) {
    if (filter === 'all') return true;
    if (filter === 'new') return !!(entry.dish && entry.dish.isNew);
    if (filter === 'notmade') return !(entry.row && entry.row.made);
    if (filter === 'fav') return !!(entry.row && entry.row.isFav);

    return tileState(entry) === (filter === 'cook' ? 'ready' : filter);
  }

  function tileName(entry) {
    return entry.row ? String(entry.row.name) : recipeOf(entry.id).name;
  }

  // A mix shows the food types it asks for; any other dish the types of the food it names. Worked out once per catalog.
  function typesOf(recipe) {
    if (recipe.__chTypes) return recipe.__chTypes;

    var types = [];
    var add = function (type) { if (type && types.indexOf(type) < 0) types.push(type); };

    (recipe.tags || []).forEach(add);

    if (!types.length) (recipe.uses || []).forEach(function (item) { add(itemOf(item).type); });

    return (recipe.__chTypes = types);
  }

  function usesItem(recipe, itemId) {
    return (recipe.uses || []).indexOf(itemId) >= 0 || (recipe.tags || []).indexOf(itemOf(itemId).type) >= 0;
  }

  // The food types any listed dish shows, for the filter chips.
  function listTypes(list) {
    if (menu.typesKey === menu.listKey) return menu.types;

    var types = [];

    list.forEach(function (entry) {
      typesOf(recipeOf(entry.id)).forEach(function (type) { if (types.indexOf(type) < 0) types.push(type); });
    });

    menu.typesKey = menu.listKey;
    menu.types = types.sort(function (a, b) { return a - b; });

    return menu.types;
  }

  // ---------- the menu's filter bar ----------

  // A chip of the menu: pressed through the page document's one click listener, like every button here.
  function menuChip(doc, label, onPress) {
    var chip = make(doc, 'span', 'ch-chip interactive-btn', label);

    chip.setAttribute('data-interactive', '');
    chip.__chPress = onPress;

    return chip;
  }

  // The buttons are built again only when the words, the catalog or the food types change; a choice only moves the lit
  // one, and the counts are written only where a number changed.
  function drawMenuBar(list) {
    var doc = menu.doc;
    var types = listTypes(list);
    var built = wordsVersion + ':' + catVersion + ':' + types.join(',');

    if (menu.keys.barBuilt !== built) {
      menu.keys.barBuilt = built;
      menu.keys.bar = '';
      menu.keys.counts = '';
      buildMenuBar(doc, types);
    }

    drawCounts(list);

    var key = [menuChoice.category, menuChoice.filter, station.sort, menuChoice.pick, menuChoice.pickName].join(':');

    if (menu.keys.bar === key) return;

    menu.keys.bar = key;
    light(menu.cats, menuChoice.category);
    light(menu.filters, menuChoice.filter);
    light(menu.sorts, station.sort);
    menu.pickRow.textContent = '';
    setStyle(menu.pickRow, 'display', menuChoice.pick ? '' : 'none');

    if (menuChoice.pick) {
      var pick = make(doc, 'span', 'ch-pick interactive-btn', say('usesItem', menuChoice.pickName || itemOf(menuChoice.pick).name));

      pick.setAttribute('data-interactive', '');
      pick.__chPress = function () { chooseMenu(function () { menuChoice.pick = 0; menuChoice.pickName = ''; }, true); };
      menu.pickRow.appendChild(pick);
    }
  }

  function light(row, choice) {
    kids(row).forEach(function (chip) { setClass(chip, 'ch-chip interactive-btn' + chip.__chMine + (chip.__chChoice === choice ? ' ch-on' : '')); });
  }

  // How many dishes of the chosen category each filter would show.
  function drawCounts(list) {
    var key = menu.listKey + ':' + menuChoice.category + ':' + menuChoice.pick + ':' + catVersion;

    if (menu.keys.counts === key) return;

    menu.keys.counts = key;

    var within = list.filter(isInCategory);

    kids(menu.filters).forEach(function (chip) {
      setText(chip.__chCount, String(within.filter(function (entry) { return isMarked(entry, chip.__chChoice); }).length));
    });
  }

  function barChip(doc, row, choice, mine, title, choose) {
    var chip = menuChip(doc, null, function () { chooseMenu(choose, true); });

    chip.__chChoice = choice;
    chip.__chMine = mine;
    chip.setAttribute('title', title);
    row.appendChild(chip);

    return chip;
  }

  function buildMenuBar(doc, types) {
    menu.search.setAttribute('placeholder', say('searchFood'));
    [menu.cats, menu.filters, menu.sorts].forEach(function (row) { row.textContent = ''; });

    var addCategory = function (choice, name, iconPath, color) {
      var chip = barChip(doc, menu.cats, choice, ' ch-cat', name, function () { menuChoice.category = choice; });

      if (iconPath) {
        var icon = make(doc, 'img');

        icon.setAttribute('src', fromRoot(iconPath));
        chip.appendChild(icon);
      }

      setStyle(chip, 'borderColor', color || '#ffc933');
      chip.appendChild(make(doc, 'span', '', name));
    };

    addCategory('all', say('fAll'));
    types.forEach(function (id) { addCategory('type:' + id, typeOf(id).name, typeOf(id).icon, TYPE_COLOR[id]); });
    addCategory('mix', say('fMix'));

    // Pressing the lit filter shows everything again.
    MENU_FILTERS.forEach(function (f) {
      var chip = barChip(doc, menu.filters, f[0], '', say(f[1]), function () { menuChoice.filter = menuChoice.filter === f[0] ? 'all' : f[0]; });

      // The mark says it, the same one the tiles wear; the words are its tooltip.
      if (f[2]) chip.appendChild(make(doc, 'i', 'ch-mark ch-m' + f[2]));
      else chip.appendChild(make(doc, 'span', '', say(f[1])));

      chip.__chCount = make(doc, 'em');
      chip.appendChild(chip.__chCount);
    });

    STATION_SORTS.forEach(function (o) {
      var stat = GIVES_SHOWN.filter(function (s) { return s[0] === o[0]; })[0];
      var chip = barChip(doc, menu.sorts, o[0], ' ch-sort' + (stat ? '' : ' ch-word'), say('sortBy') + ' ' + say(o[1]), function () { station.sort = o[0]; });

      if (stat) chip.appendChild(statIcon(doc, stat[2]));
      else chip.textContent = say(o[1]);
    });
  }

  // ---------- the menu's tiles ----------

  // Tiles keep their place in the grid in list order. A filter or a search only hides and shows them, and only the
  // first batch of the shown ones is built until the player scrolls.
  function drawGrid(list) {
    var key = menu.listKey + ':' + menuChoice.version + ':' + menu.limit + ':' + catVersion;

    if (menu.keys.grid === key) return;

    menu.keys.grid = key;

    var order = station.sort === 'none' ? list : sortedTiles(list);
    var grid = menu.grid;
    var shown = 0;
    var at = 0;
    var placed = {};

    order.forEach(function (entry) {
      var isShown = isTileShown(entry);
      var isWithin = isShown && shown < menu.limit;
      var tile = menu.tiles[entry.id];

      if (isShown) shown++;
      if (!tile && !isWithin) return;
      if (!tile) tile = menu.tiles[entry.id] = buildTile(menu.doc, entry.id);

      writeTile(tile, entry, !isWithin);
      placed[entry.id] = true;

      if (grid.children[at] !== tile) grid.insertBefore(tile, grid.children[at] || null);

      at++;
    });

    // A recipe gone from the list takes its tile with it.
    while (grid.children.length > at) {
      var gone = grid.children[at];

      delete menu.tiles[gone.__chId];
      gone.remove();
    }

    menu.hasMore = shown > menu.limit;
  }

  function sortedTiles(list) {
    return list.map(function (entry, i) { return [entry, i]; }).sort(function (a, b) {
      return sortValue(b[0].dish) - sortValue(a[0].dish) || a[1] - b[1];
    }).map(function (pair) { return pair[0]; });
  }

  // Six elements: the tile, its picture, the name, and three places for a stat or a mix's food types. The state mark,
  // the clock, the star and the New label are drawn by the style sheet on those.
  function buildTile(doc, id) {
    var tile = make(doc, 'div');
    var img = make(doc, 'img');

    img.setAttribute('decoding', 'async');
    tile.appendChild(img);
    tile.appendChild(make(doc, 'b'));

    for (var i = 0; i < TILE_STATS; i++) tile.appendChild(make(doc, 'i'));

    tile.setAttribute('data-interactive', '');
    tile.__chId = id;
    tile.__chDrawn = {};
    tile.__chPress = function () { chooseMenu(function () { menuChoice.selected = id; menuChoice.side = 'dish'; }); };

    return tile;
  }

  // Writes only the parts that differ from what the tile shows, so the same data twice writes nothing.
  function writeTile(tile, entry, isHidden) {
    var drawn = tile.__chDrawn;
    var dish = entry.dish;
    var row = entry.row;
    var recipe = recipeOf(entry.id);
    var isSoon = !!dish && dish.hours != null && dish.hours <= SPOILS_SOON;
    var now = {
      cls: 'ch-tile interactive-btn ch-' + tileState(entry) + ' ch-k' + (typesOf(recipe)[0] || 0) + (row && row.isFav ? ' ch-fav' : '') + (isSoon && dish.hours <= SPOILS_NOW ? ' ch-now' : '') + (menuChoice.selected === entry.id ? ' ch-sel' : '') + (isHidden ? ' ch-off' : ''),
      src: row && row.icon ? String(row.icon) : recipe.icon ? fromRoot(recipe.icon) : '',
      name: tileName(entry),
      isNew: dish && dish.isNew ? say('fNew') : '',
      time: isSoon ? timeLeft(dish.hours) : '',
      spots: tileSpots(recipe, dish)
    };

    if (drawn.cls !== now.cls) tile.className = now.cls;
    if (drawn.src !== now.src) tile.children[0].setAttribute('src', now.src);
    if (drawn.name !== now.name) tile.children[1].textContent = now.name;
    if ((drawn.isNew || '') !== now.isNew) setMark(tile.children[1], 'data-new', now.isNew);
    if ((drawn.time || '') !== now.time) setMark(tile, 'data-time', now.time);

    now.spots.forEach(function (spot, i) {
      var before = drawn.spots ? drawn.spots[i] : NO_SPOT;
      var node = tile.children[2 + i];

      if (before.cls !== spot.cls) node.className = spot.cls;
      if (before.text !== spot.text) node.textContent = spot.text;

      if (before.icons !== spot.icons) {
        node.style.backgroundImage = spot.icons;
        node.style.backgroundPosition = spot.at;
        node.style.width = spot.width;
      }
    });

    tile.__chDrawn = now;
  }

  var NO_SPOT = { cls: '', text: '', icons: '', at: '', width: '' };

  // A mix shows its food types first, then as many stats as still fit; any other dish shows its first three stats.
  function tileSpots(recipe, dish) {
    var gives = (dish && dish.gives) || [];
    var spots = [];

    if (recipe.mix) {
      var types = typesOf(recipe).slice(0, TILE_TYPES).filter(function (id) { return typeOf(id).icon; });

      spots.push({
        cls: 'ch-types', text: '',
        icons: types.map(function (id) { return 'url("' + fromRoot(typeOf(id).icon) + '")'; }).join(','),
        at: types.map(function (id, i) { return (i * 18) + 'px 0'; }).join(','),
        width: types.length * 18 + 'px'
      });
    }

    GIVES_SHOWN.forEach(function (stat) {
      var value = gives[stat[0]];

      if (value && spots.length < TILE_STATS) spots.push({ cls: 'ch-s' + stat[0], text: String(value), icons: '', at: '', width: '' });
    });

    while (spots.length < TILE_STATS) spots.push(NO_SPOT);

    return spots;
  }

  function setMark(node, name, value) {
    if (value) node.setAttribute(name, value);
    else node.removeAttribute(name);
  }

  // The recipes this stove can't cook, folded under the grid; open, each names the cookers that can.
  function drawOthers() {
    var doc = menu.doc;
    var others = (overlay.layout && overlay.layout.others) || [];
    var key = JSON.stringify(others) + ':' + menuChoice.isOthersOpen + ':' + menuChoice.selected + ':' + catVersion;

    if (menu.keys.others === key) return;

    menu.keys.others = key;
    menu.others.textContent = '';

    if (!others.length) return;

    var head = menuChip(doc, say('otherCookers'), function () {
      chooseMenu(function () { menuChoice.isOthersOpen = !menuChoice.isOthersOpen; });
    });

    head.appendChild(make(doc, 'em', 'ch-count', String(others.length)));
    head.className += ' ch-ohead' + (menuChoice.isOthersOpen ? ' ch-on' : '');
    menu.others.appendChild(head);

    if (!menuChoice.isOthersOpen) return;

    others.forEach(function (other) {
      var row = make(doc, 'div', 'ch-orow interactive-btn' + (menuChoice.selected === other.id ? ' ch-sel' : ''));

      row.setAttribute('data-interactive', '');
      row.appendChild(make(doc, 'b', '', recipeOf(other.id).name));
      row.appendChild(make(doc, 'span', '', cookOnText(other)));
      row.__chPress = function () { chooseMenu(function () { menuChoice.selected = other.id; menuChoice.side = 'dish'; }); };
      menu.others.appendChild(row);
    });
  }

  function cookOnText(other) {
    return other.cookers && other.cookers.length ? say('cookOn', other.cookers.join(say('listComma'))) : say('cookOnNone');
  }

  // ---------- the menu's side panel ----------

  // Next to the dishes, under the tabs: the chosen dish with the player's five needs, or the pantry. The pot tab shows
  // the game's pot and its Cook button in the same place.
  function buildSide(doc) {
    var side = make(doc, 'div');

    side.id = 'ch-side';
    side.appendChild(make(doc, 'div', 'ch-stop'));
    side.appendChild(make(doc, 'div', 'ch-needs'));
    side.appendChild(make(doc, 'div', 'ch-sbody'));

    return side;
  }

  // The pot comes up as a dish starts cooking; after that it stays on the tab the player picks.
  function followCooking() {
    var isCooking = !!overlay.cooking;

    if (isCooking && !menuChoice.wasCooking) menuChoice.side = 'pot';

    menuChoice.wasCooking = isCooking;
  }

  function showPot() {
    if (menuChoice.side === 'pot') return;

    chooseMenu(function () { menuChoice.side = 'pot'; });

    // At once, not with the next frame: whoever asks measures the pot right after.
    if (menu) menu.screen.classList.add(POT_SIDE);
  }

  function drawSide() {
    var doc = menu.doc;
    var side = menu.side;
    var selected = selectedDish();
    var hasColumn = !!(menu.column && menu.column.handle);

    // The bag column lists every food already.
    if (hasColumn && menuChoice.side === 'pantry') menuChoice.side = 'dish';

    var tabsKey = wordsVersion + ':' + menuChoice.side + ':' + hasColumn;

    if (menu.keys.tabs !== tabsKey) {
      menu.keys.tabs = tabsKey;
      menu.tabs.textContent = '';
      SIDE_TABS.forEach(function (t) {
        if (hasColumn && t[0] === 'pantry') return;

        var tab = make(doc, 'span', 'ch-tab interactive-btn' + (menuChoice.side === t[0] ? ' ch-on' : ''), say(t[1]));

        tab.setAttribute('data-interactive', '');
        tab.setAttribute('data-side', t[0]);
        tab.__chPress = function () { chooseMenu(function () { menuChoice.side = t[0]; }); };
        menu.tabs.appendChild(tab);
      });
      menu.screen.classList.toggle(POT_SIDE, menuChoice.side === 'pot');
    }

    // Out of sight while the pot is up; drawn when its tab is chosen again.
    if (menuChoice.side === 'pot') return;

    var top = side.children[0];
    var body = side.children[2];

    if (menuChoice.side === 'dish') {
      drawNeeds(doc, side.children[1], selected && selected.dish);
      drawDishSide(doc, top, body, selected);

      return;
    }

    if (menu.keys.body !== 'pantry') {
      menu.keys.body = 'pantry';
      top.textContent = '';
      body.textContent = '';
      body.__chRows = null;
    }

    var rows = [];

    fillPantry(doc, function (rowKey, build) { rows.push([rowKey, build]); }, menu.win);
    placeRows(doc, body, rows, 'side-pantry');
  }

  // ---------- the strip along the bottom ----------

  // What cooks now with its progress and a Stop button, the dishes queued after it, and the buttons for both.
  function buildStrip(doc) {
    var strip = make(doc, 'div', 'ch-strip');

    strip.appendChild(make(doc, 'div', 'ch-run'));
    strip.appendChild(make(doc, 'div', 'ch-next'));
    strip.appendChild(make(doc, 'div', 'ch-sacts'));

    return strip;
  }

  function drawStrip() {
    drawRunning(menu.doc, menu.strip.children[0]);
    drawNext(menu.doc, menu.strip.children[1], menu.strip.children[2]);
  }

  function drawRunning(doc, box) {
    var key = [overlay.cooking ? 1 : 0, overlay.last, catVersion].join(':');

    if (menu.keys.run === key) return;

    menu.keys.run = key;
    menu.progress = null;
    menu.progressAt = '';
    box.textContent = '';

    var dish = overlay.cooking && overlay.last != null ? recipeOf(overlay.last) : null;
    var text = make(doc, 'div');

    if (dish && dish.icon) box.appendChild(picture(doc, fromRoot(dish.icon)));

    text.appendChild(make(doc, 'b', '', dish ? dish.name : say(overlay.cooking ? 'cooking' : 'idle')));
    box.appendChild(text);

    if (!overlay.cooking) return;

    var bar = make(doc, 'span', 'ch-nbar');

    menu.progress = make(doc, 'i', 'ch-nfill');
    bar.appendChild(menu.progress);
    text.appendChild(bar);

    var stop = make(doc, 'span', 'ch-stopbtn interactive-btn', say('stop'));

    stop.setAttribute('data-interactive', '');
    stop.__chPress = stopCooking;
    box.appendChild(stop);
    moveProgress();
  }

  function picture(doc, src) {
    var img = make(doc, 'img');

    img.setAttribute('decoding', 'async');
    img.setAttribute('src', src);

    return img;
  }

  // The game writes its own bar's width as the dish cooks. This copies that text at a page check, so nothing is
  // measured, and the bar is scaled, so nothing is laid out again.
  function moveProgress() {
    if (!menu || !menu.progress) return;

    var bar = heldPart(menu.doc, '__chProgress', '#cookProgressBar');
    var width = (bar && bar.style.width) || '0%';

    if (menu.progressAt === width) return;

    menu.progressAt = width;
    setStyle(menu.progress, 'transform', 'scaleX(' + share(parseFloat(width) || 0, 100) + ')');
  }

  // The game's Cook button stops a dish while one cooks.
  function stopCooking() {
    var win = menu && menu.win;
    var cook = menu && menu.doc.getElementById('cookBtn');

    if (cook && !cook.disabled && win && win.State && win.State.isCooking) cook.click();
  }

  function drawNext(doc, box, buttons) {
    var queue = overlay.queue || [];
    var covered = overlay.queueCovered || [];
    var key = [queue.join(','), covered.join(','), catVersion].join(':');

    if (menu.keys.next === key) return;

    menu.keys.next = key;
    box.textContent = '';

    var clear = buttons.querySelector('.ch-x');

    if (clear) clear.remove();

    if (!queue.length) {
      box.appendChild(make(doc, 'div', 'ch-sub', say('stripEmpty')));

      return;
    }

    queue.forEach(function (id, i) {
      var isCovered = covered[i] !== false;
      var recipe = recipeOf(id);
      var card = make(doc, 'div', 'ch-qd' + (isCovered ? '' : ' ch-wait'));
      var text = make(doc, 'div');
      var off = make(doc, 'i', 'interactive-btn', '\u00d7');

      if (recipe.icon) card.appendChild(picture(doc, fromRoot(recipe.icon)));

      text.appendChild(make(doc, 'b', '', recipe.name));
      text.appendChild(make(doc, 'span', '', say(isCovered ? 'waiting' : 'queueShortChip')));
      off.setAttribute('data-interactive', '');
      off.setAttribute('title', say('unqueue'));
      off.__chPress = function () { sendAction('unqueue|' + id); };
      card.appendChild(text);
      card.appendChild(off);
      box.appendChild(card);
    });
    buttons.insertBefore(pageButton(doc, 'span', 'ch-x', say('clearQueue'), function () { sendAction('clearqueue'); }), buttons.children[0] || null);
  }

  // ---------- the chosen dish ----------

  // The chosen dish: its tile's entry, or one this stove can't cook (other), or null.
  function selectedDish() {
    var id = menuChoice.selected;

    if (!id) return null;
    if (menu.byId[id]) return menu.byId[id];

    var other = otherCookerIds()[id];

    return other ? { id: id, row: null, dish: null, other: other } : null;
  }

  // Five bars: what the player has now, and in green what the chosen dish adds. Bars scale, so nothing is laid out again.
  function drawNeeds(doc, box, dish) {
    var stats = overlay.layout && overlay.layout.stats;
    var gives = (dish && dish.gives) || [];
    var key = wordsVersion + ':' + JSON.stringify(stats) + ':' + gives.join(',');

    if (menu.keys.needs === key) return;

    menu.keys.needs = key;
    setStyle(box, 'display', stats ? '' : 'none');

    if (!stats) return;

    if (menu.keys.needsBuilt !== wordsVersion) {
      menu.keys.needsBuilt = wordsVersion;
      box.textContent = '';
      GIVES_SHOWN.forEach(function (stat) {
        var icon = statIcon(doc, stat[2]);
        var bar = make(doc, 'span', 'ch-nbar');
        var num = make(doc, 'span', 'ch-nnum');

        icon.setAttribute('title', say(stat[1]));
        setStyle(icon, 'color', STAT_COLOR[stat[0]]);
        setStyle(bar, 'color', STAT_COLOR[stat[0]]);
        bar.appendChild(make(doc, 'i', 'ch-ngain'));
        bar.appendChild(make(doc, 'i', 'ch-nfill'));
        num.appendChild(make(doc, 'span'));
        num.appendChild(make(doc, 'em'));
        box.appendChild(icon);
        box.appendChild(bar);
        box.appendChild(num);
      });
    }

    GIVES_SHOWN.forEach(function (stat, i) {
      var at = stat[0];
      var max = stats.max[at] || 0;
      var now = Math.max(0, Math.min(stats.now[at] || 0, max));
      var gain = Math.max(0, Math.min(gives[at] || 0, max - now));
      var bar = box.children[3 * i + 1];
      var num = box.children[3 * i + 2];

      setStyle(bar.children[1], 'transform', 'scaleX(' + share(now, max) + ')');
      setStyle(bar.children[0], 'transform', 'translateX(' + (100 * share(now, max)) + '%) scaleX(' + share(gain, max) + ')');
      setText(num.children[0], now + '/' + max);
      setText(num.children[1], gain > 0 ? '+' + gain : '');
    });
  }

  function share(part, whole) {
    return whole > 0 ? Math.round(1000 * part / whole) / 1000 : 0;
  }

  function setText(node, value) {
    if (node.textContent !== value) node.textContent = value;
  }

  function drawDishSide(doc, top, body, selected) {
    var layout = overlay.layout || {};
    var row = selected && selected.row;
    var key = [
      'dish', menuChoice.selected, JSON.stringify(selected && selected.dish), row ? [row.name, row.icon, row.isFav ? 1 : 0, row.status, row.craftLocked ? 1 : 0, row.craftLockText, row.dishId].join('|') : '-',
      selected && selected.other ? JSON.stringify(selected.other) : '-', overlay.level, layout.slots, layout.multiAt, layout.modeAt,
      overlay.queueFull ? 1 : 0, overlay.addsDish ? 1 : 0, catVersion
    ].join(':');

    if (menu.keys.body === key) return;

    menu.keys.body = key;
    top.textContent = '';
    body.textContent = '';
    body.__chRows = null;

    if (!selected) body.appendChild(make(doc, 'div', 'ch-sub', say('pickDish')));
    else if (selected.other) fillOtherCooker(doc, top, selected.other);
    else fillDish(doc, top, body, selected);

    potRules(doc, body, layout);
  }

  function fillOtherCooker(doc, body, other) {
    body.appendChild(dishHead(doc, recipeOf(other.id), recipeOf(other.id).name, null, null));
    body.appendChild(make(doc, 'div', 'ch-warn', cookOnText(other)));
  }

  function fillDish(doc, top, body, selected) {
    var dish = selected.dish;
    var row = selected.row;
    var recipe = recipeOf(selected.id);

    top.appendChild(dishHead(doc, row && row.icon ? { icon: row.icon, isGamePath: true } : recipe, tileName(selected), row, dish && dish.chances));
    top.appendChild(foodRow(doc, recipe, dish));

    if (row && row.craftLocked && row.craftLockText) body.appendChild(make(doc, 'div', 'ch-warn', String(row.craftLockText)));
    if (dish && dish.unlearned && dish.showLevel > 0) body.appendChild(make(doc, 'div', 'ch-sub', say('showsAt', dish.showLevel)));

    if (!dish) return;

    body.appendChild(whereLine(doc, dish));

    // The needs above show what it gives, when the game has sent them.
    if (!(overlay.layout && overlay.layout.stats)) addGives(doc, body, dish.gives);
    if (dish.chances) body.appendChild(oddsBlock(doc, { chances: dish.chances }));
    if ((row && row.craftLocked) || dish.state === 'locked') return;

    var isGroup = !!row && row.variantCount > 1;
    var isLoadable = isFree(dish) && !isGroup && (!row || row.status !== 2 || overlay.addsDish);

    body.appendChild(actions(doc, dish, isLoadable));
  }

  // What goes in the pot: each food by name, or the types a mix takes. What the player is short of has a red frame.
  function foodRow(doc, recipe, dish) {
    var foods = make(doc, 'div', 'ch-foods');
    var missing = (dish && dish.missing) || [];
    var add = function (thing, isMissing) {
      var box = make(doc, 'span', isMissing ? 'ch-want' : '');

      box.setAttribute('title', thing.name);

      if (thing.icon) box.appendChild(picture(doc, fromRoot(thing.icon)));
      else box.textContent = thing.name;

      foods.appendChild(box);
    };

    (recipe.uses || []).forEach(function (id) { add(itemOf(id), missing.some(function (m) { return m.id === id; })); });
    (recipe.tags || []).forEach(function (id) { add(typeOf(id), missing.some(function (m) { return !m.id && m.type === id; })); });

    return foods;
  }

  // The picture in a ring that fills with the Perfect chance.
  function dishPicture(doc, src, chances) {
    var box = make(doc, 'span', 'ch-dpic');
    var ring = doc.createElementNS(SVG_NS, 'svg');

    ring.setAttribute('viewBox', '0 0 36 36');
    [['#0e0b09', 100], ['#ffc933', (chances && chances[3]) || 0]].forEach(function (arc) {
      var circle = doc.createElementNS(SVG_NS, 'circle');
      var shape = { cx: '18', cy: '18', r: '16.5', fill: 'none', stroke: arc[0], 'stroke-width': '3', pathLength: '100', 'stroke-dasharray': arc[1] + ' 100' };

      Object.keys(shape).forEach(function (name) { circle.setAttribute(name, shape[name]); });
      ring.appendChild(circle);
    });
    box.appendChild(ring);
    box.appendChild(picture(doc, src));

    return box;
  }

  // The picture, the name and, for a dish the game can mark, its favourite star.
  function dishHead(doc, shown, name, row, chances) {
    var head = make(doc, 'div', 'ch-dhead');

    if (shown && shown.icon) head.appendChild(dishPicture(doc, shown.isGamePath ? String(shown.icon) : fromRoot(shown.icon), chances));

    head.appendChild(make(doc, 'b', '', name));

    if (row && row.dishId > 0 && menu.win && typeof menu.win.toggleDishFav === 'function') {
      var win = menu.win;
      var star = make(doc, 'span', 'ch-star interactive-btn', row.isFav ? '\u2605' : '\u2606');

      star.setAttribute('data-interactive', '');
      star.__chPress = function () { win.toggleDishFav(row); };
      head.appendChild(star);
    }

    return head;
  }

  // The stove's rules from the game's tables: its slots, and the levels where the pot opens up.
  function potRules(doc, body, layout) {
    var words = (menu.win && menu.win.i18nText) || {};

    if (layout.slots > 0) body.appendChild(make(doc, 'div', 'ch-rule', say('rSlots', layout.slots)));
    if (layout.multiAt > 0 && overlay.level < layout.multiAt) body.appendChild(make(doc, 'div', 'ch-rule', say('rMulti', layout.multiAt)));

    if (layout.modeAt > 0 && overlay.level < layout.modeAt && words.dishModeLabelMix && words.dishModeLabel) {
      body.appendChild(make(doc, 'div', 'ch-rule', say('rMode', layout.modeAt, words.dishModeLabelMix, words.dishModeLabel)));
    }
  }

  // ---------- the pot ----------

  // Over the stove line: a Struggle Meal warning when nothing in the pot makes a dish, and the food no dish uses.
  function drawPotNote() {
    var doc = menu.doc;
    var layout = overlay.layout || {};
    var spare = layout.spare || [];
    var actionsRow = heldPart(doc, '__chActions', '.action-buttons');
    var parent = actionsRow && actionsRow.parentNode;
    var line = doc.getElementById('ch-stoveline');
    var before = line && line.parentNode === parent ? line : actionsRow;
    var isShown = !!layout.struggle || spare.length > 0;
    var key = [layout.struggle ? 1 : 0, spare.join(','), catVersion].join(':');

    keepDrawn(doc, POT_NOTE_ID, key, parent, before, isShown && function () {
      var note = make(doc, 'div', OURS);

      if (layout.struggle) note.appendChild(make(doc, 'div', 'ch-warn', say('struggle', recipeOf(DARK_FOOD).name)));
      if (spare.length) note.appendChild(make(doc, 'div', 'ch-info', say('spare', spare.map(function (id) { return itemOf(id).name; }).join(say('listComma')))));

      return note;
    });
  }

  // The game's Struggle Meal recipe.
  var DARK_FOOD = 100;

  // A left click on pot food that other foods of its type could replace offers them; a right click still takes the
  // food out, as the game does. A drag is the game's.
  function clickOnPot(state, e) {
    var item = state.potGrid && e.target && e.target.closest ? e.target.closest('.item') : null;
    var box = state.swap;

    if (box && !box.contains(e.target)) closeSwap(state);
    if (!item || !state.potGrid.contains(item) || overlay.cooking) return;

    var down = state.down;

    if (down && (Math.abs(e.clientX - down.x) > DRAG_PX || Math.abs(e.clientY - down.y) > DRAG_PX)) return;

    var stack = potStack(Number(item.id));

    if (!stack || !(stack.alts || []).length) return;

    e.stopPropagation();
    openSwap(state, stack);
  }

  function potStack(inst) {
    var pot = (overlay.layout && overlay.layout.pot) || [];

    for (var i = 0; i < pot.length; i++) {
      if (pot[i].inst === inst) return pot[i];
    }

    return null;
  }

  function openSwap(state, stack) {
    var doc = state.doc;
    var box = make(doc, 'div');

    closeSwap(state);
    box.id = SWAP_ID;
    box.__chInst = stack.inst;
    box.appendChild(make(doc, 'div', 'ch-sub', say('swapFor', itemOf(stack.item).name)));
    stack.alts.forEach(function (alt) {
      var food = itemOf(alt);
      var chip = menuChip(doc, null, function () {
        closeSwap(state);
        sendAction('trade|' + stack.inst + '|' + alt);
      });

      if (food.icon) {
        var icon = make(doc, 'img');

        icon.setAttribute('src', fromRoot(food.icon));
        chip.appendChild(icon);
      }

      chip.appendChild(doc.createTextNode(food.name));
      box.appendChild(chip);
    });
    state.potGrid.parentNode.insertBefore(box, state.potGrid.nextSibling);
    state.swap = box;
  }

  function closeSwap(state) {
    if (!state.swap) return;

    state.swap.remove();
    state.swap = null;
  }

  // The offer goes once the food it was for left the pot or the pot started cooking.
  function keepSwap() {
    if (menu.swap && (overlay.cooking || !potStack(menu.swap.__chInst))) closeSwap(menu);
  }

  // ---------- Storage Hub's bag column ----------

  // Storage Hub sets window.__slbagcolumn while its bag column is on. It may load before or after this script, and
  // come and go, so this runs at every page check and on its event. Without it the game's bag panel stays.
  function keepBagColumn() {
    var api = window.__slbagcolumn;
    var usable = api && api.v === 1 && typeof api.mount === 'function' ? api : null;
    var column = menu.column;

    if (column && column.api === usable && (!column.handle || column.host.isConnected)) return;
    if (column) dropBagColumn(menu);
    if (!usable) return;

    mountBagColumn(menu, usable);
  }

  function onBagColumnChange() {
    if (menu) keepBagColumn();
  }

  function mountBagColumn(state, api) {
    var host = make(state.doc, 'div', 'ch-bagcol');
    var handle = null;

    state.screen.insertBefore(host, state.bagPanel || state.screen.firstChild);

    try {
      handle = api.mount(host, {
        kind: 'cooking',
        onPick: function (configId, name) {
          chooseMenu(function () { menuChoice.pick = Number(configId) || 0; menuChoice.pickName = configId ? String(name || '') : ''; }, true);
        },
        dropTarget: function () {
          showPot();

          return state.potGrid;
        }
      });
    } catch (e) {
      handle = null;
      send('diag|bag column mount failed: ' + e);
    }

    // Refused: no new try until Storage Hub hands over a new one.
    if (!handle) {
      host.remove();
      state.column = { api: api, handle: null, host: host, need: '' };

      return;
    }

    state.column = { api: api, handle: handle, host: host, need: '' };

    if (state.bagPanel) state.bagPanel.classList.add(GAME_BAG);

    state.screen.classList.add(BAG_COLUMN_ON);
    askForDraw();
  }

  function dropBagColumn(state) {
    var column = state.column;

    if (!column) return;

    state.column = null;

    if (column.handle) {
      try {
        column.handle.unmount();
      } catch (e) {
        // Storage Hub went away first; its host goes below either way.
      }
    }

    column.host.remove();
    state.screen.classList.remove(BAG_COLUMN_ON);

    if (state.bagPanel) state.bagPanel.classList.remove(GAME_BAG);

    askForDraw();
  }

  // The food the chosen dish names lights up in the column; told only when that list changes.
  function tellColumnNeed() {
    var column = menu.column;

    if (!column || !column.handle) return;

    var selected = selectedDish();
    var ids = selected && !selected.other ? (recipeOf(selected.id).uses || []).slice() : [];
    var key = ids.join(',');

    if (column.need === key) return;

    column.need = key;

    try {
      column.handle.need(ids);
    } catch (e) {
      send('diag|bag column need failed: ' + e);
    }
  }

  // Runs once the Toolkit's page API is there: at once when its script ran first, else when it runs. The plugin sends
  // everything again when the page says it is ready, so that waits until a message can reach it.
  function startWithToolkit(api) {
    etk = api;
    cookingWatch = etk.watchPages(COOKING_PAGE, patchPage, { everyCheck: true });
    send('ready');
  }

  window.__slcookinghub = { status: status, catalog: catalog, cooking: setCooking };
  (window.ExiledToolkitReady = window.ExiledToolkitReady || []).push(startWithToolkit);
})();
