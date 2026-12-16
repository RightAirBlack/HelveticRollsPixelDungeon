# 渲染、动画、粒子与贴图管线（`src/Game/Rendering/`）

## 地图渲染器（`src/Game/Rendering/DungeonRenderer.cs`）

`TileSizePx = 16`，坐标转换使用 `GridToWorldCenter` / `WorldToGrid`：
1. **`GroundLayer` (Z=0)**：地板、深渊拼合、流动水 Shader 与 16 向水岸边缘、南立面 `raised_wall`、侧向门底、陷阱。
2. **`ItemLayer` (Z=1)** 统一绘制生成、丢弃及读档恢复的地面物品。同格物品中，拾取队首显示在最上方。
3. **`YSortLayer` (Z=2, `YSortEnabled=true`)** 绘制英雄与怪物精灵，按 `DefaultPerspectiveRaise = 6f / 16f` 上抬，避免南墙遮檐遮挡。
4. **`UpperWallLayer` (Z=4)**：`wall_internal`、北侧遮檐 `wall_overhang`、16×32 设施上半截 `UpperRoot`、侧向门框与出口下沿（保证正面门/雕像上沿正确遮挡而非盖住前方单位）。
5. **环境粒子 (Z=6)、`_fogSprite` (Z=8) 与 `FxLayer` (Z=10)**：
   - 迷雾使用 `2×2` 线性采样平滑黑边过渡，但墙外完全不可见区域保持纯黑不泄露地形。
   - `FxLayer` 承载 Boss 蓄力警示格、`PixelParticleSystem` 与悬停状态。

区域的 `terrain_theme_id` 引用地形图集，图集携带水面路径和设施状态图集映射。下水道、监狱、矿洞、矮人都市、恶魔大厅分别从第 1、6、11、16、21 层开始，第 26 层沿用大厅主题。跨区连接由 `next_region_id` 定义。第 5 层保留粘咕，后续尚未移植的关卡使用普通层布局与现有怪物。

## 精灵表与动画状态机

- **怪物精灵**统一通过 `GameApp.MobSprites` 渲染。地图使用 `Frame` 解析动作帧，UI（含图鉴、检视、攻击按钮、开发者放置、更新日志和富文本）使用 `Preview` 获取共享待机纹理。常驻外观在 `MobSpriteRenderer.Frame` 处理，受击、死亡淡出和蓄力预警由地图驱动。UI 按整段待机帧的可见区域并集裁剪，直接绑定返回的纹理，避免截取单帧。

- 贴图加载与按帧切分由 `src/Game/Bootstrap/ModTextureLoader.cs` 缓存；具体贴图坐标、转换工具和目录结构见 [`../assets_guide_for_codex.md`](../assets_guide_for_codex.md) 和 [`../asset_catalog.json`](../asset_catalog.json)。
- **英雄精灵**（`data/base/sprites/warrior.json` 的 `base:warrior_sprite`）：`warrior.png` 为 `21×8` 帧网格（单帧 `12×15`），行偏移为 `tier * 21`（由 `hero.Inventory.Equipped(EquipmentSlot.Armor)` 决定）。
- **状态机**：支持 `idle`、`run`、`attack`、`zap`、`operate`、`fly`、`read`、`die` 及 `base:goo_sprite` 的 `pumpAttack`。一次性动作播完后自动回退到 `run` 或 `idle`。
- **外部驱动入口**：`DungeonRenderer` 提供 `PlayHeroAnim`、`SetSleeping`、`EmitSearchEffect`、`EmitUseItemEffect`。

## 粒子、领域事件特效与时序同步

- **背景平铺组件**：`src/Game/UI/PixelArchsBackground.cs` 通过显式 `(x, y)` `DrawTexture` 循环绘制全屏滚动石拱纹理。
- **环境粒子**由 `src/Game/Rendering/Effects/BlobRenderer.cs` 在迷雾下按普通和加色混合分批绘制，独立于战斗粒子上限。`data/base/sprites/effects.json` 的 `blob_particles` 按 Blob ID 配置帧、颜色、混合方式、发射间隔、寿命和角速度。时间单位为秒，角速度单位为度每秒。
- **原版事件特效工厂**：`src/Game/Rendering/Effects/VanillaFxFactory.cs` 负责投射物飞行、射线光束（`Beam`）、扇形锥区（`ConeAOE`）、受击闪白、水花波纹与爆炸光效。
- **视觉时序队列（`src/Game/Rendering/Effects/VisualSequenceQueue.cs`）**：捕获投射物飞行耗时（上限 `0.45s`）并延后同回合产生的受击飘字、流血、死亡动画与音效；`DungeonRenderer.SyncActors()` 在有飞行延迟时先保留死者精灵并标记 `IsDying` 排队播死亡动画，随后再调用 `EndTurnCapture()`。
- **事件驱动音效**：`src/Game/Audio/AudioManager.cs` 订阅 Core 事件播放打击、爆炸、法杖、投掷与 Buff 音效（其中英雄 `BuffChangedEvent` 依据 `BuffDef.IsNegative` 决定是否播放 `"debuff"`）。
- **`src/Game/Rendering/PixelParticleSystem.cs`**：挂载在 `FxLayer`（上限 420 粒子），复刻原版 `Speck.java` 35 种 `SpeckType`（来自 `res://assets/effects/specks.png` 7×7 网格）和 23 种 `ParticleKind` 样式，外加 `EmitRipple`、`EmitSearchRing`、`EmitSleepZzz`。
- **统一物品精灵渲染（`ItemSpriteControl`、`ItemSprite2D`、`ItemVisualEffects`）**：
  - 除 `VanillaFxFactory.SpawnMissileFlight` 的投掷飞行物品外，所有 UI 物品槽、快捷栏、翻页缩略图、检视窗、主副手切换与拾取标签统一通过 `src/Game/Rendering/ItemSpriteControl.cs` 渲染；所有 2D 地面物品统一通过 `src/Game/Rendering/ItemSprite2D.cs` 渲染，共同消费 `src/Game/Rendering/ItemVisualEffects.cs`。
  - UI 侧默认同时开启 Glow、Twinkle 与 Swing（仅快捷栏翻页极小缩略图显式关闭 Swing 与 Twinkle）；地面物品关闭 Swing，保留 Glow 与视野内粒子 Twinkle。
  - `base:enchantment_glow` 仅在有有效附魔或刻印时触发原版三角波染色发光（不含小闪点），颜色取附魔的 `color_hex`，强化等级不参与判断；小闪点与地面微粒闪烁由独立组件 `base:twinkle_sparkle` 按需挂载。
  - 物品特效来自 `data/base/sprite_effects/items.json`，附魔默认及专属特效来自 `data/base/enchantment_effects/default.json`。背包、装备格与信息窗共用 `data/base/swing_components/items.json` 的曲线。钢制手枪的灵动摆动优先于附魔的平滑摆动。
  - 图集、音乐入口和人工检查清单见 [UI、精灵与音乐审阅指南](../ui_resources_review.md)。
