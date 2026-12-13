# 《瑞士卷的像素地牢》Mod 开发指南

本指南面向《瑞士卷的像素地牢（Helvetic Roll's Pixel Dungeon）》的 Mod 作者，完整说明纯数据驱动 JSON、高清贴图缩放、`Facility` 不可移动立体设施、多语言与 BBCode 富文本，以及基于 **Jint** 的安全 JavaScript 脚本扩展方式。

工作区内有两个可独立安装的示例。把对应文件夹复制到主菜单「模组管理」页面底部显示的目录，确保每个文件夹的第一层有 `mod.json`。重新进入管理页，启用后选择「保存并应用」。

- [例子装备包](../examples/mods/example_equipment/) 的 `items/` 用 `copy_from` 继承基础装备。启用后新建战士，背包里会有例子剑、例子枪和例子法杖。旧存档不会补发。示例的 `heroes/warrior.json` 会整体替换初始背包数组，多个包修改该数组时，以最后加载的包为准。
- [瑞士卷示例扩展包](../examples/mods/swiss_roll_sample_mod/) 演示物品、怪物、设施、高清贴图和脚本。可同时安装两个包，调整顺序后通过信息按钮查看当前实际加载序号。

---

## 1. Mod 目录与跨平台导入路径（桌面 + 安卓）

游戏启动时会自动创建并扫描 `user://mods/<mod_id>/` 目录下的外部 Mod，无需重新编译游戏本体。

