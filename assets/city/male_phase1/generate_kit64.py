"""Generate, strictly validate, and export all 64 Phase 1 Male, Maldives Sculta archetypes."""

from __future__ import annotations

import json
import os
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
from typing import Dict, List, Tuple

ROOT = Path(__file__).resolve().parent
KIT_DIR = ROOT / "kit"
CACHE_DIR = ROOT / "cache"
PREVIEWS_DIR = ROOT / "previews"
MANIFEST_PATH = ROOT / "kit_manifest.json"

HERO_PREVIEWS = {
    "00_res_balcony_4f",
    "16_comm_awning_arcade",
    "28_landmark_mosque",
    "29_landmark_ministry_tower",
    "31_landmark_lighthouse",
    "34_dhoni_fishing",
    "41_container_barge",
    "42_sailboat",
    "43_seaplane",
    "44_motorbike",
    "52_coconut_palm",
    "58_solar_array",
    "61_cafe_umbrella",
}


def make_residential(idx: int, name: str, w: float, d: float, floors: int, style: str) -> Tuple[str, str]:
    fh = 2.85
    ground_h = 3.25
    total_h = ground_h + (floors - 1) * fh
    z_floors = [ground_h + i * fh + 1.45 for i in range(floors - 1)]
    slab_zs = [ground_h + i * fh for i in range(floors)]
    # Build window cut coordinates flat (Sculta-Pipe has no nested comprehensions).
    xs_front = [-w * 0.27, w * 0.27] if w <= 9.2 else [-w * 0.30, 0.0, w * 0.30]
    ys_side = [-d * 0.24, d * 0.24] if d <= 9.2 else [-d * 0.28, 0.0, d * 0.28]

    win_w = 1.75 if len(xs_front) == 2 else 1.55
    win_y_cuts = [(x, -d / 2 + 0.14, z) for z in z_floors for x in xs_front] + [
        (x, d / 2 - 0.14, z) for z in z_floors for x in xs_front
    ]
    win_x_cuts = [(x, y, z) for z in z_floors for y in ys_side for x in (-w / 2 + 0.14, w / 2 - 0.14)]
    pane_y = [(x, y, z) for z in z_floors for x in xs_front for y in (-d / 2 + 0.36, d / 2 - 0.36)]
    pane_x = [(x, y, z) for z in z_floors for y in ys_side for x in (-w / 2 + 0.36, w / 2 - 0.36)]

    def fmt_pts(pts: List[Tuple[float, float, float]]) -> str:
        return "[" + ", ".join(f"({x:.2f},{y:.2f},{z:.2f})" for x, y, z in pts) + "]"

    base_colors = [
        (0.94, 0.72, 0.65),
        (0.65, 0.85, 0.78),
        (0.66, 0.80, 0.93),
        (0.95, 0.89, 0.76),
        (0.91, 0.76, 0.49),
        (0.88, 0.60, 0.49),
        (0.75, 0.85, 0.72),
        (0.81, 0.77, 0.90),
    ]
    col = base_colors[idx % len(base_colors)]
    trim_col = (0.95, 0.94, 0.91) if idx % 3 != 0 else (0.92, 0.90, 0.85)
    accent_col = (0.14, 0.50, 0.56) if idx % 2 == 0 else (0.82, 0.42, 0.30)

    extra_facade = ""
    extra_trim = ""
    if style == "arcade":
        extra_facade = f"""
_ground_core = box({w - 1.2:.2f}, {d - 1.2:.2f}, {ground_h:.2f}, z0=0.0)
_p_pts = [(-{w/2-0.42:.2f},-{d/2-0.42:.2f},0),(0,-{d/2-0.42:.2f},0),({w/2-0.42:.2f},-{d/2-0.42:.2f},0),(-{w/2-0.42:.2f},{d/2-0.42:.2f},0),(0,{d/2-0.42:.2f},0),({w/2-0.42:.2f},{d/2-0.42:.2f},0)]
_body_base = _ground_core | add([box(0.50, 0.50, {ground_h+0.05:.2f}, z0=0.0, at=p) for p in _p_pts]) | add(box({w-0.24:.2f}, {d-0.24:.2f}, {total_h-ground_h+0.05:.2f}, z0={ground_h-0.04:.2f}))
"""
        extra_trim = f"""
_rail_f = [box({w+0.42:.2f}, 0.11, 0.82, z0=z+0.20, at=(0, -{d/2+0.18:.2f}, 0)) for z in {slab_zs[1:-1] if len(slab_zs)>2 else slab_zs}]
_rail_b = [box({w+0.42:.2f}, 0.11, 0.82, z0=z+0.20, at=(0, {d/2+0.18:.2f}, 0)) for z in {slab_zs[1:-1] if len(slab_zs)>2 else slab_zs}]
"""
    elif style == "setback":
        split_z = ground_h + max(2, floors - 3) * fh
        extra_facade = f"""
_body_base = box({w-0.24:.2f}, {d-0.24:.2f}, {split_z:.2f}, z0=0.0) | add(box({w-1.4:.2f}, {d-1.6:.2f}, {total_h-split_z+0.05:.2f}, z0={split_z-0.05:.2f}, at=(0, 0.55, 0)))
"""
        extra_trim = f"""
_rail_f = [box({w+0.15:.2f}, 0.12, 0.85, z0={split_z+0.18:.2f}, at=(0, -{d/2-0.06:.2f}, 0))]
_rail_b = [box({w-1.1:.2f}, 0.12, 0.80, z0={total_h-0.05:.2f}, at=(0, -{d/2-1.4:.2f}, 0))]
"""
    elif style == "louvers":
        extra_facade = f"""
_body_base = box({w-0.24:.2f}, {d-0.24:.2f}, {total_h:.2f}, z0=0.0)
"""
        fin_xs = [-w * 0.42, -w * 0.14, w * 0.14, w * 0.42]
        extra_trim = f"""
_rail_f = [box(0.16, 0.48, {total_h-ground_h-0.4:.2f}, z0={ground_h:.2f}, at=(x, -{d/2+0.02:.2f}, 0)) for x in {fin_xs}]
_rail_b = [box(0.16, 0.48, {total_h-ground_h-0.4:.2f}, z0={ground_h:.2f}, at=(x, {d/2+0.02:.2f}, 0)) for x in {fin_xs}]
"""
    else:  # bay
        bay_zs = [round(z, 2) for z in z_floors]
        extra_facade = f"""
_body_base = box({w-0.24:.2f}, {d-0.24:.2f}, {total_h:.2f}, z0=0.0) | add([box({w*0.48:.2f}, 0.62, 1.85, at=(0, -{d/2+0.10:.2f}, z)) for z in {bay_zs}])
"""
        extra_trim = f"""
_rail_f = [box({w*0.54:.2f}, 0.72, 0.18, z0=z-0.96, at=(0, -{d/2+0.14:.2f}, 0)) for z in {bay_zs}]
_rail_b = [box({w*0.54:.2f}, 0.14, 0.18, z0={ground_h-0.2:.2f}, at=(0, {d/2+0.04:.2f}, 0))]
"""

    mullion_xs = [round(x, 2) for x in xs_front]
    mullion_code = f"_mull_f = [box(0.10, 0.12, 1.48, at=(x, -{d/2-0.34:.2f}, z)) for (x, y, z) in {fmt_pts(pane_y[:len(xs_front)*len(z_floors)])}]"

    script = f"""# {name}.sculta (Residential {w}x{d}m, {floors}F, style={style})
{extra_facade}
facade = _body_base
  | cut(box({win_w:.2f}, 0.56, 1.56), at={fmt_pts(win_y_cuts)})
  | cut(box(0.56, {win_w:.2f}, 1.56), at={fmt_pts(win_x_cuts)})
  | mat("facade_tint", color={col}, metallic=0.0, roughness=0.72)

_py = [box({win_w-0.06:.2f}, 0.14, 1.48, at=p) for p in {fmt_pts(pane_y)}]
_px = [box(0.14, {win_w-0.06:.2f}, 1.48, at=p) for p in {fmt_pts(pane_x)}]
{"_g_door = box(" + f"{w-1.08:.2f}, {d-1.08:.2f}, 2.45, z0=0.25)\nwindows = union(_py + _px + [_g_door])" if style == "arcade" else "windows = union(_py + _px)"}
  | mat("r{idx:02d}_glass", color=(0.08, 0.18, 0.27), metallic=0.35, roughness=0.12)

_slabs = [box({w+0.46:.2f}, {d+0.46:.2f}, 0.22, z0=z) for z in {[round(z,2) for z in slab_zs]}]
_parapet = box({w+0.22:.2f}, {d+0.22:.2f}, 0.88, z0={total_h-0.05:.2f}) | cut(box({w-0.65:.2f}, {d-0.65:.2f}, 1.05, z0={total_h+0.12:.2f}))
_penthouse = box({min(3.2, w*0.42):.2f}, {min(2.8, d*0.36):.2f}, 1.85, z0={total_h-0.05:.2f}, at=({-w*0.18:.2f}, {d*0.15:.2f}, 0))
{extra_trim}
{mullion_code}
trim = union(_slabs + _rail_f + _rail_b + _mull_f + [_parapet, _penthouse])
  | mat("r{idx:02d}_trim", color={trim_col}, metallic=0.0, roughness=0.56)

_band = box({w+0.18:.2f}, {d+0.18:.2f}, 0.26, z0={ground_h+0.22:.2f})
accent = _band | mat("r{idx:02d}_accent", color={accent_col}, metallic=0.05, roughness=0.52)
"""
    return name, script


