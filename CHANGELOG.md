# 更新日志 / Changelog

## 1.0.2 — 2026-12-31

**中文**

- 荒径枝火、炭床直烤和斜搭大火堆支持直接放锅。有锅架的炉床仍需先搭架。
- 每个炉位独立使用原版火堆的配方和加热接口。快捷投料会优先将树脂、碳粉、蜂蜡等配方原料放入陶锅，干草可用于整组换料。
- 支持 Rustic Cookery 烤盘和夹钳交互、Herbal Infusions 茶壶配方提示、Candela 熔蜡锅搬运、SLSS 容器烧水和 Stick Roast 烤肉棒。

**English**

- Pots can sit directly on twig fires, charcoal grills and leaning bonfires. Build the rack first on designs with hanging pots.
- Each station uses the native firepit recipe and heating interfaces. Quick transfers prioritize pot ingredients such as resin, charcoal powder and beeswax. Dry grass works for bulk fuel swaps.
- Added support for Rustic Cookery dishes and tongs, Herbal Infusions teapot previews, carrying Candela wax pots, SLSS water heating and Stick Roast roasting sticks.

## 1.0.1 — 2026-12-31

**中文**
- 新增火烧采石。原版火堆、围石篝火和自定义炉床会加热上方和侧面的裸露岩石。瞄准岩面可查看温度和泼水时机。用水桶或洒水壶浇水后，岩石可能开裂或破碎，完全破碎时按原有规则掉落石块。
- 岩种、受热时间、温差和水量会影响碎裂概率。火烧采石遵循领地权限和方块加固限制，不影响炉底支撑石、矿石、加工石材和岩盐。
- 围石加满后，炉床和普通物品的升温速度提高 25%，坩埚提高 50%。可拆围石按数量生效，燃料最高温度和配方计时不变。
- 自定义炉床按原版和模组燃料自身的温度与时长燃烧，额外支持碳粉、亚麻纤维、绳索、布料和蜂蜡等材料。
- 燃料格按物品的堆叠上限收料。可直接在格内换料，或手持另一种燃料按 Ctrl + 右键整组交换。当前燃料会先烧完一份，瞄准炉床可查看两种燃料的数量。
- 手持燃料、生肉或普通工具时也能右键打开篝火窗口。瞄准篝火可查看快捷键提示。Shift + 右键放一件，Ctrl + 右键批量放入，手持木棍按 Ctrl + Shift + 右键搭架。
- 放入和替换物品时沿用原版篝火规则，成品格只能取出物品。模组容器可按自身设置启用配料格。自定义炉床支持用碗或陶罐盛饭、重新加热锅中饭菜、用水桶转移液体、熬胶和坩埚冶炼。
- 篝火窗口用原版样式的火焰显示整堆燃料余量，进度箭头内显示各炉位温度。空物品格显示物品轮廓，悬停可查看配方、产量、缺料或围石加成。
- 兼容 [Cook UI](https://github.com/EngHell/vs_cook_ui/blob/main/EXTENDING.md)。多锅烹饪时，将鼠标移到有食材的炉位上，配方面板会切换到对应的锅。
- 燃料按数量和外形堆叠，整堆一起受热卷曲、焦褐、炭化、烧红，最后塌落成灰。方形火焰粒子的大小和疏密随燃料、堆高和燃烧阶段变化，飘动方向受风和遮挡影响。
- 长灶烤串同时显示生肉和未取走的熟肉。原版红肉最多显示 5 块，超出时按生熟比例展示。搭架后，木桶和手提木桶放在横杆上，高度不随燃料减少而变化。
- 修复部分篝火读档后无法打开的问题。旧存档若已丢失炉床方块实体，可空手右键重建冷却的空炉床，已丢失的物品无法恢复。
- 降低反复开关篝火窗口时的资源占用，减少复杂燃料堆的重绘。灰片和灰床在贴图缺失时使用备用材质。
- 发布包随附英文 [LICENSE](LICENSE)，声明原创内容保留所有权利（ARR）并注明第三方资源归属。

**English**
- Added fire-setting. Vanilla firepits, stone-ring firepits and custom hearths heat exposed rock above and beside the fire. Aim at a rock face to check its temperature and see when to quench it. Water from a bucket or watering can may crack or break the rock. Only a full break yields the rock’s usual drops.
- Rock type, heating time, temperature difference and water volume affect the chance of fracture. Fire-setting respects land claims and reinforcement. It leaves supporting rock below the fire, ores, worked stone and halite intact.
- A full stone ring increases heating rates by 25% for hearths and ordinary items and 50% for crucibles. Removable edging scales with the number of stones. Fuel temperature limits and recipe timers are unchanged.
- Custom hearths use the burn temperatures and durations of vanilla and modded fuels. They also accept powdered charcoal, flax fibres, rope, cloth and beeswax.
- The fuel slot accepts the item’s normal stack size. Swap stacks directly in the slot or Ctrl + right-click with a different fuel. The current unit finishes burning first. Aim at the hearth to see both fuel counts.
- Right-click to open the hearth while holding fuel, raw meat or ordinary tools. Aim at it to see shortcuts. Shift + right-click adds one item, Ctrl + right-click adds a stack and Ctrl + Shift + right-click with sticks builds the rack.
- Placement and swaps follow vanilla firepit rules. Output slots are take-only. Modded vessels can enable their own ingredient slots. Custom hearths now support serving meals with bowls or crocks, reheating meals in pots, transferring liquids with buckets, making pitch and smelting metal in crucibles.
- A vanilla-style flame shows how much fuel remains in the pile. Each progress arrow shows its station’s temperature. Item silhouettes mark empty slots. Hover for recipes, yields, missing ingredients or stone ring bonuses.
- Added optional [Cook UI](https://github.com/EngHell/vs_cook_ui/blob/main/EXTENDING.md) support. When cooking with several pots, hover over a row with ingredients to switch the recipe panel to that pot.
- Fuel piles reflect item shapes and quantities. The whole pile curls, browns, chars, glows and collapses into ash together. Square flame particles vary in size and density with fuel type, pile height and burn stage. Wind and shelter affect their drift.
- The long hearth spit shows raw and cooked meat together. It displays up to 5 cuts of vanilla red meat, showing the raw-to-cooked ratio for larger stacks. Barrels and wooden buckets stay level on the rack as the fuel burns down.
- Fixed an issue that prevented some hearths from opening after loading a save. If an older save has lost the block entity, right-click empty-handed to rebuild a cold, empty hearth. This cannot recover lost items.
- Reduced resource use when reopening the cooking window and cut down on redraws of complex fuel piles. Ash flakes and beds use fallback textures when their usual textures are missing.
- The release includes an English [LICENSE](LICENSE) reserving all rights to original work (ARR) and crediting third-party assets.
