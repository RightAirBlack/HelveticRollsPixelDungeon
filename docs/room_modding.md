# 房间定义与 JS 画笔

把 [example_rooms](../examples/mods/example_rooms/) 整个目录放进模组管理页显示的目录，启用并保存。下水道 1–4、监狱 6–9、洞穴 11–14、城市 16–19 和大厅 21–24 层共用特殊房、隐藏房、炼金房和井坑房表。前两区另支持普通房画笔。已生成的楼层保留原有布局。

示例的水道按房间宽高随机横放或竖放，储藏室有铁门、真箱和两条侧廊，隐藏花圃只用 JSON。房间参与随机抽取，单层可能遇不到。调试普通房时可以提高 `weight`，并把 `size` 设为 3。

## 最小房间

在自己的 Mod 的 `rooms/cache.json` 写入下面的定义。一个文件可放一个对象或对象数组。ID 使用自己的命名空间。支持 [Mod 指南](modding_guide.md) 中的 `copy_from` 和 `merge_mode`。补丁里的 `cells` 会整体替换旧数组。

```json
{
  "id": "my_mod:cache",
  "pool": "secret",
  "size": 5,
  "cells": [
    { "x": -1, "y": 0, "tile": "statue" },
    { "x": 1, "y": 0, "tile": "statue" },
    { "x": 0, "y": 1, "random_loot": true, "chest": true }
  ]
}
```

生成器放置暗门，旋转房间，让两尊石像之间的空隙正对入口。箱内奖励按本层掉落表抽取，独立于普通掉落，箱子不会变成宝箱怪。

## 选择房间

| `pool` | 选取规则 |
| --- | --- |
| `ordinary` | 按权重从能放进当前空间的房型中抽取。楼梯厅、成组牢区等有固定用途的空间由区域布局保留。 |
| `equipment`、`consumable` | 分别按权重无放回洗牌，再交错组成跨区队列。从符合条件的前三项按 60%、30%、10% 抽取，缺少的名额归最后一项。选中后移到队尾。 |
| `secret` | 独立的隐藏房队列，自动配置暗门。 |
| `laboratory` | 每区第 3 或第 4 层有一次加权选择。自定义炼金房应自行放置炼金釜。 |
| `pit` | 上层抽到断井后，按下一层的条件与权重选坑房。留空中心格供落地，出口只能从里面开。 |

- `regions` 是区域 ID 数组。省略或空数组允许所有已接入区域。`min_depth` 与 `max_depth` 按绝对层号筛选，包含两个端点。
- `weight` 为 0–10000 的整数，默认 1，0 停用。队列中权重影响初始顺序，每次抽取仍按队列位置决定。同层特殊房不能重复，设置相同 `exclusive_group` 的特殊房互斥。
- `entrance` 默认 `normal`。选 `iron` 会自动在普通区域提供铁钥匙。普通房、暗门房、坑房使用默认入口。
- 自定义布局使用默认的 `painter` 值 `pattern`。可参考[基础房表](../data/base/rooms/rooms.json)复用原生画笔。原生特殊房尺寸固定，脚本只能返回补给，不能写入格子；原生普通房（`plain`、`water`、`grass`、`guard`）不支持 `script_id`。
- `pattern` 普通房可设置 `preserve_floor: true` 保留内部空地板，避免后续水草、陷阱或解谜物资覆盖未显式声明的区域。

### 指定同层解谜物资

在房间 JSON 中写 `supplies`。每条物资独占一个无需开锁、搜索或跳坑就能到达的普通区落点，不占普通掉落名额。铁门和水晶宝库自身的钥匙仍自动提供。下面的图书室在房外生成一瓶液火和一个装有两份口粮的普通箱。

```json
{
  "id": "my_mod:archive",
  "pool": "consumable",
  "entrance": "barricade",
  "supplies": [
    { "item_id": "base:potion_liquid_flame" },
    { "item_id": "base:ration", "quantity": 2, "chest": true }
  ],
  "cells": [{ "x": 0, "y": 2, "random_loot": true }]
}
```

- 每间最多 8 条。`quantity` 默认 1，可堆叠物品最多 999，禁止投放各类钥匙。只需一件散落物资时可简写成 `"supply_id": "base:potion_liquid_flame"`，与 `supplies` 二选一。
- `chest` 默认为 `false`。设为 `true` 时优先使用无锁真箱，没有安全箱位时散落。普通房不能申请额外解谜物资。
- 路障、毒气室和陷阱房必须有非空补给（静态定义与 JS 动态返回值均不可为空）。引擎检查物品引用，作者负责选择可解题的物品。特殊房提供浮空药剂时，局部连通检查允许跨越裂隙。
- JS 画笔可以返回 `{ cells, supplies }`。省略 `supplies` 沿用静态列表，传入数组则整批替换。布局和物资一起校验，失败时一起回退。可用 `room.depth`、`room.regionId` 和 `room.randomInt(max)` 决定本次生成的机关及其解法。

以下画笔从第 6 层开始将液火放进普通箱。在上面的房间中增加 `"script_id": "my_mod:archive"` 即可使用。

```js
/**
 * @param {object} room 房间快照。
 * @returns {object} 路障解法和口粮的完整列表。
 */
mod.registerRoomPainter("my_mod:archive", room => ({
    supplies: [
        { item_id: "base:potion_liquid_flame", chest: room.depth >= 6 },
        { item_id: "base:ration", quantity: 1 + room.randomInt(2) }
    ]
}));
```

### 区域参数

