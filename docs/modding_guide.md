# 《瑞士卷的像素地牢》Mod 开发指南

本指南面向《瑞士卷的像素地牢（Helvetic Roll's Pixel Dungeon）》的 Mod 作者，完整说明纯数据驱动 JSON、高清贴图缩放、`Facility` 不可移动立体设施、多语言与 BBCode 富文本，以及基于 **Jint** 的安全 JavaScript 脚本扩展方式。

工作区内有两个可独立安装的示例。把对应文件夹复制到主菜单「模组管理」页面底部显示的目录，确保每个文件夹的第一层有 `mod.json`。重新进入管理页，启用后选择「保存并应用」。

- [例子装备包](../examples/mods/example_equipment/) 的 `items/` 用 `copy_from` 继承基础装备。启用后新建战士，背包里会有例子剑、例子枪和例子法杖。旧存档不会补发。示例的 `heroes/warrior.json` 会整体替换初始背包数组，多个包修改该数组时，以最后加载的包为准。
- [房间示例](../examples/mods/example_rooms/) 演示普通房、上锁特殊房与纯 JSON 隐藏房。详见[房间定义与 JS 画笔](room_modding.md)。

---

## 1. Mod 目录与跨平台导入路径（桌面 + 安卓）

游戏启动时会自动创建并扫描 `user://mods/<mod_id>/` 目录下的外部 Mod，无需重新编译游戏本体。

- **桌面端（Windows）**：`%APPDATA%\Godot\app_userdata\瑞士卷的像素地牢\mods\<mod_id>\`
- **安卓端（免 Root）**：游戏内部通过应用专属外部存储目录（`getExternalFilesDir(null)/mods`，通常为 `/storage/emulated/0/Android/data/<包名>/files/mods/<mod_id>/`）扫描外部 Mod，Mod 内声明的 `user://mods/...` 贴图、图标与音频路径会在运行时自动映射到该外部目录，玩家无需 Root 权限即可直接用系统文件管理器放入 Mod 文件夹。

一个典型的 Mod 目录结构：
```text
user://mods/my_awesome_mod/
├── mod.json                # 必需，Mod 元数据与依赖清单
├── stats/*.json            # 可选，自定义属性定义
├── regions/*.json          # 可选，大区配置
├── rooms/*.json            # 可选，房间抽取条件、静态布局和脚本画笔
├── heroes/*.json           # 可选，英雄定义
├── mobs/*.json             # 可选，怪物定义
├── items/*.json            # 可选，武器/护甲/药水/卷轴/食物/投掷物
├── facilities/*.json       # 可选，不可移动立体设施定义
├── buffs/*.json            # 可选，状态效果定义
├── loot_tables/*.json      # 可选，掉落表
├── swing_components/*.json    # 可选，摆动曲线与投影角度
├── sprite_effects/*.json      # 可选，物品特效组件组合
├── enchantment_effects/*.json # 可选，附魔默认及专属特效组件组合
├── sprites/*.json             # 可选，图集切片与分辨率无关缩放配置
├── music/*.json               # 可选，背景音乐与轮播组定义（.ogg/.mp3/.wav）
├── sounds/*.json              # 可选，音效定义（变体池/音高/冷却/并发上限）
├── ui_icons/*.json            # 可选，独立 UI 图标或图集中的矩形区域
├── richtext/*.json         # 可选，富文本样式、命名颜色与自定义表情定义（见 richtext_guide.md）
├── i18n/                   # 可选，zh_CN.json / en_US.json 等
├── assets/                 # 可选，Mod 自带高清 PNG 贴图
└── scripts/*.js            # 可选，Jint JavaScript 扩展脚本
```

---

## 2. `mod.json` 清单与合并策略

```json
{
  "id": "swiss_roll_sample",
  "name": "瑞士卷示例扩展包",
  "version": "1.0.0",
  "author": "HelveticRoll",
  "description": "示例 Mod",
  "load_order": 10,
  "dependencies": [],
  "scripts": ["scripts/swiss_roll.js"],
  "enabled": true
}
```

- **命名规范**：所有实体的 `id` 必须使用 `命名空间:本地名`（例如 `swiss_roll_sample:cream_slime`），按序数区分大小写。
- **合并模式（`merge_mode`）**：
  - 省略或 `"replace"`：若 ID 已存在，整体替换原实体；
  - `"patch"`：对已有实体做 **JSON 字段级深度合并**，仅覆盖声明的字段，未写字段保留原值（适合微调原版怪物血量或武器数值）。
