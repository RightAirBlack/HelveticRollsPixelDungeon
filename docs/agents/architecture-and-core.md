# Core 引擎与数据驱动架构（`src/Core/`）

`HelveticRolls.Core`（`src/Core/HelveticRolls.Core.csproj`）是纯 .NET 8 类库，**零 Godot 依赖**，支持独立构建与 xUnit 单元测试（`tests/HelveticRolls.Core.Tests/`）。

## 核心回合与实体模型（`src/Core/Actors/`）

遵循原版 SPD 调度架构：
- **基类层次**：`Actor` -> `Character`（`Hero`、`Mob`）、`Buff`、`Blob`；全部注册到 `TurnScheduler` 时间轮。
- **回合调度与命令**：`GameSession`（拆分于 `GameSession.cs`、`GameSession.Items.cs`、`GameSession.Equipment.cs`、`GameSession.Save.cs`）通过 `DungeonCommands.cs` / `src/Core/Commands/GameCommands.cs` 执行 `MoveCommand`、`MeleeAttackCommand`、`WaitCommand`、`SearchCommand`、`InteractCommand`、`PickUpCommand`、`DescendCommand`、`AscendCommand`、`ThrowItemCommand`、`UseItemOnCommand`（含分支选择参数）等，由 `TurnScheduler` 推进怪物、元素 `Blob`（`Fire`、`ToxicGas`、`ParalyticGas`、`ConfusionGas`、`LiquidFlame`、`Freezing`、`Electricity`、`WaterOfHealth`、`Foliage`、`GooWarn`）与 `Buff` 时序。
- **双事件总线物理隔离（`src/Core/Events/`）**：
  - `GameplayEvents`（`IGameplayEventBus` / `GameplayEventBus`）：纯确定性玩法事件管道，支持命名空间事件 ID（`GameplayEventIds`）、`Before`（可改写/可取消短路；如 `base:turn`、`base:damage`、`base:move` 同时派发 `Before` 与 `After` 阶段，`base:item_use` 支持 `Before` 取消）与 `After` 两阶段、`EventPriority` 优先级档位以及按 `(eventId, phase, entityId)` 建索引的作用域订阅 `EventScope`，并通过 `ToScriptSnapshot` / `ApplyScriptMutation` 统一对接脚本层。
  - `PresentationEvents`（`IPresentationEventBus` / `PresentationEventBus`）：单向表现层演出总线，向 Godot 广播投射物、光束、锥区、附魔、爆炸、音频和游戏日志信号，保持 Core 与 Godot 解耦。
- **组合式数据驱动 ECS（`src/Core/Components/`）**：
  - 所有核心实体（`Hero`、`Mob`、`Buff`、`ItemInstance` 含附魔、`FacilityInstance`）挂载 `ComponentHost`，按基础 `components` + 有序 `active_groups`（`component_groups`，组内显式 `null` 可在激活期间临时屏蔽常驻组件）分层合成有效组件并在作用域内自动管理事件订阅与传感器状态机 `events`。其中设施通过 `FacilityInstance.BindSession` 绑定当前会话并在 `LevelMap.Facilities.Detach` 时解绑；副手槽位（`EquipmentSlot.SecondaryWeapon`）的武器附魔保持休眠直至切换到主手（`Weapon`）；读档经 `RestoreState` / `BindScope(..., fireLifecycle: false)` 静默恢复，不重复触发 `OnAttach`。
  - 组件保持**无状态**（`IGameplayComponent` / `ComponentRegistry`），持久化标量数据存实体黑板 `EntityBlackboard`（`Properties`）、`StatSet` 或 `Buff`。
- **战斗与饥饿**：
  - `src/Core/Combat/CombatResolver.cs` 负责命中、闪避、减伤及 SPD 伏击（Surprise Attack，必中）。
  - `Hero.HungerStage` 由饥饿 Buff 推导。饱腹时不挂效果，饥饿与饥肠辘辘互斥，仅后者阻断自然恢复并扣血。读档直接恢复效果和计时，净化保留饥饿计时。
  - `RunIdentificationState` 按地牢种子独立打乱药水与卷轴外观。存档记录普通款映射和已知类型，合剂和秘卷由对应普通款推导。鉴定后保留底图，图鉴始终按定义配图。
- **物品与背包**：`src/Core/Items/Inventory.cs`、`LootRoller.cs`。装备槽位使用 `EquipmentSlot.Weapon` / `EquipmentSlot.Armor`，读取接口为 `hero.Inventory.Equipped(EquipmentSlot.Armor)`。

## 世界、视野、弹道与寻路（`src/Core/World/`）

