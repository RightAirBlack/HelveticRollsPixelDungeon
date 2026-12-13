# UI、精灵与音乐审阅指南

## 主菜单与继续游戏

主菜单和继续游戏的存档选择页共用 [PixelArchsBackground](../src/Game/UI/PixelArchsBackground.cs)。控件铺满父级，直接平铺 `arcs1.png` 和 `arcs2.png`。后景每秒移动 20 个原图像素，前景移动 40 个，切换页面时沿用滚动相位。

审阅时观察标题上方及存档列表两侧。两层石拱应同时可见，底部逐渐变暗。调整窗口、切换横竖屏或返回主菜单时，检查四边是否露出空隙。

## Android 换手与信息窗

[DungeonSceneController](../src/Game/UI/DungeonSceneController.cs) 根据游戏视口排布动作标签和快捷栏。原生层已经扣除挖孔与导航键区域。不要在 UI 中再次减去系统边距。

1. 在双持状态分别检查竖屏和横屏。换手标签应位于背包上方，横屏时贴在侧边快捷栏内侧。点小图或大图都应交换双手。卸下任一件后标签消失。
2. 进入检视时日志隐藏，标签变暗、禁止点击并留在原侧。提示条与关闭按钮应避开侧栏和标签。翻转界面后重复检查。
3. 同时出现拾取、攻击与换手时，从上到下检查三枚标签。低倍率优先保证 96×96 逻辑像素触摸区。高倍率按状态栏和底栏间的净高统一收缩。
4. 在背包里打开带多行动作的物品详情，旋转手机。操作按钮按剩余高度分配 60–96 逻辑像素，正文超高时独立滚动。

## 从使用位置找到资源

固定界面布局由 [BuiltInSprites](../src/Core/Data/Constants/BuiltInSprites.cs) 注册 Chrome、状态栏、工具栏和 Boss 血条。[UiIcon](../src/Game/UI/PixelUiFactory.Icons.cs) 负责 `icons.png` 的非等宽切片。玩法资源在 [data/base/sprites](../data/base/sprites/) 与 [data/base/music](../data/base/music/) 中维护。新增帧、替换贴图和新增曲目只需要改数据并重新加载。新增交互、粒子运动或战斗规则仍需对应行为实现。

按以下顺序检查一次图标调用。

1. 在实体 JSON 找 `sprite_sheet_id` 与 `icon_key`，或从下表找默认图集。命名帧以图集为作用域，同名帧可存在于不同图集中。
2. [ModLoader](../src/Core/Mods/ModLoader.cs) 合并数据包，展开 `copy_from`，将格坐标转换成行优先序号。[GameDatabase](../src/Core/Data/GameDatabase.cs) 检查实体引用。只有被继承或修补的编译图集需要展开为 JSON。
3. [ModTextureLoader](../src/Game/Bootstrap/ModTextureLoader.cs) 的 `GetNamedFrame` 查表、按实际图片检查边界，按路径和矩形缓存裁图。角色静态预览用 `GetIdleFrame`，优先取 `base:idle`，否则取 `idle` 动画首帧。
4. [PixelUiFactory](../src/Game/UI/PixelUiFactory.cs) 的 `GetSheetIcon(sheetId, key, scale)` 返回最近邻整数放大的纹理。下表的快捷方法省略了图集 ID。富文本可直接写 `[sprite sheet:base:talent_icons/base:iron_will]`。

