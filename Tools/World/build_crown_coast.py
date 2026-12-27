"""REDLINE: Crown Coast layout builder (numpy only, runs inside Blender's Python).

Defines every road as straight lines with rounded corners, adds heights, then shapes the terrain
around the roads. Writes to the output folder:
  crown_coast_layout.json   road centrelines sampled every 4 m, junctions, zones, spawn point
  crown_coast_height.raw    2049 x 2049, 16-bit little endian, first row = south (z = 0)
Units are metres. x = east, z = north, y = up. Sea level = 0.

Blender --background --python Tools/World/build_crown_coast.py -- <output folder>
"""
import json, math, os, sys
import numpy as np

SIZE, RES, STEP = 2500.0, 2049, 4.0
Y_MIN, Y_MAX = -20.0, 300.0

# name, kind, width, closed, [(x, z, corner radius, height)]
MAIN = [
    (2150, 1200, 0, 13), (2150, 2170, 150, 16), (1890, 2340, 110, 30),
    (1660, 2130, 60, 50), (1800, 1880, 38, 70), (1560, 1760, 40, 86), (1610, 2060, 34, 104),
    (1440, 2190, 60, 116), (1270, 2060, 70, 126), (1130, 2230, 70, 132), (930, 2150, 60, 126),
    (960, 1900, 38, 108), (740, 1870, 36, 92), (720, 2110, 36, 76), (540, 2130, 40, 64),
    (470, 1780, 70, 42), (300, 1560, 110, 26), (300, 700, 120, 9), (330, 230, 130, 8),
    (1950, 210, 170, 8), (2150, 520, 180, 9),
]
CITY_X, CITY_Z = (1000, 1200, 1400, 1600), (430, 630, 830)


def polyline(pts, closed):
    """Sample straights and corner arcs. Returns an (n, 2) array and the height keys."""
    n = len(pts)
    v = np.array([(p[0], p[1]) for p in pts], float)
    out, keys = [], []
    for i in range(n):
        p = v[i]
        if not closed and i in (0, n - 1) or pts[i][2] == 0:
            out.append(p[None]); keys.append((len(out) - 1, 0.5, pts[i][3])); continue
        a, b = v[i - 1] - p, v[(i + 1) % n] - p
        la, lb = np.linalg.norm(a), np.linalg.norm(b)
        a, b = a / la, b / lb
        half = math.acos(np.clip(a @ b, -1, 1)) / 2
        cut = pts[i][2] / math.tan(half)
        assert cut < 0.98 * min(la, lb), ("corner too big", pts[i], cut, la, lb)
        mid = (a + b) / np.linalg.norm(a + b)
        c = p + mid * pts[i][2] / math.sin(half)
        s, e = p + a * cut - c, p + b * cut - c
        ang = math.atan2(s[0] * e[1] - s[1] * e[0], s @ e)
        k = max(4, int(abs(ang) * pts[i][2] / 1.0))
        t = np.linspace(0, ang, k)
        out.append(c + np.stack([s[0] * np.cos(t) - s[1] * np.sin(t), s[0] * np.sin(t) + s[1] * np.cos(t)], 1))
        keys.append((len(out) - 1, 0.5, pts[i][3]))
    starts = np.cumsum([0] + [len(o) for o in out])
    xy = np.vstack(out + ([out[0][:1]] if closed else []))
    d = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(xy, axis=0), axis=1))])
    ks = [d[min(starts[i] + int(f * (len(out[i]) - 1)), len(d) - 1)] for i, f, _ in keys]
    kh = [h for _, _, h in keys]
    total = d[-1]
    m = max(2, round(total / STEP))
    s = np.arange(m) * total / m if closed else np.linspace(0, total, m + 1)
    x, z = np.interp(s, d, xy[:, 0]), np.interp(s, d, xy[:, 1])
    if closed:
        ks2 = [k - total for k in ks] + ks + [k + total for k in ks]
        y = np.interp(s, ks2, kh * 3)
    else:
        y = np.interp(s, ks, kh)
    return np.stack([x, y, z], 1), total


def smooth(y, closed, metres):
    r = int(metres / STEP / 2)
    for _ in range(2):
        p = np.pad(y, r, "wrap") if closed else np.concatenate([2 * y[0] - y[r:0:-1], y, 2 * y[-1] - y[-2:-r - 2:-1]])
        y = np.convolve(p, np.ones(2 * r + 1) / (2 * r + 1), "valid")
    return y


def nearest(road, x, z):
    d = np.hypot(road[:, 0] - x, road[:, 2] - z)
    i = int(d.argmin())
    return i, float(d[i])


