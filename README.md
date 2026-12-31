# Cooking Hub

Know what you can cook and how good it will turn out before you light the stove. Cooking Hub shows the chance of each quality right on the cooking screen, with the reasons and one-click fixes. It lists every dish the stove can make from your food, and fills the pot with food from your bag and home storages.

Open any stove, juicer, microwave, oven or coffee machine and its cooking screen shows every dish as a card with a big picture, with search, filters and odds, a Load button that pulls food from storage, a cooking queue, Repeat last and fuel top up.

## Features

- **A cooking screen with pictures**: every dish the open stove can cook is a card with a big picture. Each card shows what the dish restores, how soon its food spoils, and a mark for whether you can cook it, are one thing short, are missing food, or haven't unlocked it. Pick a food type or Mixes, search by dish or food, and filter by Can cook, One thing missing, Missing food, Locked, Favorites, New or Not made. Sort by Satiety, Stamina, Morale, Fitness, Life, Quality or Spoils first. Dishes for other cookers sit in a folded list that names the cooker each one needs. Hovering a card shows the cooking screen's tooltip, with Info Pack's details if you have it.
- **Dish tab**: click a card to see the dish's odds, with a ring for the Perfect chance, where its food is or what's missing, and your Satiety, Stamina, Morale, Fitness and Life as bars with what the dish adds. If there's more than one recipe for the dish, pick the one you want there.
- **Pot tab**: the pot, the fuel, what the pot will make and the Start Cooking button. It warns you when the pot would cook a Struggle Meal and names food no dish uses. Click a food in the pot to swap it for other food of the same type. Right click still takes it out.
- **Your bag on the left**: with Storage Hub's bag column on, your bag and storages show next to the dishes, and the food the chosen dish needs lights up. Pick an item there to see only the dishes that use it. Without the column you get the game's bag and a Pantry tab, which lists all your cooking food and puts one of any food in the pot with a click.
- **Hot pot**: a hot pot has no recipes, so its screen shows only your bag, the pot and what the pot will give you.
- **Load from storage**: the game only counts the food in your bag, so it calls a recipe short even when your storages have the food. Cooking Hub gives that recipe a Load button. Food already in the pot goes back where it came from first. Once your cooking level lets one pot cook several dishes, Load adds the new dish next to what's already in the pot, if it fits. A dish the pot already makes keeps its Load button too, so three Watermelons go in for three Watermelon Juices. Right click Load to put in as many of the dish as fit. Load uses the food closest to spoiling first, or the freshest first if you prefer (setting `FillSpoilingFirst`).
- **Cooking queue**: click Queue next to Load to add the dish to that stove's queue (up to 20). Queuing a dish reserves its ingredients, so Load, Repeat last and other stoves won't use them. The Queue button only shows up if you have enough ingredients left after everything already queued, and a dish whose ingredients are reserved is marked as one thing short. When you take the finished dishes out of a stove, it fills itself for the next queued dish and starts cooking, even with its screen closed. Once your cooking level lets one pot cook several dishes, it puts in every queued dish that fits and cooks them together. If a queued dish's ingredients spoil or you use them yourself, it's marked "short of food" and the next dish cooks first. The strip along the bottom shows what's cooking, with a Stop button, and the queue in order, with a button to remove each dish or clear them all. The stove needs fuel, or power if it's electric. The queue lasts until you quit the game. Pairs well with Put dishes away.
- **Repeat last**: refills an empty stove with the dish it last started and starts it again.
- **Top up from storage**: fills the free fuel slots with the fuel the stove already burns, from your bag and storages. Put the first fuel in by hand so the mod knows which kind.
- **Put dishes away** (setting `PutDishesAway`, off by default): a finished dish moves out of the stove into the home storage whose tags want it, the way Storage Hub puts items away. When a pot cooks several dishes, each one is put away. A dish no storage has room for stays in the stove, and a warning names the full storage. Cooking Hub tries again every 30 seconds, and that stove's queue waits until the dish is out. Each dish put away shows a toast.
- **Dishes you haven't learned** (setting `ShowUnlearnedRecipes`, off by default): adds the recipes this stove can cook that your recipe book doesn't show yet at the end of the dishes, with the food you have for each, what's missing, and the cooking level the recipe shows up at. Load and Queue work on the ones you have the ingredients for. Cooking one teaches it. These dishes are marked "not learned". With the setting off, the mod lists only the recipes the game shows.
- **Odds on the cooking screen**: under each dish the pot will make, Cooking Hub shows the chance of a Failed, Average, Good and Perfect result, and why: your cooking level's roll, spoiled food, seasonings, the stove and the difficulty. It also shows the worst result a roll can give.
- **Seasonings** (setting `UseSeasonings`, on by default): Load, Repeat last and queued dishes also put in the seasonings you have, closest to spoiling first, until the pot is full or one more wouldn't raise the quality. A seasoning that would turn the pot into a different dish is skipped, and so is one a queued dish needs. The odds on each dish count the seasonings Load would add.
- **What would help**: buttons under the dishes in the pot add a seasoning you have, or swap a spoiled ingredient in the pot for a fresh one. Each button shows how much it adds to the Perfect chance.