- **加载顺序**：基础包固定最先加载。每轮从依赖已满足的启用项中选择列表位置最靠前的一项。未配置的包排在已配置项后，默认使用清单的 `enabled`，按 `load_order` 升序排列，同值按 ID 排列。
- **保存与恢复**：玩家设置保存在 `user://mod-settings.json`，按模组 ID 匹配，不改动清单。返回会放弃未保存的更改。损坏的清单会被跳过并在管理页报告。缺失依赖、循环依赖或数据解析失败时，应用操作会保留原配置。如果启动时加载失败，游戏会暂时只加载基础包，可进入管理页调整后重新保存。

---

### 2.1 定义继承

同一类 Def 可用 `"copy_from": "命名空间:父项ID"` 继承，支持跨包、多级继承和前向引用。加载器先完成同 ID 的替换和补丁，再展开继承。子项必须声明自己的 `id`，嵌套对象按字段合并，数组、标量和显式 `null` 整体覆盖，最终结果仍须符合 Def 类型。父项缺失或循环引用会导致加载失败。

仅供复用的父项可标记 `"abstract": true`，它不会注册为游戏实体，该标记也不会传给子项。例如四个标准袋子从 `base:standard_bag` 继承容量和通用动作，各自覆盖 `bag.tab_order` 和收纳规则。

物品默认先显示放下、扔出，再显示专属动作。`can_throw: false` 单独移除扔出，`can_drop: false` 同时移除两者。整袋操作会检查袋内成员的对应限制。`default_action` 仍单独决定默认动作和快捷栏用途。

## 3. 数据模块与高清贴图缩放

### 3.1 高清贴图与分辨率无关缩放（`sprites/*.json`）
固定 UI 的四张布局图集由 [BuiltInSprites.cs](../src/Core/Data/Constants/BuiltInSprites.cs) 创建。玩法图集由 [data/base/sprites](../data/base/sprites/) 与 Mod 的同名目录注册。两者共用 `GameDatabase.Sprites`，支持 `copy_from` 继承和 `merge_mode: patch` 局部修改。图集 ID、列数、工厂方法见 [UI、精灵与音乐审阅指南](ui_resources_review.md)。

在 `SpriteSheetDef` 中配置双模式缩放字段，允许 `16×16`、`32×32`、`64×64`、`64×128` 任意分辨率贴图等比锚定到标准地牢格内：
- `pixels_per_tile`（默认 `16.0`）：源图多少像素对应 1 个逻辑格（`64×64` 贴图设为 `64` 即精确占 `1×1` 格，不会在地图上显得大一圈）；
- `scale`（默认 `[1.0, 1.0]`）：视觉额外缩放倍率；
- `target_size_tiles`（可选 `[w, h]`）：强行指定最终占用的逻辑格数；
- `pivot`（默认 `[0.5, 1.0]`）：排序锚点（默认底边居中），配合 Y-Sort 层自然前后遮挡；
- `offset_tiles`（默认 `[0.0, 0.0]`）：微调偏移。

> 若需要把类似原版大区图集转为本项目的 `256×144`（9×16）紧凑 `terrain_tiles.png` 与 `16×32` `facilities/*.png`，可使用工具脚本 `uv run --python 3.14 tools/asset_converter/convert_assets.py --region <name> ...`。

#### 所有图集的二维命名帧

`base:items_sheet` 每行 32 格。帧名和物品的 `icon_key` 都使用完整的 `命名空间:本地名`。坐标 `[x, y]` 从左上角 `[0, 0]` 开始，向右增加 x，向下增加 y，单位为格。例如 `"base:dagger": [4, 6]` 位于第 5 列、第 7 行。

Mod 可以在 `sprites/*.json` 中为已有格子添加自己的帧名，物品通过 `"sprite_sheet_id": "base:items_sheet"` 和 `"icon_key": "demo:knife"` 引用。

```json
{
  "id": "base:items_sheet",
  "merge_mode": "patch",
  "frames": { "demo:knife": [4, 6] }
}
```

