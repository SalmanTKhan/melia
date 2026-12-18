"""Filter Laima treasure spawn points for the Gabija world.

Drops points on maps Gabija-world never references, and points within
--radius (XZ) of any Gabija NPC, warp statue or warp entrance on the same map.

Usage: python tools/treasure_filter.py [--radius 40] [--dry-run]
"""
import argparse, math, re, sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "packages/laima-world/db/treasure_spawn_points.txt"
DST = ROOT / "packages/gabija-world/db/treasure_spawn_points.txt"
SCRIPTS = ROOT / "packages/gabija-world/scripts/zone/content/world/gabija"

NUM = r"(-?\d+(?:\.\d+)?)"
POINT_RE = re.compile(r'\{\s*map:\s*"([^"]+)",\s*x:\s*' + NUM + r',\s*y:\s*' + NUM + r',\s*z:\s*' + NUM + r',\s*direction:\s*' + NUM + r'\s*\}')
NPC_RE = re.compile(r'AddNpc\(([^;]*?)"(\w+)"\s*,\s*' + NUM + r'\s*,\s*' + NUM + r'\s*,')
STATUE_RE = re.compile(r'AddWarpStatue\([^;]*?"(\w+)"\s*,\s*' + NUM + r'\s*,\s*' + NUM + r'\s*,\s*' + NUM + r'\s*,')
FROM_RE = re.compile(r'From\(\s*"(\w+)"\s*,\s*' + NUM + r'\s*,\s*' + NUM + r'\s*\)')
ANY_MAP_RE = re.compile(r'"([a-z]{1,3}_\w+)"', re.I)


def collect_obstacles():
    obstacles = defaultdict(list)
    maps = set()
    unparsed = []
    for f in SCRIPTS.rglob("*.cs"):
        text = f.read_text(encoding="utf-8-sig", errors="replace")
        maps.update(m.lower() for m in ANY_MAP_RE.findall(text))
        npc_calls = text.count("AddNpc(")
        found = 0
        for m in NPC_RE.finditer(text):
            obstacles[m.group(2).lower()].append((float(m.group(3)), float(m.group(4)), "npc"))
            found += 1
        for m in STATUE_RE.finditer(text):
            obstacles[m.group(1).lower()].append((float(m.group(2)), float(m.group(4)), "statue"))
        for m in FROM_RE.finditer(text):
            obstacles[m.group(1).lower()].append((float(m.group(2)), float(m.group(3)), "warp"))
        if found < npc_calls:
            unparsed.append((f.relative_to(ROOT), npc_calls - found))
    return obstacles, maps, unparsed


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--radius", type=float, default=40.0)
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    src_text = SRC.read_text(encoding="utf-8-sig")
    header = src_text[: src_text.index("[")]
    points = POINT_RE.findall(src_text)
    obstacles, maps, unparsed = collect_obstacles()

    kept, dropped_map, near = [], defaultdict(int), defaultdict(list)
    per_map_kept = defaultdict(int)
    for mp, x, y, z, d in points:
        key = mp.lower()
        if key not in maps:
            dropped_map[mp] += 1
            continue
        px, pz = float(x), float(z)
        hit = next(((ox, oz, k) for ox, oz, k in obstacles.get(key, [])
                    if math.hypot(px - ox, pz - oz) <= args.radius), None)
        if hit:
            near[mp].append((x, z, hit))
            continue
        kept.append((mp, x, y, z, d))
        per_map_kept[mp] += 1

    print(f"Source points: {len(points)}  kept: {len(kept)}  "
          f"removed (no map): {sum(dropped_map.values())}  removed (near NPC/warp): {sum(len(v) for v in near.values())}")
    print("\nMaps not in Gabija world:")
    for mp, n in sorted(dropped_map.items()):
        print(f"  {mp}: {n}")
    print(f"\nRemoved within {args.radius:g} of an NPC/warp:")
    for mp, items in sorted(near.items()):
        for x, z, (ox, oz, k) in items:
            print(f"  {mp} ({x},{z}) near {k} ({ox:g},{oz:g})")
    print("\nAddNpc calls with non-literal coords (not checked):")
    for f, n in unparsed:
        print(f"  {f}: {n}")

    if args.dry_run:
        return
    lines = [f'{{ map: "{mp}", x: {x}, y: {y}, z: {z}, direction: {d} }},' for mp, x, y, z, d in kept]
    DST.write_text(header + "[\n" + "\n".join(lines) + "\n]\n", encoding="utf-8")
    print(f"\nWrote {DST.relative_to(ROOT)}")


if __name__ == "__main__":
    sys.exit(main())
