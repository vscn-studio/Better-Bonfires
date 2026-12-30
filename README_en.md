# Better Bonfires

**1.0.1** · HansJack · `betterbonfires` · Vintage Story 1.22.7 / 1.22.8

[中文](README.md) · [All Rights Reserved (ARR)](LICENSE) · [Asset credits](ASSET-CREDITS.md) · [Changelog](CHANGELOG.md)

Place [betterbonfires-1.0.1.zip](artifacts/betterbonfires-1.0.1.zip) in your game data directory's `Mods` folder. Install the same file on the server and every client. The mod requires the base game and Survival. Seraph is optional.

**Unresponsive fires in older saves**　After updating, right-click the completed bed with an empty hand. Existing inventory data loads normally. If a previous version discarded the block entity and the world was saved, this recreates a cold, empty bed in place. Recover lost items from a backup made before the error.

## Build a fire

Shift-right-click dry, level, solid ground with one dry grass. Right-click the tinder empty-handed to open the same style of icon grid as the F-key tool modes. Hover for a name and cost, then click the desired fire. Press Esc to cancel. You can change your mind until the first piece of fuel goes in.

For a large fire, place tinder at the centre of a clear 3 × 3 area, choose **Leaning bonfire** and Ctrl-right-click with twelve pieces of firewood. A plain right-click adds one at a time. Use the same kind of fuel for the entire build. Hold right-click on the bed or its ends with a lit torch for about three seconds. A firestarter may take several attempts.

For a quick meal, add four sticks directly to freshly placed tinder. Light it, Shift-right-click with raw meat, then right-click empty-handed to open the fire and take cooked meat on the right.

Press **H** and search for **Better Bonfires** in Guides. Shift + H on tinder, any bed or a stone-ring firepit opens the same illustrated guide.

For batch roasting, Shift-right-click with one piece of food or Ctrl-right-click to add a stack to a roasting spot or spit. You can also drag the stack into the left slot in the cooking window. Each station uses the food's own stack limit, which is 64 for vanilla raw redmeat. Pieces roast one at a time and stack on the right. Add more or take cooked pieces without interrupting the current piece. A full output pauses cooking until you make room.

On the long hearth, build the rack with 10 sticks. The spit on the right shows both raw meat and cooked pieces waiting to be collected. The spit displays up to five cuts of vanilla redmeat, or fewer for complex modded models. Larger loads show the raw and cooked proportions. When the first of 20 pieces cooks, the spit shows four raw cuts and one cooked cut. Check the window for exact counts.

Manual placement in the fuel and input slots follows the vanilla firepit. Inert items stay intact and food without a roasting recipe can be taken back. Pots still need a free hook. The spit does not hold vessels. Pots, crucibles and modded vessels with `cookingContainerSlots` use their own ingredient limits. Wild daisies, resin and charcoal powder can also burn. Drag them directly into an ingredient slot for recipes.

Right-click to open the window even while holding fuel, food or a regular tool. Aim at the bed to see current shortcuts. The top row shows the hearth and its temperature. The flame beside the fuel slot shows the fraction of the whole pile remaining. Soft-edged slot outlines follow the loaded item models at their inventory viewing angles. Place a pot or crucible on the left to light up the four material slots in its row. Each arrow shows progress and the temperature of its station. Pots and crucibles show the coolest ingredient. When only a finished result remains, the arrow shows its temperature. Hover over a row to see its recipe and yield, or a warning for unmatched ingredients or a full output. Right-click the same hearth empty-handed again to close. Larger stacks heat more slowly. Extra Info 2.2.1 can show cooking progress for the targeted station and fuel timers based on the current burn rate. Cooking estimates exclude warm-up time.

| Design | Footprint | Fuel | Rack sticks | Stations |
|---|---|---:|---:|---|
| Trail twig fire | 1 × 1 | 4 | — | 1 roasting |
| Charcoal grill | 1 × 1 | 4 | — | 1 roasting |
| Tripod fire | 1 × 1 | 4 | 6 | 1 pot |
| Twin-pot hearth | 3 × 1 | 6 | 7 | 2 pots |
| Long hearth and spit | 3 × 1 | 8 | 10 | 2 pots and a spit |
| Peat cookfire | 3 × 3 | 12 | 14 | 4 pots |
| Leaning bonfire | 3 × 3 | 12 | — | 4 roasting |

The first piece of fuel fixes the bed to your facing. A long bed runs east–west when facing north or south, and north–south when facing east or west. If an obstacle blocks one direction, approach from another side and try again. The tinder remembers your choice. Support the entire footprint. Breaking an unfinished bed returns tinder and fuel. Dismantling a completed fire returns the remaining contents.

