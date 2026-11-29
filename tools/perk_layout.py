"""Lay out each perk tree in tiers (COS-222): the root at the bottom, every perk directly above the perk that unlocks it, one
row per unlock step. Writes the x/y of every perk in content/perks.json; unlock paths do not change.

How: a perk's tree parent is its unlock path perk (each perk has one; a perk with only requirements hangs under the first).
Children are ordered by level requirement. Leaves take the next free column and a parent sits over the middle of its
children, so no two unlock lines cross (the page draws them as elbows: up, across, up). A tree with several roots puts them side by side; when that gets wider than MAX_W
columns the small trees wrap onto a second shelf above the first.

  python -I tools/perk_layout.py            # rewrite content/perks.json
  python -I tools/perk_layout.py --check    # print the trees and their line crossings, change nothing
"""
import json
import math
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PERKS = ROOT / "content" / "perks.json"

TREES = ["melee_offense", "ranged_offense", "magic_offense", "defense", "support", "utility"]  # mastery perks are not in a tree
MAX_W = 6        # columns before a tree with several roots wraps
SHELF_GAP = 0.6  # extra rows between two shelves, so a shelf does not read as the next tier


def tree_parent(p, ids):
    for q in p.get("unlockPath", []) + p.get("requires", []):
        if q in ids:
            return q
    return None


def layout_tree(perks):
    """{id: (x, y)} for one tree: columns and rows 1 apart, y down, roots on the bottom row of their shelf."""
    ids = {p["id"] for p in perks}
    by = {p["id"]: p for p in perks}
    order = lambda i: (by[i]["levelReq"], by[i].get("legacyIndex", 0), i)
    kids = {i: [] for i in ids}
    roots = []
    for p in perks:
        if len([q for q in p.get("unlockPath", []) if q in ids]) > 1:
            print(f"warning: {p['id']} has several unlock parents; drawn under the first", file=sys.stderr)
        parent = tree_parent(p, ids)
        (kids[parent] if parent else roots).append(p["id"])
    for v in kids.values():
        v.sort(key=order)
    roots.sort(key=order)

    def place(i, depth, col, out):
        """Places the subtree of i from column col on; returns its width."""
        if not kids[i]:
            out[i] = (col, depth)
            return 1
        w = 0
        for k in kids[i]:
            w += place(k, depth + 1, col + w, out)
        out[i] = ((out[kids[i][0]][0] + out[kids[i][-1]][0]) / 2, depth)
        return w

    comps = []
    for r in roots:
        out = {}
        w = place(r, 0, 0, out)
        comps.append((w, 1 + max(d for _, d in out.values()), out))

    total = sum(w for w, _, _ in comps)
    shelves = [comps]
    if total > MAX_W and len(comps) > 1:
        target = max(math.ceil(total / math.ceil(total / MAX_W)), max(w for w, _, _ in comps))
        shelves = [[]]
        for c in sorted(comps, key=lambda c: -c[1]):  # stable: tall trees first, each group still in root order
            if shelves[-1] and sum(w for w, _, _ in shelves[-1]) + c[0] > target:
                shelves.append([])
            shelves[-1].append(c)

    widest = max(sum(w for w, _, _ in s) for s in shelves)
    pos, base = {}, 0.0
    for s in shelves:
        col = (widest - sum(w for w, _, _ in s)) / 2
        for w, _, out in s:
            for i, (x, d) in out.items():
                pos[i] = (x + col, base + d)
            col += w
        base += max(h for _, h, _ in s) + SHELF_GAP
    top = max(t for _, t in pos.values())
    return {i: (round(x, 2), round(top - t, 2)) for i, (x, t) in pos.items()}


def layout(data):
    out = {}
    for cat in TREES:
        out.update(layout_tree([p for p in data["perks"] if p["category"] == cat]))
    return out


def edges(perks):
    ids = {p["id"] for p in perks}
    return [(q, p["id"]) for p in perks for q in p.get("unlockPath", []) if q in ids]


def crossings(perks, pos):
    """Unlock lines that cross each other, as straight lines between the boxes. The layout gives none; this guards the tool."""
    def side(a, b, c):
        return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])

    es = edges(perks)
    n = 0
    for k, (a, b) in enumerate(es):
        for c, d in es[k + 1:]:
            if len({a, b, c, d}) == 4 and side(pos[a], pos[b], pos[c]) * side(pos[a], pos[b], pos[d]) < 0                     and side(pos[c], pos[d], pos[a]) * side(pos[c], pos[d], pos[b]) < 0:
                n += 1
    return n


def text_view(perks, pos):
    rows = {}
    for p in perks:
        x, y = pos[p["id"]]
        rows.setdefault(y, []).append((x, p["name"]))
    lines = []
    for y in sorted(rows):
        line = ""
        for x, name in sorted(rows[y]):
            line = line.ljust(int(x * 14)) + name[:13]
        lines.append(line)
    return "\n".join(lines)


def main():
    data = json.load(open(PERKS, encoding="utf-8"))
    pos = layout(data)
    if "--check" in sys.argv:
        for cat in TREES:
            perks = [p for p in data["perks"] if p["category"] == cat]
            w = 1 + max(pos[p["id"]][0] for p in perks)
            h = 1 + max(pos[p["id"]][1] for p in perks)
            print(f"== {cat}: {len(perks)} perks, {w:g} x {h:g}, {crossings(perks, pos)} crossings")
            print(text_view(perks, pos))
        return
    for p in data["perks"]:
        if p["id"] in pos:
            p["x"], p["y"] = pos[p["id"]]
    open(PERKS, "w", encoding="utf-8", newline="\n").write(json.dumps(data, ensure_ascii=False, indent=2) + "\n")
    print("laid out", len(pos), "perks")


if __name__ == "__main__":
    main()