所有包含 `frames` 命名帧表的图集都必须声明或继承 `frame_columns`。列数取贴图宽度除以单帧宽度的整数部分，右侧留白不足一格时舍去。单格图集也要写 `"frame_columns": 1`，帧坐标为 `[0, 0]`。加载器在合并补丁与继承后将坐标转换为 `y * frame_columns + x`。旧的短帧名和单个整数坐标不再接受。

- 角色预览优先取 `base:idle`。动画名称仍为 `idle`，`animations.idle.frames` 保留整数播放序列。缺少待机命名帧时使用待机动画首帧。
- 设施的 `default_frame` 和 `states.*.frame` 使用完整帧 ID，例如 `base:open`。状态名仍为 `open`。
- 物品的 `corner_icon_key` 指定角标帧，例如 `base:potion_healing`。`corner_sprite_sheet_id` 默认为 `base:item_icons_sheet`。
- `base:items_sheet` 的 `appearance_pools` 按 `potion`、`scroll`、`ring` 列出可随机分配的命名帧。每种普通药水或卷轴需要一个独立外观，译名键为 `appearance.<完整帧名>`。物品的 `icon_key` 保留给图鉴等固定预览。
- 合剂或秘卷设置 `identifiable: true`，用 `identification_base_id` 引用普通款。两者共用鉴定进度，特殊款使用普通款外观帧名加 `_exotic` 的帧及译名。英雄的 `starting_known_items` 指定新局已知的物品 ID，不会向背包发放物品。
- Buff 的 `icon_key` 指定图标帧，例如 `base:healing`。默认使用 `base:buff_icons` 和 `base:small_buff_icons`，设置 `sprite_sheet_id` 可让大小图标都使用自定义图集。
- 地形按完整帧 ID 取图，例如 `base:floor`、`base:water_mask_3`。富文本可用 `[sprite sheet:base:sewers_terrain/base:floor]` 指定图集和帧。

#### 大区地形主题

| 层数 | 区域 | terrain_theme_id |
|---|---|---|
| 1–5 | `base:sewers` | `base:sewers_terrain` |
| 6–10 | `base:prison` | `base:prison_terrain` |
| 11–15 | `base:cave` | `base:caves_terrain` |
| 16–20 | `base:city` | `base:city_terrain` |
| 21–26 | `base:halls` | `base:halls_terrain` |

在 `sprites/ice.json` 中继承监狱布局，替换地形、流动水和关门图集。设施映射以设施状态的原始 `sprite_id` 为键，替换图集须保留对应帧名。

```json
[
  {
    "id": "demo:ice_door",
    "copy_from": "base:door_closed",
    "texture_path": "user://mods/demo/door.png"
  },
  {
    "id": "demo:ice_terrain",
    "copy_from": "base:prison_terrain",
    "texture_path": "user://mods/demo/tiles.png",
    "water_texture": "user://mods/demo/water.png",
    "facility_sprites": { "base:door_closed": "demo:ice_door" }
  }
]
```

在 `regions/prison.json` 中启用这个主题，其他门状态和设施继续使用监狱贴图。

```json
{ "id": "base:prison", "merge_mode": "patch", "terrain_theme_id": "demo:ice_terrain" }
```

区域的 `next_region_id` 指向下一区域，其 `min_depth` 应等于本区 `max_depth + 1`。末区省略该字段，从末层出口下楼即胜利。每个普通层都要有对应的 `extra.mob_counts`、`extra.item_counts` 和可用的怪物生成条目。

### 3.2 `Facility` 不可移动立体设施（`facilities/*.json`）
将雕像、门、高草、路障、展示台等抽象为 `FacilityDef`（支持多 `states` 切换通行性与遮挡视野，如开关门、踩平高草），与怪物、英雄共同进入 Godot `YSort` 层自动排序。

---

### 3.3 UI 图标（`ui_icons/*.json`）

图标使用区分大小写的完整 ID。内置图标保留 `base` 命名空间，按 [UiIcon 分类表](../src/Game/UI/PixelUiFactory.Icons.cs) 中的枚举名转为小写蛇形命名，例如 `BackpackLrg` 对应 `base:backpack_lrg`。不再使用 `base:ui_icons` 固定网格或短名。

在 `user://mods/demo/ui_icons/icons.json` 中注册自定义图标。省略 `region` 使用整张图片。指定时从左上角以像素计量，依次填写横坐标、纵坐标、宽度和高度。超出图片边界的区域不会显示。