When you skip the grid or choose the tinder icon, sticks select the twig fire, firewood the tripod, charcoal the grill and peat bricks the peat cookfire. Construction fuel goes straight into the reserve. After construction, Shift-right-click to add one unit or Ctrl-right-click to fill the reserve. Shift-right-click empty-handed to retrieve the reserve. Click the occupied fuel slot with another fuel to swap stacks, or Ctrl-right-click the bed with the new fuel. The slot accepts a full stack up to the item’s own limit. An idle hearth near peak temperature consumes fuel at a quarter of the usual rate. Add fuel within two in-game hours to relight the embers. Stay close for warmth. Stepping into flames can burn you. The last fuel burned determines which of the four ash beds remains.

The fuel slot reads burn time and temperature from the item. Logs, boards, dry grass, lignite, bituminous coal, anthracite, coke and compatible modded fuels all work. Custom beds also accept powdered charcoal, flax fibres, twine, rope, cloth, linen pulp, beeswax and candles without native fuel values. Powdered charcoal defaults to 1100 °C for 24 seconds and forms a shallow bed. Existing fuel values take priority. Construction requires a fuel whose stack limit covers the build cost. Smaller stacks can fuel a finished bed. Coal glows hotter as the fire warms up. Wood and peat char unevenly.

**Reading the pile**  The entire bed changes with temperature and the fraction of fuel left. Watch the pile curl, brown and char, then settle into glowing embers and ash. The ends of dry grass bundles curl and shrink. Stalks turn brown and black, then glow through the char before collapsing into ash. All cooking positions and both materials in a mixed pile share the same stage.

The inventory still spends fuel in order. Aim at the bed for exact counts. “Peat brick × 1 → Dry grass × 9” means the brick is used first, then the grass. The flame gauge tracks the fraction left by unit count and adjusts when you add more.

**Watching the flames**  The fire uses the vanilla firepit’s small square particles. They rise in clusters from gaps in the pile and around pots and crucibles. Dry grass flares quickly, firewood burns high, and peat and charcoal burn low. The squares shrink and thin out as the fuel runs out. Flames, smoke and sparks use the game’s particle system, wind, local shelter and particle settings.

Grass, reeds, leaves, boards and other fuels use the original game or mod models, arranged by shape. Large piles change in steps to reduce chunk rebuilds. Complex meshes share a copy limit. Missing or oversized models use a simplified shape with the original texture when available.

## Fire-setting

1. Build a standard firepit, stone ring or custom bed beside a rock face or under a ledge. The first block overhead gets the most heat. One air gap still allows some heat through. The outer ring of blocks can heat at fire level and one block higher. Supports below the fire stay cool.
2. Aim at the fire to see if any surface is ready. Aim at **the rock itself** to see its temperature from 100 °C and up. Once that surface is ready, aim a bucket at it and press **Ctrl + right-click**. About five litres of cold water works well. A full bucket can flood the fire. Alternatively, hold right-click with a filled watering can on the same hot rock for about **1.5 seconds**. The game measures flow in seconds. The cooling effect of this stream is estimated as five litres of room-temperature water. Watering the centre or ends of the bed extinguishes it.
3. The rock may stay intact, crack or break. A complete thermal break uses the rock’s drop table in both survival and creative modes, typically producing two or three matching stones. Sustained heating, a greater temperature difference and existing cracks favour breakage. Reheat before trying again. Dry heat alone leaves blocks intact. Ores, worked stone, halite, reinforced blocks and areas without build permission are excluded.

| Example rock | Damage starts | Intact rock can break |
|---|---:|---:|
| Shale, slate | 220 °C | 510 °C |
| Limestone, marble | 300 °C | 650 °C |
| Sandstone, chert | 350 °C | 590 °C |
| Granite | 400 °C | 740 °C |
| Basalt, andesite | 460 °C | 930 °C |

