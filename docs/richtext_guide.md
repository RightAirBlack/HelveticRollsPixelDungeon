# 富文本系统指南（面向创作者与 Mod 作者）

本文档介绍如何在本地化文本（`i18n/*.json`）、UI 模板以及 Mod 数据包中使用《瑞士卷的像素地牢》统一富文本语法，并通过 `richtext/*.json` 自定义样式、命名颜色与表情。

---

## 1. 基础机制：本地化展开、参数与转义

富文本管线按以下顺序工作：

1. **本地化展开**：`$some.key` 会递归查找当前语言的文本（最多 8 层引用，防止循环引用）。
2. **参数替换**：`{name}` 替换为调用方传入的同名参数；动态字符串应经转义处理，防止外部文本中的 `[` / `]` / `$` 被误解析。
3. **标签解析**：只识别统一 `=` 风格的 `[xxx]` / `[/xxx]` 标签；未知或格式非法的标签**不会报错**，而是按原样文字直接显示。

常用转义字符：
- `\[` → 字面 `[`
- `\]` → 字面 `]`
- `\$` → 字面 `$`

---

## 2. 标签语法速查表

### 2.1 颜色：`[color=...]`、`[color=... /]` 与 `[color/]`

支持 `#RGB`、`#RRGGBB`、`#RRGGBBAA` 十六进制色值，以及 `colors.json` 中注册的命名颜色。

| 写法 | 语义 | 示例 |
| --- | --- | --- |
| `[color=值]...[/color]` | 成对嵌套，闭合时精确恢复外层颜色 | `[color=#FFE488]重点：[/color][color=red]危险[/color]` |
| `[color=值 /]`（斜杠前空格可选） | 流式切换颜色，连续使用时自动替换前一个流式色 | `[color=red /]红字[color=cyan /]青字[color/]` |
| `[color/]` | 闭合或恢复当前颜色 | `[color=gold /]金币[color/] 普通字` |

> [!TIP]
> 当在 `[b][color=red /]加粗红字[/b]` 这类外层容器内使用流式切换色时，外层 `[/b]` 闭合会自动把内层未手动 `[color/]` 的流式颜色一并收口，不会污染后续文本。

基础包 `data/base/richtext/colors.json` 预置颜色名：
`white`、`light_gray`、`gray`、`dark_gray`、`black`、`red`、`green`、`blue`、`yellow`、`gold`、`orange`、`purple`、`cyan`、`pink`。

---

### 2.2 字号：`[size=...]...[/size]`

为兼容桌面端与移动端 UI 缩放，字号优先使用相对倍率或偏移：

| 写法 | 含义 | 示例 |
| --- | --- | --- |
| `[size=1.5]...[/size]` / `[size=1.5x]...[/size]` | 相对当前有效字号的倍率（范围 `(0, 6]`） | `[size=1.4]大标题[/size]` |
| `[size=120%]...[/size]` | 相对当前有效字号的百分比（范围 `(0, 600]`） | `[size=85%]小号备注[/size]` |
| `[size=+2]...[/size]` / `[size=-2]...[/size]` | 相对当前有效字号的像素偏移（范围 `[-64, 64]`） | `[size=+3]放大 3px[/size]` |
| `[size=20px]...[/size]` | 显式像素字号（范围 `[6, 128]`，仅推荐固定尺寸场景） | `[size=20px]固定字号[/size]` |

> [!NOTE]
> 行内嵌入的精灵默认随当前所在段落的有效字号等比缩放；自适应弹窗测宽也会自动按多字号与粗斜体精确计算。

---

### 2.3 文本样式与段落对齐

| 标签 | 效果 | 示例 |
| --- | --- | --- |
| `[b]...[/b]` | 粗体（与 `[i]` 嵌套时自动合并为粗斜体） | `[b]粗体[/b]、[b][i]粗斜体[/i][/b]` |
| `[i]...[/i]` | 斜体 | `[i]斜体说明[/i]` |
| `[u]...[/u]` | 下划线 | `[u]下划线重点[/u]` |
| `[s]...[/s]` | 删除线 | `[s]已移除效果[/s]` |
| `[left]...[/left]` / `[center]...[/center]` / `[right]...[/right]` | 段落左对齐 / 居中 / 右对齐 | `[center]居中标题[/center]` |

