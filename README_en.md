# Better Bonfires

[Download 1.0.2](https://mods.vintagestory.at/betterbonfires) · Vintage Story 1.22.7–1.22.8 · [中文](README.md)

Roast meat over four sticks or hang two pots beside a spit. All seven hearths provide warmth, heat crucibles and let you quarry rock with fire and water.

![Model previews of the trail twig fire, long hearth and spit, and leaning bonfire](images/hearths.webp)

**Installation** — Place the ZIP in your game data folder under `Mods`. Use the same version on the server and all clients. No other mods required.

## Roast your first meal

1. Hold **dry grass** and **Shift + right-click** dry, level ground to place tinder.
2. Hold **four sticks** and **Ctrl + right-click** the tinder to build a trail twig fire.
3. Hold right-click with a lit torch for **3 seconds**, or use a firestarter.
4. **Shift + right-click** with raw meat to add one cut, or **Ctrl + right-click** for a stack. Right-click empty-handed to open the window. Collect cooked cuts on the right.

Press **Shift + H** over a fire for an illustrated guide with your key bindings. This page uses the defaults.

## Choose a hearth

**Right-click the tinder empty-handed** to pick a design. Face the way you want to build, then **Ctrl + right-click** with one type of fuel. Long hearths extend to either side of the tinder.

| Design & size | Fuel | Sticks | Stations |
| --- | ---: | ---: | --- |
| Trail twig fire 1×1 | 4 | — | 1 roast or pot |
| Charcoal grill 1×1 | 4 | — | 1 roast or pot |
| Tripod fire 1×1 | 4 | 6 | 1 pot |
| Twin-pot hearth 3×1 | 6 | 7 | 2 pots |
| Long hearth & spit 3×1 | 8 | 10 | 2 pots + spit |
| Peat cookfire 3×3 | 12 | 14 | 4 pots |
| Leaning bonfire 3×3 | 12 | — | 4 roasts or pots |

Sticks build the rack. The twin-pot and long hearths give 15% more warmth, the peat cookfire 30% and the leaning bonfire 50%.

## Cooking and smelting

- **Place a pot** — Right-click a free station with a fired pot. For designs with a rack, clear all stations first and **Ctrl + Shift + right-click** with sticks to build the rack. Each pot cooks independently.
- **Add ingredients** — **Shift + right-click** a pot to add one ingredient. Recipe ingredients that also burn, such as resin, charcoal powder and beeswax, go into the pot first. Drag them to the fuel slot to burn them.
- **Make a stew** — Put two cuts of raw red meat in separate slots in one row. When the lid lifts, right-click with a bowl or crock to serve. Rehang the pot to reheat.
- **Use the spit** — The long hearth shows up to five cuts of red meat. Larger stacks show the raw-to-cooked ratio. Check the window for counts.
- **Smelt metal** — Place a fired crucible on a free station and add nuggets to its row. The spit only holds food.

The flame gauge shows how much fuel remains. Green arrows show each station’s progress and temperature. Hover over a row for the recipe, yield and missing ingredients.

## Fuel and stone rings

![Dry grass curling, browning and charring before it glows and collapses into ash](images/fuel.webp)

Burn dry grass, planks, logs, coal, powdered charcoal, beeswax or modded fuels. The pile chars, glows and crumbles into ash as the flames drift with the wind.

- **Refuel** — Shift + right-click adds one piece. Ctrl + right-click adds a stack or swaps in a different fuel. Refuel within two in-game hours to rekindle embers.
- **Custom hearths** — Right-click with matching loose stones. A full ring extends burn time by **20%**. Take stones back from the hearth window.
- **Vanilla firepits** — **Shift + right-click** an unlit firepit with **12 matching loose stones** to make fuel last **30%** longer.

Both full rings heat the hearth and ordinary items **25% faster** and crucibles **50% faster**. Each fuel keeps its usual maximum temperature.

## Fire-setting

1. Light a fire beside a rock face or under a ledge. Rock directly above receives the most heat. Supporting blocks below stay cool.
2. Aim at the rock and wait for the water prompt. **Ctrl + right-click** with about 5 litres of cold water in a bucket, or hold right-click on the same rock with a watering can for **1.5 seconds**.
3. Only a full break yields stones. If the rock just cracks or stays intact, reheat it and try again. Shale cracks more easily than basalt.

Fire-setting excludes ores, worked stone, halite, reinforced blocks and areas where you lack build permission.

## Optional mods

- [Cook UI](https://mods.vintagestory.at/cookui) shows recipes and missing ingredients. Hover over another pot’s row to switch recipes.
- Rustic Cookery dishes fit on a free station. Hold tongs in your offhand and right-click with fat, then ingredients. Right-click with an empty main hand to pick up the dish.
- [Extra Info](https://mods.vintagestory.at/extrainfo) shows cooking progress and fuel timers. [Real Smoke](https://mods.vintagestory.at/realsmoke) adds smoke effects.
- [Seraph Living Survival Simulation](https://mods.vintagestory.at/slssmod) gives one ash per fully burned fuel unit. Use it as fertilizer or to make lye.

<details>
<summary>A hearth won’t open in an older save</summary>

Right-click the completed hearth empty-handed. If its data is missing, this rebuilds a cold, empty hearth. Recover lost items from an earlier backup.

</details>

<details>
<summary>Build and test</summary>

Use .NET 10 and PowerShell 7. Replace the path with your game installation directory.

```powershell
./build.ps1 -RunTests -VsGamePath D:/Vintagestory
./scripts/Smoke-Server.ps1 -Integration -VsGamePath D:/Vintagestory
```

Find the ZIP in `artifacts/`.

</details>

---

HansJack · [Changelog](CHANGELOG.md) · [All Rights Reserved](LICENSE) · [Asset credits](ASSET-CREDITS.md)