def make_commercial(idx: int, name: str, w: float, d: float, floors: int, style: str) -> Tuple[str, str]:
    total_h = 3.8 + (floors - 1) * 3.1
    z_floors = [3.8 + i * 3.1 + 1.55 for i in range(floors - 1)]
    col = [(0.92, 0.81, 0.56), (0.82, 0.87, 0.90), (0.94, 0.78, 0.70), (0.72, 0.84, 0.80)][idx % 4]
    sign_col = [(0.86, 0.34, 0.26), (0.12, 0.48, 0.68), (0.18, 0.58, 0.42), (0.88, 0.62, 0.16)][idx % 4]
    awn_col = [(0.10, 0.52, 0.58), (0.82, 0.34, 0.28), (0.18, 0.42, 0.68), (0.24, 0.54, 0.36)][idx % 4]

    if style == "curtain":
        script = f"""# {name}.sculta (Commercial curtain-wall {w}x{d}m, {floors}F)
_core = box({w-0.4:.2f}, {d-0.4:.2f}, {total_h:.2f}, z0=0.0)
facade = _core | mat("facade_tint", color={col}, metallic=0.10, roughness=0.45)

_glass = box({w-0.18:.2f}, {d-0.18:.2f}, {total_h-1.2:.2f}, z0=0.6)
windows = _glass | mat("c{idx:02d}_curtain_glass", color=(0.08, 0.26, 0.38), metallic=0.62, roughness=0.08)

_bands = [box({w+0.12:.2f}, {d+0.12:.2f}, 0.32, z0=z) for z in {[round(3.8+i*3.1,2) for i in range(floors)]}]
_fins_x = [box(0.18, {d+0.24:.2f}, {total_h-0.4:.2f}, z0=0.2, at=(x, 0, 0)) for x in [{-w*0.36:.2f}, 0.0, {w*0.36:.2f}]]
_crown = box({w+0.3:.2f}, {d+0.3:.2f}, 0.85, z0={total_h-0.1:.2f}) | cut(box({w-0.8:.2f}, {d-0.8:.2f}, 1.0, z0={total_h+0.1:.2f}))
trim = union(_bands + _fins_x + [_crown])
  | mat("c{idx:02d}_mullion", color=(0.86, 0.88, 0.90), metallic=0.45, roughness=0.32)
"""
    elif style == "warehouse":
        script = f"""# {name}.sculta (Harbour warehouse / market hall {w}x{d}m)
_hall = box({w-0.2:.2f}, {d-0.2:.2f}, {total_h*0.72:.2f}, z0=0.0)
_roof = loft([({total_h*0.71:.2f}, [(-{w/2+0.3:.2f},-{d/2+0.3:.2f}),({w/2+0.3:.2f},-{d/2+0.3:.2f}),({w/2+0.3:.2f},{d/2+0.3:.2f}),(-{w/2+0.3:.2f},{d/2+0.3:.2f})]), ({total_h*0.95:.2f}, [(-{w/2+0.2:.2f},-0.4),({w/2+0.2:.2f},-0.4),({w/2+0.2:.2f},0.4),(-{w/2+0.2:.2f},0.4)])], segs=12)
facade = _hall | mat("facade_tint", color={col}, metallic=0.05, roughness=0.72)
roof = _roof | mat("c{idx:02d}_corrugated", color={awn_col}, metallic=0.35, roughness=0.48)
_doors = [box(2.6, 0.25, 3.2, z0=0.05, at=(x, -{d/2-0.02:.2f}, 0)) for x in [{-w*0.26:.2f}, {w*0.26:.2f}]]
doors = union(_doors) | mat("c{idx:02d}_doors", color=(0.22, 0.26, 0.30), metallic=0.4, roughness=0.45)
"""
    elif style == "kiosk":
        script = f"""# {name}.sculta (Waterfront pier kiosk / cafe {w}x{d}m)
_base = box({w-0.4:.2f}, {d-0.4:.2f}, 3.1, z0=0.0)
facade = _base | cut(box({w-1.4:.2f}, 0.5, 1.8, z0=1.0, at=(0, -{d/2-0.2:.2f}, 0)))
  | mat("facade_tint", color={col}, metallic=0.0, roughness=0.65)
_glass = box({w-1.45:.2f}, 0.16, 1.75, z0=1.02, at=(0, -{d/2-0.40:.2f}, 0))
windows = _glass | mat("c{idx:02d}_glass", color=(0.10, 0.22, 0.30), metallic=0.4, roughness=0.14)
_awning = box({w+0.8:.2f}, 2.2, 0.22) | rot(10, 0, 0) | move(0, -{d/2+0.7:.2f}, 3.0)
_roof = box({w+0.6:.2f}, {d+0.6:.2f}, 0.42, z0=3.08)
canopy = _awning | add(_roof) | mat("c{idx:02d}_awning", color={awn_col}, metallic=0.05, roughness=0.5)
_sign = box({w-0.4:.2f}, 0.28, 0.65, z0=3.48, at=(0, -{d/2+0.15:.2f}, 0))
signage = _sign | mat("c{idx:02d}_sign", color={sign_col}, metallic=0.1, roughness=0.42)
"""
    else:  # awning_arcade
        rib_pts = [(0, -d / 2 + 0.12, round(z, 2)) for z in z_floors] + [(0, d / 2 - 0.12, round(z, 2)) for z in z_floors]
        pane_pts = [(0, -d / 2 + 0.32, round(z, 2)) for z in z_floors] + [(0, d / 2 - 0.32, round(z, 2)) for z in z_floors]
        r_str = "[" + ", ".join(f"({x:.2f},{y:.2f},{z:.2f})" for x, y, z in rib_pts) + "]"
        p_str = "[" + ", ".join(f"({x:.2f},{y:.2f},{z:.2f})" for x, y, z in pane_pts) + "]"
        script = f"""# {name}.sculta (Waterfront commercial block {w}x{d}m, {floors}F)
_body = box({w-0.2:.2f}, {d-0.2:.2f}, {total_h:.2f}, z0=0.0)
facade = _body | cut(box({w-1.2:.2f}, 0.52, 1.80), at={r_str}) | cut(box({w-1.4:.2f}, 0.6, 2.95, z0=0.1, at=(0, -{d/2-0.1:.2f}, 0)))
  | mat("facade_tint", color={col}, metallic=0.0, roughness=0.64)
_gp = [box({w-1.26:.2f}, 0.16, 1.74, at=p) for p in {p_str}]
_gs = box({w-1.46:.2f}, 0.16, 2.90, z0=0.12, at=(0, -{d/2-0.32:.2f}, 0))
windows = union(_gp + [_gs]) | mat("c{idx:02d}_glass", color=(0.08, 0.22, 0.30), metallic=0.45, roughness=0.10)
_awning = box({w+0.3:.2f}, 2.0, 0.22) | rot(10, 0, 0) | move(0, -{d/2+0.70:.2f}, 3.25)
awning = _awning | mat("c{idx:02d}_awning", color={awn_col}, metallic=0.05, roughness=0.52)
_sign = box({w+0.14:.2f}, 0.36, 0.88, z0=3.52, at=(0, -{d/2+0.02:.2f}, 0))
signage = _sign | mat("c{idx:02d}_sign", color={sign_col}, metallic=0.1, roughness=0.42)
_parapet = box({w+0.2:.2f}, {d+0.2:.2f}, 0.85, z0={total_h-0.05:.2f}) | cut(box({w-0.65:.2f}, {d-0.65:.2f}, 1.0, z0={total_h+0.12:.2f}))
_cols = [box(0.26, 0.26, 1.9, z0={total_h-0.05:.2f}, at=p) for p in [(-{w*0.34:.2f},-{d*0.26:.2f},0),(-{w*0.34:.2f},{d*0.26:.2f},0),(0,-{d*0.26:.2f},0),(0,{d*0.26:.2f},0),({w*0.34:.2f},-{d*0.26:.2f},0),({w*0.34:.2f},{d*0.26:.2f},0)]]
_beams = [box({w*0.72:.2f}, 0.18, 0.16, z0={total_h+1.75:.2f}, at=(0, y, 0)) for y in [-{d*0.26:.2f}, 0.0, {d*0.26:.2f}]]
trim = union([_parapet] + _cols + _beams) | mat("c{idx:02d}_trim", color=(0.94, 0.94, 0.92), metallic=0.0, roughness=0.55)
"""
    return name, script


