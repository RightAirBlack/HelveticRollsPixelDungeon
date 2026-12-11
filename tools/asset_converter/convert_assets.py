# /// script
# requires-python = ">=3.11"
# dependencies = [
#   "pillow>=10.0.0",
# ]
# ///
"""
瑞士卷的像素地牢（Helvetic Roll's Pixel Dungeon）离线资产转换与导入工具。

功能：
1. 将原版 16x16 固定网格图集（tiles_<region>.png）中分散绘制在两处的立体物件
   （下半截 RAISED_* 与上半截 *_OVERHANG）垂直拼合为完整连续的 16x32 独立设施 PNG；
2. 保留各区域规整的地形/16 向墙体瓦片图集（terrain_tiles.png）与水面纹理（water.png）；
3. 全量导入 sprites/、interfaces/（存在 *_rt.png 重制版时优先采用并去除 _rt 后缀）、
   effects/、splashes/、sounds/、music/、fonts/ 到 assets/；
4. 生成机器可读的 docs/asset_catalog.json 供后续 Codex 阶段直接读取尺寸、重制版状态与缩放建议。

用法示例：
  uv run tools/asset_converter/convert_assets.py --all
  uv run tools/asset_converter/convert_assets.py --region custom --input path/to/tiles_custom.png --output assets/environment/custom
"""

from __future__ import annotations

import argparse
import json
import shutil
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from PIL import Image


# 原版图集每行 16 格，每格 16x16 像素；DungeonTileSheet.java 中 xy(x, y) 为 1-based 坐标。
TILE_SIZE = 16
SHEET_COLUMNS = 16


def xy(col_1_based: int, row_1_based: int) -> int:
    """将 DungeonTileSheet.java 的 1-based xy(x, y) 转换为 0-based 格子索引。"""
    return (col_1_based - 1) + SHEET_COLUMNS * (row_1_based - 1)


@dataclass(frozen=True)
class VerticalFacilitySpec:
    """描述一个由 upper (*_OVERHANG) + lower (RAISED_*) 垂直拼合的 16x32 立体设施。"""

    name: str
    lower_index: int
    upper_index: int
    category: str
    default_blocks_movement: bool
    default_blocks_vision: bool


# 严格对照 references/.../tiles/DungeonTileSheet.java 第 266-393 行的索引映射
FACILITY_SPECS: tuple[VerticalFacilitySpec, ...] = (
    VerticalFacilitySpec("door_closed", xy(1, 8) + 0, xy(1, 15) + 0, "door", True, True),
    VerticalFacilitySpec("door_open", xy(1, 8) + 1, xy(1, 15) + 1, "door", False, False),
    VerticalFacilitySpec("door_locked", xy(1, 8) + 2, xy(1, 15) + 0, "door", True, True),
    VerticalFacilitySpec("door_crystal", xy(1, 8) + 3, xy(1, 15) + 2, "door", True, False),
    VerticalFacilitySpec("alchemy_pot", xy(9, 8) + 0, xy(9, 15) + 0, "station", True, False),
    VerticalFacilitySpec("barricade", xy(9, 8) + 1, xy(9, 15) + 1, "obstacle", True, True),
    VerticalFacilitySpec("high_grass", xy(9, 8) + 2, xy(9, 15) + 2, "foliage", False, True),
    VerticalFacilitySpec("high_grass_alt", xy(9, 8) + 5, xy(9, 15) + 5, "foliage", False, True),
    VerticalFacilitySpec("furrowed_grass", xy(9, 8) + 3, xy(9, 15) + 3, "foliage", False, False),
    VerticalFacilitySpec("furrowed_grass_alt", xy(9, 8) + 6, xy(9, 15) + 6, "foliage", False, False),
    VerticalFacilitySpec("statue", xy(9, 8) + 8, xy(9, 15) + 8, "statue", True, False),
    VerticalFacilitySpec("statue_sp", xy(9, 8) + 9, xy(9, 15) + 9, "statue", True, False),
    VerticalFacilitySpec("region_deco", xy(9, 8) + 10, xy(9, 15) + 10, "deco", True, False),
    VerticalFacilitySpec("region_deco_alt", xy(9, 8) + 11, xy(9, 15) + 11, "deco", True, False),
)

