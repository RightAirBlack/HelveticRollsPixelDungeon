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
 * 保留中央通道与尽头真箱，以横向裂隙隔开前后两区，并随机交换食物与机关所在的侧廊，
 * 让普通区投放的浮空药剂成为跨越裂隙的解法。
 * @param {object} room 正 Y 朝向房间深处，入口在负 Y 一侧。
 * @returns {object} 裂隙桥段、两列石像和侧廊内容，另在普通区投放浮空药剂。
 */
function columns(room) {
    const side = room.randomInt(2) === 0 ? -1 : 1;
    const cells = [
        { x: -1, y: -1, tile: "statue" },
        { x: 1, y: -1, tile: "statue" },
        { x: -1, y: 2, tile: "statue" },
        { x: 1, y: 2, tile: "statue" },
        { x: 2 * side, y: 2, item_id: room.params?.bonus ?? "base:ration" },
        { x: -2 * side, y: 2, trap: "gripping" }
    ];
    for (let x = -3; x <= 3; x++) {
        cells.push({ x, y: 0, tile: "chasm" });
    }
    return {
        cells,
        supplies: [{ item_id: room.params?.solution ?? "base:potion_levitation", chest: room.depth > 4 }]
    };
}

mod.registerRoomPainter("example_rooms:channel", channel);
mod.registerRoomPainter("example_rooms:columns", columns);