| 用途 | 图集 ID | 单格像素、列数 | JSON 文件 | 工厂入口 |
|---|---|---|---|---|
| 物品、占位轮廓 | `base:items_sheet` | 16×16，32 | [items](../data/base/sprites/items.json) | `GetItemSprite`、`GetTrimmedItemSheetFrame` |
| 物品角标 | `base:item_icons_sheet` | 8×8，16 | [items](../data/base/sprites/items.json) | `GetItemCornerIcon` |
| 天赋 | `base:talent_icons` | 16×16，32 | [talent_icons](../data/base/sprites/talent_icons.json) | `GetTalentIcon` |
| 英雄专精与技能 | `base:hero_icons` | 16×16，8 | [hero_icons](../data/base/sprites/hero_icons.json) | `GetHeroIcon` |
| 状态栏 Buff | `base:small_buff_icons` | 7×7，18 | [buffs](../data/base/sprites/buffs.json) | `GetBuffIcon(key, false)` |
| 详情 Buff | `base:buff_icons` | 16×16，16 | [buffs](../data/base/sprites/buffs.json) | `GetBuffIcon(key, true)` |
| 徽章 | `base:badges` | 16×16，8 | [badges](../data/base/sprites/badges.json) | `GetBadgeIcon`，支持 BadgeDef |
| 头顶法术 | `base:spell_icons` | 16×16，8 | [effects](../data/base/sprites/effects.json) | `GetSpellIcon` |
| 飘字 | `base:text_icons` | 7×7，18 | [effects](../data/base/sprites/effects.json) | `GetTextIcon` |
| 图标粒子 | `base:specks` | 7×7，18 | [effects](../data/base/sprites/effects.json) | `GetSpeckIcon` |
| 水波、闪电、锁链、射线 | `base:effects` | 像素矩形 | [effects](../data/base/sprites/effects.json) | `GetSheetIcon`、`GetNamedFrame` |
| 英雄、怪物、召唤物 | 由实体指定 | 见各图集 | [warrior](../data/base/sprites/warrior.json)、[sewers_mobs](../data/base/sprites/sewers_mobs.json)、[sheep](../data/base/sprites/sheep.json) | `GetHeroAvatar`、`GetIdleFrame` |

- `frames` 使用从零开始的格坐标 `[x,y]`，`frame_columns` 为每行完整格数。大小 Buff 共用帧名，列数不同，按各自图集定位。动画的 `animations.*.frames` 使用按时间排序的数字序列。
- `regions` 使用左上角像素坐标与尺寸 `[x,y,width,height]`，同一图集内不得与 `frames` 重名。例子见 `base:effects` 的 `base:lightning`。
- 物品实例经 [ItemDisplayHelper](../src/Game/UI/ItemDisplayHelper.cs) 解析鉴定外观。药水等物品的背包轮廓、图鉴占位与角标分别取帧。`base:holder_scroll` 是占位轮廓，`base:scroll_holder` 是卷轴筒物品。
- 英雄职业标识使用 `GetHeroClassIcon`，英雄肖像使用 `GetHeroAvatar`。天赋和专精图集提供资源接口，图集条目不代表已实现对应职业或技能。
- 区域的 `terrain_theme_id` 指向地形图集。四个后续区域继承 [下水道布局](../data/base/sprites/sewers_environment.json)，覆盖地形、水面和设施贴图。修改公共帧坐标会影响继承它的大区。

## 按钮

底板由控件用途和同组样式决定。即使使用同一张图标，不同位置也可以有不同的底板。

| 位置 | 做法 |
|---|---|
| 主菜单“关于”、损坏存档行、删除存档 | 保留各组原有的 Chrome，图标与文字共用一个按钮 |
| 图鉴指南页签 | 与相邻页签共用底板和状态样式，即使按钮只显示图标 |
| 带文字的勾选行 | 整行使用灰底，Checked 和 Unchecked 只表示当前状态 |
| 选角详情、排行分数说明、炼金清空与重复、添加能量、取消瞄准 | 直接用 `CreateIconButton` 或 `CreateCloseButton`，图标本身接收点击，无额外底板 |

组合按钮使用 `CreateStyledButton` 或 `ApplyButtonChrome`。独立图标按钮的点击区可以大于图像，图像居中并保留悬停与按压反馈。Mod 图标通过 `GetIcon(id, scale)` 或 `[sprite ui:demo:star]` 引用。