def build_all_specs() -> List[Tuple[str, str]]:
    specs: List[Tuple[str, str]] = []

    # 00-15: 16 Detailed Residential Mid-Rise Blocks
    res_defs = [
        ("00_res_balcony_4f", 8.0, 8.0, 4, "arcade"),
        ("01_res_balcony_5f", 8.0, 8.0, 5, "arcade"),
        ("02_res_balcony_6f", 8.5, 8.5, 6, "arcade"),
        ("03_res_balcony_7f", 9.0, 8.5, 7, "arcade"),
        ("04_res_setback_5f", 8.0, 8.0, 5, "setback"),
        ("05_res_setback_6f", 8.5, 8.5, 6, "setback"),
        ("06_res_setback_8f", 9.5, 9.0, 8, "setback"),
        ("07_res_setback_9f", 10.0, 9.5, 9, "setback"),
        ("08_res_louver_5f", 7.5, 8.0, 5, "louvers"),
        ("09_res_louver_6f", 8.0, 8.5, 6, "louvers"),
        ("10_res_louver_8f", 9.0, 9.0, 8, "louvers"),
        ("11_res_louver_10f", 10.5, 9.5, 10, "louvers"),
        ("12_res_bay_4f", 6.2, 8.0, 4, "bay"),
        ("13_res_bay_5f", 6.5, 8.2, 5, "bay"),
        ("14_res_bay_6f", 7.0, 8.5, 6, "bay"),
        ("15_res_bay_7f", 7.8, 8.8, 7, "bay"),
    ]
    for i, (n, w, d, fl, st) in enumerate(res_defs):
        specs.append(make_residential(i, n, w, d, fl, st))

    # 16-27: 12 Waterfront & Commercial
    comm_defs = [
        ("16_comm_awning_arcade", 10.0, 8.0, 4, "awning_arcade"),
        ("17_comm_cafe_corner", 9.5, 8.5, 3, "awning_arcade"),
        ("18_comm_boutique_hotel", 11.0, 9.0, 6, "awning_arcade"),
        ("19_comm_harbour_mart", 10.5, 8.5, 4, "awning_arcade"),
        ("20_comm_office_glass_6f", 11.0, 10.0, 6, "curtain"),
        ("21_comm_office_glass_8f", 12.0, 10.5, 8, "curtain"),
        ("22_comm_bank_tower_9f", 11.5, 11.0, 9, "curtain"),
        ("23_comm_hotel_glass_7f", 12.5, 9.5, 7, "curtain"),
        ("24_comm_fish_market", 14.0, 10.0, 2, "warehouse"),
        ("25_comm_port_warehouse", 15.0, 11.0, 3, "warehouse"),
        ("26_comm_pier_kiosk", 6.5, 5.2, 1, "kiosk"),
        ("27_comm_dive_shop", 8.0, 6.0, 1, "kiosk"),
    ]
    for i, (n, w, d, fl, st) in enumerate(comm_defs):
        specs.append(make_commercial(i, n, w, d, fl, st))

    # 28-33: 6 Civic Landmarks
    specs.append(("28_landmark_mosque", """# 28_landmark_mosque.sculta (Grand Islamic Centre landmark)
_step1 = box(24.0, 24.0, 0.85, z0=0.0)
_step2 = box(21.6, 21.6, 0.80, z0=0.80)
_hall = box(18.0, 18.0, 8.2, z0=1.55)
_arch_y_pos = [(-5.2,-8.9,0),(-1.7,-8.9,0),(1.7,-8.9,0),(5.2,-8.9,0),(-5.2,8.9,0),(-1.7,8.9,0),(1.7,8.9,0),(5.2,8.9,0)]
_arch_x_pos = [(-8.9,-5.2,0),(-8.9,-1.7,0),(-8.9,1.7,0),(-8.9,5.2,0),(8.9,-5.2,0),(8.9,-1.7,0),(8.9,1.7,0),(8.9,5.2,0)]
_parapet = box(18.8, 18.8, 1.35, z0=9.65) | cut(box(17.2, 17.2, 1.5, z0=9.85))
_drum = cyl(6.1, 2.7, segs=36, z0=9.65)
_min_base = box(3.5, 3.5, 10.2, z0=1.55, at=(8.6, -8.6, 0))
_min_shaft = cyl(1.42, 14.5, segs=24, z0=11.65, at=(8.6, -8.6, 0))
_min_b1 = pipe(2.12, 0.9, 0.6) | move(8.6, -8.6, 18.6)
_min_b2 = pipe(1.92, 0.8, 0.55) | move(8.6, -8.6, 24.4)
_min_top = cyl(1.05, 2.6, segs=24, z0=26.0, at=(8.6, -8.6, 0))
marble = _step1 | add(_step2) | add(_hall)
  | cut(box(2.2, 0.95, 4.8, z0=1.9), at=_arch_y_pos)
  | cut(box(0.95, 2.2, 4.8, z0=1.9), at=_arch_x_pos)
  | add(_parapet) | add(_drum) | add(_min_base) | add(_min_shaft) | add(_min_b1) | add(_min_b2) | add(_min_top)
  | mat("mosque_marble", color=(0.95, 0.94, 0.91), metallic=0.0, roughness=0.36)

_dome_pts = [(0.0,12.2),(5.85,12.2),(6.1,13.5),(5.85,15.0),(5.05,16.6),(3.75,18.0),(2.1,19.1),(0.7,19.9),(0.0,20.5)]
_dome = revolve(_dome_pts, segs=40)
_finial = cyl(0.16, 2.6, segs=12, z0=20.2) | add(sphere(0.36, segs=14, at=(0,0,21.3))) | add(sphere(0.24, segs=12, at=(0,0,22.2)))
_mcap = cone(1.15, 0.08, 2.2, segs=24, z0=28.55, at=(8.6,-8.6,0))
_mfin = cyl(0.09, 1.3, segs=10, z0=30.3, at=(8.6,-8.6,0)) | add(sphere(0.20, segs=10, at=(8.6,-8.6,31.2)))
gold = _dome | add(_finial) | add(_mcap) | add(_mfin)
  | mat("mosque_gold", color=(0.95, 0.73, 0.22), metallic=0.90, roughness=0.18)

_wy_pos = [(-5.2,-8.55,0),(-1.7,-8.55,0),(1.7,-8.55,0),(5.2,-8.55,0),(-5.2,8.55,0),(-1.7,8.55,0),(1.7,8.55,0),(5.2,8.55,0)]
_wx_pos = [(-8.55,-5.2,0),(-8.55,-1.7,0),(-8.55,1.7,0),(-8.55,5.2,0),(8.55,-5.2,0),(8.55,-1.7,0),(8.55,1.7,0),(8.55,5.2,0)]
_ring = pipe(6.2, 5.95, 0.6) | move(0, 0, 11.6)
bronze = union([box(2.0, 0.2, 4.5, z0=2.0, at=p) for p in _wy_pos] + [box(0.2, 2.0, 4.5, z0=2.0, at=p) for p in _wx_pos] + [_ring])
  | mat("mosque_bronze", color=(0.24, 0.18, 0.12), metallic=0.55, roughness=0.35)
"""))

    specs.append(("29_landmark_ministry_tower", """# 29_landmark_ministry_tower.sculta (Modern tiered glass civic tower)
_podium = box(20.0, 16.0, 6.2, z0=0.0)
_mid = box(14.5, 12.5, 22.0, z0=6.15)
_top = box(10.8, 10.2, 12.0, z0=28.1)
_cap = box(11.6, 11.0, 1.2, z0=40.0)
_helipad = cyl(4.2, 0.35, segs=24, z0=41.15)
glass = _mid | add(_top) | mat("min_tower_glass", color=(0.09, 0.29, 0.42), metallic=0.68, roughness=0.08)
_fins = [box(0.38, 13.0, 22.2, z0=6.15, at=(x, 0, 0)) for x in [-6.8, -3.4, 0.0, 3.4, 6.8]]
_bands = [box(15.0, 13.0, 0.36, z0=z) for z in [10.0, 14.0, 18.0, 22.0, 26.0]]
_tbands = [box(11.3, 10.7, 0.34, z0=z) for z in [31.5, 35.0, 38.5]]
structure = union([_podium, _cap, _helipad] + _fins + _bands + _tbands)
  | mat("min_tower_concrete", color=(0.90, 0.91, 0.93), metallic=0.12, roughness=0.45)
_spire = cyl(0.22, 6.5, segs=12, z0=41.1, at=(4.2, 3.8, 0))
_beacon = sphere(0.32, segs=12, at=(4.2, 3.8, 47.7))
mast = _spire | mat("min_tower_steel", color=(0.35, 0.40, 0.46), metallic=0.80, roughness=0.28)
beacon = _beacon | mat("min_tower_beacon", color=(1.0, 0.24, 0.16), emissive=(1.0, 0.22, 0.14), emissive_strength=3.0)
"""))

    specs.append(("30_landmark_harbour_control", """# 30_landmark_harbour_control.sculta (Port control tower)
_plinth = box(11.0, 11.0, 3.4, z0=0.0)
_shaft = box(5.6, 5.6, 11.4, z0=3.35)
_flange = cone(4.0, 5.6, 2.0, segs=8, z0=14.65) | rot(0, 0, 22.5)
_deck = cyl(5.65, 0.70, segs=8, z0=16.55) | rot(0, 0, 22.5)
_roof = cone(6.0, 4.0, 1.1, segs=8, z0=19.2) | rot(0, 0, 22.5)
concrete = _plinth | add(_shaft) | add(_flange) | add(_deck) | add(_roof)
  | mat("ctrl_concrete", color=(0.88, 0.89, 0.90), metallic=0.05, roughness=0.58)
glass = cone(5.1, 5.4, 2.1, segs=8, z0=17.2) | rot(0, 0, 22.5)
  | mat("ctrl_glass", color=(0.08, 0.24, 0.36), metallic=0.60, roughness=0.09)
_mast = cyl(0.20, 2.8, segs=12, z0=20.2) | add(box(2.8, 0.30, 0.26, z0=21.7))
steel = _mast | mat("ctrl_steel", color=(0.30, 0.36, 0.42), metallic=0.80, roughness=0.30)
beacon = sphere(0.26, segs=12, at=(0, 0, 23.1)) | mat("ctrl_beacon", color=(1.0, 0.25, 0.16), emissive=(1.0, 0.22, 0.14), emissive_strength=3.0)
"""))

    specs.append(("31_landmark_lighthouse", """# 31_landmark_lighthouse.sculta (Red-and-white striped coral breakwater lighthouse)
_base = cyl(3.4, 2.0, segs=20, z0=0.0)
_w1 = cone(2.8, 2.45, 4.0, segs=20, z0=1.95)
_w2 = cone(2.1, 1.78, 4.0, segs=20, z0=9.85)
_gallery = cyl(2.25, 0.45, segs=20, z0=17.6)
white = union([_base, _w1, _w2, _gallery]) | mat("lh_white", color=(0.95, 0.95, 0.93), metallic=0.0, roughness=0.45)
_r1 = cone(2.46, 2.11, 4.0, segs=20, z0=5.90)
_r2 = cone(1.79, 1.48, 4.0, segs=20, z0=13.75)
_cap = cone(1.88, 0.15, 1.9, segs=20, z0=19.8)
red = union([_r1, _r2, _cap]) | mat("lh_red", color=(0.82, 0.18, 0.15), metallic=0.08, roughness=0.40)
lantern = cyl(1.35, 1.85, segs=16, z0=18.0)
  | mat("lh_glow", color=(1.0, 0.92, 0.70), emissive=(1.0, 0.88, 0.55), emissive_strength=3.5, roughness=0.14)
"""))

    specs.append(("32_landmark_pavilion", """# 32_landmark_pavilion.sculta (Waterfront Republic Monument Pavilion)
_plinth = box(14.0, 14.0, 1.2, z0=0.0)
_step = box(12.2, 12.2, 0.65, z0=1.15)
_cols = [cyl(0.45, 6.0, segs=12, z0=1.75, at=p) for p in [(-4.8,-4.8,0),(4.8,-4.8,0),(-4.8,4.8,0),(4.8,4.8,0),(0,-4.8,0),(0,4.8,0),(-4.8,0,0),(4.8,0,0)]]
_entab = box(12.6, 12.6, 0.9, z0=7.65)
stone = union([_plinth, _step, _entab] + _cols) | mat("pav_stone", color=(0.94, 0.92, 0.88), metallic=0.0, roughness=0.42)
_roof = cone(8.8, 0.5, 3.6, segs=4, z0=8.5) | rot(0, 0, 45)
roof = _roof | mat("pav_teal_roof", color=(0.10, 0.48, 0.54), metallic=0.25, roughness=0.38)
_monument = cyl(1.2, 3.2, segs=16, z0=1.75) | add(sphere(0.95, segs=14, at=(0,0,5.2)))
gold = _monument | mat("pav_gold", color=(0.94, 0.72, 0.22), metallic=0.88, roughness=0.22)
"""))

    specs.append(("33_landmark_footbridge", """# 33_landmark_footbridge.sculta (Arched harbour pedestrian bridge)
_span = box(28.0, 4.4, 0.65, z0=4.2)
_ramp_l = box(9.5, 4.4, 0.6, z0=0.0) | rot(0, -24, 0) | move(-17.8, 0, 2.3)
_ramp_r = box(9.5, 4.4, 0.6, z0=0.0) | rot(0, 24, 0) | move(17.8, 0, 2.3)
_piers = [box(1.8, 4.2, 4.6, z0=0.0, at=(x, 0, 0)) for x in [-11.5, 11.5]]
deck = union([_span, _ramp_l, _ramp_r] + _piers) | mat("br_concrete", color=(0.88, 0.89, 0.88), metallic=0.0, roughness=0.55)
_arch1 = arc_tube(center=(0, -2.0, 1.5), rx=13.5, rz=6.2, start=0, end=180, r=0.32)
_arch2 = arc_tube(center=(0,  2.0, 1.5), rx=13.5, rz=6.2, start=0, end=180, r=0.32)
_rail1 = box(28.0, 0.14, 1.05, z0=4.8, at=(0, -2.1, 0))
_rail2 = box(28.0, 0.14, 1.05, z0=4.8, at=(0,  2.1, 0))
steel = union([_arch1, _arch2, _rail1, _rail2]) | mat("br_steel", color=(0.14, 0.48, 0.68), metallic=0.55, roughness=0.30)
"""))

    # 34-43: 10 Boats & Harbour Craft (incl. Twin Otter Seaplane!)
    for idx, (bn, sc, stripe, canopy) in enumerate([
        ("34_dhoni_fishing", 1.0, (0.10, 0.52, 0.78), (0.90, 0.42, 0.24)),
        ("35_dhoni_dive", 1.15, (0.12, 0.62, 0.52), (0.95, 0.94, 0.91)),
        ("36_dhoni_cargo", 1.30, (0.82, 0.30, 0.24), (0.20, 0.42, 0.64)),
    ]):
        specs.append((bn, f"""# {bn}.sculta (Maldivian dhoni)
_hp = [(-5.8,-0.55),(-4.0,-1.35),(-1.2,-1.60),(1.8,-1.55),(4.2,-1.10),(6.0,0.0),(4.2,1.10),(1.8,1.55),(-1.2,1.60),(-4.0,1.35),(-5.8,0.55)]
_hc = [(-5.2,-0.45),(-3.7,-1.12),(-1.1,-1.34),(1.6,-1.30),(3.7,-0.88),(5.1,0.0),(3.7,0.88),(1.6,1.30),(-1.1,1.34),(-3.7,1.12),(-5.2,0.45)]
hull = extrude2d(_hp, 0.0, 1.15) | cut(extrude2d(_hc, 0.58, 1.5)) | scale({sc:.2f},{sc:.2f},{sc:.2f}) | mat("dh{idx}_hull", color=(0.94,0.94,0.91), metallic=0.05, roughness=0.40)
stripe = extrude2d(_hp, 0.55, 0.92) | cut(extrude2d(_hc, 0.4, 1.2)) | scale({sc*1.015:.3f},{sc*1.025:.3f},{sc:.2f}) | mat("dh{idx}_stripe", color={stripe}, metallic=0.08, roughness=0.38)
_bow = tube([(4.9,0,0.9),(5.75,0,1.45),(6.05,0,2.25),(5.92,0,2.82)], r=0.14)
wood = (_bow | add(extrude2d(_hc, 0.46, 0.62))) | scale({sc:.2f},{sc:.2f},{sc:.2f}) | mat("dh{idx}_wood", color=(0.56,0.36,0.20), metallic=0.0, roughness=0.65)
_cab = union([box(4.6,2.25,0.95,z0=0.60,at=(-1.2,0,0)), box(5.4,2.65,0.16,z0=1.78,at=(-1.0,0,0))] + [cyl(0.06,1.25,segs=8,z0=0.58,at=p) for p in [(-3.4,-1.1,0),(-3.4,1.1,0),(1.2,-1.1,0),(1.2,1.1,0)]])
cabin = _cab | scale({sc:.2f},{sc:.2f},{sc:.2f}) | mat("dh{idx}_canopy", color={canopy}, metallic=0.05, roughness=0.50)
"""))

    specs.append(("37_harbour_ferry", """# 37_harbour_ferry.sculta (Twin-deck inter-island ferry)
_hp = [(-7.8,-1.9),(-5.5,-2.2),(3.8,-2.2),(6.5,-1.45),(8.0,0.0),(6.5,1.45),(3.8,2.2),(-5.5,2.2),(-7.8,1.9)]
_body = union([extrude2d(_hp,0.0,1.25), box(10.8,3.65,1.35,z0=1.22,at=(-0.6,0,0)), box(9.4,3.85,0.22,z0=2.55,at=(-0.9,0,0)), box(4.4,3.0,1.15,z0=2.74,at=(0.9,0,0)), box(8.8,3.6,0.18,z0=3.92,at=(-1.3,0,0))] + [cyl(0.08,1.25,segs=8,z0=2.72,at=p) for p in [(-5.1,-1.55,0),(-5.1,1.55,0),(-2.9,-1.55,0),(-2.9,1.55,0)]])
body = _body | mat("ferry_white", color=(0.95,0.95,0.93), metallic=0.08, roughness=0.35)
accent = extrude2d(_hp,0.38,0.72) | scale(1.01,1.02,1.0) | mat("ferry_navy", color=(0.08,0.32,0.56), metallic=0.15, roughness=0.34)
glass = (box(9.8,3.74,0.62,z0=1.68,at=(-0.6,0,0)) | add(box(4.48,3.08,0.62,z0=3.08,at=(0.9,0,0)))) | mat("ferry_glass", color=(0.08,0.18,0.28), metallic=0.45, roughness=0.12)
"""))

    specs.append(("38_speedboat", """# 38_speedboat.sculta (Maldives island transfer speedboat)
_hp = [(-4.2,-1.15),(-2.0,-1.35),(2.2,-1.25),(4.5,0.0),(2.2,1.25),(-2.0,1.35),(-4.2,1.15)]
hull = extrude2d(_hp, 0.0, 0.85) | mat("sb_white", color=(0.95,0.96,0.97), metallic=0.12, roughness=0.25)
stripe = extrude2d(_hp, 0.42, 0.65) | scale(1.015,1.02,1.0) | mat("sb_teal", color=(0.08,0.62,0.66), metallic=0.15, roughness=0.28)
cabin = box(3.2, 1.9, 0.85, z0=0.82, at=(-0.4, 0, 0)) | mat("sb_glass", color=(0.09,0.18,0.26), metallic=0.55, roughness=0.10)
canopy = box(3.6, 2.05, 0.14, z0=1.65, at=(-0.55, 0, 0)) | mat("sb_roof", color=(0.95,0.95,0.93), metallic=0.05, roughness=0.35)
"""))

    specs.append(("39_liveaboard_yacht", """# 39_liveaboard_yacht.sculta (Dive liveaboard yacht)
_hp = [(-10.5,-2.4),(-6.5,-2.9),(5.0,-2.8),(8.8,-1.8),(11.0,0.0),(8.8,1.8),(5.0,2.8),(-6.5,2.9),(-10.5,2.4)]
_b = union([extrude2d(_hp,0.0,1.6), box(13.5,4.8,1.7,z0=1.55,at=(-1.2,0,0)), box(9.8,4.1,1.5,z0=3.20,at=(-1.0,0,0)), box(6.0,3.2,0.9,z0=4.65,at=(0.2,0,0))])
body = _b | mat("yacht_white", color=(0.96,0.96,0.95), metallic=0.1, roughness=0.22)
glass = union([box(12.2,4.9,0.75,z0=2.1,at=(-1.2,0,0)), box(8.6,4.2,0.68,z0=3.7,at=(-1.0,0,0))]) | mat("yacht_glass", color=(0.06,0.15,0.24), metallic=0.65, roughness=0.08)
trim = extrude2d(_hp,0.4,0.85) | scale(1.01,1.02,1.0) | mat("yacht_navy", color=(0.08,0.18,0.36), metallic=0.2, roughness=0.28)
"""))

    specs.append(("40_tugboat", """# 40_tugboat.sculta (Harbour tugboat)
_hp = [(-5.8,-2.2),(-3.5,-2.7),(3.0,-2.7),(5.5,-1.5),(6.2,0.0),(5.5,1.5),(3.0,2.7),(-3.5,2.7),(-5.8,2.2)]
hull = extrude2d(_hp, 0.0, 1.55) | mat("tug_red", color=(0.74,0.18,0.14), metallic=0.15, roughness=0.45)
wheelhouse = box(4.4, 3.2, 2.3, z0=1.5, at=(0.5, 0, 0)) | mat("tug_white", color=(0.94,0.93,0.90), metallic=0.05, roughness=0.42)
funnel = cyl(0.65, 2.2, segs=12, z0=3.5, at=(-1.2, 0, 0)) | mat("tug_yellow", color=(0.94,0.72,0.18), metallic=0.15, roughness=0.40)
glass = box(4.5, 3.3, 0.72, z0=2.8, at=(0.5, 0, 0)) | mat("tug_glass", color=(0.08,0.16,0.24), metallic=0.5, roughness=0.12)
"""))

    specs.append(("41_container_barge", """# 41_container_barge.sculta (Supply barge with colorful shipping containers)
hull = box(22.0, 7.6, 1.45, z0=0.0) | mat("barge_dark", color=(0.20,0.24,0.28), metallic=0.35, roughness=0.55)
_c1 = box(6.0, 2.5, 2.5, z0=1.42, at=(-5.5, -1.6, 0)) | add(box(6.0, 2.5, 2.5, z0=1.42, at=(1.5, 1.6, 0)))
_c2 = box(6.0, 2.5, 2.5, z0=1.42, at=(-5.5, 1.6, 0)) | add(box(6.0, 2.5, 2.5, z0=3.90, at=(-5.5, -1.6, 0)))
_c3 = box(6.0, 2.5, 2.5, z0=1.42, at=(1.5, -1.6, 0)) | add(box(6.0, 2.5, 2.5, z0=3.90, at=(1.5, 1.6, 0)))
cont_blue = _c1 | mat("barge_blue", color=(0.12,0.42,0.72), metallic=0.25, roughness=0.48)
cont_red = _c2 | mat("barge_red", color=(0.78,0.26,0.20), metallic=0.25, roughness=0.48)
cont_green = _c3 | mat("barge_green", color=(0.16,0.56,0.38), metallic=0.25, roughness=0.48)
cabin = box(3.2, 5.2, 3.6, z0=1.42, at=(8.2, 0, 0)) | mat("barge_cab", color=(0.94,0.93,0.90), metallic=0.05, roughness=0.44)
"""))

    specs.append(("42_sailboat", """# 42_sailboat.sculta (Lagoon sailboat with tall mast and billowing sail)
_hp = [(-5.4,-0.8),(-2.6,-1.6),(2.2,-1.45),(5.8,0.0),(2.2,1.45),(-2.6,1.6),(-5.4,0.8)]
hull = extrude2d(_hp, 0.0, 1.05) | mat("sail_hull", color=(0.95,0.95,0.93), metallic=0.05, roughness=0.32)
mast = cyl(0.11, 10.6, segs=10, z0=0.9, at=(0.4, 0, 0)) | add(box(4.8, 0.14, 0.14, z0=2.1, at=(-2.0, 0, 0))) | mat("sail_mast", color=(0.78,0.80,0.82), metallic=0.75, roughness=0.28)
_main = extrude2d([(0.2, 0.0),(0.2, 8.2),(-4.2, 0.0)], -0.06, 0.06) | rot(90, 0, 0) | move(0.2, 0, 2.2)
_jib = extrude2d([(0.6, 0.0),(0.6, 6.8),(4.6, 0.0)], -0.05, 0.05) | rot(90, 0, 0) | move(0.6, 0, 1.6)
sail = (_main | add(_jib)) | mat("sail_cloth", color=(0.97,0.96,0.92), metallic=0.0, roughness=0.68)
"""))

    specs.append(("43_seaplane", """# 43_seaplane.sculta (Maldivian Twin Otter floatplane on twin pontoons)
_f1 = box(8.6, 0.92, 0.68, z0=0.0, at=(0, -1.65, 0))
_f2 = box(8.6, 0.92, 0.68, z0=0.0, at=(0,  1.65, 0))
floats = _f1 | add(_f2) | mat("sp_floats", color=(0.94,0.95,0.96), metallic=0.18, roughness=0.32)
_struts = [cyl(0.09, 1.9, segs=8, z0=0.55, at=p) for p in [(-1.4,-1.65,0),(-1.4,1.65,0),(1.4,-1.65,0),(1.4,1.65,0)]]
_xbars = [box(0.24, 3.5, 0.16, z0=0.72, at=(-1.4,0,0)), box(0.24, 3.5, 0.16, z0=0.72, at=(1.4,0,0)), box(0.24, 3.5, 0.16, z0=2.12, at=(-1.4,0,0)), box(0.24, 3.5, 0.16, z0=2.12, at=(1.4,0,0))]
_fus = box(10.8, 1.85, 1.85, z0=2.15, at=(-0.4, 0, 0))
_wing = box(2.35, 16.4, 0.28, z0=3.92, at=(0.4, 0, 0))
_tail_v = box(1.9, 0.22, 2.75, z0=3.65, at=(-5.2, 0, 0))
_tail_h = box(1.3, 5.2, 0.20, z0=3.95, at=(-5.2, 0, 0))
body = union([_fus, _wing, _tail_v, _tail_h] + _struts + _xbars) | mat("sp_body", color=(0.95,0.95,0.93), metallic=0.22, roughness=0.28)
_eng = [cyl(0.45, 2.2, segs=12, axis=x, at=(0.9, y, 3.85)) for y in [-3.1, 3.1]]
accent = union(_eng + [box(10.9, 1.92, 0.55, z0=2.45, at=(-0.4, 0, 0))]) | mat("sp_red_livery", color=(0.88,0.22,0.18), metallic=0.25, roughness=0.30)
glass = box(1.8, 1.90, 0.65, z0=3.05, at=(3.0, 0, 0)) | mat("sp_glass", color=(0.08,0.16,0.24), metallic=0.60, roughness=0.10)
"""))

    # 44-51: 8 Vehicles
    specs.append(("44_motorbike", """# 44_motorbike.sculta (Compact urban motorbike)
_body = box(1.55, 0.42, 0.52, z0=0.45) | add(box(0.55, 0.72, 0.14, z0=0.98, at=(0.55, 0, 0)))
body = _body | mat("facade_tint", color=(0.86,0.26,0.22), metallic=0.35, roughness=0.32)
tires = (cyl(0.30, 0.16, segs=14, axis=y, at=(-0.68,0,0.30)) | add(cyl(0.30, 0.16, segs=14, axis=y, at=(0.68,0,0.30)))) | mat("mb_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
seat = box(0.85, 0.36, 0.18, z0=0.88, at=(-0.22,0,0)) | mat("mb_seat", color=(0.16,0.16,0.18), metallic=0.0, roughness=0.72)
"""))
    specs.append(("45_scooter", """# 45_scooter.sculta (Male street scooter)
_body = box(1.35, 0.52, 0.48, z0=0.34) | add(box(0.32, 0.50, 0.68, z0=0.36, at=(0.52, 0, 0))) | add(box(0.28, 0.66, 0.12, z0=1.02, at=(0.52, 0, 0)))
body = _body | mat("facade_tint", color=(0.20,0.62,0.68), metallic=0.30, roughness=0.30)
tires = (cyl(0.24, 0.14, segs=12, axis=y, at=(-0.56,0,0.24)) | add(cyl(0.24, 0.14, segs=12, axis=y, at=(0.56,0,0.24)))) | mat("sc_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))
    specs.append(("46_compact_car", """# 46_compact_car.sculta (Compact city car)
body = (box(4.0,1.66,0.56,z0=0.28) | add(box(2.15,1.46,0.58,z0=0.82,at=(-0.2,0,0))) | add(box(1.98,1.40,0.08,z0=1.37,at=(-0.2,0,0)))) | mat("facade_tint", color=(0.86,0.32,0.28), metallic=0.32, roughness=0.32)
glass = (box(1.92,1.50,0.44,z0=0.88,at=(-0.2,0,0)) | add(box(2.20,1.28,0.42,z0=0.88,at=(-0.2,0,0)))) | mat("car_glass", color=(0.09,0.13,0.18), metallic=0.45, roughness=0.12)
tires = union([cyl(0.31,0.24,segs=16,axis=y,at=p) for p in [(-1.22,-0.78,0.31),(-1.22,0.78,0.31),(1.22,-0.78,0.31),(1.22,0.78,0.31)]]) | mat("car_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))
    specs.append(("47_taxi", """# 47_taxi.sculta (Island taxi with roof sign)
body = (box(4.1,1.68,0.56,z0=0.28) | add(box(2.2,1.48,0.58,z0=0.82,at=(-0.2,0,0)))) | mat("taxi_yellow", color=(0.95,0.74,0.16), metallic=0.25, roughness=0.34)
sign = box(0.38, 0.72, 0.22, z0=1.38, at=(0.0, 0, 0)) | mat("taxi_sign", color=(1.0,0.94,0.72), emissive=(1.0,0.90,0.60), emissive_strength=1.5)
glass = (box(1.98,1.52,0.44,z0=0.88,at=(-0.2,0,0)) | add(box(2.24,1.30,0.42,z0=0.88,at=(-0.2,0,0)))) | mat("taxi_glass", color=(0.09,0.13,0.18), metallic=0.45, roughness=0.12)
tires = union([cyl(0.31,0.24,segs=14,axis=y,at=p) for p in [(-1.24,-0.80,0.31),(-1.24,0.80,0.31),(1.24,-0.80,0.31),(1.24,0.80,0.31)]]) | mat("taxi_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))
    specs.append(("48_minivan", """# 48_minivan.sculta (Family/hotel minivan)
body = box(4.6, 1.82, 1.48, z0=0.34) | mat("facade_tint", color=(0.92,0.93,0.94), metallic=0.25, roughness=0.32)
glass = (box(3.4,1.88,0.56,z0=1.10,at=(-0.15,0,0)) | add(box(4.66,1.58,0.54,z0=1.10,at=(0,0,0)))) | mat("van_glass", color=(0.08,0.14,0.20), metallic=0.50, roughness=0.12)
tires = union([cyl(0.34,0.26,segs=14,axis=y,at=p) for p in [(-1.42,-0.86,0.34),(-1.42,0.86,0.34),(1.42,-0.86,0.34),(1.42,0.86,0.34)]]) | mat("van_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))
    specs.append(("49_pickup_truck", """# 49_pickup_truck.sculta (Compact utility pickup)
body = (box(4.8,1.78,0.62,z0=0.36) | add(box(1.9,1.66,0.78,z0=0.96,at=(0.75,0,0)))) | mat("facade_tint", color=(0.24,0.44,0.62), metallic=0.25, roughness=0.38)
glass = box(1.96, 1.56, 0.56, z0=1.08, at=(0.75, 0, 0)) | mat("pk_glass", color=(0.08,0.14,0.20), metallic=0.5, roughness=0.12)
tires = union([cyl(0.36,0.28,segs=14,axis=y,at=p) for p in [(-1.48,-0.86,0.36),(-1.48,0.86,0.36),(1.48,-0.86,0.36),(1.48,0.86,0.36)]]) | mat("pk_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))
    specs.append(("50_delivery_truck", """# 50_delivery_truck.sculta (Box delivery truck)
cab = box(1.8, 2.0, 1.85, z0=0.45, at=(2.1, 0, 0)) | mat("tr_cab", color=(0.94,0.94,0.92), metallic=0.15, roughness=0.38)
cargo = box(4.2, 2.15, 2.35, z0=0.55, at=(-0.95, 0, 0)) | mat("facade_tint", color=(0.88,0.88,0.86), metallic=0.12, roughness=0.48)
glass = box(0.4, 1.82, 0.72, z0=1.42, at=(2.85, 0, 0)) | mat("tr_glass", color=(0.08,0.14,0.20), metallic=0.5, roughness=0.12)
tires = union([cyl(0.42,0.30,segs=14,axis=y,at=p) for p in [(-1.85,-0.98,0.42),(-1.85,0.98,0.42),(1.95,-0.98,0.42),(1.95,0.98,0.42)]]) | mat("tr_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))
    specs.append(("51_city_minibus", """# 51_city_minibus.sculta (Island shuttle minibus)
body = box(6.8, 2.15, 2.25, z0=0.42) | mat("bus_body", color=(0.12,0.56,0.58), metallic=0.22, roughness=0.35)
stripe = box(6.86, 2.20, 0.36, z0=0.88) | mat("bus_stripe", color=(0.95,0.95,0.93), metallic=0.1, roughness=0.36)
glass = (box(5.9,2.21,0.82,z0=1.48) | add(box(6.86,1.88,0.80,z0=1.48))) | mat("bus_glass", color=(0.08,0.15,0.22), metallic=0.55, roughness=0.12)
tires = union([cyl(0.42,0.30,segs=14,axis=y,at=p) for p in [(-2.15,-0.98,0.42),(-2.15,0.98,0.42),(2.15,-0.98,0.42),(2.15,0.98,0.42)]]) | mat("bus_tire", color=(0.12,0.12,0.13), metallic=0.0, roughness=0.82)
"""))

    # 52-63: 12 Street & Rooftop Clutter Props
    specs.append(("52_coconut_palm", """# 52_coconut_palm.sculta (Single coconut palm)
_tp = [(0,0,0),(0.04,0.01,1.4),(0.14,0.04,2.9),(0.29,0.09,4.5),(0.46,0.14,6.1),(0.58,0.17,7.65)]
trunk = (cone(0.32,0.23,0.9,segs=12,z0=0.0) | add(tube(_tp, r=0.20))) | mat("p52_bark", color=(0.46,0.36,0.26), metallic=0.0, roughness=0.88)
coconuts = union([sphere(0.17,segs=8,at=(0.58+0.23*cos(2*pi*i/4),0.17+0.23*sin(2*pi*i/4),7.40)) for i in range(4)]) | mat("p52_nut", color=(0.42,0.30,0.14), metallic=0.0, roughness=0.72)
def fb(a,p,l=3.2) = ((box(l*0.44,0.62,0.10) | rot(0,-14,0) | move(l*0.20,0,0.12)) | add(box(l*0.44,0.48,0.09) | rot(0,8,0) | move(l*0.56,0,0.20)) | add(box(l*0.42,0.30,0.08) | rot(0,26,0) | move(l*0.88,0,-0.02))) | rot(0,p,a) | move(0.58,0.17,7.62)
fronds = union([fb(i*60,8,3.2) for i in range(6)] + [fb(i*90+25,-18,2.55) for i in range(4)]) | mat("p52_frond", color=(0.20,0.54,0.22), metallic=0.0, roughness=0.62)
"""))
    specs.append(("53_double_palm", """# 53_double_palm.sculta (Twin leaning coconut palms)
_t1 = [(0,0,0),(0.1,0.0,1.8),(0.35,0.05,3.8),(0.68,0.1,5.8),(0.95,0.12,7.6)]
_t2 = [(-0.2,0,0),(-0.35,-0.05,1.5),(-0.65,-0.12,3.4),(-0.92,-0.18,5.4),(-1.12,-0.22,6.6)]
trunk = (tube(_t1, r=0.19) | add(tube(_t2, r=0.17))) | mat("p53_bark", color=(0.45,0.35,0.25), metallic=0.0, roughness=0.88)
def fb1(a,p,l=2.9) = ((box(l*0.48,0.58,0.09) | rot(0,-12,0) | move(l*0.24,0,0.12)) | add(box(l*0.48,0.38,0.08) | rot(0,18,0) | move(l*0.66,0,0.10))) | rot(0,p,a) | move(0.95,0.12,7.55)
def fb2(a,p,l=2.5) = ((box(l*0.48,0.52,0.09) | rot(0,-12,0) | move(l*0.24,0,0.10)) | add(box(l*0.48,0.34,0.08) | rot(0,18,0) | move(l*0.66,0,0.08))) | rot(0,p,a) | move(-1.12,-0.22,6.55)
fronds = union([fb1(i*60,8,2.9) for i in range(6)] + [fb2(i*72+18,10,2.5) for i in range(5)]) | mat("p53_frond", color=(0.18,0.50,0.20), metallic=0.0, roughness=0.62)
"""))
    specs.append(("54_banyan_tree", """# 54_banyan_tree.sculta (Shade banyan tree for Republic Square)
trunk = (cone(0.65,0.42,3.4,segs=10,z0=0.0) | add(cyl(0.18,3.2,segs=8,z0=0.0,at=(0.9,0.2,0))) | add(cyl(0.16,3.1,segs=8,z0=0.0,at=(-0.8,-0.3,0)))) | mat("ban_bark", color=(0.38,0.30,0.22), metallic=0.0, roughness=0.90)
canopy = union([icosphere(2.8,subdiv=1,at=(0,0,5.2)), icosphere(2.1,subdiv=1,at=(1.9,0.6,4.8)), icosphere(2.0,subdiv=1,at=(-1.8,-0.5,4.9)), icosphere(1.9,subdiv=1,at=(0.3,-1.6,4.7))]) | mat("ban_leaf", color=(0.16,0.46,0.18), metallic=0.0, roughness=0.72)
"""))
    specs.append(("55_street_lamp", """# 55_street_lamp.sculta (Single coastal lamp)
post = union([cyl(0.24,0.22,segs=12,z0=0.0), cyl(0.16,0.65,segs=12,z0=0.20), cone(0.09,0.055,4.45,segs=12,z0=0.82), arc_tube(center=(0.38,0,5.15),rx=0.38,rz=0.32,start=180,end=0,r=0.045), cone(0.24,0.06,0.18,segs=12,z0=5.12,at=(0.76,0,0))]) | mat("l55_metal", color=(0.20,0.24,0.28), metallic=0.82, roughness=0.32)
lamp = cyl(0.14,0.26,segs=12,z0=4.88,at=(0.76,0,0)) | mat("l55_glow", color=(1.0,0.90,0.68), emissive=(1.0,0.85,0.55), emissive_strength=3.0)
"""))
    specs.append(("56_twin_lamp", """# 56_twin_lamp.sculta (Boulevard twin-arm lamp)
post = union([cyl(0.26,0.26,segs=12,z0=0.0), cone(0.12,0.07,5.4,segs=12,z0=0.24), box(2.2,0.12,0.12,z0=5.45), cone(0.24,0.06,0.18,segs=12,z0=5.42,at=(-1.05,0,0)), cone(0.24,0.06,0.18,segs=12,z0=5.42,at=(1.05,0,0))]) | mat("l56_metal", color=(0.20,0.24,0.28), metallic=0.82, roughness=0.32)
lamps = (cyl(0.14,0.24,segs=10,z0=5.20,at=(-1.05,0,0)) | add(cyl(0.14,0.24,segs=10,z0=5.20,at=(1.05,0,0)))) | mat("l56_glow", color=(1.0,0.90,0.68), emissive=(1.0,0.85,0.55), emissive_strength=3.0)
"""))
    specs.append(("57_rooftop_ac_tank", """# 57_rooftop_ac_tank.sculta (Water tank + twin AC condensers)
stand = box(1.12,1.12,0.28,z0=0.0,at=(-0.68,0,0)) | mat("rt_stand", color=(0.36,0.38,0.40), metallic=0.45, roughness=0.55)
tank = (cyl(0.52,1.12,segs=16,z0=0.26,at=(-0.68,0,0)) | add(cyl(0.22,0.16,segs=10,z0=1.36,at=(-0.68,0,0)))) | mat("rt_tank", color=(0.14,0.44,0.72), metallic=0.05, roughness=0.44)
ac = (box(0.95,0.58,0.72,z0=0.0,at=(0.68,-0.38,0)) | add(box(0.95,0.58,0.72,z0=0.0,at=(0.68,0.38,0)))) | mat("rt_ac", color=(0.82,0.80,0.74), metallic=0.18, roughness=0.52)
vents = (cyl(0.20,0.08,segs=10,axis=y,at=(0.68,-0.66,0.36)) | add(cyl(0.20,0.08,segs=10,axis=y,at=(0.68,0.66,0.36)))) | mat("rt_vent", color=(0.16,0.18,0.20), metallic=0.35, roughness=0.60)
"""))
    specs.append(("58_solar_array", """# 58_solar_array.sculta (Rooftop tilted solar panel rack)
_p1 = box(1.8, 1.05, 0.08) | rot(22, 0, 0) | move(-0.98, 0, 0.58)
_p2 = box(1.8, 1.05, 0.08) | rot(22, 0, 0) | move( 0.98, 0, 0.58)
panels = (_p1 | add(_p2)) | mat("sol_blue", color=(0.08,0.18,0.42), metallic=0.72, roughness=0.16)
frame = union([box(0.10,0.10,0.72,z0=0.0,at=p) for p in [(-1.6,0.38,0),(-0.3,0.38,0),(0.3,0.38,0),(1.6,0.38,0)]]) | mat("sol_frame", color=(0.72,0.75,0.78), metallic=0.80, roughness=0.30)
"""))
    specs.append(("59_satellite_dish", """# 59_satellite_dish.sculta (Rooftop satellite dish)
base = (cyl(0.32,0.12,segs=12,z0=0.0) | add(cyl(0.06,0.95,segs=10,z0=0.10))) | mat("sat_base", color=(0.35,0.38,0.42), metallic=0.75, roughness=0.38)
_d = (cone(0.15, 0.72, 0.24, segs=18) | rot(48, 0, 0) | move(0, 0.08, 1.05))
dish = _d | mat("sat_white", color=(0.92,0.92,0.90), metallic=0.25, roughness=0.40)
"""))
    specs.append(("60_mooring_bollard", """# 60_mooring_bollard.sculta (Harbour quay cast-iron bollard)
bollard = union([cyl(0.26,0.10,segs=12,z0=0.0), cyl(0.16,0.55,segs=12,z0=0.08), cyl(0.22,0.14,segs=12,z0=0.58)]) | mat("bol_iron", color=(0.24,0.26,0.28), metallic=0.78, roughness=0.48)
"""))
    specs.append(("61_cafe_umbrella", """# 61_cafe_umbrella.sculta (Waterfront cafe shade umbrella)
pole = (cyl(0.28,0.10,segs=12,z0=0.0) | add(cyl(0.045,2.45,segs=10,z0=0.08))) | mat("umb_pole", color=(0.45,0.34,0.22), metallic=0.2, roughness=0.55)
canopy = cone(1.65, 0.08, 0.62, segs=8, z0=2.05) | mat("facade_tint", color=(0.14,0.58,0.62), metallic=0.0, roughness=0.68)
"""))
    specs.append(("62_seawall_barrier", """# 62_seawall_barrier.sculta (Concrete coastal bollard/barrier segment)
barrier = box(2.4, 0.58, 0.72, z0=0.0) | mat("bar_conc", color=(0.76,0.75,0.72), metallic=0.0, roughness=0.84)
stripe = box(2.44, 0.62, 0.16, z0=0.42) | mat("bar_stripe", color=(0.88,0.58,0.14), metallic=0.05, roughness=0.55)
"""))
    specs.append(("63_bench_planter", """# 63_bench_planter.sculta (Promenade concrete bench & shrub planter)
planter = box(2.2, 0.85, 0.58, z0=0.0) | mat("pl_conc", color=(0.82,0.80,0.76), metallic=0.0, roughness=0.78)
bush = union([icosphere(0.46,subdiv=1,at=(-0.62,0,0.78)), icosphere(0.50,subdiv=1,at=(0.0,0,0.84)), icosphere(0.45,subdiv=1,at=(0.62,0,0.76))]) | mat("pl_bush", color=(0.18,0.52,0.22), metallic=0.0, roughness=0.72)
"""))

    assert len(specs) == 64, f"Expected 64 archetypes, got {len(specs)}"
    return specs


def parse_bbox(eval_out: str) -> Tuple[float, float, float]:
    min_x = min_y = min_z = 1e9
    max_x = max_y = max_z = -1e9
    found = False
    for m in re.finditer(
        r"bbox=\[(-?\d+\.?\d*),(-?\d+\.?\d*),(-?\d+\.?\d*)\]\.\.\[(-?\d+\.?\d*),(-?\d+\.?\d*),(-?\d+\.?\d*)\]",
        eval_out,
    ):
        found = True
        x0, y0, z0, x1, y1, z1 = map(float, m.groups())
        min_x = min(min_x, x0)
        min_y = min(min_y, y0)
        min_z = min(min_z, z0)
        max_x = max(max_x, x1)
        max_y = max(max_y, y1)
        max_z = max(max_z, z1)
    if not found:
        return (1.0, 1.0, 1.0)
    return (round(max_x - min_x, 2), round(max_y - min_y, 2), round(max_z - min_z, 2))


def process_one(idx: int, name: str, script: str) -> Dict:
    sc_path = KIT_DIR / f"{name}.sculta"
    glb_path = CACHE_DIR / f"{name}.glb"
    sc_path.write_text(script, encoding="utf-8")

    cmd = ["sculta", "eval", "--strict", "--scene", "--out", str(glb_path)]
    if name in HERO_PREVIEWS:
        cmd += ["--render", str(PREVIEWS_DIR / f"{name}.png")]
    cmd.append(str(sc_path))

    ev = subprocess.run(cmd, capture_output=True, text=True)
    eval_text = (ev.stdout or "") + "\n" + (ev.stderr or "")
    wt_ok = ("WT=ok" in eval_text) and not re.search(r"NM=[1-9]", eval_text)

    lt = subprocess.run(["sculta", "lint", "--json", str(sc_path)], capture_output=True, text=True)
    err_count = 0
    if lt.returncode != 0:
        err_count = -1
    else:
        try:
            lj = json.loads(lt.stdout)
            err_count = sum(1 for f in lj.get("findings", []) if f.get("severity") == "error")
        except Exception:
            err_count = -1

    ok = (
        ev.returncode == 0
        and lt.returncode == 0
        and wt_ok
        and err_count == 0
        and glb_path.exists()
        and glb_path.stat().st_size > 0
    )
    bx, by, bz = parse_bbox(eval_text)
    return {
        "id": idx,
        "name": name,
        "ok": ok,
        "eval_rc": ev.returncode,
        "lint_rc": lt.returncode,
        "err_count": err_count,
        "wt_ok": wt_ok,
        "glb_bytes": glb_path.stat().st_size if glb_path.exists() else 0,
        "bbox": [bx, by, bz],
        "supports_tint": 'mat("facade_tint"' in script,
        "error": eval_text.strip() if not ok else "",
    }


def main() -> int:
    KIT_DIR.mkdir(parents=True, exist_ok=True)
    CACHE_DIR.mkdir(parents=True, exist_ok=True)
    PREVIEWS_DIR.mkdir(parents=True, exist_ok=True)

    specs = build_all_specs()
    results: List[Dict] = []
    with ThreadPoolExecutor(max_workers=8) as ex:
        futs = [ex.submit(process_one, i, n, s) for i, (n, s) in enumerate(specs)]
        for f in as_completed(futs):
            results.append(f.result())

    results.sort(key=lambda r: r["id"])
    failed = [r for r in results if not r["ok"]]
    total_glb = sum(r["glb_bytes"] for r in results)

    MANIFEST_PATH.write_text(json.dumps(results, indent=2), encoding="utf-8")
    print(f"Validated {len(results)} archetypes: {len(results)-len(failed)} passed, {len(failed)} failed")
    print(f"Total LOD0 .glb size: {total_glb:,} bytes ({total_glb/1024:.1f} KB)")

    if failed:
        for r in failed:
            print(f"\nFAIL [{r['id']:02d}] {r['name']}: eval={r['eval_rc']} lint={r['lint_rc']} err={r['err_count']} wt={r['wt_ok']}")
            print(r["error"][:400])
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
