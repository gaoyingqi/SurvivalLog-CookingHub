// Just enough of Root.html and the game's HUD page (UI/CoreUI/CoreUI1.html) for page.js and Exiled's Toolkit's page
// API (api.js) to run in Jint: the root document with its page iframes, the vuplex bridge, and clicks and other events
// that bubble. Test code only; nothing here ships.
var window = this;

var location = { protocol: 'https:', href: 'https://game.local/Root.html' };

var intervals = [];

function setInterval(callback) {
  intervals.push(callback);

  return intervals.length;
}

// One run of every interval the scripts set, which is how the Toolkit's 250 ms page check runs.
function poll() {
  intervals.slice().forEach(function (callback) { callback(); });
}

// Held and never fired: the tests answer every press themselves, as the plugin does.
var timers = {};
var nextTimer = 1;

function setTimeout(callback) {
  timers[nextTimer] = callback;

  return nextTimer++;
}

function clearTimeout(id) {
  delete timers[id];
}

var FakeElement = class {
  constructor(tagName) {
    var element = this;

    // Browsers report HTML tag names in capitals, and page.js checks them that way.
    this.tagName = tagName.charAt(0) === '#' ? tagName : tagName.toUpperCase();
    this.id = '';
    this.parentElement = null;
    this.children = [];
    this.text = '';
    this.attrs = {};
    this.classes = [];
    this.listeners = {};
    // Every change the script makes to this element: its class, text, attributes, style, or a move. A test resets it
    // and then sees which elements a draw touched.
    this.writes = 0;
    this.style = new Proxy({}, {
      get: function (target, key) {
        if (key === 'setProperty') return function (name, value) { element.wrote(); target[name] = value; };
        if (key === 'removeProperty') return function (name) { element.wrote(); delete target[name]; };

        return target[key];
      },
      set: function (target, key, value) {
        element.wrote();
        target[key] = value;

        return true;
      }
    });
    this.value = '';
    this.disabled = false;
    this.scrollTop = 0;
    this.classList = {
      contains: function (name) { return element.classes.indexOf(name) >= 0; },
      add: function (name) { element.classList.toggle(name, true); },
      remove: function (name) { element.classList.toggle(name, false); },
      toggle: function (name, isOn) {
        var has = element.classes.indexOf(name) >= 0;

        if (isOn === undefined) isOn = !has;
        if (isOn !== has) element.wrote();
        if (isOn && !has) element.classes.push(name);
        if (!isOn && has) element.classes.splice(element.classes.indexOf(name), 1);

        return isOn;
      }
    };
  }

  wrote() {
    this.writes++;
    writeCount++;
  }

  get parentNode() { return this.parentElement; }

  get firstChild() { return this.children.length ? this.children[0] : null; }

  get nextSibling() { return this.sibling(1); }

  get previousSibling() { return this.sibling(-1); }

  sibling(step) {
    if (!this.parentElement) return null;

    return this.parentElement.children[this.parentElement.children.indexOf(this) + step] || null;
  }

  get className() { return this.classes.join(' '); }

  set className(value) {
    this.wrote();
    this.classes = String(value).split(' ').filter(function (name) { return name !== ''; });
  }

  // As in a browser: an element's text is all of its descendants' text, and setting it replaces the children.
  get textContent() {
    return this.text + this.children.map(function (child) { return child.textContent; }).join('');
  }

  set textContent(value) {
    this.wrote();
    this.children.slice().forEach(function (child) { this.removeChild(child); }, this);
    this.text = value == null ? '' : String(value);
  }

  hasAttribute(name) { return Object.prototype.hasOwnProperty.call(this.attrs, name); }

  getAttribute(name) { return this.hasAttribute(name) ? this.attrs[name] : null; }

  setAttribute(name, value) {
    this.wrote();
    this.attrs[name] = String(value);
  }

  removeAttribute(name) {
    this.wrote();
    delete this.attrs[name];
  }

  addEventListener(type, listener) {
    listenerCount++;
    (this.listeners[type] = this.listeners[type] || []).push(listener);
  }

  removeEventListener(type, listener) {
    this.listeners[type] = (this.listeners[type] || []).filter(function (heard) { return heard !== listener; });
  }

  // On the page while its top ancestor is one of a document's own roots, as in a browser.
  get isConnected() { return !!documentOf(this); }

  // A live list, as in a browser: it sees cards the page adds after it was asked for.
  getElementsByClassName(name) {
    var element = this;

    return liveList(function () { return descendantsOf([element]).filter(function (child) { return child.classList.contains(name); }); });
  }

  // A fragment's children move into the parent, as in a browser.
  appendChild(child) {
    if (child.tagName === '#fragment') {
      child.children.slice().forEach(function (moved) { this.appendChild(moved); }, this);

      return child;
    }

    if (child.parentElement) child.parentElement.removeChild(child);

    child.wrote();
    child.parentElement = this;
    this.children.push(child);

    return child;
  }

  insertBefore(child, before) {
    if (!before) return this.appendChild(child);

    if (child.parentElement) child.parentElement.removeChild(child);

    child.wrote();
    child.parentElement = this;
    this.children.splice(this.children.indexOf(before), 0, child);

    return child;
  }

  replaceChild(child, old) {
    if (child.parentElement) child.parentElement.removeChild(child);

    this.children[this.children.indexOf(old)] = child;
    child.parentElement = this;
    old.parentElement = null;

    return old;
  }

  removeChild(child) {
    this.wrote();
    this.children = this.children.filter(function (c) { return c !== child; });
    child.parentElement = null;

    return child;
  }

  remove() {
    if (this.parentElement) this.parentElement.removeChild(this);
  }

  contains(other) {
    for (var element = other; element; element = element.parentElement) {
      if (element === this) return true;
    }

    return false;
  }

  matches(selector) {
    var element = this;

    return selectorSteps(selector).every(function (step) { return matchesStep(element, step); });
  }

  closest(selector) {
    for (var element = this; element; element = element.parentElement) {
      if (element.matches(selector)) return element;
    }

    return null;
  }

  querySelectorAll(selector) {
    return descendantsOf([this]).filter(function (element) { return element.matches(selector); });
  }

  querySelector(selector) {
    return this.querySelectorAll(selector)[0] || null;
  }
};