def build_roads():
    roads = []
    main, length = polyline(MAIN, True)
    main[:, 1] = smooth(main[:, 1], True, 120)
    roads.append(dict(name="Crown Loop", kind="main", width=16.0, closed=True, pts=main))

    def add(name, kind, width, pts, snap=(None, None)):
        p, _ = polyline(pts, False)
        h = []
        for end, target in zip((0, -1), snap):
            if target is not None:
                r = roads[target]["pts"]
                h.append(r[nearest(r, p[end, 0], p[end, 2])[0], 1])
            else:
                h.append(p[end, 1])
        if len(p) > 50:
            p[:, 1] = smooth(p[:, 1], False, 100)
        t = np.linspace(0, 1, len(p))
        p[:, 1] += (h[0] - p[0, 1]) * (1 - t) + (h[1] - p[-1, 1]) * t
        # arrive level at junctions
        for end, target in zip((0, -1), snap):
            if target is not None:
                dist = np.arange(len(p)) * STEP
                dist = dist if end == 0 else dist[::-1]
                w = np.clip(1 - (dist - 10) / 50, 0, 1); w = w * w * (3 - 2 * w)
                p[:, 1] = p[:, 1] * (1 - w) + h[0 if end == 0 else 1] * w
        roads.append(dict(name=name, kind=kind, width=width, closed=False, pts=p))
        return len(roads) - 1

    south = lambda x: float(np.interp(x, (330, 1950), (230, 210)))
    top = add("City North Street", "street", 12.0, [(620, 830, 0, 9), (1000, 830, 0, 8), (1600, 830, 0, 8), (2150, 830, 0, 11)], (None, 0))
    for z in CITY_Z[:-1]:
        add("City Street %d" % z, "street", 12.0, [(1000, z, 0, 8), (1600, z, 0, 8)])
    for x in CITY_X:
        add("Avenue %d" % x, "street", 12.0, [(x, south(x), 0, 8), (x, 830, 0, 8)], (0, top))
    j, _ = nearest(main, 1270, 2060)
    add("Valley Road", "main", 12.0, [(1400, 830, 0, 8), (1400, 1060, 130, 23), (1180, 1280, 110, 49),
        (1300, 1530, 90, 77), (1130, 1760, 80, 104), (main[j, 0], main[j, 2], 0, 126)], (top, 0))
    ind = add("Industrial Road", "service", 13.0, [(300, 1060, 0, 14), (620, 1060, 40, 10), (620, 480, 40, 8), (314, 480, 0, 8)], (0, 0))
    west = roads[top]["pts"]                              # meet Industrial Road without a step
    lift = roads[ind]["pts"][nearest(roads[ind]["pts"], 620, 830)[0], 1] - west[0, 1]
    west[:, 1] += lift * (1 - sstep(west[:, 0], 640, 800))
    add("Dock Road", "service", 13.0, [(300, 770, 0, 9), (620, 770, 0, 9)], (0, ind))
    # where roads cross, the smaller road takes the height of the bigger one
    for _ in range(3):
        for c in crossings(roads):
            a, b = (roads[k]["pts"] for k in c["roads"])
            p, q = nearest(a, c["pos"][0], c["pos"][2])[0], nearest(b, c["pos"][0], c["pos"][2])[0]
            dist = np.abs(np.arange(len(b)) - q) * STEP
            w = np.clip(1 - (dist - 14) / 60, 0, 1)
            b[:, 1] += (a[p, 1] - b[q, 1]) * w * w * (3 - 2 * w)
    return roads


def crossings(roads):
    found = []
    for i, a in enumerate(roads):
        for j, b in enumerate(roads[i + 1:], i + 1):
            A, B = a["pts"], b["pts"]
            D = np.hypot(A[:, None, 0] - B[None, :, 0], A[:, None, 2] - B[None, :, 2])
            hit = np.argwhere(D < 3.2)
            used = []
            for p, q in hit[np.argsort(D[hit[:, 0], hit[:, 1]])]:
                c = (A[p] + B[q]) / 2
                if all(np.hypot(c[0] - u[0], c[2] - u[2]) > 40 for u in used):
                    used.append(c)
                    found.append(dict(pos=c, dy=abs(A[p, 1] - B[q, 1]), roads=(i, j), radius=max(a["width"], b["width"]) * 0.75 + 4))
    return found


def fractal(n, seed, base, octaves):
    rng = np.random.default_rng(seed)
    out, amp = np.zeros((n, n)), 1.0
    u = np.linspace(0, 1, n)
    for o in range(octaves):
        c = base * 2 ** o + 1
        g = rng.standard_normal((c, c))
        f = u * (c - 1); i = np.minimum(f.astype(int), c - 2); t = f - i; t = t * t * t * (t * (6 * t - 15) + 10)
        rows = g[i] * (1 - t)[:, None] + g[i + 1] * t[:, None]
        out += amp * (rows[:, i] * (1 - t) + rows[:, i + 1] * t); amp *= 0.5
    return out / out.std()


