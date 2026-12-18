# 开发约定、环境注意与已知状态

## 编码、日志与 i18n 规则

1. **注释原则**：编写标准但不冗余的中文注释。简单一眼能看懂的成员或语句不写注释；复杂逻辑、关键算法、域边界、绕过引擎行为与非显而易见的方法须补充简要中文注释——C# 使用标准 XML 文档注释（`/// <summary>`、`/// <param>`、`/// <returns>`），JS 脚本使用 JSDoc（`@param`、`@returns`），方便 review。
2. **日志与异常**：`src/Game/` 中所有 `GD.PushError`、`GD.PushWarning`、`GD.PrintErr` 及异常消息必须使用**英文**。
3. **i18n 文本（`data/base/i18n/zh_CN.json`、`en_US.json`）**：
   - 双语键集合保持同步；
   - 只写简洁的描述性游戏文本，不把需求文档/提示词原文、内部实现细节或无意义的 `*_hint` 提示语塞进界面。

## Windows 环境与工具链

- 当前工作区 `e:\Godot\works\hpd` 使用 Git 管理（默认分支 `main`）；`.gitignore` 忽略 `.godot/`、`bin/`、`obj/`、`build/`、`prompts/`、`references/`、`tmp/` 等本地/缓存产物，同时**保留跟踪** `*.uid` 与 `*.import`。
- 默认 Shell 为 **Windows PowerShell 5.1**：使用 `;` 分隔命令（不要用 `&&` / `||`），不要假设有 `grep` / `rm -rf` 等 POSIX 工具。
- 本地 Godot 4.7.2 .NET 控制台二进制位于：
  `E:\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`
- 所有新增文档如放在 `docs/` 下，依靠现有的 `docs/.gdignore` 避开 Godot 导入；若建新纯文档目录也需放 `.gdignore`。

## 已知非致命告警与易踩坑点

### Godot 4.7 C# 与渲染陷阱

- **Godot C# Source Generator (`GD0002`)**：任何 `Node` / `Control` 的 `partial` 子类（例如 `OptionsModalControl`）**不能嵌套在 `static class`**（如 `PixelUiFactory`）内部，必须声明为顶层 `internal sealed partial class`。
- **动态贴图瓦片平铺**：在动态创建的 `ImageTexture` 上直接调用 `DrawTextureRect(..., tile: true)` 在部分渲染后端会失效或拉伸边缘；需要设置 `TextureRepeat = TextureRepeatEnum.Enabled`，更稳妥的做法是采用显式 `(x, y)` 偏移的 `DrawTexture` 循环平铺（见 `PixelArchsBackground`）。
- **`TextureFilterEnum` 作用域**：在非 `CanvasItem` 派生类（例如静态工厂 `VanillaFxFactory`）中必须显式写全限定名 `CanvasItem.TextureFilterEnum.Nearest`。
- **Headless 退出日志（历史参考，默认禁止自动执行无头冒烟测试）**：此前运行 `DungeonScene.tscn` 无头测试退出时，`DungeonExit=0` 属于正常通过；控制台存在的 6 条 `_set_size` anchor 警告及退出时的 `4 ObjectDB instances` / `2 resources still in use` 源自 `ThemeFactory` 与 `ItemVisualEffects` 的静态缓存（非 C# 异常）。按当前工作流规定，日常编码后不得启动 Godot 执行无头冒烟测试。

### UI 布局与原版像素规范

- **`IsLandscape` 语义必须是逻辑或 `||` 而非 `&&`**：对照原版 `PixelScene.landscape()`（`SPDSettings.interfaceSize() > 0 || Game.width > Game.height`），统一使用 `PixelUiFactory.IsLandscape(viewSize)`。若误写成 `&&`，当玩家在桌面宽屏下把界面尺寸调为 `0`（紧凑）时，页面会退回竖屏布局，导致竖版大标题图遮挡并裁切底部按钮。双栏桌面布局（如 `ChangesDialog`、`AlchemyPotDialog`）应按逻辑宽高门槛（`logicalW >= 300f && logicalH >= 200f`）判断，而不是死卡 `InterfaceSize != 0`。
- **九宫格边距与自适应宽度**：`StyleBoxTexture` 必须保证 `ContentMargin >= TextureMargin`，避免内容压住像素边框；禁止把需要自适应宽高的内容包进裸 `Control`（会阻断最小尺寸向上传递，导致弹窗无法随最宽文本展开）；横幅缩放须同时受限于视口宽度与高度（`Math.Min(scaleW, scaleH)`），多行按钮区按剩余可用高度动态收敛行高与间距。
- **严禁硬编码固定缩放、字号或网格尺寸**：新增工具窗口、确认窗子面板或槽位网格时，不得写死 `Math.Clamp(_uiScale, 2, 2)`、`scale = 2`、`font_size = 13` 或固定小像素宽高，否则在 Android（`uiScale = 4`）和高缩放桌面下会出现上半部大、下半部小或按钮/格子过小难以点击的问题；须统一使用 `PixelUiFactory.LocalLayout` / `AdaptiveWindowHelper` 计算全套布局指标并在视口变化时重排。
- **全屏页与弹窗关闭规范**：全屏页面（桌面端 `MainMenu`、`StartScene`、`HeroSelectScene`、`AboutDialog`、`RankingsDialog`、`ChangesDialog`、标题图鉴 `JournalDialog`、`AlchemyPotDialog`）右上角使用无边框 `Icons.EXIT` `(0,16,15,11)`，且桌面端 `MainMenu` 不再额外保留底部 Quit 按钮；普通居中弹窗不设右上角红底 X（`Icons.CLOSE` `(80,32,11,11)` 仅用于删档确认、清空炼金槽或关闭悬浮提示等销毁/清除操作），改由点击遮罩或 `Esc` 关闭；`PixelUiFactory.CreateOptionsModal` 的 Yes/No 及分支选项统一为纯文本 `RedButton`，不放左侧图标。

