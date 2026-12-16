# 场景、像素 UI 与输入控制（`src/Game/UI/` & `src/Game/Input/`）

## 场景流与画面基调

`MainMenu.tscn`（滚动拱门背景和标题横幅，桌面 7 个按钮，安卓竖屏开始和排行榜各占一行） -> `StartScene.tscn`（4 槽位存档选择与纯文本删除确认） -> `HeroSelectScene.tscn`（支持自定义种子、开发者模式和英雄信息） -> `DungeonScene.tscn`。
- `Startup.tscn` 先绘制启动页，再初始化 GameApp，失败时可重试。平台判断统一经 `GamePlatform`。Android 按可用视口宽高决定横竖屏，桌面沿用界面模式及宽高判断。
- `GameAudio` 常驻节点统一管理音乐和音效。主菜单、存档和选角在进入时调用 `PlayMenuMusic()`，同曲保留进度。地牢通过 `BindSession` 选择区域或首领音乐，退出时调用 `UnbindSession` 清理事件和延迟音效。音量和静音由设置页统一控制。
- Android 使用 `canvas_items` / `expand`，逻辑短边 760。原生 `GodotApp.java` 按挖孔和导航键区域给整个游戏视图留黑边，HUD 不再二次扣减。手机血条 50×4，经验条沿可用屏顶边铺满、高 1，均随 UI 倍率缩放。
- 单指复用鼠标点击与拖拽，长按地块检视，第二指按下取消点击并进入缩放。返回键复用 Escape；切后台时取消连续动作并保存进行中的游戏。
- Android 地图缩放 2–6 倍，默认 5 倍。界面可选自动（4 倍）或 2–6 倍。底部操作按钮、侧边快捷栏与动作标签统一使用同一整数倍率：5X 为 5 倍，其他档位比界面倍率大一级。空间不足时快捷栏等比缩小，标签按可用高度降级。翻页按钮使用工具栏 21×23 专用切片，四个窗口均预览另一页物品。
- 手机战斗日志在底栏上方向上排列，字号为界面倍率的 6 倍，最低 18。按实际换行保留最近三行，最新一条始终完整显示。检视或瞄准提示出现时暂时隐藏日志。
- 每个存档有两页共 8 格快捷栏。手机侧边竖排，桌面横排。田字按钮预览并切换到另一页，数字键 1–4 对应当前页。触摸或左键长按 0.45 秒、鼠标右键单击均可重绑。翻转指示器时镜像操作区和情境按钮，格内顺序不变。
- 全局配置由 `src/Game/Bootstrap/GameSettings.cs` 持久化至 `user://settings.json`；所有界面展示、开发者工具、日志与剪贴板复制的局种子全局必须经 `DungeonSeed.FormatAnySeed` 处理为 `XXX-XXX-XXX`，严禁直接显示数字 `long`。

## 像素 UI 组件与物品角标