// Compound selectors of a tag, classes, ids and attributes ("iframe", ".ch-hud-btn", "[data-act]"); the script uses
// nothing else.
function selectorSteps(selector) {
  var steps = selector.match(/^[a-z]+|\.[\w-]+|#[\w-]+|\[[\w-]+\]/g) || [];

  if (steps.join('') !== selector) throw new Error('the fake page does not know the selector "' + selector + '"');

  return steps;
}

function matchesStep(element, step) {
  switch (step.charAt(0)) {
    case '.':
      return element.classList.contains(step.slice(1));
    case '#':
      return element.id === step.slice(1);
    case '[':
      return element.hasAttribute(step.slice(1, -1));
    default:
      return element.tagName === step.toUpperCase();
  }
}

function descendantsOf(roots) {
  var found = [];

  roots.forEach(function (root) {
    root.children.forEach(function walk(child) {
      found.push(child);
      child.children.forEach(walk);
    });
  });

  return found;
}

// Every listener the script added on any element or document, so a test can see that redraws add none.
var listenerCount = 0;

// Every write to any element, as FakeElement.wrote counts them.
var writeCount = 0;

// A list that is read afresh on every index and length, as a browser's live HTMLCollection is.
function liveList(find) {
  return new Proxy({}, {
    get: function (target, key) {
      var found = find();

      if (key === 'length') return found.length;
      if (typeof key === 'string' && /^\d+$/.test(key)) return found[Number(key)];

      return undefined;
    }
  });
}

// The document an element is on, or null once it was taken off the page.
function documentOf(element) {
  var top = element;

  while (top.parentElement) top = top.parentElement;

  return top.ownerRoot || null;
}

var FakeDocument = class {
  // href is the page's address; the Toolkit's page check never hands over a document still at about:blank.
  constructor(href) {
    this.head = new FakeElement('head');
    this.body = new FakeElement('body');
    this.head.ownerRoot = this;
    this.body.ownerRoot = this;
    this.defaultView = { location: { href: href || 'about:blank' } };
    // Listeners on the document itself: heard while an event travels down (captures) or after it bubbled up.
    this.listeners = {};
    this.captures = {};
    // How many lookups and new nodes the page cost, so a test can see that a page check with nothing new costs none.
    this.lookups = 0;
    this.queries = 0;
    this.made = 0;
  }

  addEventListener(type, listener, isCapture) {
    var table = isCapture ? this.captures : this.listeners;

    listenerCount++;
    (table[type] = table[type] || []).push(listener);
  }

  removeEventListener(type, listener, isCapture) {
    var table = isCapture ? this.captures : this.listeners;

    table[type] = (table[type] || []).filter(function (heard) { return heard !== listener; });
  }

  createElement(tagName) {
    this.made++;

    return new FakeElement(tagName);
  }

  createElementNS(namespace, tagName) {
    this.made++;

    return new FakeElement(tagName);
  }

  createTextNode(text) {
    var node = new FakeElement('#text');

    this.made++;
    node.textContent = text;

    return node;
  }

  createDocumentFragment() { return new FakeElement('#fragment'); }

  getElementById(id) {
    this.lookups++;

    return descendantsOf([this.head, this.body]).filter(function (element) { return element.id === id; })[0] || null;
  }

  getElementsByTagName(tagName) {
    var doc = this;

    return liveList(function () {
      return descendantsOf([doc.head, doc.body]).filter(function (element) { return element.tagName === tagName.toUpperCase(); });
    });
  }

  querySelectorAll(selector) {
    this.queries++;

    return descendantsOf([this.head, this.body]).filter(function (element) { return element.matches(selector); });
  }

  querySelector(selector) {
    return this.querySelectorAll(selector)[0] || null;
  }
};

// Root.html's own document, which holds the page iframes.
var document = new FakeDocument();

// What the script posts to the plugin.
var posted = [];

window.vuplex = {
  postMessage: function (message) { posted.push(message); }
};

// The game showing its HUD: a fresh CoreUI1 iframe in Root.html with the tool column the bag and phone buttons sit in.
function openHud() {
  var frame = document.body.appendChild(new FakeElement('iframe'));
  var column = new FakeElement('div');

  frame.src = 'https://game.local/UI/CoreUI/CoreUI1.html';
  frame.contentDocument = new FakeDocument(frame.src);
  column.className = 'vertical-tools';
  column.appendChild(new FakeElement('button'));
  frame.contentDocument.body.appendChild(column);

  return frame;
}

function hudPage() {
  return document.querySelectorAll('iframe').filter(function (frame) { return /CoreUI1/.test(frame.src); })[0].contentDocument;
}

// The game's cooking screen (UI/Cooking/Cooking.html) with a forecast: one pot card per recipe id, and the page's
// global State naming the same ids, as renderPredictionList leaves them. Its one tooltip, #recipeTooltip, and its
// global showItemTip, which writes an item's name there (Cooking.html showItemTip). The list sits in .pot-row between
// the two dish arrows, a side-by-side row, as on the game's page.
function openCooking(recipeIds) {
  var frame = document.body.appendChild(new FakeElement('iframe'));
  var section = new FakeElement('div');
  var row = new FakeElement('div');
  var previous = new FakeElement('div');
  var list = new FakeElement('div');
  var next = new FakeElement('div');
  var tip = new FakeElement('div');

  frame.src = 'https://game.local/UI/Cooking/Cooking.html';
  frame.contentDocument = new FakeDocument(frame.src);
  frame.contentWindow = {
    State: {},
    // The page fits itself to the window on resize; each one sent to it is counted here.
    resizes: 0,
    Event: function (type) { this.type = type; },
    dispatchEvent: function (e) { if (e.type === 'resize') frame.contentWindow.resizes++; },
    i18nText: { recipeReady: 'Ready to cook', recipeCraftable: 'Can cook', recipeInsufficient: 'Not enough materials' },
    showItemTip: function (item) {
      tip.textContent = item.name;
      tip.style.display = 'block';
      frame.contentWindow.shownItem = item;
    }
  };
  section.id = 'potSection';
  row.className = 'pot-row';
  previous.id = 'dishPrev';
  previous.className = 'dish-arrow';
  list.id = 'predictionList';
  list.className = 'prediction-list';
  next.id = 'dishNext';
  next.className = 'dish-arrow';
  tip.id = 'recipeTooltip';
  tip.style.display = 'none';
  row.appendChild(previous);
  row.appendChild(list);
  row.appendChild(next);
  section.appendChild(row);
  frame.contentDocument.body.appendChild(section);
  frame.contentDocument.body.appendChild(tip);
  forecast(frame, recipeIds);

  return frame;
}

// The cooking screen forecasting again, as it does whenever the pot changes: every card is rebuilt. Cards are known
// dishes unless cardClass says otherwise ('mystery' for an untried mix).
function forecast(frame, recipeIds, cardClass) {
  var list = frame.contentDocument.getElementById('predictionList');

  list.textContent = '';
  frame.contentWindow.State.lastPredictionEntries = recipeIds.map(function (id) { return { RecipeId: id, Level: 2 }; });
  recipeIds.forEach(function (id) {
    var card = new FakeElement('div');
    var body = new FakeElement('div');

    card.className = 'pot-card ' + (cardClass || 'known');
    body.className = 'pot-bd';
    card.appendChild(body);
    list.appendChild(card);
  });
}

// The rest of the station screen: the recipe book panel (.right-panel inside #cookingSystem, as on the game's page,
// holding the book's title with the game's search, its dish filter row, and #recipeSection with one .book-item row per
// entry of State.lastRecipes, as renderRecipeListFromData draws them), the action buttons with the game's Cook button,
// and the fuel header. Presses of the Cook button are counted in cookPresses. With shownIds, the game's dish filter
// lets through only those recipes, so only their rows are drawn.
var cookPresses = 0;

function stationParts(frame, recipes, isCooking, shownIds) {
  var doc = frame.contentDocument;
  var screen = new FakeElement('div');
  var panel = new FakeElement('div');
  var section = new FakeElement('div');
  var title = new FakeElement('div');
  var filters = new FakeElement('div');
  var list = new FakeElement('div');
  var actions = new FakeElement('div');
  var cook = new FakeElement('button');
  var fuel = new FakeElement('div');

  screen.id = 'cookingSystem';
  panel.className = 'panel right-panel';
  section.id = 'recipeSection';
  title.id = 'recipePanelTitle';
  title.className = 'panel-title';
  filters.id = 'dishFilterBox';
  filters.className = 'dish-filter-box';
  list.id = 'recipeList';
  drawGameRows(list, recipes, shownIds);
  section.appendChild(list);
  panel.appendChild(title);
  panel.appendChild(filters);
  actions.className = 'action-buttons';
  cook.id = 'cookBtn';
  cook.click = function () { cookPresses++; };
  actions.appendChild(cook);
  fuel.className = 'fuel-section-header';
  panel.appendChild(section);
  screen.appendChild(panel);
  doc.body.appendChild(screen);
  doc.body.appendChild(actions);
  doc.body.appendChild(fuel);
  screen.className = 'cooking-system';
  // The game's renderer keeps the recipes in State and draws a row each; the page calls it by its global name.
  // Each call is counted in renderCalls. Its favourite star flips the row and draws the same list again.
  frame.contentWindow.renderCalls = 0;
  frame.contentWindow.renderRecipeListFromData = function (rows) {
    frame.contentWindow.renderCalls++;
    frame.contentWindow.State.lastRecipes = rows || [];
    list.textContent = '';
    drawGameRows(list, rows || [], shownIds);
  };
  frame.contentWindow.favs = [];
  frame.contentWindow.toggleDishFav = function (recipe) {
    if (!recipe || !(recipe.dishId > 0)) return;

    recipe.isFav = !recipe.isFav;
    frame.contentWindow.favs.push(recipe.dishId);
    frame.contentWindow.renderRecipeListFromData(frame.contentWindow.State.lastRecipes);
  };
  frame.contentWindow.State.lastRecipes = recipes;
  frame.contentWindow.State.isCooking = !!isCooking;
}

// One .book-item row per recipe, as renderRecipeListFromData draws them; with shownIds only those recipes.
function drawGameRows(list, recipes, shownIds) {
  recipes.forEach(function (recipe) {
    if (shownIds && shownIds.indexOf(recipe.recipeId) < 0) return;

    var row = new FakeElement('div');
    var body = new FakeElement('div');
    var name = new FakeElement('div');
    var state = new FakeElement('span');

    row.className = 'book-item' + (recipe.status === 0 ? ' insuff' : '');
    body.className = 'book-bd';
    name.className = 'book-nm';
    name.textContent = recipe.name;

    if (recipe.craftLocked) {
      var badge = new FakeElement('span');

      badge.className = 'recipe-lock-badge';
      name.appendChild(badge);
    }

    state.className = recipe.status === 0 ? 'st-fill' : 'st-ready';
    body.appendChild(name);
    row.appendChild(body);
    row.appendChild(state);
    list.appendChild(row);
  });
}

// The bag panel and the pot panel of the station screen, left of the book, as on the game's page: #backpackGrid in
// the first panel, #mainPotGrid in the second with one .item per pot stack (its id is the stack's instance id).
function menuParts(frame, potInstances) {
  var doc = frame.contentDocument;
  var screen = doc.getElementById('cookingSystem');
  var bag = new FakeElement('div');
  var bagGrid = new FakeElement('div');
  var pot = new FakeElement('div');
  var potGrid = new FakeElement('div');

  bag.className = 'panel';
  bagGrid.id = 'backpackGrid';
  bag.appendChild(bagGrid);
  pot.className = 'panel';
  potGrid.id = 'mainPotGrid';
  (potInstances || []).forEach(function (instance) {
    var item = new FakeElement('div');

    item.id = String(instance);
    item.className = 'item';
    item.appendChild(new FakeElement('img'));
    potGrid.appendChild(item);
  });
  pot.appendChild(potGrid);
  screen.insertBefore(pot, screen.firstChild);
  screen.insertBefore(bag, pot);
}

// ---------- counting what a draw does ----------

// Writes to root and everything under it since the last clearWrites.
function writesUnder(root) {
  return [root].concat(descendantsOf([root])).reduce(function (sum, element) { return sum + element.writes; }, 0);
}

function clearWrites(root) {
  [root].concat(descendantsOf([root])).forEach(function (element) { element.writes = 0; });
}

// The menu tiles any of whose parts were written since the last clearWrites.
function touchedTiles(doc) {
  return doc.querySelectorAll('.ch-tile').filter(function (tile) { return writesUnder(tile) > 0; });
}

// Listeners still attached: on Root.html's window, and on every document and connected element of the root page and
// its iframes.
function liveListeners() {
  var count = 0;
  var add = function (table) { Object.keys(table).forEach(function (type) { count += table[type].length; }); };
  var docs = [document].concat(document.querySelectorAll('iframe').map(function (frame) { return frame.contentDocument; }).filter(Boolean));

  add(windowListeners);
  docs.forEach(function (doc) {
    add(doc.captures);
    add(doc.listeners);
    descendantsOf([doc.head, doc.body]).forEach(function (element) { add(element.listeners); });
  });

  return count;
}

// ---------- Root.html's window events ----------

var windowListeners = {};

window.addEventListener = function (type, listener) {
  listenerCount++;
  (windowListeners[type] = windowListeners[type] || []).push(listener);
};

window.removeEventListener = function (type, listener) {
  windowListeners[type] = (windowListeners[type] || []).filter(function (heard) { return heard !== listener; });
};

window.dispatchEvent = function (event) {
  (windowListeners[event.type] || []).slice().forEach(function (listener) { listener(event); });

  return true;
};

var CustomEvent = class {
  constructor(type, init) {
    this.type = type;
    this.detail = init ? init.detail : null;
  }
};

// ---------- animation frames ----------

// Frames run only when a test flushes them, so it can count what one frame draws.
var frames = {};
var nextFrame = 1;
var frameRequests = 0;

window.requestAnimationFrame = function (callback) {
  frameRequests++;
  frames[nextFrame] = callback;

  return nextFrame++;
};

window.cancelAnimationFrame = function (id) {
  delete frames[id];
};

function pendingFrames() {
  return Object.keys(frames).length;
}

// Runs every frame asked for so far; returns how many ran.
function flushFrames() {
  var due = frames;

  frames = {};
  Object.keys(due).forEach(function (id) { due[id](Date.now()); });

  return Object.keys(due).length;
}

function pendingTimers() {
  return Object.keys(timers).length;
}

// ---------- IntersectionObserver ----------

// Every observer still watching something. scrollToEnd tells each that its targets came into view.
var observers = [];

var IntersectionObserver = class {
  constructor(callback, options) {
    this.callback = callback;
    this.options = options;
    this.targets = [];
  }

  observe(target) {
    this.targets.push(target);

    if (observers.indexOf(this) < 0) observers.push(this);
  }

  disconnect() {
    this.targets = [];
    observers = observers.filter(function (observer) { return observer !== this; }, this);
  }
};

function activeObservers() {
  return observers.length;
}

function scrollToEnd() {
  observers.slice().forEach(function (observer) {
    observer.callback(observer.targets.map(function (target) { return { target: target, isIntersecting: true }; }), observer);
  });
}

// ---------- Storage Hub's bag column ----------

// A stand-in for Storage Hub's window.__slbagcolumn. It records each mount and what the hub told the handle. With
// refuse set, mount returns null, as for a kind it doesn't support.
var bagColumn = { mounts: 0, unmounts: 0, needs: [], owners: [], options: null, host: null, refuse: false };

function fakeBagColumn() {
  return {
    v: 1,
    mount: function (host, options) {
      bagColumn.mounts++;
      bagColumn.options = options;
      bagColumn.host = host;

      if (bagColumn.refuse) return null;

      var isMounted = true;

      return {
        need: function (configIds) { bagColumn.needs.push(configIds.slice()); },
        setOwner: function (ownerId) { bagColumn.owners.push(ownerId); },
        unmount: function () {
          if (isMounted) bagColumn.unmounts++;

          isMounted = false;
        }
      };
    }
  };
}

// Storage Hub turning its column on (a fresh api) or off (null), and telling the page.
function setBagColumn(api) {
  window.__slbagcolumn = api;
  window.dispatchEvent(new CustomEvent('slbagcolumn'));
}

function cookingPage() {
  return document.querySelectorAll('iframe').filter(function (frame) { return /Cooking\.html/.test(frame.src); })[0].contentDocument;
}

function hudButton() {
  return hudPage().querySelector('.ch-hud-btn');
}

// An event of any type as a browser sends it: down through the document's capturing listeners first, then bubbling up
// from the target through its ancestors to the document, until a listener stops it. Listeners on the node that
// stopped it still all hear it.
function dispatch(target, type, extra) {
  var isStopped = false;
  var event = { type: type, target: target, relatedTarget: null, stopPropagation: function () { isStopped = true; }, preventDefault: function () {} };
  var doc = documentOf(target);
  var hear = function (listeners) { (listeners || []).slice().forEach(function (listener) { listener(event); }); };

  Object.keys(extra || {}).forEach(function (key) { event[key] = extra[key]; });

  if (doc) hear(doc.captures[type]);

  for (var node = target; node && !isStopped; node = node.parentElement) hear(node.listeners[type]);

  if (doc && !isStopped) hear(doc.listeners[type]);
}

// focusin, focusout and input bubble the same way.
function fire(target, type, extra) {
  dispatch(target, type, extra);
}

// The cursor moving onto node (or off everything, for null): the node it leaves hears mouseout, if it is still on the
// page, and node hears mouseover, each naming the other as relatedTarget.
var pointed = null;

function pointTo(node) {
  var from = pointed;

  pointed = node;

  if (from && from.isConnected) dispatch(from, 'mouseout', { relatedTarget: node });
  if (node) dispatch(node, 'mouseover', { relatedTarget: from });
}

// Typing into a text box: it takes focus, its value changes, and the page hears the input.
function type(input, text) {
  fire(input, 'focusin');
  input.value = text;
  fire(input, 'input');
}

// A click as the game's click-through delivers one: dispatched on whatever is under the pointer, greyed buttons
// included, bubbling up until a listener stops it (webui-core.js:33-36).
function click(target) {
  dispatch(target, 'click');
}