def upsample(g, n):
    c = len(g); f = np.linspace(0, c - 1, n); i = np.minimum(f.astype(int), c - 2); t = f - i
    r = g[i] * (1 - t)[:, None] + g[i + 1] * t[:, None]
    return r[:, i] * (1 - t) + r[:, i + 1] * t


sstep = lambda x, a, b: (lambda t: t * t * (3 - 2 * t))(np.clip((x - a) / (b - a), 0, 1))


def bridge_mask(p):
    """The highway crosses the inlet here, so the terrain must stay below the deck."""
    return (p[:, 0] > 2000) & (np.abs(p[:, 2] - 1330) < 85)


def build_terrain(roads):
    cell = SIZE / (RES - 1)
    P = np.vstack([r["pts"] for r in roads])
    W = np.concatenate([np.full(len(r["pts"]), r["width"] / 2) for r in roads])
    ok = ~bridge_mask(P)
    # broad natural height that follows the roads
    c = 161; g = np.linspace(0, SIZE, c); X, Z = np.meshgrid(g, g)
    S = P[ok][::4]
    d2 = (X[..., None] - S[:, 0]) ** 2 + (Z[..., None] - S[:, 2]) ** 2 + 60 ** 2
    w = d2 ** -1.6
    base = upsample((w * S[:, 1]).sum(-1) / w.sum(-1), RES)
    dist = upsample(np.sqrt(d2.min(-1)) - 60, RES)
    del d2, w
    ax = np.linspace(0, SIZE, RES); X, Z = np.meshgrid(ax, ax)
    ridge = 1 - np.abs(fractal(RES, 5, 5, 7)) ; hills = fractal(RES, 9, 7, 6)
    north, west = sstep(Z, 1250, 2100), sstep(X, 260, 60)
    border = np.maximum(sstep(Z, 2350, 2500), sstep(X, 240, 20) * sstep(Z, 250, 700))
    away = sstep(dist, 20, 170)
    mount = np.maximum(north * sstep(X, 2110, 1900), 0.55 * west * sstep(Z, 250, 700))
    h = base + away * (mount * (34 + 40 * np.clip(ridge, -1.0, 1)) + (1 - mount) * (3 + 4 * hills) * sstep(Z, 850, 1250) + 0.4 * hills)
    h += border * (70 + 25 * ridge) * sstep(X, 2200, 1950)
    # sea to the south and east, plus an inlet under the highway bridge
    coast = 26 * np.sin(Z / 173) + 14 * np.sin(Z / 61 + 1)
    sea = np.clip(np.hypot(sstep(X, 2215 + coast * 0.6, 2330 + coast), sstep(Z, 165 + 0.25 * coast, 70 + 0.5 * coast)), 0, 1)
    corner = np.hypot(np.maximum(X - 1980, 0), np.maximum(420 - Z, 0))
    sea = np.maximum(sea, sstep(corner, 262, 370))
    inlet = sstep(np.abs(Z - 1330 - 18 * np.sin(X / 70)), 78, 26) * sstep(X, 1700, 1810)
    sea = np.maximum(sea, inlet)
    h = h * (1 - sea) + (-12) * sea
    # flatten along every road
    num, den, near = np.zeros((RES, RES)), np.zeros((RES, RES)), np.full((RES, RES), 1e9)
    R = 75.0; k = int(R / cell) + 1
    for (x, y, z), hw, use in zip(P, W, ok):
        if not use:
            continue
        i, j = int(round(z / cell)), int(round(x / cell))
        a, b, e, f = max(i - k, 0), min(i + k + 1, RES), max(j - k, 0), min(j + k + 1, RES)
        d = np.hypot(X[a:b, e:f] - x, Z[a:b, e:f] - z)
        ww = np.where(d < R, 1 / (d + 1.0) ** 5, 0)
        num[a:b, e:f] += ww * y; den[a:b, e:f] += ww
        np.minimum(near[a:b, e:f], np.maximum(d - hw, 0), out=near[a:b, e:f])
    road_h = np.where(den > 0, num / np.maximum(den, 1e-30), 0)
    reach = np.clip(14 + 1.3 * np.abs(h - road_h), 14, 60)
    blend = 1 - sstep(near, 3.5, 3.5 + reach)
    blend[den == 0] = 0
    h = h * (1 - blend) + (road_h - 0.15) * blend
    # flat building ground
    for x0, x1, z0, z1, y in ((960, 1640, 235, 850, None), (300, 640, 470, 1070, None)):
        m = sstep(X, x0 - 40, x0) * sstep(X, x1 + 40, x1) * sstep(Z, z0 - 25, z0) * sstep(Z, z1 + 40, z1) * (1 - blend)
        h = h * (1 - m) + (base - 0.15) * m
    # nothing may poke through the asphalt or its shoulders
    for (x, y, z), hw, use in zip(P, W, ok):
        if use:
            i, j, k = int(round(z / cell)), int(round(x / cell)), int((hw + 4) / cell) + 1
            q = np.s_[max(i - k, 0):i + k + 1, max(j - k, 0):j + k + 1]
            m = np.hypot(X[q] - x, Z[q] - z) < hw + 3
            h[q] = np.where(m, np.minimum(h[q], y - 0.12), h[q])
    return np.clip(h, Y_MIN, Y_MAX), blend


