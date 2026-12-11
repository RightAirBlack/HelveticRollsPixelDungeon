# 场景、像素 UI 与输入控制（`src/Game/UI/` & `src/Game/Input/`）

## 场景流与画面基调

`MainMenu.tscn`（`PixelArchsBackground` 滚动拱门背景 + 宽高双约束标题横幅 + 桌面端 7 按钮网格与右上角无边框 `Icons.EXIT`） -> `StartScene.tscn`（4 槽位存档选择与纯文本删除确认） -> `HeroSelectScene.tscn`（支持 `XXX-XXX-XXX` 种子输入与挑战/英雄信息） -> `DungeonScene.tscn`。
- 主窗口拉伸适配桌面与移动端（`canvas_items` / `expand`），通过 `PixelUiFactory.IsLandscape(viewSize)`（按原版 `InterfaceSize > 0 || width > height` 语义）与 `GameSettings.InterfaceSize` / `UiScale` 实时重排 HUD 与全屏布局。
- 全局配置由 `src/Game/Bootstrap/GameSettings.cs` 持久化至 `user://settings.json`；种子格式统一由 `DungeonSeed` 处理为 `XXX-XXX-XXX`。

## 像素 UI 组件与物品角标

- **`PixelUiFactory.cs`**：提供原版 9-slice Chrome 面板/按钮样式（强制 `ContentMargin >= TextureMargin`）、像素图标切分、`IsLandscape`、`ComputeAdaptiveWindowWidth`、`CreateExitButton`、`CreateFullscreenHeader`、`CreateOptionsModal`（顶层 `OptionsModalControl` + 无左图标纯文本选项按钮）及 `GetEffectiveUiScale`。
- **`ThemeFactory.cs`**：`GetPixelBadgeFont()` 加载 `res://assets/fonts/pixel_font.ttf`，禁用抗锯齿/子像素定位/Mipmap，保证物品数字与 HUD 飘字 `FloatingText` 锐利。
- **物品角标布局**（在 `ItemSlotControl.cs` 与 `DungeonSceneController.cs` 的 `QuickSlotUi` 中统一）：
  - **右上角**：力量需求（`:STR`）
  - **右下角**：强化等级（`+N` / `-N`）
  - **左下角**：堆叠数量（`> 1` 时显示）
  - **左上角（仅快捷栏）**：快捷键编号 `1~4`
- **弹窗与全屏界面体系**：`InventoryDialog`（含装备栏、背包格、增强/附魔/直觉纯文本分支弹窗与 `WndUseItem` 操作）、`HeroInfoDialog`（含 `XXX-XXX-XXX` 种子展示与 Buff 列表）、`BuffInfoDialog`、`CellInfoDialog`（放大镜检视）、`JournalDialog`、`AboutDialog`、`RankingsDialog`、`ChangesDialog`（桌面双栏 / 移动端弹窗切换）、`AlchemyPotDialog` + 9 分类 `AlchemyTabControl`、`SettingsDialog` + 独立 `KeyBindingsDialog`。

## 按键配置与冲突检测（`src/Game/Input/KeyBindingsConfig.cs`）

- 预设方案：`wasd_numpad`（WASD 4 向 + 方向键 + 小键盘 8 向，`hero_info=C`、`journal=J`）、`vi_numpad`（`hjkl`+`yubn` 8 向 + 方向键 + 小键盘 8 向，`hero_info=C`、`journal=O`）、`custom`。
- 每个动作最多绑定 3 个键位；改键在独立的 `KeyBindingsDialog` 中进行并实时运行 `DetectConflicts()` 高亮冲突行与提示条，但**不阻塞玩家输入**；`open_menu` 始终兜底保留 `Key.Escape`。

## 桌面输入、长按与睡眠（`src/Game/Input/DungeonInputController.cs`）

- **动画锁与 UI 锁分离**：`IsAnimationBlocking` 仅在 `_UnhandledInput` 和即时指令入口阻断新输入，不并入 `IsUiBlocking`，防止投射物飞行延时期间误中断 `_Process` 中的自动寻路或睡眠循环。
- **方向长按**：按下 `0.25s` 后以 `0.10s` 间隔重复执行 `MoveCommand`（自动连续走步或近战攻击），松键即停。
- **等待长按（睡眠）**：按住等待键或长按底部等待按钮 `>= 0.45s` 进入睡眠循环（`0.075s` / 回合）；满血、视野内出现活体敌人、受伤、饥饿达到 `HungerStage.Starving` 或任意按键/鼠标点击立即结束。**仅饥饿（`Starving`）触发或打断睡眠时发出提示消息 `ui.rest.interrupted_starving`**，其余情况静默退出。
- **搜索 / 检视**：短按搜索键/按钮切换放大镜检视模式；长按 `>= 0.45s` 直接执行 `SearchCommand`。
- **鼠标操作**：左键点击邻格攻击/互动/移动，点击已探索远格 A* 自动寻路（遇敌中断，目的地有物品时到达后自动拾取）；拖拽平移视角，滚轮整数倍缩放。
