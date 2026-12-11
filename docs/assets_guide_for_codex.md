# 《瑞士卷的像素地牢》资产转换与接入指南（供 Codex 后续阶段使用）

本文档面向后续负责 **04b（Facility 与缩放数学）**、**05（Godot 表现层与 UI）** 和 **06（联调与示例 Mod）** 的 Codex 实例编写。
工作区内所有游戏资产已经通过离线 Python 脚本完成转换与全量导入，且**严格未触碰任何核心逻辑代码**。

---

## 1. 资产目录结构总览（`res://assets/`）

- `assets/environment/`
  - `sewers/`、`prison/`、`caves/`、`city/`、`halls/`：5 个主大区均已转换完毕，每个目录包含：
    - `terrain_tiles.png`（**紧凑版 `256×144`，9 行 × 16 列**，彻底剔除原版第 8 行往后的半截立体物件与旧版平面冗余图，仅保留纯地面、深渊、水 16 向边缘、连续墙体南立面、16 向墙顶、墙上沿与横向门槽）
    - `water.png`（`32×32`，对应原版 `water0.png` ~ `water4.png`）
    - `facilities/*.png`（14 张已将 `RAISED_*` + `*_OVERHANG` 垂直拼合好的 **`16×32` 完整立面贴图**）
  - `common/`：共用环境贴图（`terrain_features.png`、`visual_grid.png`、`wall_blocking.png`）
  - `custom_tiles/`：原版自定义剧情/特殊地形贴图
- `assets/sprites/`：全部 **76 张**角色、怪物、物品与设施精灵图集（含第 1 大区 `warrior.png` `256×128`、`rat.png` `256×64`、`gnoll.png` `256×64`、`crab.png` `256×64`、`swarm.png` `256×16`、`goo.png` `256×16`、`items.png` `512×512`、`item_icons.png` `128×64`、`facilities.png` `128×128`）。
- `assets/interfaces/`：全部 **20 张** UI 图集。**重要约定**：存在 `*_rt.png` 重制版的 8 张图集已优先采用重制版并以**无 `_rt` 后缀的规范文件名**落盘，后续 UI 场景统一引用规范路径：
  - 重制版替换（`source_variant: "rt"`）：`boss_hp.png`（64×32）、`chrome.png`（128×64）、`icons.png`（256×128）、`menu_button.png`（64×16）、`menu_pane.png`（32×16）、`status_pane.png`（128×128）、`talent_button.png`（128×32）、`toolbar.png`（256×32）
  - 原版保留（`source_variant: "original"`）：`arcs1.png`、`arcs2.png`、`badges.png`、`banners.png`、`buffs.png`、`hero_icons.png`、`large_buffs.png`、`locked_badge.png`、`radial_menu.png`、`shadow.png`、`surface.png`、`talent_icons.png`
