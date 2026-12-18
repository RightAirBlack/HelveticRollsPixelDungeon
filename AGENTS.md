# AGENTS.md — 瑞士卷的像素地牢（Helvetic Roll's Pixel Dungeon）

基于破碎像素地牢（Shattered Pixel Dungeon）移植到 **Godot 4.7.2 (.NET / C#)** 的 Roguelike 项目。当前实现桌面端（Windows 优先），预留 Android 适配接口；已完成第一大区（下水道 1–5 层 + Goo Boss）与英雄 `base:warrior` 垂直切片。

## 硬性边界（严禁违反）

1. **`references/helveticrolls-pixel-dungeon/` 严格只读**：仅作原版 SPD Java 行为与贴图逻辑参照，禁止修改或纳入 Godot 资源管理。
2. **`HelveticRolls.Core`（`src/Core/`）零 Godot 依赖**：核心逻辑必须保持纯 C#/.NET 8。
3. **构建与验证边界（主代理与 Codex 提示词均须遵守）**：
   - 用户无明确要求时，**禁止新增单元测试**、默认不运行 `dotnet test`、**严禁启动 Godot 进行无头冒烟测试**。
   - 写完代码后**只允许运行 `dotnet build HelveticRollsPixelDungeon.sln --no-restore`** 验收编译。若重构导致 `tests/` 中已有测试编译失败，须同步修复已有测试的引用以保证全方案编过。
4. **Jint 沙箱安全边界**：严禁把 `Godot.Node` 或可变内部 C# 领域对象传给 `SetValue()`；`src/Game/**/*.cs` 中不得出现 `using Jint` 或 `SetValue(`。所有脚本交互须经纯 C# DTO / ID 映射封装。
5. **数据驱动与 Def 常量规范**：
   - 实体、物品、怪物、动画、粒子样式与本地化放在 `data/base/`（JSON）及外部 `user://mods/<mod_id>/`，避免硬编码内容。
   - 所有数据定义类型统一命名为 `Def` / `NamedDef` / `*Def`，注册接口为 `IDefRegistry<T>`。
   - **严禁**在代码中用字符串字面量硬编码检测或引用 Def 的 Tag、Category、Subcategory、DefaultAction、TargetFilter、EquipSlot、State、AiType、Trigger、`base:*` 实体 ID 或数据包目录名，必须统一引用 `src/Core/Data/Constants/` 下对应维度的静态常量类（`public const string`）；新增字段值或基础 ID 时先补常量再使用。
6. **注释、日志与 i18n 规范（主代理与 Codex 协作通用）**：
   - 编写标准但不冗余的注释：简单一眼能看懂的成员或语句不写注释；复杂逻辑、关键不变量、领域规则与非显而易见的方法必须加上简要**中文**注释以便 review——C# 使用标准 XML 文档注释（`/// <summary>`、`/// <param>`、`/// <returns>`），JS 脚本使用 JSDoc（`@param`、`@returns`）。
   - 错误与警告日志（`GD.PushError`/`GD.PushWarning`/`GD.PrintErr` 及异常消息）统一使用**英文**。
   - i18n（`data/base/i18n/zh_CN.json`、`en_US.json`）只放描述性游戏文本，不写提示词要求、内部枚举编号或冗余的 `*_hint` 说明。
7. **UI 样式与缩放统一规范**：
   - 所有新增或改动的 UI（弹窗、面板、网格、表单、按钮、勾选框、输入框与物品图标）必须统一复用项目像素 UI 体系（`PixelUiFactory`、`ThemeFactory`、`AdaptiveWindowHelper`、`WndInfo`、`ItemSpriteControl`），禁止混用裸默认控件样式或另起零散渲染路径。
   - 所有面板宽高、网格槽位、图标倍率、字号、边框内边距及最小触控高度必须基于 `PixelUiFactory.LocalLayout` / `GetEffectiveUiScale` 随当前 UI 倍率与视口变化（含横竖屏切换）自适应，**严禁**硬编码固定 `scale`（如锁死 `2x`）、固定小字号或固定小像素边长导致桌面与移动端缩放割裂或移动端过小。
8. **种子格式全局统一**：
   - 所有向界面展示、写入日志或复制到剪贴板的局种子，全局必须经 `DungeonSeed.FormatAnySeed(seed)` 格式化为 `XXX-XXX-XXX`（录入解析统一走 `DungeonSeed.ConvertFromText`），**严禁**直接显示或复制原始 `long` 数值。

9. **i18n 文本参考**:
   - `references\helveticrolls-pixel-dungeon\core\src\main\assets\messages` 包含原版 i18n 文本，尽量参照原版标准。本项目只写简体中文与英文文本，优先编写 cn 文本，如无要求，不编写 en 文本。

## 下发 Codex 任务时的强制约束清单

在向本机 Codex 生成任务简报时，必须显式附带以下要求：
1. **构建验证**：只运行 `dotnet build HelveticRollsPixelDungeon.sln --no-restore`，禁止新增单元测试、禁止运行 `dotnet test`、禁止启动 Godot。
2. **Def 与常量**：统一使用 `*Def` / `IDefRegistry<T>`，严禁使用字符串字面量硬编码检测 Def 字段或 `base:*` ID，一律引用或补充 `src/Core/Data/Constants/` 静态常量类。
3. **注释要求**：简单逻辑不写废话注释；复杂逻辑与非显而易见的方法补齐标准中文 XML 文档注释（`<summary>`/`<param>`/`<returns>`）或 JS JSDoc（`@param`/`@returns`）。
4. **UI 样式与缩放统一**：新增或修改 UI 必须复用 `PixelUiFactory` / `AdaptiveWindowHelper` / `ItemSpriteControl` 统一像素样式，所有尺寸、字号、网格与触控高度须跟随 `LocalLayout` / `GetEffectiveUiScale` 响应式缩放，严禁写死固定缩放或小字号。
5. **种子格式统一**：界面、日志与剪贴板中的局种子全局必须经 `DungeonSeed.FormatAnySeed` 格式化为 `XXX-XXX-XXX`，严禁直接输出数字 `long`。

## 目录总览

- `src/Core/`：纯 C# 核心引擎（回合调度、Actor/Buff/Blob、战斗、地牢生成、FOV/A*、存档、Mod 加载、Jint 脚本宿主）
- `src/Game/`：Godot 适配层（Bootstrap、Render、Particle/FX、Pixel UI、Input）
- `scenes/`：`MainMenu.tscn`、`StartScene.tscn`、`HeroSelectScene.tscn`、`DungeonScene.tscn`
- `data/base/`：基础数据包 JSON（`heroes/`、`mobs/`、`items/`、`buffs/`、`facilities/`、`regions/`、`sprites/`、`stats/`、`loot_tables/`、`i18n/`、`manifest.json`）
- `assets/`：转换后的精灵表、UI Chrome、字体、音效与粒子贴图
- `tests/HelveticRolls.Core.Tests/`：核心引擎 xUnit 测试套件
- `docs/`：文档目录（含 `.gdignore`，不会被 Godot 导入）

## 按需加载模块文档（节省上下文 Token）

只读取与当前任务相关的模块，不必全量读完：

| 任务领域 | 读取文档 |
|---|---|
| 核心玩法、Actor/Buff/Blob、存档、数据包/Mod、Jint 脚本 | [`docs/agents/architecture-and-core.md`](docs/agents/architecture-and-core.md)、[`docs/modding_guide.md`](docs/modding_guide.md) |
| 地图渲染、16×32 设施分层、精灵动画、FogOfWar、粒子与物品特效 | [`docs/agents/rendering-and-assets.md`](docs/agents/rendering-and-assets.md)、[`docs/assets_guide_for_codex.md`](docs/assets_guide_for_codex.md) |
| 场景流、像素 UI、背包/设置、自定义按键、长按搜索与睡眠 | [`docs/agents/ui-and-input.md`](docs/agents/ui-and-input.md) |
| 富文本语法、样式/颜色/表情数据驱动与渲染管线 | [`docs/agents/richtext.md`](docs/agents/richtext.md)、[`docs/richtext_guide.md`](docs/richtext_guide.md) |
| 编码约定、PowerShell 技巧、已知非致命警告与待办路线图 | [`docs/agents/conventions-and-pitfalls.md`](docs/agents/conventions-and-pitfalls.md) |

## 常用验证命令（Windows PowerShell 5.1）

```powershell
# 编译整个解决方案（Core + Tests + Game）——默认唯一允许的验收命令
dotnet build HelveticRollsPixelDungeon.sln --no-restore
```
