/**
 * 水道横竖随机，中央保留静态定义中的木桥。
 * @param {object} room 房间的只读快照。
 * @returns {object[]} 局部坐标下的水面格。
 */
function channel(room) {
    const horizontal = room.randomInt(2) === 0;
    const radius = Math.floor((horizontal ? room.width : room.height) / 2);
    const cells = [];
    for (let i = -radius; i <= radius; i++) {
        if (i === 0) continue;
        cells.push({ x: horizontal ? i : 0, y: horizontal ? 0 : i, tile: "deep_water" });
    }
    return cells;
}

/**
 * 保留中央通道和尽头的真箱，随机交换食物与机关所在的侧廊。
 * @param {object} room 正 Y 朝向房间深处，入口在负 Y 一侧。
 * @returns {object} 两列石像和侧廊内容，另在普通区投放一瓶浮空药剂。
 */
function columns(room) {
    const side = room.randomInt(2) === 0 ? -1 : 1;
    const cells = [
        { x: -1, y: -1, tile: "statue" },
        { x: 1, y: -1, tile: "statue" },
        { x: -1, y: 1, tile: "statue" },
        { x: 1, y: 1, tile: "statue" },
        { x: 2 * side, y: 1, item_id: room.params.bonus },
        { x: -2 * side, y: 1, trap: "gripping" }
    ];
    return {
        cells,
        supplies: [{ item_id: room.params.solution, chest: room.depth > 4 }]
    };
}

mod.registerRoomPainter("example_rooms:channel", channel);
mod.registerRoomPainter("example_rooms:columns", columns);