- **桌面端（Windows）**：`%APPDATA%\Godot\app_userdata\瑞士卷的像素地牢\mods\<mod_id>\`
- **安卓端（免 Root）**：游戏内部使用 `ProjectSettings.GlobalizePath("user://mods")` 映射到应用专属外部存储目录（通常为 `Android/data/<包名>/files/mods/<mod_id>/`）并结合 `System.IO.Directory` 扫描子目录，玩家无需 Root 权限即可直接用系统文件管理器放入 Mod 文件夹。

一个典型的 Mod 目录结构：
```text
user://mods/my_awesome_mod/
├── mod.json                # 必需，Mod 元数据与依赖清单
├── stats/*.json            # 可选，自定义属性定义
├── regions/*.json          # 可选，大区配置
├── heroes/*.json           # 可选，英雄定义
├── mobs/*.json             # 可选，怪物定义
├── items/*.json            # 可选，武器/护甲/药水/卷轴/食物/投掷物
├── facilities/*.json       # 可选，不可移动立体设施定义
├── buffs/*.json            # 可选，状态效果定义
├── loot_tables/*.json      # 可选，掉落表
├── sprites/*.json          # 可选，图集切片与分辨率无关缩放配置
├── richtext/*.json         # 可选，语义富文本样式覆盖
├── i18n/                   # 可选，zh_CN.json / en_US.json 等
├── assets/                 # 可选，Mod 自带高清 PNG 贴图
└── scripts/*.js            # 可选，Jint JavaScript 扩展脚本
```

---

## 2. `mod.json` 清单与合并策略

```json
{
  "id": "swiss_roll_sample",
  "name": "瑞士卷示例扩展包",
  "version": "1.0.0",
  "author": "HelveticRoll",
  "description": "示例 Mod",
  "load_order": 10,
  "dependencies": [],
  "scripts": ["scripts/swiss_roll.js"],
  "enabled": true
}
```

- **命名规范**：所有实体的 `id` 必须使用 `命名空间:本地名`（例如 `swiss_roll_sample:cream_slime`），按序数区分大小写。
- **合并模式（`merge_mode`）**：
  - 省略或 `"replace"`：若 ID 已存在，整体替换原实体；
  - `"patch"`：对已有实体做 **JSON 字段级深度合并**，仅覆盖声明的字段，未写字段保留原值（适合微调原版怪物血量或武器数值）。
- **加载顺序**：基础包固定最先加载。每轮从依赖已满足的启用项中选择列表位置最靠前的一项。未配置的包排在已配置项后，默认使用清单的 `enabled`，按 `load_order` 升序排列，同值按 ID 排列。
- **保存与恢复**：玩家设置保存在 `user://mod-settings.json`，按模组 ID 匹配，不改动清单。返回会放弃未保存的更改。损坏的清单会被跳过并在管理页报告。缺失依赖、循环依赖或数据解析失败时，应用操作会保留原配置。如果启动时加载失败，游戏会暂时只加载基础包，可进入管理页调整后重新保存。

---

### 2.1 定义继承

同一类 Def 可用 `"copy_from": "命名空间:父项ID"` 继承，支持跨包、多级继承和前向引用。加载器先完成同 ID 的替换和补丁，再展开继承。子项必须声明自己的 `id`，嵌套对象按字段合并，数组、标量和显式 `null` 整体覆盖，最终结果仍须符合 Def 类型。父项缺失或循环引用会导致加载失败。

仅供复用的父项可标记 `"abstract": true`，它不会注册为游戏实体，该标记也不会传给子项。例如四个标准袋子从 `base:standard_bag` 继承容量和通用动作，各自覆盖 `bag.tab_order` 和收纳规则。

物品默认先显示放下、扔出，再显示专属动作。`can_throw: false` 单独移除扔出，`can_drop: false` 同时移除两者。整袋操作会检查袋内成员的对应限制。`default_action` 仍单独决定默认动作和快捷栏用途。

## 3. 数据模块与高清贴图缩放

### 3.1 高清贴图与分辨率无关缩放（`sprites/*.json`）
在 `SpriteSheetDefinition` 中配置双模式缩放字段，允许 `16×16`、`32×32`、`64×64`、`64×128` 任意分辨率贴图等比锚定到标准地牢格内：
- `pixels_per_tile`（默认 `16.0`）：源图多少像素对应 1 个逻辑格（`64×64` 贴图设为 `64` 即精确占 `1×1` 格，不会在地图上显得大一圈）；
- `scale`（默认 `[1.0, 1.0]`）：视觉额外缩放倍率；
- `target_size_tiles`（可选 `[w, h]`）：强行指定最终占用的逻辑格数；
- `pivot`（默认 `[0.5, 1.0]`）：排序锚点（默认底边居中），配合 Y-Sort 层自然前后遮挡；
- `offset_tiles`（默认 `[0.0, 0.0]`）：微调偏移。

> 若需要把类似原版大区图集转为本项目的 `256×144`（9×16）紧凑 `terrain_tiles.png` 与 `16×32` `facilities/*.png`，可使用工具脚本 `uv run --python 3.14 tools/asset_converter/convert_assets.py --region <name> ...`。

### 3.2 `Facility` 不可移动立体设施（`facilities/*.json`）
将雕像、门、高草、路障、展示台等抽象为 `FacilityDefinition`（支持多 `states` 切换通行性与遮挡视野，如开关门、踩平高草），与怪物、英雄共同进入 Godot `YSort` 层自动排序。

---

## 4. i18n 与语义富文本（BBCode）
- 语言文件 `i18n/zh_CN.json`、`i18n/en_US.json` 支持嵌套 JSON 或扁平 `"a.b.c"` 键，多 Mod 同名键按加载顺序覆盖。
- 支持命名占位符 `{name}`、`{damage}`、回退链：`当前语言` -> `en_US` -> `原样 key`。
- 文本中可使用语义标签（映射规则见 `data/base/richtext/styles.json`）：
  - `<dmg>...</dmg>`、`<heal>...</heal>`、`<item>...</item>`、`<mob>...</mob>`、`<warn>...</warn>`、`<buff>...</buff>`，最终转为 Godot 原生 `RichTextLabel` BBCode 渲染。

---

## 5. 内置 `behavior_id` 清单

| 类别 | `behavior_id` | 常用 `params` 参数 | 说明 |
| --- | --- | --- | --- |
| 英雄初始化 | `warrior_rules` | `capacity`, `xp_base`, `xp_per_level`, `level_heal`, `hungry_at`, `starving_at`, `hunger_per_time`, `hungry_buff_id`, `starving_buff_id`, `natural_buff_id` | 两档饥饿效果使用不同 ID，省略 `hungry_buff_id` 时沿用 `base:hungry` |
| 物品使用 | `heal_hp` | `amount` | 立即治疗固定生命 |
| 物品使用 | `restore_hunger` | `amount` | 恢复饱食度 |
| 物品使用 | `upgrade_equipment` | `amount` | 升级目标武器/护甲 |
| 物品使用 | `identify_item` | `{}` | 鉴定目标物品 |
| 物品使用 | `apply_buff_on_use` | `buff_id` | 施加指定 Buff |
| 物品使用 | `increase_stat` | `stat_id`, `amount` | 永久增加指定属性 |
| 投掷命中 | `throw_damage` | `min`, `max` | 投掷命中敌人造成伤害 |
| 怪物 AI | `standard_ai` | `flee_fraction` | 通用巡逻/追猎/低血逃跑 |
| 怪物 AI | `goo_boss_ai` | 见 `data/base/mobs/goo.json` | 粘咕蓄力预警、踩踏与水回血 |
| 怪物受击/命中 | `chance_apply_buff_on_hit` | `chance`, `buff_id` | 命中概率附加 Buff |
| 怪物受击/命中 | `split_on_hit` | `mob_id` 等 | 受物理伤害分裂 |
| Buff 效果 | `ooze_dot` | `damage` | 渗液腐蚀，入水立即清除 |
| Buff 效果 | `bleeding_dot` | `initial`, `decay` | 流血伤害逐回合递减 |
| Buff 效果 | `starving_dot` | `interval`, `damage` | 饥饿掉血 |
| Buff 效果 | `regeneration` | `interval`, `amount`, `blocked_by_tag` | 自然恢复生命 |

---

## 6. Jint JavaScript 脚本扩展与安全沙箱

如果未在 `mod.json` 中声明 `scripts` 数组，加载器默认按字典序扫描 Mod 下 `scripts/*.js`。

### 6.1 沙箱安全红线
1. **每个 Mod 拥有独立 `Jint.Engine`**：全局变量与原型链互不污染。
2. **禁止 CLR 反射与文件访问**：禁止调用任何 `.NET` / `System.*` 类型；`Strict(true)`、单次调用限制 **250 ms 超时 / 50,000 条语句 / 64 层递归 / 16 MiB 内存**。
3. **纯 DTO / 整型 ID 边界**：引擎层与表现层严禁传递 `Godot.Node` 或 C# 可变领域对象，JS 仅通过整型的 `actorId`/`facilityId` 与冻结的 DTO 快照和 `game.*` 交互。
4. **容错隔离**：运行时脚本异常或超时将被捕获并记录到 `ModScriptHost.Diagnostics`，不会崩溃主游戏循环。

### 6.2 可用全局接口（`mod.*` & `game.*`）

#### 注册自定义行为（无缝接入 JSON `behavior_id`）
```javascript
mod.registerItemBehavior("my_mod:my_use", {
    canUse(ctx) { return true; },
    use(ctx) {
        // ctx: { actorId, itemId, itemInstanceId, targetItemId, targetItemInstanceId, targetMobId, params }
        game.heal(ctx.actorId, ctx.params.amount || 5);
    }
});

mod.registerMobBehavior("my_mod:boss_skill", {
    takeTurn(ctx) { return false; }, // 返回 true 表示已处理完本回合
    onHit(ctx) {},
    onDamaged(ctx) {},
    onDeath(ctx) {}
});

mod.registerBuffBehavior("my_mod:custom_dot", {
    apply(ctx) {},
    tick(ctx) {},
    onTerrain(ctx) {},
    remove(ctx) {}
});

mod.registerFacilityBehavior("my_mod:altar", {
    onInteract(ctx) {
        // ctx: { actorId, facilityId, defId, x, y, params }
        game.giveItem(ctx.actorId, "base:ration", 1);
    }
});
```

#### 只读事件与可改写拦截钩子
- `mod.onEvent(eventName, fn)`：监听核心 `EventBus` 只读事件快照（如 `"CombatEvent"`、`"FloorChangedEvent"`、`"HealthChangedEvent"`）。
- `mod.onBeforeDamage(ctx => ...)`：伤害扣血前拦截，`ctx` 含 `{ attackerId, targetId, damage, damageType, cancelled }`，可改写 `ctx.damage` 或设置 `ctx.cancelled = true`。
- `mod.onBeforeTurn(ctx => ...)`：角色行动前拦截，`ctx` 含 `{ actorId, cancelled }`。
- `mod.onBeforeItemUse(ctx => ...)`：使用/投掷物品前拦截，`ctx` 含 `{ actorId, itemId, targetMobId, cancelled }`。

#### 核心状态操作与查询（`game.*`）
- 修改：`game.dealDamage(targetId, amount, sourceId, damageType)`、`game.heal(targetId, amount)`、`game.applyBuff(targetId, buffId, duration)`、`game.spawnMob(mobId, x, y)`、`game.giveItem(actorId, itemId, count)`
- 日志与随机：`game.log(textOrKey)`、`game.logKey(key, argsObj)`、`game.randomInt(minInclusive, maxExclusive)`（复用当前局确定性 `SeededRandom`）
- 只读查询快照：`game.getHero()`、`game.getActor(id)`、`game.getTile(x, y)`、`game.getFacilityAt(x, y)`、`game.findNearestFacility(x, y, tagOrDefId)`
