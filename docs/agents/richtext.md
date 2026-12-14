# 富文本系统架构与开发规范（Agent 参考）

需要对外提供语法示例或数据表模板时，请参见面向人类与 Mod 作者的 [富文本系统指南](../richtext_guide.md)。

---

## 1. 分层文件索引

| 层次 | 文件 | 职责 |
| --- | --- | --- |
| 常量契约 | [`src/Core/Data/Constants/RichTextConstants.cs`](../../src/Core/Data/Constants/RichTextConstants.cs) | 标签名、属性名、`kind` 枚举串、全部 16+ 种 Sprite 前缀与基础样式 ID |
| 分类常量 | [`src/Core/Data/Constants/DataCategories.cs`](../../src/Core/Data/Constants/DataCategories.cs) | `DataCategories.RichText = "richtext"`（已废除独立 `emojis` 目录） |
| 语法树与 Def | [`src/Core/Localization/RichTextDocument.cs`](../../src/Core/Localization/RichTextDocument.cs) | `RichTextSizeSpec`、`RichTextColorDef`、`RichTextStyleDef`、`RichTextEmojiDef` 与只读 AST 节点 |
| 解析与导出 | [`src/Core/Localization/RichTextFormatter.cs`](../../src/Core/Localization/RichTextFormatter.cs) | 本地化递归展开、词法扫描、显式栈解析、`FormatToBbCode` 降级 |
| 数据加载 | [`src/Core/Mods/ModLoader.cs`](../../src/Core/Mods/ModLoader.cs)、[`ModManifest.cs`](../../src/Core/Mods/ModManifest.cs) | `LoadRichTextRegistries` 扫描 `richtext/*.json` 并按 `kind` 分别构建 `Styles`/`Colors`/`Emojis` |
| 字体变体 | [`src/Game/UI/ThemeFactory.cs`](../../src/Game/UI/ThemeFactory.cs) | `BuildFontVariants` 构造像素主字体、CJK 回退字体各自的粗/斜/粗斜变体及 Emoji 回退链 |
| 渲染控件 | [`src/Game/UI/PixelRichText.cs`](../../src/Game/UI/PixelRichText.cs) | 基于 `RichTextLabel` 原生压栈渲染、粗斜体状态合并、字号联动与精确单行测宽 |
| 精灵解析 | [`src/Game/UI/RichTextSpriteResolver.cs`](../../src/Game/UI/RichTextSpriteResolver.cs) | 主线程按目标高度重采样，分派实体/图标前缀与 `sheet:` / 路径区域定位 |

---

## 2. 核心层设计不变量（`HelveticRolls.Core`）

- **零 Godot 依赖**：`RichTextFormatter`、`RichTextDocument` 保持纯 C#/.NET 8。
- **单一 `=` 风格与零空格旧语法**：全面废除旧 `[color #xxxxxx]` 等空格风格。参数位置只允许 `=` 分隔（如 `[color=gold]`、`[size=1.25]`、`[url=...]`、`[sprite=item:base:rat scale=1.2 /]`、`[emoji=id]`）。
- **先展开本地化再词法扫描**：`ExpandLocalization` 先展开 `$key`（深度上限 8）与顶层 `{arg}`，外部动态参数必须经 `GameApp.EscapeRichTextLiteral` 转义，防止参数中的 `[` / `]` / `$` 注入标签。
- **流式颜色栈语义**：
  - `[color=值 /]` 压入 `isStreamingColor: true` 的 `Frame`；连续流式切色时先隐式闭合栈顶 `IsStreamingColor` 帧再压新色。
  - `[color/]`（或 `[/color]`）在栈顶为 `color` 帧时将其闭合；否则保留字面原文。
  - 闭合外层容器（如 `[/b]`）时，若栈顶存在连续未手动 `[color/]` 的流式颜色帧且紧接其下是匹配的容器帧，先依次收口流式帧再闭合外层容器。
- **显式栈遍历**：`Parse` 与 `Walk` 均采用显式栈而非递归，避免深层嵌套导致调用栈溢出；未知或格式非法的标签不报错，由父容器保留为普通文字。
- **数据分类隔离**：`ModLoader.LoadRichTextRegistries` 统一扫描 `richtext/*.json`，按 `"kind"`（缺省 `"style"`）分别归入三张独立字典并各自执行 `ResolveInheritance`：
  - `RichTextStyleDef` 的 `id` 不可与保留结构标签（`IsReservedTag`）重名；`color` 字段支持十六进制（`#RGB`/`#RRGGBB`/`#RRGGBBAA`）或已注册的命名色；`size` 须通过 `RichTextSizeSpec.TryParse`。
  - **常量强制**：一切标签名、属性名、`kind` 字段、前缀、目录名须引用 `RichTextConstants` / `DataCategories`，禁止散落硬编码字面量。

---

## 3. Godot 渲染层关键机制与踩坑提示（`HelveticRolls.Game`）

1. **`ThemeFactory` 变体不能只包一层**：
   Godot 4 中 `FontVariation` 的 `VariationEmbolden` 与 `VariationTransform` 不会自动传播到 `Fallbacks` 列表中的备用字体。因此 `BuildFontVariants` 必须同时为像素字体和 `cjkBase` 各自生成 Normal / Bold / Italics / BoldItalics 四个版本并分别挂载；而末尾的 `emojiFallback` 保持不增粗、不倾斜，且 `GetDefaultTheme()`、`GetMenuTheme()`、`GetReadingTheme()` 三者均统一配置 `RichTextLabel` 的 `normal_font`、`bold_font`、`italics_font`、`bold_italics_font`。
2. **`PixelRichText` 必须手动合并 `[b]` 与 `[i]`**：
   `RichTextLabel` 原生嵌套 `PushBold()` + `PushItalics()` 时后入栈的字体会直接覆盖前一个，无法自动切到 `bold_italics_font`。`PixelRichText.RenderDocument` 通过追踪当前 `(curBold, curItalic, curFontSize)` 状态，在状态变化时精确调用 `PushBold()` / `PushItalics()` / `PushBoldItalics()` 与 `PushFontSize()`，弹栈时恢复外层字体状态。
3. **自适应宽度测算 `MeasureNaturalSingleLineWidth()`**：
   每次写入文本或图片 run 时均记录当时的 `(FontSize, Bold, Italic)` 或 `ImageWidth`；测宽时按实际生效字体面与字号调用 `font.GetStringSize(...)`，确保多字号和粗斜体混排下 `AdaptiveWindowHelper` 计算的弹窗宽度不溢出也不留过多空白。
4. **`RichTextSpriteResolver` 定位与纹理缓存**：
   - `mob:<id>` 委托给 `GameApp.Instance.MobSprites.Preview(sheet, trim ?? false, targetH)`，复用动态待机帧纹理。
   - `sheet:` 支持无定位符、`/帧名`、`#序号`、`@col,row`、`@x,y,w,h`；`res://` / `user://` 支持尾部 `@x,y,w,h`；区域裁剪统一走 `ModTextureLoader.GetRegion` 共享图集切片缓存。
   - 对角标、小像素图（最大边 `<= 32`）使用 `Nearest` 缩放保留像素锐利，高清素材使用 `Lanczos`；重载数据包时由 `GameApp.ApplyLoadedData` 调用 `RichTextSpriteResolver.ClearCache()` 清理缓存。