- `LevelMap` / `LevelMap.Facilities.cs`：地形 `TerrainType`、设施 `FacilityInstance`、地面物品与已探索标记 `Explored[]`。
- `Fov/ShadowcastFov.cs`：八象限 Shadowcast 视野计算。
- `Pathfinding/Ballistica.cs` & `ConeAOE.cs`：原版直线弹道碰撞检测（穿墙/停格/反弹）与锥形范围扩散。
- `Pathfinding/AStarPathfinder.cs`：支持避开已知陷阱的 A* 自动寻路。
- `Common/DungeonSeed.cs`：统一原版 `XXX-XXX-XXX` 26 进制种子编码与解析。
- `Generation/CanalLayout.cs` 负责下水道 1–4 层。先铺连续干渠和岸路，再把陆地连通块接回水系。深渠直段以木桥连接两岸，桥面按干地通行，桥侧水面不绘制岸线。普通房、楼梯和解谜道具必须在不搜暗门、不开锁的情况下可达。全图几何连通检查另计暗门、锁门和可烧路障。第 5 层仍用 `SewerBossLevelGenerator`。
- `Generation/PrisonLayout.cs` 负责监狱 6–9 层。两翼巡逻廊由横廊连接，建筑主题每局洗牌。联动牢门由任意一扇两侧开启，检视可整组关闭，门槛上有角色或物品时不关。6 层留商店房，10 层继续沿用旧布局。
- `Generation/RoomSchedule.cs` 按局种子重放跨区房表，配对断井与下一层坑房。游戏会话传入合并后的 `GameDatabase.Rooms` 与会话脚本宿主，独立生成器使用内嵌的基础房表。
- `Generation/SpecialRooms.cs` 负责入口、解谜物资和内建机关。`RoomPattern.cs` 先检查 JSON 静态方案，再合并 JS 画笔返回的局部格并检查连通性，最后落图。接口见[房间模组指南](../room_modding.md)。
- 楼层保存钥匙、门锁、井口和落点，浮空结束时结算陷阱或坠落，落地伤害在换层存档前结算。
- `GameSession.Prison.cs` 负责联动门、囚犯分配和巡逻补员。第 2–4、6–9 层每 50 回合检查人数，离层暂停。监狱敌人按层洗牌轮换，组件实现在 `src/Core/Components/MobComponents.cs`。
- `GameSession.Chests.cs` 只对普通掉落抽拟态。箱内物品随设施存档，揭露后转移到怪物。铁、金、水晶、骷髅钥匙按层计数，粘咕掉落骷髅钥匙，解锁出口与下楼分两步。
- `GameSession.Traps.cs` 处理夹伤、传送和羊群连锁。房间机关的种类按坐标保存，触发后地形恢复地面，保留灰色机关图案。
- `data/base/regions/sewers.json` 的 `generation.room_schedule` 配置断井、第二间特殊房与局部裂隙房的概率；各区从第 2 层起按 1/14 等概率独立抽取深渊、流水、草木、黑暗、广阔、陷阱、隐秘七种楼层感觉（其余 1/2 无感觉）。深水移动减速由 `data/base/buffs/wading.json` 的速度修正决定。

## 数据驱动、本地化与 Mod（`Data/`、`Localization/`、`Mods/`）

- **JSON 契约**：`src/Core/Data/EntityDefs.cs`、`Defs.cs` + `DefJson.cs`（使用 `SnakeCaseLower` 命名策略；六大实体类型 `heroes / mobs / items / buffs / facilities / enchantments` 统一五段式 `header / description / components / component_groups / events`，由 `ModLoader.NormalizeEntitySections` 在展开继承与补丁后剥离 `components` 中的 `null` 移除标记，并保留 `component_groups` 组内用于运行时临时屏蔽的 `null` 标记），配套 `src/Core/Data/Constants/` 下的静态常量类约束字段值、`ComponentIds`、`GameplayEventIds` 与基础 ID。
- **加载路径**：`IDataFileProvider` 由游戏端 `GodotDataFileProvider` 实现，同时扫描 `res://data/base/` 与外部 Mod 目录（桌面端为 `ProjectSettings.GlobalizePath("user://mods")`，安卓端映射到应用专属外部存储 `Android/data/<包名>/files/mods` 且 `user://mods/...` 虚拟路径在运行时同步重定向到该目录）；支持热重载，具体字段规范见 [`../modding_guide.md`](../modding_guide.md)。
- **i18n 与富文本**：`JsonLocalizationService` + `RichTextFormatter`（解析 `=` 风格 `[color=...]` / `[color=... /]` / `[color/]`、`[size=...]`、`[b]`/`[i]`/`[u]`/`[s]`、`[url]`、`[emoji]`、`[sprite]` 及 `richtext/*.json` 定义；详见 [`richtext.md`](richtext.md)）。

## Jint 沙箱脚本（`src/Core/Scripting/`）

使用 **Jint 4.18.2**，通过 `ModScriptHost`、`ModScriptContext`、`JsComponentAdapter`、`ScriptDtos`、`ScriptEntityRegistry`、`ScriptGameApi`、`ScriptSandboxOptions` 运行 Mod JS 逻辑：
- 提供 `mod.registerComponent`、`mod.events.on/onBefore/once`、`game.events.emit`、`game.entities.*`（黑板与状态机操控）及 `mod.registerRoomPainter`。
- 仅暴露不可变 DTO 与整型实体 ID，通过 `GameplayEvents` 统一桥接 `Before` 阶段改写（仅无异常正常返回后提交）。
- 严禁向 `SetValue()` 传递 `Godot.Node` 或可变内部领域实例。

## 存档系统（`src/Core/Save/`）

- `SaveManager` + `SaveModels`：4 槽位 JSON 存档，当前版本 `SaveConstants.CurrentSaveVersion = 0`（严格校验不兼容旧档），完整保存楼层快照、`SavedHero`/`SavedMob`/`SavedFacility`/`SavedItem`/`SavedBuff` 的激活 `ActiveGroups` 与黑板 `Properties`、Mod 校验提示与死亡删档（Permadeath）。