def report(roads, cross):
    total = 0
    for r in roads:
        p = r["pts"]; q = np.vstack([p, p[:1]]) if r["closed"] else p
        d = np.diff(q, axis=0); L = np.hypot(d[:, 0], d[:, 2]); total += L.sum()
        a = np.unwrap(np.arctan2(d[:, 0], d[:, 2])); turn = np.abs(np.diff(a))
        rad = (L[1:] / np.maximum(turn, 1e-6)).min() if len(turn) else 0
        g = np.abs(d[:, 1] / L).max() * 100
        run = best = 0
        for t, l in zip(np.concatenate([turn, turn]), np.concatenate([L[1:], L[1:]])):
            run = run + l if t < 1e-3 else 0; best = max(best, run)
        print("WORLD road %-20s %6.0f m  min radius %6.0f m  max slope %4.1f %%  longest straight %5.0f m"
              % (r["name"], L.sum(), min(rad, 9999), g, min(best, L.sum())))
    print("WORLD total road length %.1f km, junctions %d, worst height step %.2f m" % (total / 1000, len(cross), max(c["dy"] for c in cross)))


def build(out):
    os.makedirs(out, exist_ok=True)
    roads = build_roads(); cross = crossings(roads)
    report(roads, cross)
    h, blend = build_terrain(roads)
    cell = SIZE / (RES - 1)
    for r in roads:
        p = r["pts"][~bridge_mask(r["pts"])]
        t = h[np.clip((p[:, 2] / cell).round().astype(int), 0, RES - 1), np.clip((p[:, 0] / cell).round().astype(int), 0, RES - 1)]
        e = p[:, 1] - t
        print("WORLD clearance %-20s min %.2f max %.2f m" % (r["name"], e.min(), e.max()))
    raw = np.round((h - Y_MIN) / (Y_MAX - Y_MIN) * 65535).astype("<u2")
    raw.tofile(os.path.join(out, "crown_coast_height.raw"))
    main = roads[0]["pts"]; i, _ = nearest(main, 1300, 214)
    ahead = main[(i + 3) % len(main)] - main[i]
    data = dict(size=SIZE, heightmapResolution=RES, yMin=Y_MIN, yMax=Y_MAX, seaLevel=0, sampleStep=STEP,
        spawn=dict(x=round(float(main[i, 0]), 2), y=round(float(main[i, 1]), 2), z=round(float(main[i, 2]), 2),
                   yaw=round(math.degrees(math.atan2(ahead[0], ahead[2])), 2)),
        roads=[dict(name=r["name"], kind=r["kind"], width=r["width"], closed=r["closed"], priority=n,
                    points=[round(float(v), 3) for q in r["pts"] for v in q],
                    bridge=[bool(b) for b in bridge_mask(r["pts"])]) for n, r in enumerate(roads)],
        junctions=[dict(x=round(float(c["pos"][0]), 2), y=round(float(c["pos"][1]), 2), z=round(float(c["pos"][2]), 2),
                        radius=c["radius"], roads=list(c["roads"])) for c in cross],
        zones=[dict(name="City", xMin=960, xMax=1640, zMin=235, zMax=850), dict(name="Industrial", xMin=300, xMax=640, zMin=470, zMax=1070),
               dict(name="Coastal Highway", xMin=2000, xMax=2230, zMin=450, zMax=2150), dict(name="Mountain Pass", xMin=250, xMax=1950, zMin=1450, zMax=2400)])
    with open(os.path.join(out, "crown_coast_layout.json"), "w") as f:
        json.dump(data, f)
    print("WORLD DONE spawn", data["spawn"])
    return roads, cross, h


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    build(args[0] if args else "CrownCoast/Assets/World/Data")