基础包 `data/base/richtext/styles.json` 预置语义样式：
- `[dmg]...[/dmg]`：伤害值（`#FF5555` + 粗体）
- `[heal]...[/heal]`：治疗量（`#55DD55`）
- `[item]...[/item]`：物品名称（`#FFD966`）
- `[warn]...[/warn]`：警告提示（`#FF8800` + 粗体）
- `[mob]...[/mob]`：怪物名称（`#FF9999`）
- `[info]...[/info]`：信息高亮（`#88CCFF`）

---

### 2.4 超链接：`[url]`

| 写法 | 效果 | 示例 |
| --- | --- | --- |
| `[url=目标]显示文字[/url]` | 点击打开外部链接或触发控件 `LinkClicked` 事件 | `[url=https://example.com]访问官网[/url]` |
| `[url]目标[/url]` | 省略参数时以内部文本作为跳转目标 | `[url]https://example.com[/url]` |

---

### 2.5 Emoji：直接输入与 `[emoji=...]`

1. **直接写入 Unicode Emoji**：所有游戏与阅读主题均挂有系统 Emoji 字体回退链，可以直接在文案里写 `🔥`、`❤️`、`✨` 等字符。
2. **自定义表情标签**：
   - 自闭合：`[emoji=id /]`（仅在 `id` 已注册时渲染；未知 `id` 按原文保留）。
   - 成对闭合：`[emoji=id]回退文字[/emoji]`（已注册时优先显示 `sprite` 贴图，其次 `text` 字符；若 `id` 未定义或贴图加载失败，则显示标签体内的 `回退文字`）。
   - 可选属性：`scale=<小数>`、`size=<像素高度>`、`trim=<true|false>`，以空格跟在主值后面：
     `[emoji=guild_smile scale=1.2 trim=true /]`

---

### 2.6 精灵与图标嵌入：`[sprite=... /]`

支持自闭合 `[sprite=目标 ... /]` 以及带回退文字的成对写法 `[sprite=目标 ...]缺图回退文字[/sprite]`。
可选属性：`scale=<小数>`（附加倍率）、`size=<像素高度>`（基准高度，不指定时随当前字号自动计算）、`trim=<true|false>`（是否裁去透明留白）。

#### 实体与图标前缀清单

| 前缀格式 | 来源 | 示例 |
| --- | --- | --- |
| `item:<item_id>` | `ItemDef` 物品精灵 | `[sprite=item:base:potion_healing /]` |
| `mob:<mob_id>` | `MobDef` 怪物预览（自动播放待机动画） | `[sprite=mob:base:rat trim=true /]` |
| `hero:<hero_id>` | `HeroDef` 英雄完整待机精灵 | `[sprite=hero:base:warrior trim=true /]` |
| `facility:<facility_id>` | `FacilityDef` 场景设施默认帧 | `[sprite=facility:base:alchemy_pot /]` |
| `buff:<buff_id>` | `BuffDef` 关联的大 Buff 图标 | `[sprite=buff:base:burning /]` |
| `bufficon:<frame_key>` | `base:buff_icons` 大 Buff 图标表帧名 | `[sprite=bufficon:base:haste /]` |
| `small_buff:<frame_key>` | `base:small_buff_icons` 小 Buff 图标表帧名 | `[sprite=small_buff:base:poison /]` |
| `badge:<badge_id或帧名>` | `BadgeDef` 或 `base:badges` 徽章帧名 | `[sprite=badge:base:boss_slain_1 /]` |
| `ui:<icon_id>` | 内置 `UiIcon`（蛇形命名）或 `ui_icons` 注册表 | `[sprite=ui:base:gold /]`、`[sprite=ui:base:skull /]` |
| `talent:<frame_key>` | `base:talent_icons` 天赋图标 | `[sprite=talent:base:hearty_meal /]` |
| `hero_icon:<frame_key>` | `base:hero_icons` 职业徽记图标 | `[sprite=hero_icon:base:heroic_leap /]` |
| `spell:<frame_key>` | `base:spell_icons` 法术图标 | `[sprite=spell:base:phase_shift /]` |
| `text_icon:<frame_key>` | `base:text_icons` 文本内小图标 | `[sprite=text_icon:base:sword /]` |
| `item_icon:<frame_key>` | `base:item_icons_sheet` 物品角标 | `[sprite=item_icon:base:potion_healing /]` |
| `speck:<frame_key>` | `base:specks` 粒子帧 | `[sprite=speck:base:star /]` |

