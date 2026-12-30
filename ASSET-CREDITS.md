# Better Bonfires · 模型与资源来源

模组作者为 HansJack。原版素材来自 Anego Studios 的 Vintage Story 1.22.7。模组引用安装目录内的原版资源，成品包不附带游戏纹理 PNG、音频、游戏程序集或测试插件。

## 围石篝火 / Stone-ring firepit

- 围石篝火模型版权归 KitamuraEri（喜多村樱璃Eri）所有。作者已授权 Better Bonfires 使用该模型。保留所有权利，授权范围仅限本项目。
- Model copyright © KitamuraEri (喜多村樱璃Eri). All rights reserved. Used with permission in Better Bonfires. This permission grants no further redistribution or reuse rights.
- `assets/betterbonfires/shapes/block/stonefirepit.json` 和 `stonefirepit-ring.json` 取自 Seraph Living Survival Simulation 提交 `94d974b`，保留原文件与逐面 UV。两者的围石 PNG 尺寸为 32 × 32 像素，逻辑 UV 为 32 × 32，使用游戏自带的花岗岩圆石纹理。
- 围石升级、燃料时长和拆除返还机制经授权改编自 HansJack 的 Seraph Living Survival Simulation（`NativeStoneFirepit.cs`）。Copyright © 2026 HansJack. All rights reserved.
- Native firepit geometry, materials and settings remain the property of Anego Studios.

## 模型

11 份原生 shape 来自 Better Bonfires 营火工坊。8 个基础造型中已含「余灰与残炭」，另外三个文件是厚积木灰、风扫薄灰和焦柴残床。工坊通过 Blockbench 的 Vintage Story 插件导出模型。导入脚本直接复制 shape，并从 `assembly.json` 读取炉位、燃料中心、支架数量和尺寸。

- 工坊输出目录为 `../bbmodel/Better Bonfires/output`，其中 `materials.json` 记录原版资源路径和尺寸，`vanilla_sources.json` 记录部件及逐面 UV 来源，`validation_report.json` 记录原有的编辑器往返检查。
- 11 份模型共引用 27 张 `game:` 纹理。PNG 实际尺寸均为 32 × 32 像素，逻辑 UV 尺寸均为 16 × 16。原生 shape 保留原有逐面 UV、旋转与发光设定。
- 搭建时使用原版引火草和逐层堆柴模型 `block/wood/firepit/construct1-normal` 至 `construct4-normal`，以及实际放入的木棍、木炭和泥炭砖。建成后，游戏根据实际炉位中的原版物品加载陶锅和食物。

## 原版来源

下表中的 shape 路径相对于 `assets/survival/shapes`。纹理路径见[方块定义](assets/betterbonfires/blocktypes/bonfire.json)中的 `textures`。

| 部件 | 原版路径 |
|---|---|
| 围石、垫石 | `block/wood/firepit/stone-ring`、`block/stone/loosestones/free2`、`free3` |
| 叉枝、横杆 | `block/wood/firepit/lit-spit` |
| 枝条、劈柴 | `item/stick`、`block/wood/loosestick/free1`、`item/firewood`、`block/wood/firepit/lit-normal` |
| 木炭、泥炭 | `item/ore/ungraded/charcoal`、`block/peatbrick` |
| 陶锅与盖 | `block/clay/pot-opened-empty`、`block/clay/pot-part-lid` |
| 红肉 | `item/food/meat/red` |
| 灰烬与余火 | `block/wood/firepit/lit-normal`、`extinct-normal`、`cold-wide`，灰粒绑定 `game:block/clay/oven/ashes` |
| 烧痕、焦柴、碎炭 | `block/clutter/firepit/extinct-normal`、`extinct-wide` |

燃烧声引用 `game:sounds/environment/fireplace.ogg`，沸腾声引用 `game:sounds/effect/cooking.ogg`，石块交互声引用 `game:block/loosestone*`。火焰、火星与烟雾均采用游戏当前加载的火堆粒子定义。

## Asset credits

Vintage Story and its vanilla assets are by Anego Studios. The eleven workshop exports retain the original face UVs. They reference 27 vanilla textures with a physical size of 32 × 32 pixels and a logical UV size of 16 × 16. The mod loads game textures and sounds from the player's installation. The tinder and construction stages use the vanilla firepit shapes.
