"""REDLINE: decides where every building, tree and prop stands in Crown Coast (numpy only).

Reads the world kit's kit.json, uses the road and terrain builder, writes crown_coast_placement.json.
Blender --background --python Tools/World/build_placement.py -- <kit folder> <data folder>
yaw follows Unity: 0 = facing north (+z), 90 = facing east (+x).
"""
import json, math, os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_crown_coast as W


def build(kit, out):
    K = {m["name"]: m for m in json.load(open(os.path.join(kit, "kit.json")))["models"]}
    roads = W.build_roads(); cross = W.crossings(roads); H, _ = W.build_terrain(roads)
    rng = np.random.default_rng(7); cell = W.SIZE / (W.RES - 1)
    P = np.vstack([r["pts"] for r in roads]); HW = np.concatenate([np.full(len(r["pts"]), r["width"] / 2) for r in roads])

    def ground(x, z):
        x, z = np.clip(np.asarray(x, float) / cell, 0, W.RES - 1.001), np.clip(np.asarray(z, float) / cell, 0, W.RES - 1.001)
        i, j = z.astype(int), x.astype(int); a, b = z - i, x - j
        return H[i, j] * (1 - a) * (1 - b) + H[i + 1, j] * a * (1 - b) + H[i, j + 1] * (1 - a) * b + H[i + 1, j + 1] * a * b

    def edge(x, z):
        """Distance to the nearest asphalt edge."""
        x, z = np.atleast_1d(x).astype(float), np.atleast_1d(z).astype(float); d = np.empty(len(x))
        for k in range(0, len(x), 4000):
            d[k:k + 4000] = (np.hypot(x[k:k + 4000, None] - P[:, 0], z[k:k + 4000, None] - P[:, 2]) - HW).min(1)
        return d

    items, boxes, slabs = [], [], []

    def corners(x, z, yaw, w, d, grow=0.0, n=2):
        a = math.radians(yaw); f = np.array([math.sin(a), math.cos(a)]); r = np.array([math.cos(a), -math.sin(a)])
        u = np.linspace(-1, 1, n)
        return np.array([np.array([x, z]) + r * p * (w / 2 + grow) + f * q * (d / 2 + grow) for p in u for q in u])

    def hits(x, z, yaw, w, d, gap):
        a = corners(x, z, yaw, w, d, gap)
        for bx, bz, by, bw, bd in boxes:
            if math.hypot(bx - x, bz - z) > (math.hypot(w, d) + math.hypot(bw, bd)) / 2 + gap: continue
            b = corners(bx, bz, by, bw, bd); sep = False
            for t in (yaw, yaw + 90, by, by + 90):
                n = np.array([math.sin(math.radians(t)), math.cos(math.radians(t))]); p, q = a @ n, b @ n
                if p.max() <= q.min() or q.max() <= p.min(): sep = True; break
            if not sep: return True
        return False

    def put(name, x, z, yaw, y=None, scale=1.0):
        items.append([name, round(float(x), 2), round(float(ground(x, z) if y is None else y), 2), round(float(z), 2), round(float(yaw) % 360, 1), round(float(scale), 3)])

    def place(name, x, z, yaw, road=5.0, gap=2.0, drop=2.4, y=None):
        m = K[name]; w, d = m["width"], m["depth"]; c = corners(x, z, yaw, w, d, 0, 5)
        g = ground(c[:, 0], c[:, 1])
        if edge(c[:, 0], c[:, 1]).min() < road or hits(x, z, yaw, w, d, gap): return False
        if y is None:
            if g.max() - g.min() > drop or g.min() < 2.5: return False
            y = g.max() + .05
        boxes.append((x, z, yaw, w, d)); put(name, x, z, yaw, y); return True

    def fill(names, x0, x1, z0, z1, y, gaps=(3, 7)):
        """Buildings around the edge of a block, each facing its street."""
        for yaw, a0, a1 in ((180, x0, x1), (0, x0, x1), (270, z0, z1), (90, z0, z1)):
            t = a0 + rng.uniform(0, 4); tries = 0
            while t < a1 - 10 and tries < 40:
                n = names[rng.integers(len(names))]; w, d = K[n]["width"], K[n]["depth"]; tries += 1
                if t + w > a1: t += 2; continue
                c = t + w / 2
                x, z = {180: (c, z0 + d / 2), 0: (c, z1 - d / 2), 270: (x0 + d / 2, c), 90: (x1 - d / 2, c)}[yaw]
                if place(n, x, z, yaw, 4.5, 2.5, 99, y): t += w + rng.uniform(*gaps)
                else: t += 3

    # ---------------- city
    xs, zs = (1000, 1200, 1400, 1600), (217, 430, 630, 830)
    flats, offices = ["Apartment_A", "Apartment_B", "Apartment_C", "Apartment_D"], ["Office_A", "Office_B", "Office_C"]
    towers = ["Tower_A", "Tower_B", "Tower_C", "Tower_D"]
    look = {(0, 0): flats + ["Hotel"], (1, 0): ["Hotel", "Apartment_C", "Office_C"], (2, 0): flats + ["Hotel"],
            (0, 1): offices + ["Apartment_C"], (1, 1): towers, (2, 1): towers + offices, (0, 2): flats, (1, 2): offices + ["Tower_D"], (2, 2): flats + ["Office_C"]}
    top = 8.12
    for (i, j), names in look.items():
        x0, x1, z0, z1 = xs[i] + 7.6, xs[i + 1] - 7.6, zs[j] + (10.5 if j == 0 else 7.6), zs[j + 1] - 7.6
        slabs.append(dict(x=(x0 + x1) / 2, z=(z0 + z1) / 2, width=x1 - x0, depth=z1 - z0, top=top, height=1.2, material="WK_Paving"))
        fill(names, x0 + 3.6, x1 - 3.6, z0 + 3.6, z1 - 3.6, top)
        for x in np.arange(x0 + 45, x1 - 40, 13):
            for z in np.arange(z0 + 45, z1 - 40, 13):
                if not hits(x, z, 0, 5, 5, 1):
                    put(("Palm_C", "Olive", "Oak", "Palm_A")[rng.integers(4)], x + rng.uniform(-2, 2), z + rng.uniform(-2, 2), rng.uniform(0, 360), top, rng.uniform(.8, 1.1))

    # ---------------- houses along roads
    def along(road, name_list, spacing, offset, ok, sides=(-1, 1), jitter=0.0, road_gap=6.0, face=True, small=False):
        p = roads[road]["pts"]; hw = roads[road]["width"] / 2; t = np.gradient(p, axis=0); t /= np.linalg.norm(t[:, [0, 2]], axis=1)[:, None]; n = 0
        step = max(1, int(spacing / W.STEP))
        for side in sides:
            for k in range(int(step * (.25 if side > 0 else .7)), len(p), step):
                q, d = p[k], t[k]
                if not ok(q) or W.bridge_mask(q[None])[0]: continue
                if any(math.hypot(q[0] - c["pos"][0], q[2] - c["pos"][2]) < c["radius"] + 9 for c in cross): continue
                r = np.array([d[2], -d[0]]) * side; off = hw + offset + rng.uniform(0, jitter); nm = name_list[rng.integers(len(name_list))]
                x, z = q[0] + r[0] * off, q[2] + r[1] * off; yaw = math.degrees(math.atan2(-r[0], -r[1])) if face else rng.uniform(0, 360)
                if small:
                    if edge(x, z)[0] > offset - .7 and not hits(x, z, yaw, .6, .6, .8) and ground(x, z) > 2: put(nm, x, z, yaw, None, rng.uniform(.88, 1.12) if K[nm]["kind"] == "tree" else 1); n += 1
                elif place(nm, x, z, yaw, road_gap, 4): n += 1
        return n
    top_road = 1; valley = next(i for i, r in enumerate(roads) if r["name"] == "Valley Road")
    villas = ["Villa_A", "Villa_B", "Villa_C", "Apartment_B"]
    along(top_road, villas + ["Apartment_A"], 34, 15, lambda q: 665 < q[0] < 975 or 1625 < q[0] < 2080, jitter=5)
    along(0, ["Apartment_D", "Villa_A", "Villa_C", "Hotel", "Apartment_B"], 36, 19, lambda q: q[2] < 300 and (470 < q[0] < 975 or 1625 < q[0] < 1900), (-1,), 4)
    along(valley, villas[:3], 72, 17, lambda q: 890 < q[2] < 1900, jitter=14)
    along(0, villas[:3], 110, 22, lambda q: q[0] > 2140 and 560 < q[2] < 2080, (1, -1), 14)
    along(0, villas[:3], 130, 20, lambda q: q[2] > 1450 and q[0] < 2000, jitter=12)

    # ---------------- industrial district and quay
    wh = ["Warehouse_A", "Warehouse_B", "Warehouse_C"]
    for z0, z1 in ((492, 757), (783, 1048)):
        y = float(np.median(ground(np.linspace(335, 600, 30), np.full(30, (z0 + z1) / 2)))) + .2
        slabs.append(dict(x=463.5, z=(z0 + z1) / 2, width=291 if z0 > 700 else 279, depth=z1 - z0 - 4, top=round(y, 2), height=2.5, material="WK_Paving"))
        if z0 < 700: slabs[-1]["x"] = 470.0
        fill(wh, 334, 598, z0 + 8, z1 - 8, y, (10, 20))
        for x in np.arange(382, 560, 3.1):
            for z in np.arange(z0 + 62, z1 - 60, 13.6):
                lane = int((x - 382) / 3.1) % 7
                if lane > 3 or hits(x, z, 0, 2.6, 12.4, 1.5) or rng.random() < .25: continue
                for lv in range(1 + int(rng.integers(0, 3))): put("Container_" + ("Red", "Blue", "Green", "Orange", "Grey")[rng.integers(5)], x, z, 0 if rng.random() < .5 else 180, y + lv * 2.6)
    for x, z in ((680, 905), (700, 925), (680, 945), (700, 965), (722, 905), (722, 945)): place("Storage_Tank", x, z, 0, 6, 1.5, 3)
    for x, z in ((672, 1010), (690, 1012)): place("Chimney", x, z, 0, 6, 1, 3)
    gx, gz = np.meshgrid(np.linspace(395, 725, 60), np.linspace(126, 204, 30)); qy = round(float(ground(gx, gz).max()) + .12, 2); slabs.append(dict(x=560, z=165, width=330, depth=78, top=qy, height=20, material="WK_Paving"))
    for x in (455, 560, 660): boxes.append((x, 165, 180, 21, 74)); put("Harbour_Crane", x, 150, 180, qy)
    for x in np.arange(410, 715, 3.1):
        for z in (187,):
            if int((x - 410) / 3.1) % 8 < 5 and rng.random() < .8 and min(abs(x - c) for c in (455, 560, 660)) > 12:
                for lv in range(1 + int(rng.integers(0, 3))): put("Container_" + ("Red", "Blue", "Green", "Orange", "Grey")[rng.integers(5)], x, z, 0, qy + lv * 2.6)

    # ---------------- roadside
    streets = [i for i, r in enumerate(roads) if r["kind"] == "street"]
    for i in streets: along(i, ["Street_Lamp"], 40, 2.3, lambda q: 640 < q[0] < 2120, small=True)
    along(0, ["Street_Lamp"], 48, 2.4, lambda q: q[2] < 300 or q[0] > 2140, small=True)
    along(0, ["Palm_A", "Palm_B", "Palm_A"], 20, 5.2, lambda q: (q[2] < 300 and 380 < q[0] < 1960) or (q[0] > 2140 and 560 < q[2] < 2120), small=True, face=False)
    along(valley, ["Cypress"], 16, 6.0, lambda q: 880 < q[2] < 1250, small=True, face=False)
    along(0, ["Bench"], 60, 3.6, lambda q: q[2] < 300 and 960 < q[0] < 1660, (1,), small=True)
    along(0, ["Stone_Wall"], 9, 8.2, lambda q: q[2] < 300 and 960 < q[0] < 1660, (1,), small=True)
    along(0, ["Bus_Shelter"], 300, 3.4, lambda q: q[2] < 300 and 960 < q[0] < 1660, (-1,), small=True)
    main = roads[0]["pts"]; tan = np.gradient(main, axis=0); ang = np.unwrap(np.arctan2(tan[:, 0], tan[:, 2])); turn = np.gradient(ang) / W.STEP
    for k in range(0, len(main), 3):
        if abs(turn[k]) > 1 / 95 and main[k, 2] > 1450:
            d = tan[k] / np.hypot(tan[k, 0], tan[k, 2]); r = np.array([d[2], -d[0]]) * -np.sign(turn[k]); x, z = main[k, [0, 2]] + r * (8 + 3.3)
            if edge(x, z)[0] > 2.6: put("Chevron_Sign", x, z, math.degrees(math.atan2(-r[0], -r[1])), main[k, 1] - .1)
    for x, z, yaw in ((2126, 700, 165), (2174, 1050, 350), (2126, 1560, 165), (2174, 1900, 350), (820, 252, 100), (1760, 246, 285), (276, 1300, 160), (800, 852, 285)): place("Billboard", x, z, yaw, 6, 1, 3)

    # ---------------- forests, bushes, rocks
    def scatter(step, seed):
        r = np.random.default_rng(seed); g = np.arange(step / 2, W.SIZE, step); X, Z = np.meshgrid(g, g)
        return (X + r.uniform(-.48, .48, X.shape) * step).ravel().clip(2, 2498), (Z + r.uniform(-.48, .48, X.shape) * step).ravel().clip(2, 2498), r
    n1 = W.fractal(257, 77, 9, 4)
    bb = np.array([(b[0], b[1], math.hypot(b[3], b[4]) / 2) for b in boxes]); sb = [(s["x"], s["z"], s["width"] / 2 + 3, s["depth"] / 2 + 3) for s in slabs]

    def free(x, z, margin):
        ok = np.ones(len(x), bool)
        for bx, bz, br in bb: ok &= np.hypot(x - bx, z - bz) > br * .92 + margin
        for sx, sz, sw, sd in sb: ok &= (np.abs(x - sx) > sw) | (np.abs(z - sz) > sd)
        return ok
    slope = lambda x, z: np.hypot(ground(x + 3, z) - ground(x - 3, z), ground(x, z + 3) - ground(x, z - 3)) / 6
    patch = lambda x, z: n1[(z / W.SIZE * 256).astype(int), (x / W.SIZE * 256).astype(int)]
    x, z, r = scatter(12.5, 1); h, e = ground(x, z), edge(x, z); near = np.exp(-np.maximum(e - 60, 0) / 160)
    p = np.clip(.10 + .34 * (patch(x, z) > .1) + .30 * (patch(x, z) > .8), 0, 1) * (.22 + .78 * near) * np.where(h > 25, 1.35, .62)
    ok = (r.random(len(x)) < p) & (h > 3.5) & (h < 190) & (slope(x, z) < .75) & (e > 7) & free(x, z, 3)
    kinds = np.empty(len(x), object); u = r.random(len(x))
    for k in np.flatnonzero(ok):
        t = [("Palm_A", .45), ("Palm_B", .62), ("Olive", .88), ("Oak", 1)] if h[k] < 12 and (x[k] > 1900 or z[k] < 330) else \
            [("Olive", .42), ("Oak", .80), ("Cypress", .92), ("Pine_A", 1)] if h[k] < 35 else [("Pine_A", .34), ("Pine_B", .80), ("Oak", .92), ("Olive", 1)]
        kinds[k] = next(a for a, b in t if u[k] <= b); put(kinds[k], x[k], z[k], r.uniform(0, 360), h[k] - .1, r.uniform(.75, 1.25))
    x, z, r = scatter(14, 2); h, e = ground(x, z), edge(x, z)
    ok = (r.random(len(x)) < .55 * np.exp(-np.maximum(e - 20, 0) / 90) * (.5 + .5 * (patch(x, z) > -.2))) & (h > 2.6) & (h < 180) & (slope(x, z) < .9) & (e > 4.5) & free(x, z, 1)
    for k in np.flatnonzero(ok): put(("Bush_A", "Bush_B")[r.integers(2)], x[k], z[k], r.uniform(0, 360), h[k] - .05, r.uniform(.7, 1.5))
    x, z, r = scatter(24, 3); h, e = ground(x, z), edge(x, z); sl = slope(x, z)
    ok = (r.random(len(x)) < (.05 + .5 * (sl > .35)) * np.exp(-np.maximum(e - 40, 0) / 200)) & (h > 1) & (e > 9) & free(x, z, 4)
    for k in np.flatnonzero(ok): put(("Rock_A", "Rock_B", "Rock_C")[min(2, int(r.random() * 2.4))], x[k], z[k], r.uniform(0, 360), h[k] - .2, r.uniform(.7, 1.3))

    # ---------------- checks and output
    names = sorted(K); count = {n: sum(i[0] == n for i in items) for n in names}
    solid = [i for i in items if K[i[0]]["kind"] != "tree"]; c = []
    for i in solid:
        m = K[i[0]]
        if i[0] in ("Harbour_Crane", "Street_Lamp"): continue
        q = corners(i[1], i[3], i[4], m["width"], m["depth"], 0, 4); c.append((edge(q[:, 0], q[:, 1]).min(), i[0]))
    tr = np.array([(i[1], i[3]) for i in items if K[i[0]]["kind"] == "tree"])
    print("PLACE buildings %d, plants %d, other %d, slabs %d" % (sum(K[i[0]]["kind"] == "building" for i in items), len(tr), len(solid) - sum(K[i[0]]["kind"] == "building" for i in items), len(slabs)))
    print("PLACE closest solid object to asphalt %.1f m (%s), closest plant %.1f m" % (min(c)[0], min(c)[1], edge(tr[:, 0], tr[:, 1]).min()))
    print("PLACE", ", ".join("%s %d" % (n, c) for n, c in count.items()))
    data = dict(models=names, slabs=[{k: (round(v, 2) if not isinstance(v, str) else v) for k, v in s.items()} for s in slabs], fields=["model", "x", "y", "z", "yaw", "scale"], items=[v for i in items for v in [names.index(i[0])] + i[1:]])
    with open(os.path.join(out, "crown_coast_placement.json"), "w") as f: json.dump(data, f)
    print("PLACE DONE", len(items), "objects")
    return items, slabs, roads, H


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    build(args[0] if args else "CrownCoast/Assets/World/Kit", args[1] if len(args) > 1 else "CrownCoast/Assets/World/Data")