These are in-game surface temperatures. Radiant heating scales with the fourth power of absolute temperature, adjusted for direction, distance and heat capacity. The granite model draws on [cyclic heating and water cooling](https://doi.org/10.1371/journal.pone.0312460) and [granite splitting tests](https://doi.org/10.1371/journal.pone.0294258), including the quartz transition near 573 °C. Thresholds and probabilities are gameplay estimates. Heating takes time even after the fire reaches temperature. Rock cools after the fire goes out. Restarting the world clears temporary heat. Cracked blocks persist.

## Cook in two pots

Choose Twin-pot hearth on the middle block of a three-block strip. Add six firewood. With all stations empty, Ctrl-Shift-right-click with seven sticks to build the rack. You can add the sticks in batches. Shift-right-click adds sticks as fuel.

Right-click with an empty fired pot. Repeat with a second pot. Aiming at an occupied position automatically finds the next free pot position. Right-click empty-handed to see all stations. Put one raw red meat into each of two separate ingredient slots in each row. Light the fire. A lid begins to rattle when the coolest ingredient passes 50 °C. The lid comes off when the meal is done. Take each finished pot from the result on the right. Clear its ingredients before lifting an uncooked pot.

**Serving and reheating**. Right-click a finished pot with a bowl or crock to serve it. A stack supplies one bowl at a time. The empty pot remains after the last serving. Put a cooked pot back on a free hook to reheat it.

**Optional [Cook UI](https://github.com/EngHell/vs_cook_ui/blob/main/EXTENDING.md)**. Add at least one ingredient to see recipes and missing ingredients. The panel follows the pot you aimed at when opening. Hover over another pot, its ingredients or its output for about 0.2 seconds to change rows. Empty pots skip the recipe search. Registration was tested with version 0.0.9.

Each pot has four ingredient slots holding up to six items or six litres each. Left-click a slot with a bucket to add water and right-click to retrieve it. Drag resin and powdered charcoal into ingredient slots for pitch. Any empty station can roast food directly. Place a fired crucible on a free bed and add nuggets to its row. Spits cannot hold crucibles. Tinder on a full firewood pile still starts a charcoal pit.

## Stones and warmth

- **Optional edging**. Right-click a completed bed with loose stones of the same type. Ctrl-right-click adds several. The Stones slot lets you recover them. Fuel lasts up to **20% longer** with a full ring. Each stone contributes proportionally. Removing stones immediately reduces the benefit for the remaining fuel.
- **Stone-ring firepit**. Choose this design on the tinder and add four firewood one at a time. Once the vanilla firepit is complete and unlit, Shift-right-click with twelve matching loose stones. The same upgrade works on an existing vanilla firepit. It retains inventory, temperature and native cooking. Each new fuel charge lasts 30% longer. Breaking the upgraded pit returns the twelve stones you used. The stone-ring model is used with permission from KitamuraEri (喜多村樱璃Eri).

Both types of full ring increase **furnace and ordinary item heating rates by 25%**. **Crucibles heat 50% faster** in total. Removable edging scales with the number of stones and responds immediately to removal. Fuel temperature limits, cooling rates and recipe timers stay the same. Hover over the stone slot to see the current bonuses.

Twin and long hearths provide **15%** more radiant heat, the peat cookfire **30%** and the leaning bonfire **50%**. Each bed contributes once, even across nine blocks. These warmth bonuses affect nearby players only.

## SLSS firepit ash

With SLSS installed, each unit of fuel that burns out produces one `vsslssmod:ash` in a take-only slot. Collect it before the stack reaches 64. More pots do not yield more ash. Quenching a partly burned piece produces none. Stone-ring firepits use the existing SLSS slot. Without SLSS, the ash beds remain visible and no extra item is produced.

Use the ash as fertilizer or make lye. In SLSS 1.0.42, seal three ash with five litres of water in a barrel for 24 in-game hours.

## Development

Use .NET 10 and PowerShell 7. Both scripts accept `-VsGamePath`. The default game directory is `../vs_client_linux-x64_1.22.7/vintagestory`.

```powershell
./build.ps1 -RunTests
./scripts/Smoke-Server.ps1 -Integration
./scripts/Smoke-Server.ps1 -Integration -VsGamePath D:/Vintagestory
```

Refresh workshop assets and footprint data with `py -3.12 scripts/Import-Models.py "../bbmodel/Better Bonfires/output"`. The two authorized stone-ring shapes are separate. Tests use the game's tessellator, native Cairo layouts at four scales on Windows and isolated loopback servers with simulated interactions. A rapid open/close test runs the game’s dialog controls at 1.125× with a mock texture API. Pass the local Herbal Infusions 1.48.2 ZIP with `-HerbalInfusionsPath` to test brewing tea. Use `-RealSmokePath` and `-SlssPath` to test with local Real Smoke 2.0.0 and SLSS 1.0.42 packages. The in-game guide follows the player's bindings. This file uses default controls. Set `BETTERBONFIRES_TEST_EXTRAINFO` to the full path of a local Extra Info 2.2.1 ZIP to test its settings and formatter in the test process. On Windows, set `COOKUI_DLL` to your local `CookUi.dll` to test optional registration. Full modpack and graphical client checks remain outstanding. No legacy Seraph firepit migration is included.