#### 图集与直接图片定位语法

| 格式 | 定位方式 | 示例 |
| --- | --- | --- |
| `sheet:<sheet_id>` | 取图集 `default` / `idle` / 第 0 帧 | `[sprite=sheet:base:items_sheet /]` |
| `sheet:<sheet_id>/<frame_name>` | 按命名帧或命名区域 | `[sprite=sheet:base:items_sheet/base:swiss_roll /]` |
| `sheet:<sheet_id>#<index>` | 按图集线性帧序号（从 0 开始） | `[sprite=sheet:base:items_sheet#0 /]` |
| `sheet:<sheet_id>@<col>,<row>` | 按图集 `frame_width`/`frame_height` 网格列行（从 0 开始） | `[sprite=sheet:base:items_sheet@2,3 /]` |
| `sheet:<sheet_id>@<x>,<y>,<w>,<h>` | 按图集底层贴图的绝对像素矩形裁剪 | `[sprite=sheet:base:ui_chrome@0,0,16,16 /]` |
| `res://...` / `user://...` | 直接加载工程或 Mod 图片资源 | `[sprite=user://mods/my_mod/assets/icon.png /]` |
| `res://...@<x>,<y>,<w>,<h>` / `user://...@<x>,<y>,<w>,<h>` | 加载图片并裁剪指定像素矩形 | `[sprite=res://assets/interfaces/icons.png@17,0,17,16 /]` |

---

## 3. 在数据包与 Mod 中自定义（`richtext/*.json`）

所有富文本定义统一放在数据包的 `richtext/` 目录（支持任意文件名 `*.json`，支持单对象或对象数组）。
通过 `"kind"` 字段区分三类定义（各自独立注册，不同 `kind` 间重名互不影响，支持 `merge_mode: "replace" | "patch"` 与 `copy_from`）：

### 3.1 语义样式（`"kind": "style"`，可省略）

```json
[
  {
    "id": "boss_title",
    "kind": "style",
    "color": "orange",
    "size": "1.35x",
    "bold": true,
    "underline": true
  }
]
```
- `id` 不能与内置保留标签（`color`、`size`、`b`、`i`、`u`、`s`、`left`、`center`、`right`、`sprite`、`emoji`、`url`）重名。
- `color` 可填 `#RGB`/`#RRGGBB`/`#RRGGBBAA` 或已注册的命名颜色 ID；`size` 语法同 `[size=...]`。
- 支持可选字段：`color`、`size`、`bold`、`italic`、`underline`、`strikethrough`（旧模组的 `open`/`close` 仅在无上述语义字段时保留回退）。

### 3.2 命名颜色（`"kind": "color"`）

```json
[
  { "id": "arcane", "kind": "color", "color": "#AA77FF" },
  { "id": "warning_alpha", "kind": "color", "color": "#FF4444CC" }
]
```
定义后即可在文案中写 `[color=arcane]...[/color]` 或 `[color=arcane /]...[color/]`。

### 3.3 自定义表情（`"kind": "emoji"`）

```json
[
  {
    "id": "guild_fire",
    "kind": "emoji",
    "sprite": "res://assets/interfaces/icons.png@0,0,16,16",
    "text": "🔥",
    "scale": 1.15,
    "trim": true
  }
]
```
- `sprite` 与 `text` 至少填写一项；`scale` 必须为正有限数。
- 渲染优先级：`sprite` 贴图 → `text` 字符 → 成对标签内的回退文字 → 字面 `[emoji=id]`。