## 特效与人工检查

[物品特效组合](../data/base/sprite_effects/items.json) 与物品定义分开维护，[附魔特效组合](../data/base/enchantment_effects/default.json) 提供 `base:default` 默认组合与按附魔 ID 覆写。[ItemVisualEffects](../src/Game/Rendering/ItemVisualEffects.cs) 先按物品 ID 查组件，有有效附魔时再合并对应附魔（或 `base:default`）的组件，重复组件只生效一次。图鉴的附魔占位图仅使用附魔组合。

- `base:enchantment_glow` 仅从附魔的 `color_hex` 和 `is_curse` 取得颜色与周期，以原版三角波混合染色，缺少附魔时不生效；小闪点与地面微粒闪烁由独立组件 `base:twinkle_sparkle` 控制，默认附魔不启用。
- [摆动组件](../data/base/swing_components/items.json) 围绕独立裁图的中心竖轴转动。物品指定的摆动优先于附魔默认摆动。角标和点击区固定。
- 地图事件的射线由 `VanillaFxFactory.SpawnWorldFlare` 创建。物品和附魔预览均无光环。

| 组件 ID | 周期 | 单侧最大角度 | 节奏与默认用途 |
|---|---:|---:|---|
| `base:swing_3d_smooth` | 3 秒 | 42° | 正弦往返，附魔默认使用 |
| `base:swing_3d_lively` | 2.4 秒 | 42° | 快速经过正面，在两端舒缓转向，钢制手枪使用 |
| `base:swing_3d_gentle` | 4 秒 | 28° | 小幅慢摆，正面停留更久，可选 |

| 人工检查场景 | 预期 |
|---|---|
| 未挂组件的普通物品、仅强化或降级、仅祝福或诅咒状态 | 无附魔发光和摆动，等级文字与背景照常显示 |
| `base:steel_handgun` | 未附魔时在背包和详情中仅摆动，无闪光或粒子。附魔后增加闪光，摆动速度和幅度不变 |
| 有附魔、刻印或诅咒附魔的装备 | 地面、快捷栏、背包共用附魔颜色。背包、装备格和物品详情持续摆动，地面与快捷栏图标不摆动 |
| 图鉴附魔页 | 已解锁武器和护甲占位图按各自附魔闪光，详情同时闪光和摆动，周围无光环。未解锁项保持暗色，切换条目不残留上一个效果 |
| 信息窗复用 | 查看带附魔物品后查看普通物品、怪物或地形，之前的材质消失。排行榜详情按快照还原附魔，炼金配方详情仅使用物品定义可确定的效果 |
| 背包物品有透明孔洞 | CanvasItem 着色器按投影覆盖率混合正面和较暗的侧面。检查孔洞内沿、细线和最外侧像素，转动时应连续变化，无相邻格串色 |
| 换手指示器 | 仅双手均装备且允许换手时，在侧边动作组最下方显示灰色标签。主手居中，副手半尺寸叠在右下角。点击后大小图和提示互换，翻转界面后副手仍在右下角，卸下任一件后标签消失 |
| 设置、炼金、主菜单、存档、图鉴 | 同组按钮底板一致，独立图标没有额外底板，悬停、按压和点击区可用 |
| 从第 5、10、15、20 层下楼再上楼 | 地形、门、水面和大区曲目双向切换。第 5 层使用 Boss 曲，第 26 层沿用大厅主题 |

## 音乐与 Mod 入口

[tracks.json](../data/base/music/tracks.json) 注册 Ogg Vorbis 曲目。[AudioManager](../src/Game/Audio/AudioManager.cs) 按 ID 查表，菜单使用 `base:theme_1`。区域用 `bgm_id`，Boss 层优先使用 `extra.boss_bgm_id`。每次播放一首循环曲目，曲库中的其他曲目可由数据包引用。详细注册方式见 [Mod 指南](modding_guide.md)。
