# Better Bonfires

**1.0.0** · HansJack · `betterbonfires` · Vintage Story 1.22.7 / 1.22.8

[中文](README.md) · [Asset credits](ASSET-CREDITS.md) · [Changelog](CHANGELOG.md)

Place [betterbonfires-1.0.0.zip](artifacts/betterbonfires-1.0.0.zip) in your game data directory's `Mods` folder. Install the same file on the server and every client. The mod requires the base game and Survival. Seraph is optional.

## Build a fire

Shift-right-click dry, level, solid ground with one dry grass. Right-click the tinder empty-handed to open the same style of icon grid as the F-key tool modes. Hover for a name and cost, then click the desired fire. Press Esc to cancel. You can change your mind until the first piece of fuel goes in.

For a large fire, place tinder at the centre of a clear 3 × 3 area, choose **Leaning bonfire** and Ctrl-right-click with twelve pieces of firewood. A plain right-click adds one at a time. Use the same kind of fuel for the entire build. Hold right-click on the bed or its ends with a lit torch for about three seconds. A firestarter may take several attempts.

For a quick meal, add four sticks directly to freshly placed tinder. Light it, add raw meat with a right-click, then right-click empty-handed to open the fire and take cooked meat on the right.

Press **H** and search for **Better Bonfires** in Guides. Shift + H on tinder, any bed or a stone-ring firepit opens the same illustrated guide.

For batch roasting, right-click with one piece of food or Ctrl-right-click to add a stack to a roasting spot or spit. You can also drag the stack into the left slot in the cooking window. Each station uses the food's own stack limit, which is 64 for vanilla raw redmeat. Pieces roast one at a time and stack on the right. Add more or take cooked pieces without interrupting the current piece. A full output pauses cooking until you make room.

The cooking window opens on the right by default. The fire icon, temperature and colour indicate the state of the fire. Right-click the same hearth empty-handed again to close. Each row shows food temperature during warm-up and progress while cooking. Larger stacks heat more slowly. Green means the batch is done. Extra Info 2.2.1 can show cooking progress for the targeted station and fuel timers based on the current burn rate. Cooking estimates exclude warm-up time.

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

When you skip the grid or choose the tinder icon, sticks select the twig fire, firewood the tripod, charcoal the grill and peat bricks the peat cookfire. Construction fuel goes straight into the reserve. Right-click to add one piece or Ctrl-right-click to fill it. Empty the reserve to switch fuels. An idle hearth near peak temperature consumes fuel at a quarter of the usual rate. Add fuel within two in-game hours to relight the embers. Stay close for warmth. Stepping into flames can burn you. The last fuel burned determines which of the four ash beds remains.

## Cook in two pots

Choose Twin-pot hearth on the middle block of a three-block strip. Add six firewood. With all stations empty, Shift-right-click with seven sticks to build the rack. You can add the sticks in batches. A plain right-click adds fuel.

Right-click with an empty fired pot. Repeat with a second pot. Aiming at an occupied position automatically finds the next free pot position. Right-click empty-handed to see all stations. Put one raw red meat into each of two separate ingredient slots in each row. Light the fire. A lid begins to rattle when the coolest ingredient passes 50 °C. The lid comes off when the meal is done. Take each finished pot from the result on the right. Clear its ingredients before lifting an uncooked pot.

Each pot holds up to six items per ingredient slot across four slots. Any empty station can roast food directly. Choose **Vanilla firepit** for the original interface, liquids or crucibles. Tinder on a full firewood pile still starts a charcoal pit.

## Stones and warmth

- **Optional edging**. Right-click a completed bed with loose stones of the same type. Ctrl-right-click adds several. The Stones slot lets you recover them. Fuel lasts up to **20% longer** with a full ring. Each stone contributes proportionally. Removing stones immediately reduces the benefit for the remaining fuel.
- **Stone-ring firepit**. Choose this design on the tinder and add four firewood one at a time. Once the vanilla firepit is complete and unlit, Shift-right-click with twelve matching loose stones. The same upgrade works on an existing vanilla firepit. It retains inventory, temperature and native cooking. Each new fuel charge lasts 30% longer. Breaking the upgraded pit returns the twelve stones you used. The stone-ring model is used with permission from KitamuraEri (喜多村樱璃Eri).

Twin and long hearths provide **15%** more radiant heat, the peat cookfire **30%** and the leaning bonfire **50%**. Each bed contributes once, even across nine blocks. Adding stones to a large bed still saves fuel. Furnace temperature, cooking speed and contact damage stay the same. The cooking window shows the current bonuses.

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

Refresh workshop assets and footprint data with `py -3.12 scripts/Import-Models.py "../bbmodel/Better Bonfires/output"`. The two authorized stone-ring shapes are separate. Tests use the game's tessellator, native Cairo layouts on Windows and isolated loopback servers with simulated interactions. Use `-RealSmokePath` and `-SlssPath` to test with local Real Smoke 2.0.0 and SLSS 1.0.42 packages. The in-game guide follows the player's bindings. This file uses default controls. Set `BETTERBONFIRES_TEST_EXTRAINFO` to the full path of a local Extra Info 2.2.1 ZIP to test its settings and formatter in the test process. Full modpack and graphical client checks remain outstanding. No legacy Seraph firepit migration is included.
