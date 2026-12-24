#!/usr/bin/env python3
"""Genera il marchio di MyJFit in tutti i formati: icona, apertura dell'app, componente Logo e tracciati per i PDF.

Il segno è una J fatta di due corsie di pista d'atletica che girano in curva; il punto è la testa del corridore.
Uso: python3 scripts/marchio.py <BarlowCondensed-ExtraBoldItalic (ttf/woff2)>   (serve fonttools, brotli)
"""
import math, pathlib, sys
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen

ROOT = pathlib.Path(__file__).resolve().parent.parent
PETROL, WHITE, MINT, CORAL = "#06423D", "#FFFFFF", "#38E0C4", "#FF6A3D"
SLANT = math.tan(math.radians(12))
CX, CY, LANE, TOP, BASE = 200, 268, 34, 150, 365   # BASE = fondo della curva


def arc(cx, cy, r, a0, a1):
    """Arco in curve di Bézier (gradi, senso orario sullo schermo): lista di (p1, p2, p3)."""
    n = max(1, math.ceil(abs(a1 - a0) / 60)); out = []
    for i in range(n):
        s = math.radians(a0 + (a1 - a0) * i / n); e = math.radians(a0 + (a1 - a0) * (i + 1) / n)
        k = 4 / 3 * math.tan((e - s) / 4)
        p = lambda t: (cx + r * math.cos(t), cy + r * math.sin(t))
        d = lambda t: (-r * math.sin(t), r * math.cos(t))
        (x0, y0), (x3, y3) = p(s), p(e)
        out.append(((x0 + k * d(s)[0], y0 + k * d(s)[1]), (x3 - k * d(e)[0], y3 - k * d(e)[1]), (x3, y3)))
    return out


def lane(r):
    o, i = r + LANE / 2, r - LANE / 2
    end = 186
    inner_end = (CX + i * math.cos(math.radians(end)), CY + i * math.sin(math.radians(end)))
    return [("M", [(CX + o, TOP)]), ("L", [(CX + o, CY)])] + [("C", c) for c in arc(CX, CY, o, 0, end)] \
        + [("L", [inner_end])] + [("C", c) for c in arc(CX, CY, i, end, 0)] + [("L", [(CX + i, TOP)]), ("Z", [])]


def dot(x, y, r):
    return [("M", [(x + r, y)])] + [("C", c) for c in arc(x, y, r, 0, 360)] + [("Z", [])]


SHAPES = [("lane-out", WHITE, lane(80)), ("lane-in", MINT, lane(40)), ("dot", CORAL, dot(CX + 60, 104, 31))]


def place(shape, scale, dx, dy):
    """Inclina il segno, poi lo scala e lo sposta: (dx, dy) è dove finisce il punto (CX, BASE)."""
    return [(c, [(((x - CX) - (y - BASE) * SLANT) * scale + dx, (y - BASE) * scale + dy) for x, y in pts]) for c, pts in shape]


def d(shape, nd=1):
    return "".join(c + " ".join(f"{round(x, nd):g} {round(y, nd):g}" for x, y in pts) for c, pts in shape)


def bbox(shapes):
    xs, ys = zip(*[p for s in shapes for _, pts in s for p in pts])
    return min(xs), min(ys), max(xs), max(ys)


def centered(size, height):
    x0, y0, x1, y1 = bbox([place(s, 1, 0, 0) for *_, s in SHAPES])
    k = height / (y1 - y0)
    return [(n, col, place(s, k, size / 2 - k * (x0 + x1) / 2, size / 2 - k * (y0 + y1) / 2)) for n, col, s in SHAPES]


def svg(size, shapes, bg=None):
    body = (f'    <rect width="{size}" height="{size}" fill="{bg}" />\n' if bg else "") + \
        "".join(f'    <path d="{d(s)}" fill="{col}" />\n' for _, col, s in shapes)
    return f'<?xml version="1.0" encoding="UTF-8" standalone="no"?>\n<svg width="{size}" height="{size}" viewBox="0 0 {size} {size}" xmlns="http://www.w3.org/2000/svg">\n{body}</svg>\n'


def word(font):
    """«My» + J del marchio + «Fit», in unità con la maiuscola alta 70. Restituisce (tracciato lettere, J, larghezza)."""
    gs, cmap, hmtx = font.getGlyphSet(), font.getBestCmap(), font["hmtx"]
    k = 70 / font["OS/2"].sCapHeight
    letters, x = "", 0.0
    def put(text, x):
        out = ""
        for ch in text:
            g = cmap[ord(ch)]; pen = SVGPathPen(gs, ntos=lambda v: f"{round(v, 1):g}")
            gs[g].draw(TransformPen(pen, (k, 0, 0, -k, x, 92))); out += pen.getCommands(); x += hmtx[g][0] * k
        return out, x
    a, x = put("My", x)
    s = 70 / (BASE - TOP)
    x += 97 * s + 4 - 5
    j = [(n, col, place(sh, s, x, 92)) for n, col, sh in SHAPES]
    x += 97 * s + 10
    b, x = put("Fit", x)
    return a + b, j, x


if __name__ == "__main__":
    res = ROOT / "src/MyJFit.App/Resources"
    (res / "AppIcon/appicon.svg").write_text(f'<?xml version="1.0" encoding="UTF-8" standalone="no"?>\n<svg width="456" height="456" viewBox="0 0 456 456" xmlns="http://www.w3.org/2000/svg">\n    <rect width="456" height="456" fill="{PETROL}" />\n</svg>\n')
    (res / "AppIcon/appiconfg.svg").write_text(svg(456, centered(456, 238)))
    (res / "Splash/splash.svg").write_text(svg(128, centered(128, 104)))
    letters, j, w = word(TTFont(sys.argv[1]))
    w = math.ceil(w)
    paths = "".join(f'<path class="pf-logo-{n}" d="{d(s)}" />' for n, _, s in j)
    (ROOT / "src/MyJFit.UI/Components/Logo.razor").write_text(
        "@* Generato da scripts/marchio.py: per cambiarlo modifica lo script. *@\n"
        f'<svg class="pf-logo" viewBox="0 -5 {w} 120" height="@Height" width="@(Height * {w} / 120)" role="img" aria-label="MyJFit">'
        f'<path class="pf-logo-text" d="{letters}" />{paths}</svg>\n\n@code {{\n    [Parameter] public int Height {{ get; set; }} = 40;\n}}\n')
    (ROOT / "src/MyJFit.UI/wwwroot/pdf/logo.svg").write_text(
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 -5 {w} 120" width="{w}" height="120"><path fill="{PETROL}" d="{letters}"/>'
        + "".join(f'<path fill="{ {"lane-out": PETROL, "lane-in": "#12A893", "dot": "#F0501F"}[n]}" d="{d(s)}"/>' for n, _, s in j) + "</svg>\n")
    boot = f'<svg class="pf-boot-logo" viewBox="0 -5 {w} 120" width="220" role="img" aria-label="MyJFit"><path fill="#fff" d="{letters}"/>' + \
        "".join(f'<path fill="{col}" d="{d(s)}"/>' for _, col, s in j) + "</svg>"
    page = ROOT / "src/MyJFit.App/wwwroot/index.html"
    t = page.read_text(encoding="utf-8"); a, z = "<!--logo-->", "<!--/logo-->"
    if a in t:
        page.write_text(t[:t.index(a) + len(a)] + boot + t[t.index(z):], encoding="utf-8")
    print("fatto, scritta larga", w)