- Android 菜单根节点通过 `PixelUiFactory.MenuLayout` 统一缩放。子弹窗使用 `LocalLayout` 取得父节点坐标下的可用尺寸，避免重复缩放。菜单字体在 `ThemeFactory` 中提高采样倍率，中文优先使用支持汉字和中文句号的设备字库。
- 选角竖屏在底部职业头像上方显示以职业名标识的启动按钮，左右为无底框选项和详情图标。横屏左栏显示职业名和介绍，详情在名称旁，可临时隐藏界面查看立绘。再次点击已选头像打开详情。开局选项中的开发者模式按勾选项展示，确认后应用。
- 地牢底部的 `ActionTag` 使用 24 像素底板。蓝色标签优先拾取脚下物品，其次使用楼梯。红色标签保留上次可近战的目标，消失后留空 0.75 秒。灰色换手标签位于动作组最下方，双手均装备且可换手时才显示。主手居中，副手以半尺寸叠在右下角，翻转时仅镜像底板。安卓三个标签与底栏同倍率，可用高度不足时统一降级。检视时标签留在原侧，提示条避开标签和快捷栏。力量、饱食度和炼金能量在人物属性页查看，饥饿阶段变化写入左下角日志。
- **TabWindow 标准**：带底部页签的窗口（背包、局内日志、设置、排行榜详情、多页更新日志）统一使用 `TabSet` 底板，加 `PixelUiFactory.LayoutBottomTabs` 和 `CreateBottomTab`。边框用 2–3 倍的 `chromeScale`，页签倍率取 `PixelUiFactory.GetTabScale`：安卓用界面倍率（不低于边框），桌面与边框一致。页签压住窗口下边框 6 个边框像素，左右边距和页签间距各 1 个页签像素，等宽铺满。选中页签与窗口连成一体；未选中页签上移、裁去伸入窗口的部分，并半透明显示。小图标（10×10）的页签高 20，大图标高 25，文字页签高 20；图标按真实尺寸整数倍放大。窗口最大高度要按页签倍率预留页签伸出的部分。主菜单进入的日志使用 `GreyButtonTr` 场景页签，不受此标准约束。
- 地牢右上角显示层数和楼层感觉图标。点击普通层指示器打开日志，有楼层感觉时打开对应说明。菜单下方显示版本号。局内日志依次为冒险日志、指南、炼金手册、图鉴和徽章，使用 `JournalTabKind` 定位页签。
- 检视与投掷共用提示条，使用 `CreateCloseButton` 原始图标。弹窗遮罩通过 `BindBackdropDismiss` 接收完整点击，避免松开时重新触发底层按钮。
- **新增 UI 样式与缩放统一标准**：
  - **样式统一**：窗口、按钮、像素勾选框与全屏遮罩统一复用 `PixelUiFactory`（9-slice Chrome、`ApplyButtonChrome`、`CreatePixelCheckBox`、`BindBackdropDismiss`）与 `ThemeFactory`；所有 UI 物品图标（含附魔光波、闪点与预览）统一使用 `ItemSpriteControl`。
  - **缩放与重排统一**：统一通过 `PixelUiFactory.LocalLayout` 或 `AdaptiveWindowHelper` 获取当前坐标系视口尺寸与 `uiScale`（桌面随界面倍率设置、Android 默认 4x），禁止写死 `scale = 2`、固定小字号或固定像素边长。面板宽度按逻辑宽度 × `uiScale` 与视口比例限幅，格子槽位对标背包（约 `20~24 × uiScale` 并随可用宽度防越界收缩），图标取不溢出的最大整数倍缩放，字号、内边距及最小触控高度同步随 `uiScale` 放大并监听 `SizeChanged` 实时重排（参考 `InventoryDialog`、`WndInfoSelection` 及 `DungeonSceneController.Developer.cs` 中的 `DevUiMetrics`）。

- 同组按钮保持统一底板。独立纯图标使用 `PixelUiFactory.CreateIconButton`，直接以图标作为按钮纹理。详见 [UI、精灵与音乐审阅指南](../ui_resources_review.md)。
- **`PixelUiFactory.cs`**：提供原版 9-slice Chrome 面板/按钮样式（强制 `ContentMargin >= TextureMargin`）、像素图标切分、`IsLandscape`、`ComputeAdaptiveWindowWidth`、`CreateExitButton`、`CreateFullscreenHeader`、`CreateOptionsModal`（顶层 `OptionsModalControl` + 无左图标纯文本选项按钮）及 `GetEffectiveUiScale`。
- **`ThemeFactory.cs`**：`GetPixelBadgeFont()` 加载 `res://assets/fonts/pixel_font.ttf`，禁用抗锯齿/子像素定位/Mipmap，保证物品数字与 HUD 飘字 `FloatingText` 锐利；同时通过 `FontVariation` 为默认、菜单与阅读三套主题提供粗/斜/粗斜体变体及 Emoji 回退链。
- **`PixelRichText.cs` & `RichTextSpriteResolver.cs`**：统一富文本渲染控件与多前缀/图集定位精灵解析器，详见 [`richtext.md`](richtext.md)。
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