```json
[
  { "id": "demo:star", "texture_path": "user://mods/demo/assets/star.png" },
  { "id": "demo:moon", "texture_path": "user://mods/demo/assets/icons.png", "region": [16, 0, 12, 14] }
]
```

| 使用位置 | 内置图标 | 自定义图标 |
|---|---|---|
| 更新日志（`icon_type` 为 `icon`）的 `icon_key` | `base:gold` | `demo:star` |
| 表情的 `sprite` | `ui:base:gold` | `ui:demo:star` |
| 富文本 | `[sprite ui:base:gold]` | `[sprite ui:demo:star]` |

### 3.4 不规则图标、徽章与附魔

单个图集含有不同大小的图标时，可按像素声明 `regions`。例如以下补丁为水波增加一个可独立引用的名字。与 `frames` 共用名称空间，不能重名。

```json
{
  "id": "base:effects",
  "merge_mode": "patch",
  "regions": { "demo:wave": [0, 0, 16, 16] }
}
```

在富文本中使用 `[sprite sheet:base:effects/demo:wave]`。徽章使用 `icon_key` 引用 `base:badges` 的命名帧，或通过 `sprite_sheet_id` 选择其他图集。附魔物品的颜色读取附魔定义的 `color_hex`，仅调整强化等级不会触发发光。

### 3.5 背景音乐与音效（`music/*.json` 与 `sounds/*.json`）

音频路径允许 `res://` 与 `user://mods/` 下的 `.ogg`、`.mp3`、`.wav` 文件，路径不能包含 `..`。

#### 背景音乐（`music/*.json`）
支持单曲 `path` 或多曲轮播 `tracks`，同时支持交叉淡入淡出与默认增益配置：

```json
[
  { "id": "demo:night", "path": "user://mods/demo/audio/night.ogg", "volume": 0.6, "fade_duration": 0.8 },
  {
    "id": "demo:forest_bgm",
    "tracks": [
      "user://mods/demo/audio/forest_1.ogg",
      "user://mods/demo/audio/forest_2.mp3"
    ],
    "volume": 0.55,
    "loop": true,
    "shuffle": true,
    "fade_duration": 0.6
  }
]
```

- `volume`：默认 `0.55`，有效范围 `(0, 2]`。
- `loop`（默认 `true`）、`shuffle`（默认 `true`，多曲随机时不连续重复同一首）、`fade_duration`（默认 `0.6` 秒，范围 `[0, 10]`）。
- 在 `regions/*.json` 中通过 `bgm_id`（普通层）或 `extra.boss_bgm_id`（Boss 层）引用；菜单共享主题曲组 `base:menu_theme`。重新加载数据包后会自动清缓存并重解析当前播放的曲目。

#### 音效定义（`sounds/*.json`）
在 `sounds/*.json` 中注册命名空间化音效（内置全部 67 个音效已在 `data/base/sounds/sounds.json` 中注册为 `base:*`）：

```json
{
  "id": "demo:crystal_hit",
  "clips": [
    "user://mods/demo/audio/crystal_1.wav",
    "user://mods/demo/audio/crystal_2.ogg"
  ],
  "volume": 0.9,
  "pitch_min": 0.92,
  "pitch_max": 1.08,
  "cooldown": 0.04,
  "max_instances": 3,
  "priority": 2
}
```

- 可填写单个 `path` 或多变体 `clips`（每次触发随机抽取）。
- `pitch_min` / `pitch_max` 须满足 `0.5 <= pitch_min <= pitch_max <= 2.0`（默认 `1.0`）。
- `cooldown`（默认 `0.04` 秒，范围 `[0, 10]`）用于同 ID 防叠音爆音；`max_instances`（默认 `3`，范围 `[1, 16]`）限制同 ID 最大并发数；`priority`（默认 `0`）决定满池时抢占顺序。

### 3.6 物品与附魔特效组件

在 `sprite_effects/items.json` 中仅按真实物品 ID 挂载组件。以下配置让已有物品 `demo:pendant` 在背包、装备格和信息窗中轻缓摆动。

```json
{ "id": "demo:pendant", "components": ["base:swing_3d_gentle"] }
```

附魔特效在 `enchantment_effects/*.json` 中配置：`base:default` 作为所有附魔的默认组件组合（参考[默认附魔特效配置](../data/base/enchantment_effects/default.json)），也可以按具体附魔 ID（如 `base:blazing`）单独覆写；将其 `components` 设为 `[]` 可关闭该附魔的特效。