Cooking Hub adds nothing to your save and does not edit game files. You can remove it at any time.

Cooking Hub does everything ProjectCook's dish preview does, so use one or the other.

The panel and its messages follow the game's language: English, Chinese, Korean, Japanese, Russian, French or Spanish. Korean, Japanese, Russian, French and Spanish are machine translations and need Exiled's Toolkit 0.47.0 or later (0.53.1 for Spanish). The game has no French pack, so to get French, pick it in the Toolkit's `Language` setting.

## Requirements

- Survival Log 1.3.25706. Built for this version. A game update can break it until the mod is updated.
- The [BepInEx Pack for Survival Log](https://www.nexusmods.com/survivallog/mods/12), the BepInEx 6 (IL2CPP) build for the game.
- Optional: [Stacking](https://www.nexusmods.com/survivallog/mods/74). Cooking Hub loads food Stacking made stackable one unit at a time, the way Stacking wants it. Without Stacking, nothing changes.
- Optional: [Machine Speed](https://www.nexusmods.com/survivallog/mods/83). When it makes cooking faster, the cook time Cooking Hub shows on the cooking screen is the faster time. Without Machine Speed, nothing changes.
- Optional: Kitchen Expanded. When a Professional Stove has its fuel backup turned on, the cooking queue starts dishes on it during a power outage if it has fuel, and Top up fills its fuel slots. Without Kitchen Expanded, nothing changes.
- [Exiled's Toolkit](https://github.com/AnExiledDev/SurvivalLog-ExiledToolkit) 0.38.0 or newer. Cooking Hub does not load without it. It shows Cooking Hub's messages as toasts and applies settings changed on the Mod Manager's Mods screen without a restart.
- Optional: [Mod Manager](https://www.nexusmods.com/survivallog/mods/73). With it, you can change every setting in game on its Mods screen and see what each one does, without opening the config file.

## Install

1. Install the [BepInEx Pack for Survival Log](https://www.nexusmods.com/survivallog/mods/12) (if no other mods were installed before, start the game once so BepInEx finishes setup, then quit).
2. If ProjectCook is installed, delete its DLL from the `BepInEx\plugins` folder.
3. Install Exiled's Toolkit. Download `ExiledToolkit-x.y.z.zip` from [its latest release](https://github.com/AnExiledDev/SurvivalLog-ExiledToolkit/releases/latest) or from [Nexus Mods](https://www.nexusmods.com/survivallog/mods/61), and extract it into the game folder (the folder with `SurvivalLog.exe`).
4. Download `CookingHub-x.y.z.zip` from the [latest release](https://github.com/AnExiledDev/SurvivalLog-CookingHub/releases/latest) or from [Nexus Mods](https://www.nexusmods.com/survivallog/mods/95).
5. Extract the zip into the game folder. It holds a `BepInEx` folder, so the DLL lands in the right place. When asked, merge the folders. The result should be:
   `C:\Program Files (x86)\Steam\steamapps\common\Survival Log\BepInEx\plugins\CookingHub.dll`

## Uninstall

Delete `CookingHub.dll` from the `BepInEx\plugins` folder. For a clean slate, also delete `BepInEx\config\com.dev.survivallog.cookinghub.cfg` and, if it exists, `BepInEx\cooking-hub.log`.

## Configuration

Settings live in `BepInEx\config\com.dev.survivallog.cookinghub.cfg`, created the first time the game starts with the mod. See [CONFIG.md](CONFIG.md) for every setting.

## Troubleshooting

Built against BepInEx `6.0.0-be.788`.

Check `BepInEx\LogOutput.log` for `===== Cooking Hub 0.10.6 started`. A line starting with `could not` means part of the mod does not work on this game version.

## Feedback and bug reports

Found a bug, have an idea, or something feels off? Come say hi in the [unofficial modding Discord for Survival Log](https://discord.gg/pDrQtqbZgb). When reporting a bug, attach `BepInEx\LogOutput.log` and, if you turned on `LogToFile`, `BepInEx\cooking-hub.log`.

To reach me directly, message `exiled.dev` on Discord. You can find me in the [unofficial modding Discord](https://discord.gg/pDrQtqbZgb) and the [official Survival Log Discord](https://discord.gg/MZGg4gQAUe). I'm also on X as [@AnExiledDev](https://x.com/AnExiledDev).