# 5 个主大区及其对应的原版水面纹理文件名
REGION_WATER_MAP: dict[str, str] = {
    "sewers": "water0.png",
    "prison": "water1.png",
    "caves": "water2.png",
    "city": "water3.png",
    "halls": "water4.png",
}

COMMON_ENV_FILES: tuple[str, ...] = (
    "terrain_features.png",
    "visual_grid.png",
    "wall_blocking.png",
)


@dataclass(frozen=True)
class CompactTileSpec:
    """描述紧凑版 9x16 terrain_tiles.png 中每一个 16x16 瓦片的映射位置。"""

    target_index: int
    name: str
    group: str
    source_index: int


COMPACT_TERRAIN_ROWS = 9


def build_compact_terrain_layout() -> tuple[CompactTileSpec, ...]:
    """
    构建 9 行 x 16 列（256x144）紧凑版 terrain_tiles.png 布局：
    - 彻底剔除原版第 4~5 行平面模式冗余图，以及第 8~9、15~16 行所有半截立体设施（已移至 facilities/*.png）；
    - 仅保留地面、深渊、水 16 向边缘、墙体南立面、16 向墙顶、墙上沿及横向门槽。
    """
    specs: list[CompactTileSpec] = []

    def add(target_index: int, name: str, group: str, source_index: int) -> None:
        specs.append(CompactTileSpec(target_index, name, group, source_index))

    # Row 0 (0..15): 常规地面、草地、余烬、特殊地板与上下楼梯
    row0 = [
        (0, "floor", xy(1, 1) + 0),
        (1, "floor_alt_1", xy(1, 1) + 6),
        (2, "floor_alt_2", xy(1, 1) + 12),
        (3, "floor_deco", xy(1, 1) + 1),
        (4, "floor_deco_alt", xy(1, 1) + 7),
        (5, "grass", xy(1, 1) + 2),
        (6, "grass_alt", xy(1, 1) + 8),
        (7, "embers", xy(1, 1) + 3),
        (8, "embers_alt", xy(1, 1) + 9),
        (9, "floor_sp", xy(1, 1) + 4),
        (10, "floor_sp_alt", xy(1, 1) + 10),
        (11, "entrance", xy(1, 1) + 16),
        (12, "entrance_sp", xy(1, 1) + 22),
        (13, "exit", xy(1, 1) + 17),
        (14, "unlocked_exit", xy(1, 4) + 12),
        (15, "locked_exit", xy(1, 4) + 13),
    ]
    for idx, name, src in row0:
        add(idx, name, "ground", src)

    # Row 1 (16..25): 泉水、基座、深渊及其顶边拼接、横向门底垫与出口下沿
    row1 = [
        (16, "well", xy(1, 1) + 18),
        (17, "empty_well", xy(1, 1) + 19),
        (18, "pedestal", xy(1, 1) + 20),
        (19, "chasm", xy(9, 2) + 0),
        (20, "chasm_floor", xy(9, 2) + 1),
        (21, "chasm_floor_sp", xy(9, 2) + 2),
        (22, "chasm_wall", xy(9, 2) + 3),
        (23, "chasm_water", xy(9, 2) + 4),
        (24, "door_sideways_floor", xy(1, 8) + 4),
        (25, "exit_underhang", xy(1, 15) + 6),
    ]
    for idx, name, src in row1:
        add(idx, name, "special_ground_and_chasm", src)

    # Row 2 (32..47): 水 16 向地面拼接 (+1 top, +2 right, +4 bottom, +8 left)
    for mask in range(16):
        add(32 + mask, f"water_mask_{mask}", "water_edge", xy(1, 3) + mask)

    # Row 3..4 (48..79): 墙体南立面 (+1 open_right, +2 open_left)
    wall_face_groups = [
        ("raised_wall", 0),
        ("raised_wall_deco", 4),
        ("raised_wall_door", 8),
        ("raised_wall_bookshelf", 12),
        ("raised_wall_alt", 16),
        ("raised_wall_deco_alt", 20),
        ("raised_wall_door_alt", 24),
        ("raised_wall_bookshelf_alt", 28),
    ]
    for group_idx, (prefix, src_offset) in enumerate(wall_face_groups):
        base_target = 48 + group_idx * 4
        for mask in range(4):
            add(base_target + mask, f"{prefix}_{mask}", "wall_face", xy(1, 6) + src_offset + mask)

    # Row 5..7 (80..127): 16 向连续墙顶 (+1 open_right, +2 open_down_right, +4 open_down_left, +8 open_left)
    wall_internal_groups = [
        ("wall_internal", 0),
        ("wall_internal_deco", 16),
        ("wall_internal_wooden", 32),
    ]
    for group_idx, (prefix, src_offset) in enumerate(wall_internal_groups):
        base_target = 80 + group_idx * 16
        for mask in range(16):
            add(base_target + mask, f"{prefix}_{mask}", "wall_internal", xy(1, 10) + src_offset + mask)

    # Row 8 (128..143): 墙体上沿 (+1 open_down_right, +2 open_down_left) 与 4 种侧门门框下半截 (0..3,13)
    wall_overhang_groups = [
        ("wall_overhang", 0),
        ("wall_overhang_deco", 4),
        ("wall_overhang_wooden", 8),
    ]
    for group_idx, (prefix, src_offset) in enumerate(wall_overhang_groups):
        base_target = 128 + group_idx * 4
        for mask in range(4):
            add(
                base_target + mask,
                f"{prefix}_{mask}",
                "wall_overhang_and_side_door",
                xy(1, 13) + src_offset + mask,
            )

    for mask in range(4):
        add(
            140 + mask,
            f"door_sideways_frame_{mask}",
            "wall_overhang_and_side_door",
            xy(1, 14) + mask,
        )

    return tuple(specs)