可以直接引用[基础包摆动组件](../data/base/swing_components/items.json)中的平滑款 `base:swing_3d_smooth`、灵动款 `base:swing_3d_lively` 或轻缓款 `base:swing_3d_gentle`。也可以在 Mod 的 `swing_components/items.json` 定义新组件，再把上例的组件 ID 换成 `demo:pendant_swing`。

```json
{ "id": "demo:pendant_swing", "period": 3.6, "angle_degrees": 35, "phase_warp": 0.16 }
```

- `period` 是完整往返的秒数，至少 0.1 秒。`angle_degrees` 是单侧转角，须大于 0° 且小于 45°。
- `phase_warp` 取值在 (-0.5, 0.5) 之间。默认 0 为正弦摆动。正值加快经过正面，负值让正面停留更久，左右始终对称。
- 单个组合最多挂一个摆动组件。物品自身的摆动优先于附魔组合（具体附魔 ID 或 `base:default`）的摆动。参考[钢制手枪配置](../data/base/sprite_effects/items.json)。
- `base:enchantment_glow` 仅在有有效附魔时产生原版三角波染色发光（不含小闪点）。图鉴中已解锁的附魔占位图显示闪光，打开详情后同时摆动。
- `base:twinkle_sparkle` 为独立小闪点组件，可在 `sprite_effects` 或 `enchantment_effects` 中按需挂载，为槽位/快捷栏提供星芒闪点、为地面物品提供微粒闪烁（有附魔时自动采用附魔色）。
- 同 ID 的 `components` 数组整体替换。空数组清除这一条配置的组件，其他来源的组件仍会生效。特效组合可用 `copy_from` 继承，物品或附魔本身的继承不会跨目录复制组合。

## 4. i18n 与统一富文本系统

- 语言文件 `i18n/zh_CN.json`、`i18n/en_US.json` 支持嵌套 JSON 或扁平 `"a.b.c"` 键，多 Mod 同名键按加载顺序覆盖。
- 支持 `$key` 键引用、命名占位符 `{name}`、`{damage}`，回退链：`当前语言` -> `en_US` -> `原样 key`。
- 文本统一使用 `=` 风格方括号富文本标签（`[color=#xxxxxx]` / `[color=gold /]...[color/]`、`[size=1.2x]`、`[b]`/`[i]`/`[u]`/`[s]`、`[url=...]`、`[emoji=...]`、`[sprite=... /]` 与 `[dmg]`/`[heal]`/`[item]`/`[mob]`/`[warn]`/`[info]` 等）。
- 完整标签语法、`sprite` 寻址全表与 `richtext/*.json` Schema 见 [富文本系统指南](richtext_guide.md)。

---

## 5. 内置 `behavior_id` 清单

| 类别 | `behavior_id` | 常用 `params` 参数 | 说明 |
| --- | --- | --- | --- |
| 英雄初始化 | `warrior_rules` | `capacity`, `xp_base`, `xp_per_level`, `level_heal`, `hungry_at`, `starving_at`, `hunger_per_time`, `hungry_buff_id`, `starving_buff_id`, `natural_buff_id` | 两档饥饿效果使用不同 ID，省略 `hungry_buff_id` 时沿用 `base:hungry` |
| 物品使用 | `heal_hp` | `amount` | 立即治疗固定生命 |
| 物品使用 | `restore_hunger` | `amount` | 恢复饱食度 |
| 物品使用 | `upgrade_equipment` | `amount` | 升级目标武器/护甲 |
| 物品使用 | `identify_item` | `{}` | 鉴定目标物品 |
| 物品使用 | `apply_buff_on_use` | `buff_id` | 施加指定 Buff |
| 物品使用 | `increase_stat` | `stat_id`, `amount` | 永久增加指定属性 |
| 投掷命中 | `throw_damage` | `min`, `max` | 投掷命中敌人造成伤害 |
| 怪物 AI | `ai_sleeping` | `wake_cost`, `distance_factor` | 默认醒来耗时 1，距离系数 1。负面状态也能唤醒 |
| 怪物 AI | `ai_wandering` | `distance_factor` | 默认距离系数 0.5，察觉敌人后继续执行后续行为 |
| 怪物 AI | `ai_hunting` | `attack_range` | 默认近战 1 格，超过 1 格还需双向射线畅通 |
| 怪物 AI | `ai_fleeing` 或 `ai_flee_low_hp` | `flee_fraction`, `escape_distance` | 默认仅受恐惧驱动。追猎时可按血量比例逃跑，失去视野后的脱离阈值默认 6 |
| 怪物 AI | `ai_passive` | `wake_on_damage` | 默认不还击，设为 true 后受伤可进入追猎 |
| 怪物 AI | `water_heal` | `water_heal` | 水中每次行动前回血，不占行动 |
| 怪物 AI | `goo_pump_charge` | 见 `data/base/mobs/goo.json` | 近身概率蓄力，失去目标或超出范围会取消 |
| 怪物受击/命中 | `chance_apply_buff_on_hit` | `chance`, `buff_id` | 命中概率附加 Buff |
| 怪物受击/命中 | `split_on_hit` | `min_hp`, `chance` | 受物理伤害后分裂出同种怪物 |
| Buff 效果 | `ooze_dot` | `damage` | 渗液腐蚀，入水立即清除 |
| Buff 效果 | `bleeding_dot` | `initial`, `decay` | 流血伤害逐回合递减 |
| Buff 效果 | `starving_dot` | `interval`, `damage` | 饥饿掉血 |
| Buff 效果 | `regeneration` | `interval`, `amount`, `blocked_by_tag` | 自然恢复生命 |

