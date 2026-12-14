# 房间定义与 JS 画笔

把 [example_rooms](../examples/mods/example_rooms/) 整个目录放进模组管理页显示的目录，启用并保存。新生成的下水道 1–4 层和监狱 6–9 层会从合并后的房间表选房。已有楼层会保留已生成的地形、设施、物品和角色。首领层与其他区域沿用各自的生成器。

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
| `laboratory` | 下水道 3 或 4 层、监狱 8 或 9 层各有一次加权选择。自定义炼金房应自行放置炼金釜。 |
| `pit` | 上层抽到断井后，按下一层的条件与权重选坑房。留空中心格供落地，出口只能从里面开。 |

- `regions` 是区域 ID 数组。省略或空数组允许所有已接入区域。`min_depth` 与 `max_depth` 按绝对层号筛选，包含两个端点。
- `weight` 为 0–10000 的整数，默认 1，0 停用。队列中权重影响初始顺序，每次抽取仍按队列位置决定。同层特殊房不能重复，设置相同 `exclusive_group` 的特殊房互斥。
- `entrance` 默认 `normal`。选 `iron` 会自动在普通区域提供铁钥匙。选 `barricade` 必须填写 `supply_id`，如 `base:potion_liquid_flame`。普通房、暗门房、坑房使用默认入口。
- `supply_id` 为特殊房额外指定一件放在普通区域的物品。生成器检查物品引用，作者负责选择能解题的物品。
- 自定义布局使用默认的 `painter` 值 `pattern`。基础包中的断井、水晶宝库、毒气室等沿用原生机关，可参考[基础房表](../data/base/rooms/rooms.json)复用原生画笔。原生画笔有固定尺寸，不能叠加 `cells` 或 `script_id`。

### 整间使用同一种陷阱

内建画笔 `minefield` 使用 7×7 的房间，首尾两行留空，远端放真箱。设置 `supply_id` 提供解谜药剂。`minefields` 数组必须有一条省略 `region_id` 的默认配置，同一区域最多一条覆盖配置。每个 `traps` 条目占一个抽签名额，`chasm: true` 会额外加入一个裂隙名额。基础包在监狱使用夹伤、毒镖、爆炸和裂隙四选一，在下水道使用夹伤、传送和羊群三选一。

## 坐标与内容

`size` 取 3–13 的奇数。普通房默认 3，表示最小可写边长。实际可写尺寸由布局决定，外圈保留供通行。特殊房默认 7，表示不含墙的正方形边长。每格相对房心 `(0, 0)` 编址，7 格宽的横坐标范围是 −3 到 3。普通房的正 X 向右，正 Y 向下。特殊房会随门旋转，入口总在负 Y 侧，正 Y 指向房间深处。

每格必须有整数 `x` 和 `y`，并选择下表中的一种内容。

| 字段 | 可用值 |
| --- | --- |
| `tile` | `floor`、`grass`、`high_grass`、`water`、`deep_water`、`wooden_bridge`、`wall`、`statue`、`chasm`、`cell_floor`、`cage` |
| `trap` | `gripping`、`teleport`、`flock`、`chilling`、`shocking`、`toxic`、`burning`、`poison_dart`、`alarm`、`ooze`、`confusion`、`summoning`、`gateway`、`geyser`、`explosive`。默认可见，`hidden: true` 可隐藏。 |
| `item_id` | 普通物品 ID。可堆叠物品支持 `quantity`，范围 1–999。 |
| `random_loot` | 设为 `true` 从楼层掉落表抽取。此字段和 `item_id` 都能配合 `chest: true` 放入真箱。 |
| `facility_id` | 设施 ID。门由布局管理，箱子用物品格的 `chest` 字段。 |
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
    return [{ x, y: 0, tile: room.params.water }];
});
```

画笔收到 `id`、`regionId`、`depth`、可写尺寸 `width` 和 `height`、单入口标记 `hasEntrance`、`seed`、`params` 及 `randomInt(max)`。没有参数时 `params` 为 `null`。随机函数返回从 0 到 max−1 的整数，使用该次画笔调用的独立种子。地图重试可能多次调用画笔。为保证同种子可重放，请避免依赖全局计数、系统时间或 `Math.random()`。绘制期间无法调用 `game.*`。

脚本同步返回格子数组，字段与 JSON 的 `cells` 一致。同一批次不能重复坐标，脚本可以覆盖静态定义中的格子。数组最多包含 `width * height` 格，序列化后上限为 65536 个字符。

静态数据在加载时校验。画笔提交前检查范围、内容引用、入口和四向连通性。箱子与设施按占位处理，必须能走到旁边。陷阱按可通行地面计算，裂隙按不可通行计算。无效脚本结果整批丢弃，默认记录脚本诊断并保留静态布局。严格模式会抛出错误。未启用脚本宿主时只使用静态布局。