### Core 引擎与 .NET 8 陷阱

- **`Hero.Act` 对非正耗时判定为取消回合**：`Hero.Act` 将 `elapsed <= 0` 视为 `ActorActResult.WaitingForPlayerInput`（不会增加 `Actions` 计数或刷新 UI）。原版“零回合消耗”动作（例如移动后瞬发手里剑 `shuriken`）必须返回极小正数 epsilon（如 `0.0001`），绝不能返回 `0`。
- **`GridPoint.EuclideanDistanceSquared` 返回值**：该属性返回 `Int128`，与 `double` 比较或传入 `Math.Sqrt` 前必须显式强转为 `(double)`。
- **匿名弃元参数遮蔽**：若方法签名里写了未使用的 `JsonElement _`，方法体内的 `out _` 会尝试引用形参变量 `_` 而报错；只要方法体内用到弃元，形参必须起正式名称（如 `JsonElement parameters`）。
- **.NET 8 数学与工具复用**：Core 工程是纯 .NET 8（无 Godot `Mathf`），且不存在 `MathF.Clamp`，统一使用 `Math.Clamp`；`Inventory.TrySlot` 保持 `public static`，供 `InventoryDialog` 等 UI 复用槽位解析逻辑。

### 事件驱动特效、时序同步与音频

- **严禁在 UI 层预先触发使用特效**：UI 控制器不要在 `session.Execute(...)` 之前直接播放动画或粒子（命令失败/取消时会出假特效，从背包界面使用时也会漏播）；所有物品、投掷、法杖、附魔与 `Blob` 表现必须由 Core 双总线事件（`GameplayEvents.cs` / `PresentationEvents.cs`）驱动。
- **投射物飞行与延迟死亡生命周期**：一次同步 Core 回合会在同一调用栈连续发出发射、命中、扣血和死亡事件。`VisualSequenceQueue` 会捕获当前投射物飞行耗时（上限锁死在 `<= 0.45s` 防死锁）以延后受击飘字、流血、闪白、爆炸、水花与死亡动画；且因为 `GameSession.OnDeath` 会立刻从 `_floor.Mobs` 移除死者，`DungeonRenderer.SyncActors()` 必须在检测到 `CurrentFlightDelay > 0` 时把精灵标记为 `vis.IsDying = true` 并通过 `VisualSequenceQueue` 调度 `TriggerDeathAnimation`，随后**在 `SyncActors()` 结束之后**再调用 `_sequenceQueue.EndTurnCapture()`。
- **动画锁与自动行动分离**：不要把 `IsVisualTimelineBusy` 混入 `DungeonInputController.IsUiBlocking`，否则 `_Process` 会把飞行期间当成弹窗阻塞并中断自动寻路或睡眠；应使用独立的 `IsAnimationBlocking` 仅在 `_UnhandledInput` 和即时指令入口处拦截新输入。
- **音频与附魔事件判断细节**：`AudioManager` 在监听英雄 `BuffChangedEvent` 时，必须先查 `BuffDef.IsNegative` 再播放 `"debuff"`（避免回血、疾行、护盾等正面 Buff 误播负面音效）；`DungeonRenderer.OnEnchantmentTriggered` 检查武器附魔的事件类型为 `ev.Kind == "weapon_enchant"`（而非 `"weapon"`）。

### 数据驱动、种子与存档

- **先核对 JSON `components` 再写 Core 逻辑**：改造物品效果前务必检查 `data/base/items/*.json` 实际挂载的 `component_id`（防止旧配置误指或与同类组件规则冲突）。
- **统一种子格式**：所有种子展示、开发者工具、日志、剪贴板复制与录入解析，全局必须经 `DungeonSeed.FormatAnySeed` / `ConvertFromText` 统一使用原版 26 进制 9 位大写格式 `XXX-XXX-XXX`（总空间 `5_429_503_678_976L`，随机生成跳过元音 `AEIOU`），严禁直接输出或复制原始 `long` 数值。
- **存档格式** 统一使用版本 0（`SaveConstants.CurrentSaveVersion = 0`）。存取两端按当前结构读写完整快照，不迁移旧档或推算缺失字段。

### 历史遗留与日常 API

- **已弃用文件**：`src/Game/UI/SaveSlotsDialog.cs` 与 `scenes/SaveSlotsDialog.tscn` 为早期遗留文件，当前已由 `StartScene.tscn` + `StartSceneController.cs` 替代。
- **常见 API 命名**：背包装备槽位枚举是 `EquipmentSlot`（不是 `EquipSlot`），查询方法为 `hero.Inventory.Equipped(EquipmentSlot.Armor)`。
- **按钮长按联动**：底部 HUD 的等待与搜索按钮长按在 `DungeonSceneController.cs` 中处理并与 `DungeonInputController` 联动，修改长按行为时需两边一并检查。

## 后续演进方向（按优先级参考）

- **打磨与清理**：消除静态渲染资源退出告警、清理 `DungeonScene.tscn` 的 `_set_size` 警告、接入设置中剩余选项（`VisualGrid`、`CameraFollow`、`ScreenShake`）。
- **玩法补全**：`Hero.Gold` 与商店机制、更多层间任务与特殊房事件、炼金配方扩展至后续大区。
- **平台与内容扩展**：Android 触控/双指缩放与安全区 `DisplayServer.GetDisplaySafeArea()`、导出预设；第 2–5 大区（相关贴图资源已转换就绪）与更多英雄职业。