### 怪物的初始状态和行动顺序

`ai_type` 决定出生状态，可选 `Sleeping`（默认）、`Wandering`、`Hunting`、`Fleeing` 和 `Passive`。每次行动按数组顺序处理 `turn` 行为，直到有行为消耗行动。先放回血等维护行为，再放逃跑、睡眠和游荡，最后放特殊攻击和常规追猎。被动怪若需要反击，应在追猎前绑定 `ai_passive`，并开启 `wake_on_damage`。

例如在 Mod 的 `mobs/rat.json` 中让老鼠更警觉，并在剩余生命不超过四分之一时逃跑。补丁会替换整个 `behaviors` 数组，修改带有特殊技能的怪物时也要保留相应绑定。

```json
{
  "id": "base:marsupial_rat",
  "merge_mode": "patch",
  "ai_type": "Sleeping",
  "behaviors": [
    { "behavior_id": "ai_fleeing", "trigger": "turn", "params": { "flee_fraction": 0.25, "escape_distance": 6 } },
    { "behavior_id": "ai_sleeping", "trigger": "turn", "params": { "distance_factor": 0.75, "wake_cost": 1 } },
    { "behavior_id": "ai_wandering", "trigger": "turn", "params": { "distance_factor": 0.5 } },
    { "behavior_id": "ai_hunting", "trigger": "turn", "params": { "attack_range": 1 } }
  ]
}
```

- 视野由 `base:view_distance` 决定。隐身目标不参与察觉判定。察觉难度为切比雪夫距离乘以非负的 `distance_factor`，再加目标的 `base:stealth`（默认 0）。难度不超过 1 时必定察觉，否则概率为难度的倒数。睡眠时取可见敌人中最低的难度。自然醒来消耗 `wake_cost`，最小值为 0.001。
- 普通逃跑时若已看不到敌人，从 1 到最后已知位置的距离之间等概率抽取整数，达到 `escape_distance` 就脱离。设为 1 可立即脱离。恐惧持续期间被堵住也不会反击。
- 粘咕的 `start_range` 控制起手距离，不能大于重击半径 `radius`。`charge_turns` 控制预警时长，`min` 和 `max` 给出重击伤害区间，`cooldown` 控制重击后的冷却。生命比例不超过 `low_hp_fraction` 时以 `low_hp_chance` 替代 `chance`。所有概率和比例均在 0 到 1 之间。

---

## 6. Jint JavaScript 脚本扩展与安全沙箱

如果未在 `mod.json` 中声明 `scripts` 数组，加载器默认按字典序扫描 Mod 下 `scripts/*.js`。

### 6.1 沙箱安全红线
1. **每个 Mod 拥有独立 `Jint.Engine`**：全局变量与原型链互不污染。
2. **禁止 CLR 反射与文件访问**：禁止调用任何 `.NET` / `System.*` 类型；`Strict(true)`、单次调用限制 **250 ms 超时 / 50,000 条语句 / 64 层递归 / 16 MiB 内存**。
3. **纯 DTO / 整型 ID 边界**：引擎层与表现层严禁传递 `Godot.Node` 或 C# 可变领域对象，JS 仅通过整型的 `actorId`/`facilityId` 与冻结的 DTO 快照和 `game.*` 交互。
4. **容错隔离**：运行时脚本异常或超时将被捕获并记录到 `ModScriptHost.Diagnostics`，不会崩溃主游戏循环。