- `assets/effects/`（6 张）、`assets/splashes/`（11 张）、`assets/sounds/`（67 个 MP3）、`assets/music/`（31 个 OGG）、`assets/fonts/`（`pixel_font.ttf`、`pixel_font.png`）。
- 全部机器可读的路径、宽高、拼合源索引与缩放建议见：[docs/asset_catalog.json](file:///e:/Godot/works/hpd/docs/asset_catalog.json)。

---

## 2. 离线转换脚本（`tools/asset_converter/convert_assets.py`）

本机环境已配置 `uv` + Python 3.14，脚本内含 PEP 723 依赖声明（`pillow`），无需手动建虚拟环境：

```powershell
# 全量转换 5 大区 + 导入全部素材 + 刷新 docs/asset_catalog.json
uv run --python 3.14 tools/asset_converter/convert_assets.py --all

# 单独转换未来新增大区或 Mod 的 tiles_*.png
uv run --python 3.14 tools/asset_converter/convert_assets.py --region my_region --input path/to/tiles_my_region.png --output assets/environment/my_region --water path/to/water.png
```

### 拼合与重排原理（不再需要 `*_OVERHANG` 硬拼，也不含半截废片）
1. **立体设施拼合（`facilities/*.png`，`16×32`）**：原版 `DungeonTileSheet.java` 把立体物件拆成了 `(x, y)` 格的 `RAISED_*` 与 `(x, y-1)` 格的 `*_OVERHANG`。脚本将其垂直合成为一张 `16×32` 完整 PNG（`upper` 在 `y=0..15`，`lower` 在 `y=16..31`）：
   - 门类：`door_closed`、`door_open`、`door_locked`、`door_crystal`
   - 设施与装饰：`alchemy_pot`、`barricade`、`statue`、`statue_sp`、`region_deco`、`region_deco_alt`
   - 植被：`high_grass`、`high_grass_alt`、`furrowed_grass`、`furrowed_grass_alt`

2. **紧凑地形图集重排（`terrain_tiles.png`，`256×144`，9 行 × 16 列）**：
   5 个大区共用完全一致的 9×16 索引表（全部 137 个命名瓦片的精确 `(col, row)` 与 `pixel_rect` 见 `docs/asset_catalog.json` 的 `terrain_tiles_layout`）：

| 行号 (Row) | 索引范围 | 分组 (`group`) | 内容与位掩码公式 |
| --- | --- | --- | --- |
| Row 0 | `0 ~ 15` | `ground` | `0:floor`, `1:floor_alt_1`, `2:floor_alt_2`, `3:floor_deco`, `4:floor_deco_alt`, `5:grass`, `6:grass_alt`, `7:embers`, `8:embers_alt`, `9:floor_sp`, `10:floor_sp_alt`, `11:entrance`, `12:entrance_sp`, `13:exit`, `14:unlocked_exit`, `15:locked_exit` |
| Row 1 | `16 ~ 25` | `special_ground_and_chasm` | `16:well`, `17:empty_well`, `18:pedestal`, `19:chasm`, `20:chasm_floor`, `21:chasm_floor_sp`, `22:chasm_wall`, `23:chasm_water`, `24:door_sideways_floor`, `25:exit_underhang` |
| Row 2 | `32 ~ 47` | `water_edge` | `32 + mask`，其中 `mask = (+1 top非水) + (+2 right非水) + (+4 bottom非水) + (+8 left非水)` |
| Row 3 | `48 ~ 63` | `wall_face` | 南方非墙时显示墙体南立面（`+1 open_right, +2 open_left`）：`48:raised_wall`, `52:raised_wall_deco`, `56:raised_wall_door`, `60:raised_wall_bookshelf` |
| Row 4 | `64 ~ 79` | `wall_face` (alt) | 同上变体：`64:raised_wall_alt`, `68:raised_wall_deco_alt`, `72:raised_wall_door_alt`, `76:raised_wall_bookshelf_alt` |
| Row 5 ~ 7 | `80 ~ 127` | `wall_internal` | 16 向墙顶拼接（`+1 open_right, +2 open_down_right, +4 open_down_left, +8 open_left`）：Row 5 (`80~95`) 常规墙顶、Row 6 (`96~111`) 装饰墙顶、Row 7 (`112~127`) 书架木墙顶 |
| Row 8 | `128 ~ 142` | `wall_overhang_and_side_door` | 墙体上方地板的顶边透视遮檐（`+1 open_down_right, +2 open_down_left`）：`128:wall_overhang`, `132:wall_overhang_deco`, `136:wall_overhang_wooden`；外加横向门框 `140:door_sideways`, `141:door_sideways_locked`, `142:door_sideways_crystal` |

---

## 3. 给 04b / 05 Codex 的渲染与数据对接规范

### 3.1 地图三层渲染 + `Facility` 不可移动设施
1. **地面层**：从 `terrain_tiles.png` 绘制地板、陷阱、上下楼梯；水洼从 `water.png` 平铺或动画渲染。
2. **连续墙体层**：从 `terrain_tiles.png` 按 16 向邻接关系渲染墙体与顶面。
3. **Y-Sort 立体层**（Godot 容器节点开启 `YSortEnabled = true`）：
   - 所有独立立体物件（门、雕像、路障、炼金锅、高草、以及 Mod 自定义设施）全部建模为不可移动的 **`Facility`**（`FacilityDefinition` + `FacilityInstance`），直接渲染 `assets/environment/<region>/facilities/*.png`（或自定义高清贴图）；
   - 与地面物品、英雄、怪物同处 Y-Sort 立体层，按格子底边中心对齐，由 Y 坐标自动决定前后遮挡，彻底消除原版 `OVERHANG` 跨格拆图逻辑。
4. `LevelMap` 需提供 O(1) 坐标查找与按定义 ID / 标签 / 矩形 / 最近距离检索 `FacilityInstance` 的快速 API。

### 3.2 分辨率无关贴图缩放规范（支持 `32×32` / `64×64` 等高清贴图）
请勿假设贴图一定是 `16×16` 并按 1:1 像素绘制！在 `SpriteSheetDefinition` 中配置双模式缩放字段：
- `pixels_per_tile`（默认 `16.0`）：源图多少像素对应 1 个逻辑地牢格。
  - 示例 1：原版怪物 `16×16`，`pixels_per_tile: 16` -> 占 `1×1` 逻辑格，渲染缩放 `(1.0, 1.0)`。
  - 示例 2：高清 `64×64` 怪物贴图，`pixels_per_tile: 64` -> 仍精确占 `1×1` 逻辑格，渲染缩放 `(0.25, 0.25)`，不会比普通怪物大一圈。
  - 示例 3：转换后的雕像 `16×32`（`pixels_per_tile: 16`）或高清雕像 `64×128`（`pixels_per_tile: 64`）-> 自动占 `1×2` 逻辑格，配合 `pivot: [0.5, 1.0]` 底边居中对齐当前格。
- `scale`（默认 `[1.0, 1.0]`）：在上述基础上叠加额外视觉倍率（例如 Boss 放大 `1.25` 倍）。
- `target_size_tiles`（可选 `[w, h]`）：显式覆写最终逻辑格尺寸（无视源图宽高比）。
- `pivot`（默认 `[0.5, 1.0]`）与 `offset_tiles`（默认 `[0.0, 0.0]`）：控制锚点与微调偏移。

### 3.3 Godot 导入与字体注意事项
1. **像素采样**：`project.godot` 已设置全局 `default_texture_filter=0`（Nearest），但 Godot 编辑器首次导入 PNG 可能会生成 `.import` 缓存，请确保 UI/场景 Sprite2D 保持 `TextureFilter = Nearest`。
2. **中文字体回退**：`assets/fonts/pixel_font.ttf` 为原版像素英文字体（通常不含 CJK 汉字字形）。桌面端渲染 `zh_CN` 时，请在 Godot `Theme` 中为英文主字体挂接系统中文回退字体（或打包开源中文字体 / 使用 `SystemFont` 作为 fallback），避免中文文本显示为空白或豆腐块。
3. **UI 与富文本**：利用 `assets/interfaces/chrome.png`（128×64 九宫格边框）、`status_pane.png`、`toolbar.png`、`icons.png`、`boss_hp.png` 等重制版图集，战斗日志与物品说明统一使用 Godot `RichTextLabel`（`BbcodeEnabled = true`）。