五大区从第 2 层起的普通层各抽一次楼层感觉。深渊、流水、草木、黑暗、广阔、陷阱、隐秘各占 1/14，其余 1/2 无特殊感觉。广阔和深渊已合并到这次抽取，原先的 `large_chance` 与 `abyss_chance` 不再使用。隐秘层在区域密室配额之外再抽一间，普通路线也可能需要搜索。

下水道与监狱默认生成中层，抽到广阔时使用大层尺寸。下水道中层使用 `middle_width` 和 `middle_height`，监狱中层使用 `middle_width` 作为边长。这些尺寸位于 `generation` 下，布局会留出小幅随机余量和大房间所需空间。

五区的 `generation.room_schedule.chest_chance` 默认为 0.75，包含普通拟态的抽取区间。金锁箱按装备另抽。无安全箱位时物品散落。房内奖励和解谜物资使用各自的容器设置。

### 整间使用同一种陷阱

内建画笔 `minefield` 使用 7×7 的房间，首尾两行留空，远端放真箱。设置 `supplies` 提供解谜药剂。`minefields` 数组必须有一条省略 `region_id` 的默认配置，同一区域最多一条覆盖配置。每个 `traps` 条目占一个抽签名额，`chasm: true` 会额外加入一个裂隙名额。基础包在监狱使用夹伤、毒镖、爆炸和裂隙四选一，其他区域使用夹伤、传送和羊群三选一。

## 坐标与内容

`size` 取 3–13 的奇数。`pattern` 普通房默认 3，表示最小可写边长（实际可写尺寸由布局决定，外圈保留供通行）；原生普通房可省略（忽略特殊房的 7×7 限制）。特殊房默认 7，表示不含墙的正方形边长。每格相对房心 `(0, 0)` 编址，7 格宽的横坐标范围是 −3 到 3。普通房的正 X 向右，正 Y 向下。特殊房会随门旋转，入口总在负 Y 侧，正 Y 指向房间深处。

每格必须有整数 `x` 和 `y`，并支持**底层地形（`tile`）+ 至多一项表层内容**的正交叠加（例如在水面放怪或高草中藏宝；陷阱仅支持可通行地面/草地/牢房地板，且禁止直接放在不可通行地形上）。

| 字段 | 可用值 |
| --- | --- |
| `tile` | `floor`、`grass`、`high_grass`、`water`、`deep_water`、`wooden_bridge`、`wall`、`statue`、`chasm`、`cell_floor`、`cage` |
| `trap` | `gripping`、`teleport`、`flock`、`chilling`、`shocking`、`toxic`、`burning`、`poison_dart`、`worn_dart`、`alarm`、`ooze`、`confusion`、`summoning`、`gateway`、`geyser`、`explosive`。默认可见，`hidden: true` 可隐藏。 |
| `item_id` | 普通物品 ID（禁止投放各类钥匙）。可堆叠物品支持 `quantity`，范围 1–999。 |
| `random_loot` | 设为 `true` 从楼层掉落表抽取。此字段、`item_id` 与 `prize_category` 都能配合容器字段放入箱子，也可设 `quality: true` 抽优质装备。 |
| `prize_category` | 按品类随深度分阶抽取：`weapon`、`armor`、`missile`、`wand`、`ring`、`artifact`。 |
| `chest` / `chest_state` | `chest: true` 等价 `chest_state: "closed"`；`chest_state` 可显式指定 `closed`、`remains`、`locked`、`crystal`。 |
| `facility_id` | 设施 ID。门由布局管理，箱子用掉落格的容器字段。可通行装饰/机关设施不会阻挡房间连通校验。 |
| `mob_id` | 非首领怪物 ID。在楼层普通布怪之外额外生成。 |

## 使用脚本

在房间定义中设置 `"script_id": "my_mod:pond"`，按需添加 `"params": { "water": "water" }`。在 `scripts/rooms.js` 注册同名函数。清单显式列出脚本时需包含该文件。

```js
/**
 * 将小水池随机放在左侧或右侧。
 * @param {object} room 只读房间快照。
 * @returns {object[]} 需补画的格子。
 */
mod.registerRoomPainter("my_mod:pond", room => {
    const x = room.randomInt(2) === 0 ? -1 : 1;
    return [{ x, y: 0, tile: room.params?.water ?? "water" }];
});
```

画笔收到 `id`、`regionId`、`depth`、可写尺寸 `width` 和 `height`、单入口标记 `hasEntrance`、`seed`、本层感觉 `feeling`（`none` / `water` / `grass` / `dark` / `large` / `traps` / `secrets` / `chasm`）、`params`，以及独立确定性随机工具 `randomInt(max)`、`chance(p)` 与 `pick(list)`。没有参数时 `params` 为 `null`。随机函数使用该次画笔调用的独立种子。地图重试可能多次调用画笔。为保证同种子可重放，请避免依赖全局计数、系统时间或 `Math.random()`。绘制期间无法调用 `game.*`。

脚本同步返回格子数组或包含 `cells`、`supplies` 的对象。**注意**：输入 `room` 属性为 `camelCase`，而返回值内所有字段名须严格使用 `snake_case`（与 JSON 一致）；省略 `cells` 可保留静态格子，但显式传 `cells: null` 会导致反序列化校验失败。同一批次不能重复坐标，脚本可以覆盖静态定义中的格子。数组最多包含 `width * height` 格，整个返回值序列化后上限为 65536 个字符。

静态数据在加载时校验。画笔提交前检查范围、内容引用、入口和四向连通性。箱子与设施按占位处理，必须能走到旁边。陷阱按可通行地面计算，缺少浮空药剂时裂隙按不可通行计算。无效脚本结果整批丢弃，默认记录脚本诊断并保留静态布局。严格模式会抛出错误。未启用脚本宿主时只使用静态布局。