### 6.2 可用全局接口（`mod.*` & `game.*`）

#### 注册自定义行为（无缝接入 JSON `behavior_id`）
```javascript
mod.registerItemBehavior("my_mod:my_use", {
    canUse(ctx) { return true; },
    use(ctx) {
        // ctx: { actorId, itemId, itemInstanceId, targetItemId, targetItemInstanceId, targetMobId, params }
        game.heal(ctx.actorId, ctx.params.amount || 5);
    }
});

mod.registerMobBehavior("my_mod:boss_skill", {
    takeTurn(ctx) { return false; }, // 返回 true 表示已处理完本回合
    onHit(ctx) {},
    onDamaged(ctx) {},
    onDeath(ctx) {}
});

mod.registerBuffBehavior("my_mod:custom_dot", {
    apply(ctx) {},
    tick(ctx) {},
    onTerrain(ctx) {},
    remove(ctx) {}
});

mod.registerFacilityBehavior("my_mod:altar", {
    onInteract(ctx) {
        // ctx: { actorId, facilityId, defId, x, y, params }
        game.giveItem(ctx.actorId, "base:ration", 1);
    }
});

// 注册自定义房间画笔（绘制期间禁用 game.*，完整字段规范见 docs/room_modding.md）
mod.registerRoomPainter("my_mod:custom_room", room => ([
    { x: 0, y: 0, tile: "water", mob_id: "base:marsupial_rat" }
]));
```

#### 只读事件与可改写拦截钩子
- `mod.onEvent(eventName, fn)`：监听核心 `EventBus` 只读事件快照（如 `"CombatEvent"`、`"FloorChangedEvent"`、`"HealthChangedEvent"`）。
- `mod.onBeforeDamage(ctx => ...)`：伤害扣血前拦截，`ctx` 含 `{ attackerId, targetId, damage, damageType, cancelled }`，可改写 `ctx.damage` 或设置 `ctx.cancelled = true`。
- `mod.onBeforeTurn(ctx => ...)`：角色行动前拦截，`ctx` 含 `{ actorId, cancelled }`。
- `mod.onBeforeItemUse(ctx => ...)`：使用/投掷物品前拦截，`ctx` 含 `{ actorId, itemId, targetMobId, cancelled }`。

#### 核心状态操作与查询（`game.*`）
- 修改：`game.dealDamage(targetId, amount, sourceId, damageType)`、`game.heal(targetId, amount)`、`game.applyBuff(targetId, buffId, duration)`、`game.spawnMob(mobId, x, y)`、`game.giveItem(actorId, itemId, count)`
- 日志与随机：`game.log(textOrKey)`、`game.logKey(key, argsObj)`、`game.randomInt(minInclusive, maxExclusive)`（复用当前局确定性 `SeededRandom`）
- 音频控制：
  - `game.playSound(soundId, opts?)`：播放已在 `sounds/*.json` 注册的音效并返回布尔值；`opts` 可选 `{ volume, pitch, delay, x, y }`（`volume` 夹取 `[0.01, 2]`、`pitch` 夹取 `[0.5, 2]`、`delay` 夹取 `[0, 2]` 秒；传入整数坐标 `x`/`y` 时仅在英雄当前视野内发声，越界返回 `false`）。
  - `game.playMusic(musicId, opts?)`：临时覆盖当前背景音乐并返回布尔值；`opts` 可选 `{ volume, fade, loop }`（`fade` 夹取 `[0, 5]` 秒）。
  - `game.stopMusic(fadeSec?)`：淡出暂停当前背景音乐（进入覆盖静音态，`fadeSec` 夹取 `[0, 5]` 秒）。
  - `game.restoreMusic(fadeSec?)`：清除临时覆盖并恢复当前大区/Boss 背景音乐。
- 只读查询快照：`game.getHero()`、`game.getActor(id)`、`game.getTile(x, y)`、`game.getFacilityAt(x, y)`、`game.findNearestFacility(x, y, tagOrDefId)`