COMPACT_TERRAIN_TILES: tuple[CompactTileSpec, ...] = build_compact_terrain_layout()


def build_terrain_tiles_layout_meta() -> dict[str, Any]:
    """生成写入 docs/asset_catalog.json 的标准 9x16 地形图集坐标与位掩码文档。"""
    return {
        "width": SHEET_COLUMNS * TILE_SIZE,
        "height": COMPACT_TERRAIN_ROWS * TILE_SIZE,
        "tile_size": TILE_SIZE,
        "columns": SHEET_COLUMNS,
        "rows": COMPACT_TERRAIN_ROWS,
        "groups": {
            "ground": {"row_range": [0, 0], "description": "常规地板、草地、余烬、特殊地板与出入口楼梯"},
            "special_ground_and_chasm": {"row_range": [1, 1], "description": "泉水、基座、深渊拼接与横向门底垫"},
            "water_edge": {
                "row_range": [2, 2],
                "base_index": 32,
                "bitmask": "+1 top, +2 right, +4 bottom, +8 left (相邻为非水陆地时置位)",
            },
            "wall_face": {
                "row_range": [3, 4],
                "bitmask": "+1 open_right, +2 open_left (南方非墙时显示墙体南立面)",
                "bases": {
                    "raised_wall": 48,
                    "raised_wall_deco": 52,
                    "raised_wall_door": 56,
                    "raised_wall_bookshelf": 60,
                    "raised_wall_alt": 64,
                    "raised_wall_deco_alt": 68,
                    "raised_wall_door_alt": 72,
                    "raised_wall_bookshelf_alt": 76,
                },
            },
            "wall_internal": {
                "row_range": [5, 7],
                "bitmask": "+1 open_right, +2 open_down_right, +4 open_down_left, +8 open_left",
                "bases": {
                    "wall_internal": 80,
                    "wall_internal_deco": 96,
                    "wall_internal_wooden": 112,
                },
            },
            "wall_overhang_and_side_door": {
                "row_range": [8, 8],
                "bitmask": "+1 open_down_right, +2 open_down_left (墙体上方地板的顶部透视边缘)",
                "bases": {
                    "wall_overhang": 128,
                    "wall_overhang_deco": 132,
                    "wall_overhang_wooden": 136,
                    "door_sideways_frame": 140,
                },
            },
        },
        "tiles": [
            {
                "name": spec.name,
                "index": spec.target_index,
                "col": spec.target_index % SHEET_COLUMNS,
                "row": spec.target_index // SHEET_COLUMNS,
                "pixel_rect": [
                    (spec.target_index % SHEET_COLUMNS) * TILE_SIZE,
                    (spec.target_index // SHEET_COLUMNS) * TILE_SIZE,
                    TILE_SIZE,
                    TILE_SIZE,
                ],
                "group": spec.group,
                "source_index": spec.source_index,
            }
            for spec in COMPACT_TERRAIN_TILES
        ],
    }


def repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def to_res_path(path: Path, root: Path) -> str:
    return "res://" + path.relative_to(root).as_posix()


def crop_tile(sheet: Image.Image, tile_index: int, tile_size: int = TILE_SIZE) -> Image.Image:
    """按 16 列网格裁剪单个 16x16 瓦片；越界时抛出明确异常。"""
    cols = sheet.width // tile_size
    if cols <= 0:
        raise ValueError(f"图集宽度 {sheet.width} 小于瓦片尺寸 {tile_size}。")
    col = tile_index % cols
    row = tile_index // cols
    left = col * tile_size
    top = row * tile_size
    right = left + tile_size
    bottom = top + tile_size
    if right > sheet.width or bottom > sheet.height:
        raise ValueError(
            f"格子索引 {tile_index} (col={col}, row={row}) 超出图集尺寸 {sheet.width}x{sheet.height}。"
        )
    return sheet.crop((left, top, right, bottom))


def is_fully_transparent(img: Image.Image) -> bool:
    """检查 RGBA 图像是否完全透明（Alpha 通道全为 0）。"""
    alpha = img.getchannel("A")
    return alpha.getbbox() is None


def strip_frame_pixels(door_with_frame: Image.Image, frame_base: Image.Image) -> Image.Image:
    """用门板含框格与门框基准格做像素差分，剥离侧门门框像素仅保留纯门板。"""
    door_px = door_with_frame.convert("RGBA").copy()
    frame_px = frame_base.convert("RGBA")
    src_data = door_px.load()
    frm_data = frame_px.load()
    for y in range(TILE_SIZE):
        for x in range(TILE_SIZE):
            fr = frm_data[x, y]
            if fr[3] > 0 and src_data[x, y] == fr:
                src_data[x, y] = (0, 0, 0, 0)
    return door_px


SIDEWAYS_DOOR_SPECS: tuple[tuple[str, int, int, bool, bool], ...] = (
    # (name, upper_index=(3..5, 14), lower_index=(4/8/12, 13), blocks_movement, blocks_vision)
    ("door_sideways_closed", xy(1, 15) + 3, xy(5, 14), True, True),
    ("door_sideways_locked", xy(1, 15) + 4, xy(9, 14), True, True),
    ("door_sideways_crystal", xy(1, 15) + 5, xy(13, 14), True, False),
)


def convert_tiles_sheet(
    region: str,
    input_tiles_png: Path,
    output_dir: Path,
    root: Path,
    water_src: Path | None = None,
) -> dict[str, Any]:
    """
    转换单个大区 tiles_*.png：
    - 输出 terrain_tiles.png（保留地板、16 向连墙瓦片与 4 种侧门门框下半截）
    - 输出 facilities/<name>.png（16x32 完整立面贴图，含解耦后的纯门板侧门）
    - 如提供 water_src，则同步复制为 water.png
    """
    output_dir.mkdir(parents=True, exist_ok=True)
    facilities_dir = output_dir / "facilities"
    facilities_dir.mkdir(parents=True, exist_ok=True)

    sheet = Image.open(input_tiles_png).convert("RGBA")

    # 若 sewers 存在手工调整模板 tmp/tiles_sewers.png，则从中读取无门框侧门纯门板
    tmp_sewers_path = root / "tmp" / "tiles_sewers.png"
    sewers_template = (
        Image.open(tmp_sewers_path).convert("RGBA")
        if region == "sewers" and tmp_sewers_path.exists()
        else None
    )

    # 按 9x16 紧凑布局重排生成 terrain_tiles.png（256x144），彻底去除所有半截立体物件与平面冗余图
    compact_w = SHEET_COLUMNS * TILE_SIZE
    compact_h = COMPACT_TERRAIN_ROWS * TILE_SIZE
    compact_sheet = Image.new("RGBA", (compact_w, compact_h), (0, 0, 0, 0))
    for spec in COMPACT_TERRAIN_TILES:
        tile_img = crop_tile(sheet, spec.source_index)
        dst_x = (spec.target_index % SHEET_COLUMNS) * TILE_SIZE
        dst_y = (spec.target_index // SHEET_COLUMNS) * TILE_SIZE
        compact_sheet.paste(tile_img, (dst_x, dst_y))

    terrain_out = output_dir / "terrain_tiles.png"
    compact_sheet.save(terrain_out, format="PNG")

    facilities_meta: list[dict[str, Any]] = []
    skipped: list[dict[str, Any]] = []

    for spec in FACILITY_SPECS:
        upper_tile = crop_tile(sheet, spec.upper_index)
        lower_tile = crop_tile(sheet, spec.lower_index)
        combined = Image.new("RGBA", (TILE_SIZE, TILE_SIZE * 2), (0, 0, 0, 0))
        combined.paste(upper_tile, (0, 0))
        combined.paste(lower_tile, (0, TILE_SIZE))

        if is_fully_transparent(combined):
            skipped.append(
                {
                    "name": spec.name,
                    "reason": "combined_image_fully_transparent",
                    "lower_index": spec.lower_index,
                    "upper_index": spec.upper_index,
                }
            )
            continue

        out_path = facilities_dir / f"{spec.name}.png"
        combined.save(out_path, format="PNG")
        facilities_meta.append(
            {
                "name": spec.name,
                "category": spec.category,
                "path": to_res_path(out_path, root),
                "width": combined.width,
                "height": combined.height,
                "source_lower_index": spec.lower_index,
                "source_upper_index": spec.upper_index,
                "blocks_movement": spec.default_blocks_movement,
                "blocks_vision": spec.default_blocks_vision,
                "recommended_sprite_config": {
                    "frame_width": TILE_SIZE,
                    "frame_height": TILE_SIZE * 2,
                    "pixels_per_tile": 16.0,
                    "pivot": [0.5, 1.0],
                    "logical_size_tiles": [1.0, 2.0],
                },
            }
        )

    # 导出解耦后的 16x32 侧门无门框纯门板设施（door_sideways_closed / locked / crystal）
    frame_base_tile = crop_tile(sheet, xy(1, 14))
    for door_name, upper_idx, lower_idx, blocks_mv, blocks_vis in SIDEWAYS_DOOR_SPECS:
        upper_tile = crop_tile(sheet, upper_idx)
        if sewers_template is not None:
            lower_tile = crop_tile(sewers_template, lower_idx)
        else:
            lower_tile = strip_frame_pixels(crop_tile(sheet, lower_idx), frame_base_tile)

        combined = Image.new("RGBA", (TILE_SIZE, TILE_SIZE * 2), (0, 0, 0, 0))
        combined.paste(upper_tile, (0, 0))
        combined.paste(lower_tile, (0, TILE_SIZE))

        if is_fully_transparent(combined):
            continue

        out_path = facilities_dir / f"{door_name}.png"
        combined.save(out_path, format="PNG")
        facilities_meta.append(
            {
                "name": door_name,
                "category": "door_sideways",
                "path": to_res_path(out_path, root),
                "width": combined.width,
                "height": combined.height,
                "source_lower_index": lower_idx,
                "source_upper_index": upper_idx,
                "blocks_movement": blocks_mv,
                "blocks_vision": blocks_vis,
                "recommended_sprite_config": {
                    "frame_width": TILE_SIZE,
                    "frame_height": TILE_SIZE * 2,
                    "pixels_per_tile": 16.0,
                    "pivot": [0.5, 1.0],
                    "logical_size_tiles": [1.0, 2.0],
                },
            }
        )

    water_meta: dict[str, Any] | None = None
    if water_src is not None and water_src.exists():
        water_out = output_dir / "water.png"
        shutil.copy2(water_src, water_out)
        with Image.open(water_out) as w_img:
            water_meta = {
                "path": to_res_path(water_out, root),
                "width": w_img.width,
                "height": w_img.height,
                "source_file": water_src.name,
            }

    return {
        "region": region,
        "source_tiles": input_tiles_png.name,
        "terrain_tiles": {
            "path": to_res_path(terrain_out, root),
            "width": compact_w,
            "height": compact_h,
            "tile_size": TILE_SIZE,
            "columns": SHEET_COLUMNS,
            "rows": COMPACT_TERRAIN_ROWS,
        },
        "water": water_meta,
        "facilities": facilities_meta,
        "skipped_facilities": skipped,
    }


def copy_directory_filtered(
    src_dir: Path,
    dst_dir: Path,
    root: Path,
    collect_image_dims: bool = False,
) -> list[dict[str, Any]]:
    """复制目录下所有非 .import 文件，并收集元数据。"""
    dst_dir.mkdir(parents=True, exist_ok=True)
    entries: list[dict[str, Any]] = []
    for src_file in sorted(src_dir.iterdir(), key=lambda p: p.name.lower()):
        if not src_file.is_file() or src_file.suffix.lower() == ".import":
            continue
        dst_file = dst_dir / src_file.name
        shutil.copy2(src_file, dst_file)
        item: dict[str, Any] = {
            "name": src_file.stem,
            "file": src_file.name,
            "path": to_res_path(dst_file, root),
        }
        if collect_image_dims and src_file.suffix.lower() in {".png", ".jpg", ".jpeg"}:
            with Image.open(dst_file) as img:
                item["width"] = img.width
                item["height"] = img.height
        entries.append(item)
    return entries


def import_interfaces_prefer_rt(src_dir: Path, dst_dir: Path, root: Path) -> list[dict[str, Any]]:
    """
    导入 interfaces/ 目录：
    凡存在 <base>_rt.png 重制版的，优先采用重制版并以 <base>.png 规范名落盘，
    不额外复制旧版 <base>.png，也不保留 _rt 后缀。
    """
    if dst_dir.exists():
        shutil.rmtree(dst_dir)
    dst_dir.mkdir(parents=True, exist_ok=True)

    all_files = {
        p.name: p
        for p in src_dir.iterdir()
        if p.is_file() and p.suffix.lower() != ".import"
    }

    rt_bases: dict[str, Path] = {}
    for name, path in all_files.items():
        if name.endswith("_rt.png"):
            base_name = name[: -len("_rt.png")] + ".png"
            rt_bases[base_name] = path

    selected: dict[str, tuple[Path, str, str]] = {}
    for base_name, rt_path in rt_bases.items():
        selected[base_name] = (rt_path, "rt", rt_path.name)

    for name, path in all_files.items():
        if name.endswith("_rt.png"):
            continue
        if name in rt_bases:
            # 已被 _rt 重制版替代，跳过原版
            continue
        selected[name] = (path, "original", name)

    entries: list[dict[str, Any]] = []
    for target_name in sorted(selected.keys(), key=lambda s: s.lower()):
        src_path, variant, source_file = selected[target_name]
        dst_path = dst_dir / target_name
        shutil.copy2(src_path, dst_path)
        with Image.open(dst_path) as img:
            entries.append(
                {
                    "name": Path(target_name).stem,
                    "file": target_name,
                    "path": to_res_path(dst_path, root),
                    "width": img.width,
                    "height": img.height,
                    "source_variant": variant,
                    "source_file": source_file,
                }
            )
    return entries


def run_all(root: Path) -> dict[str, Any]:
    ref_assets = (
        root / "references" / "helveticrolls-pixel-dungeon" / "core" / "src" / "main" / "assets"
    )
    if not ref_assets.exists():
        raise FileNotFoundError(f"找不到参考资产目录：{ref_assets}")

    out_assets = root / "assets"
    env_out_root = out_assets / "environment"
    env_src_root = ref_assets / "environment"

    regions_catalog: dict[str, Any] = {}
    for region, water_name in REGION_WATER_MAP.items():
        tiles_src = env_src_root / f"tiles_{region}.png"
        water_src = env_src_root / water_name
        regions_catalog[region] = convert_tiles_sheet(
            region=region,
            input_tiles_png=tiles_src,
            output_dir=env_out_root / region,
            root=root,
            water_src=water_src,
        )

    # 复制共用环境贴图
    common_env_dir = env_out_root / "common"
    common_env_dir.mkdir(parents=True, exist_ok=True)
    common_env_entries: list[dict[str, Any]] = []
    for fname in COMMON_ENV_FILES:
        src = env_src_root / fname
        if src.exists():
            dst = common_env_dir / fname
            shutil.copy2(src, dst)
            with Image.open(dst) as img:
                common_env_entries.append(
                    {
                        "name": dst.stem,
                        "file": dst.name,
                        "path": to_res_path(dst, root),
                        "width": img.width,
                        "height": img.height,
                    }
                )

    # 如有 custom_tiles 目录也一并复制（跳过 .import）
    custom_tiles_src = env_src_root / "custom_tiles"
    custom_tiles_entries: list[dict[str, Any]] = []
    if custom_tiles_src.exists():
        custom_tiles_entries = copy_directory_filtered(
            custom_tiles_src, env_out_root / "custom_tiles", root, collect_image_dims=True
        )

    sprites_entries = copy_directory_filtered(
        ref_assets / "sprites", out_assets / "sprites", root, collect_image_dims=True
    )
    interfaces_entries = import_interfaces_prefer_rt(
        ref_assets / "interfaces", out_assets / "interfaces", root
    )
    effects_entries = copy_directory_filtered(
        ref_assets / "effects", out_assets / "effects", root, collect_image_dims=True
    )
    splashes_entries = copy_directory_filtered(
        ref_assets / "splashes", out_assets / "splashes", root, collect_image_dims=True
    )
    sounds_entries = copy_directory_filtered(
        ref_assets / "sounds", out_assets / "sounds", root, collect_image_dims=False
    )
    music_entries = copy_directory_filtered(
        ref_assets / "music", out_assets / "music", root, collect_image_dims=False
    )
    fonts_entries = copy_directory_filtered(
        ref_assets / "fonts", out_assets / "fonts", root, collect_image_dims=True
    )

    catalog: dict[str, Any] = {
        "schema_version": 2,
        "tile_size_px": TILE_SIZE,
        "default_sprite_scaling": {
            "pixels_per_tile": 16.0,
            "scale": [1.0, 1.0],
            "pivot": [0.5, 1.0],
            "offset_tiles": [0.0, 0.0],
        },
        "terrain_tiles_layout": build_terrain_tiles_layout_meta(),
        "environment": {
            "regions": regions_catalog,
            "common": common_env_entries,
            "custom_tiles": custom_tiles_entries,
        },
        "sprites": sprites_entries,
        "interfaces": interfaces_entries,
        "effects": effects_entries,
        "splashes": splashes_entries,
        "sounds": sounds_entries,
        "music": music_entries,
        "fonts": fonts_entries,
    }

    docs_dir = root / "docs"
    docs_dir.mkdir(parents=True, exist_ok=True)
    catalog_path = docs_dir / "asset_catalog.json"
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return catalog


def main() -> None:
    parser = argparse.ArgumentParser(description="瑞士卷的像素地牢资产转换与导入工具")
    parser.add_argument("--all", action="store_true", help="转换全部 5 大区并全量导入所有资源")
    parser.add_argument("--region", type=str, help="单独转换指定大区名称")
    parser.add_argument("--input", type=Path, help="单独转换时的输入 tiles_*.png 路径")
    parser.add_argument("--output", type=Path, help="单独转换时的输出目录")
    parser.add_argument("--water", type=Path, help="可选：单独转换时同步复制的水面纹理路径")

    args = parser.parse_args()
    root = repo_root()

    if args.region:
        if not args.input or not args.output:
            parser.error("使用 --region 时必须同时指定 --input 与 --output。")
        meta = convert_tiles_sheet(args.region, args.input, args.output, root, args.water)
        print(json.dumps(meta, ensure_ascii=False, indent=2))
        return

    # 默认执行全量转换与导入
    catalog = run_all(root)
    regions = catalog["environment"]["regions"]
    facility_count = sum(len(r["facilities"]) for r in regions.values())
    rt_count = sum(1 for item in catalog["interfaces"] if item["source_variant"] == "rt")
    print(
        f"转换完成：大区={len(regions)}，拼合设施贴图={facility_count}，"
        f"精灵={len(catalog['sprites'])}，UI={len(catalog['interfaces'])}（其中 *_rt 重制版={rt_count}），"
        f"特效={len(catalog['effects'])}，插画={len(catalog['splashes'])}，"
        f"音效={len(catalog['sounds'])}，音乐={len(catalog['music'])}，字体={len(catalog['fonts'])}。"
    )


if __name__ == "__main__":
    main()
