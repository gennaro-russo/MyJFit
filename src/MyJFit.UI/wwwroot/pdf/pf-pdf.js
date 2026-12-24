/* MyJFit: PDF da condividere, uno per schermata.
   Formato A5 verticale (si legge bene sul telefono e si stampa), tutto vettoriale.
   I grafici sono quelli della schermata: si copiano in un contenitore con i colori del tema chiaro,
   si scrivono gli stili come attributi e svg2pdf li disegna nel PDF.
   Librerie locali, niente internet: jsPDF e svg2pdf.js (MIT), font Roboto (SIL OFL 1.1). */
(function () {
  "use strict";

  var BASE = "_content/MyJFit.UI/pdf/";
  var PAGE_W = 419.53, PAGE_H = 595.28;      // A5 in punti
  var CW = 358;                              // larghezza utile = larghezza dei grafici dell'app (1 unità = 1 pt)
  var M = (PAGE_W - CW) / 2;                 // margini laterali
  var TOP = 34, BOTTOM = PAGE_H - 40;        // spazio per il piè di pagina
  var FIT = 0.72;                            // un grafico si può restringere fino a qui per stare nella pagina
  var C = {
    text: "#17211e", muted: "#5a6964", line: "#e1e7e5", accent: "#0f766e", accentSoft: "#e6f4f2",
    good: "#15803d", warn: "#b45309", bad: "#b91c1c", tile: "#f3f6f5", warnSoft: "#fdf1e1"
  };
  var TONES = { good: C.good, warn: C.warn, bad: C.bad, accent: C.accent, muted: C.muted };

  var libs = null;

  function loadScript(src) {
    return new Promise(function (resolve, reject) {
      var s = document.createElement("script");
      s.src = src;
      s.async = false;
      s.onload = function () { resolve(); };
      s.onerror = function () { reject(new Error("non riesco a caricare " + src)); };
      document.head.appendChild(s);
    });
  }

  function toBase64(buffer) {
    var bytes = new Uint8Array(buffer), bin = "", step = 0x8000;
    for (var i = 0; i < bytes.length; i += step) bin += String.fromCharCode.apply(null, bytes.subarray(i, i + step));
    return btoa(bin);
  }

  /* Librerie e font si caricano solo al primo PDF: all'avvio dell'app non pesano. */
  function ensureLibs() {
    if (!libs) {
      libs = (async function () {
        if (!window.jspdf) await loadScript(BASE + "jspdf.umd.min.js");
        if (!window.svg2pdf) await loadScript(BASE + "svg2pdf.umd.min.js");
        var fonts = {};
        var files = [["normal", "Roboto-Regular.ttf"], ["bold", "Roboto-Bold.ttf"]];
        for (var i = 0; i < files.length; i++) {
          var r = await fetch(BASE + files[i][1]);
          if (!r.ok) throw new Error("font non trovato: " + files[i][1]);
          fonts[files[i][0]] = toBase64(await r.arrayBuffer());
        }
        return fonts;
      })();
      libs.catch(function () { libs = null; });
    }
    return libs;
  }

  // ---------- Grafici: copia con i colori chiari e stili scritti come attributi ----------

  var STYLE_PROPS = ["fill", "fill-opacity", "stroke", "stroke-width", "stroke-opacity", "stroke-dasharray",
    "stroke-dashoffset", "stroke-linecap", "stroke-linejoin", "opacity", "text-anchor"];
  var DROP = ".pf-hit, .pf-sel, .pf-sel-line, .pf-sel-ring, title";
  var uid = 0;

  function lightHost() {
    var host = document.createElement("div");
    host.className = "pf-light pf-pdf-host";
    host.setAttribute("aria-hidden", "true");
    host.style.cssText = "position:fixed;left:-20000px;top:0;width:" + CW + "px;pointer-events:none;";
    document.body.appendChild(host);
    return host;
  }

  function parseColor(v) {
    // "rgb(1, 2, 3)" / "rgba(1, 2, 3, 0.5)" → { rgb: "rgb(1,2,3)", a: 0.5 }
    var m = /^rgba?\(([^)]+)\)$/.exec((v || "").trim());
    if (!m) return null;
    var p = m[1].split(/[\s,\/]+/).filter(Boolean).map(parseFloat);
    return { rgb: "rgb(" + Math.round(p[0]) + "," + Math.round(p[1]) + "," + Math.round(p[2]) + ")", a: p.length > 3 ? p[3] : 1 };
  }

  function num(v) { var n = parseFloat(v); return isNaN(n) ? null : n; }

  /* Copia l'SVG nel contenitore chiaro, legge gli stili calcolati e li scrive come attributi.
     wrapClass: classe del contenitore che serve agli stili (per esempio "pf-key" per i campioni della legenda). */
  function prepareSvg(src, host, wrapClass) {
    var svg = src.cloneNode(true);
    if (wrapClass) {
      var wrap = document.createElement("div");
      wrap.className = wrapClass;
      host.appendChild(wrap);
      wrap.appendChild(svg);
    } else host.appendChild(svg);
    svg.querySelectorAll(DROP).forEach(function (el) { el.remove(); });

    // id unici: l'originale resta nella pagina con gli stessi id.
    var prefix = "pdf" + (++uid) + "-";
    svg.querySelectorAll("[id]").forEach(function (el) { el.id = prefix + el.id; });
    svg.querySelectorAll("*").forEach(function (el) {
      // Solo i riferimenti (url(#id) e href="#id"): i colori come "#0f766e" restano come sono.
      ["clip-path", "fill", "stroke", "mask"].forEach(function (a) {
        var v = el.getAttribute(a);
        if (v && /url\(\s*#/.test(v)) el.setAttribute(a, v.replace(/url\(\s*#/, "url(#" + prefix));
      });
      ["href", "xlink:href"].forEach(function (a) {
        var v = el.getAttribute(a);
        if (v && v.charAt(0) === "#") el.setAttribute(a, "#" + prefix + v.slice(1));
      });
    });

    var all = [svg].concat(Array.prototype.slice.call(svg.querySelectorAll("*")));
    var snap = all.map(function (el) {
      var cs = getComputedStyle(el), o = {};
      STYLE_PROPS.forEach(function (p) { o[p] = cs.getPropertyValue(p); });
      o.display = cs.display;
      o.visibility = cs.visibility;
      o.fontSize = cs.fontSize;
      o.fontWeight = cs.fontWeight;
      o.paintOrder = cs.getPropertyValue("paint-order") || "normal";
      return o;
    });

    var hidden = [], strokeFirst = [];
    all.forEach(function (el, i) {
      var o = snap[i], tag = el.tagName.toLowerCase();
      if (o.display === "none" || o.visibility === "hidden") { hidden.push(el); return; }
      ["fill", "stroke"].forEach(function (p) {
        var v = (o[p] || "").trim();
        if (!v || v === "none" || v.indexOf("url(") === 0) { el.setAttribute(p, v || "none"); return; }
        var c = parseColor(v);
        if (!c) { el.setAttribute(p, v); return; }
        if (c.a <= 0.001) { el.setAttribute(p, "none"); return; }
        el.setAttribute(p, c.rgb);
        var op = (num(o[p + "-opacity"]) ?? 1) * c.a;
        if (op < 0.999) el.setAttribute(p + "-opacity", String(op));
        else el.removeAttribute(p + "-opacity");
      });
      var sw = num(o["stroke-width"]);
      if (sw !== null) el.setAttribute("stroke-width", String(sw));
      var dash = (o["stroke-dasharray"] || "").replace(/px/g, "").trim();
      if (dash && dash !== "none") el.setAttribute("stroke-dasharray", dash.replace(/\s*,\s*/g, " ")); else el.removeAttribute("stroke-dasharray");
      ["stroke-linecap", "stroke-linejoin"].forEach(function (p) { if (o[p]) el.setAttribute(p, o[p]); });
      var opacity = num(o.opacity);
      if (opacity !== null && opacity < 0.999) el.setAttribute("opacity", String(opacity)); else el.removeAttribute("opacity");
      if (tag === "text" || tag === "tspan") {
        el.setAttribute("font-family", "Roboto");
        el.setAttribute("font-size", String(num(o.fontSize) || 11));
        el.setAttribute("font-weight", (parseInt(o.fontWeight, 10) >= 600 || o.fontWeight === "bold") ? "bold" : "normal");
        if (o["text-anchor"]) el.setAttribute("text-anchor", o["text-anchor"]);
      }
      if (/^stroke/.test(o.paintOrder.trim()) && el.getAttribute("stroke") !== "none" && el.getAttribute("fill") !== "none") strokeFirst.push(el);
    });
    all.forEach(function (el) { el.removeAttribute("class"); el.removeAttribute("style"); });
    hidden.forEach(function (el) { el.remove(); });

    // paint-order: stroke (aloni sotto le scritte e bordi sotto i punti): copia solo contorno, poi il riempimento.
    strokeFirst.forEach(function (el) {
      if (!el.isConnected) return;
      var under = el.cloneNode(true);
      under.setAttribute("fill", "none");
      under.querySelectorAll("tspan").forEach(function (t) { t.setAttribute("fill", "none"); });
      el.parentNode.insertBefore(under, el);
      el.setAttribute("stroke", "none");
      el.querySelectorAll("tspan").forEach(function (t) { t.setAttribute("stroke", "none"); });
    });
    return svg;
  }

  function viewBoxOf(svg) {
    var vb = (svg.getAttribute("viewBox") || "").split(/[\s,]+/).map(parseFloat);
    if (vb.length === 4 && vb[2] > 0 && vb[3] > 0) return { w: vb[2], h: vb[3] };
    var w = num(svg.getAttribute("width")) || CW, h = num(svg.getAttribute("height")) || 150;
    return { w: w, h: h };
  }

  // ---------- Impaginazione ----------

  function Pdf(jsPDF, fonts, meta) {
    var doc = new jsPDF({ unit: "pt", format: "a5", orientation: "portrait", compress: true });
    doc.addFileToVFS("Roboto-Regular.ttf", fonts.normal);
    doc.addFont("Roboto-Regular.ttf", "Roboto", "normal");
    doc.addFileToVFS("Roboto-Bold.ttf", fonts.bold);
    doc.addFont("Roboto-Bold.ttf", "Roboto", "bold");
    doc.setProperties({ title: meta.title || "MyJFit", subject: meta.subtitle || "", creator: "MyJFit", author: "MyJFit" });
    doc.setLineHeightFactor(1.25);
    this.doc = doc;
    this.meta = meta;
    this.y = TOP;
    this.host = lightHost();
  }

  Pdf.prototype.font = function (size, bold, color) {
    this.doc.setFont("Roboto", bold ? "bold" : "normal");
    this.doc.setFontSize(size);
    this.doc.setTextColor(color || C.text);
  };

  Pdf.prototype.wrap = function (text, width, size, bold) {
    this.font(size, bold);
    return this.doc.splitTextToSize(String(text == null ? "" : text), width);
  };

  Pdf.prototype.newPage = function () {
    this.doc.addPage("a5", "portrait");
    this.y = TOP;
    // Testatina sulle pagine successive.
    this.font(8, true, C.accent);
    this.doc.text("MyJFit", M, TOP - 12);
    this.font(8, false, C.muted);
    this.doc.text(this.meta.title || "", M + this.doc.getTextWidth("MyJFit ") + 4, TOP - 12);
  };

  /* Va a pagina nuova se non c'è spazio per h punti (a meno di essere già in cima). */
  Pdf.prototype.ensure = function (h) {
    if (this.y + h > BOTTOM && this.y > TOP + 1) this.newPage();
  };

  /* Righe di testo a partire da y (in alto): restituisce l'altezza usata. */
  Pdf.prototype.lines = function (lines, x, size, bold, color, align, width) {
    var lh = size * 1.3;
    this.font(size, bold, color);
    for (var i = 0; i < lines.length; i++) {
      var base = this.y + size * 0.95 + i * lh;
      if (align === "right") this.doc.text(lines[i], x + width, base, { align: "right" });
      else if (align === "center") this.doc.text(lines[i], x + width / 2, base, { align: "center" });
      else this.doc.text(lines[i], x, base);
    }
    return lines.length * lh;
  };

  /* Marchio in cima (vettoriale, da logo.svg). Se non si carica resta il nome scritto. */
  Pdf.prototype.logo = async function () {
    try {
      var r = await fetch(BASE + "logo.svg");
      if (!r.ok) return false;
      var el = new DOMParser().parseFromString(await r.text(), "image/svg+xml").documentElement;
      var vb = el.getAttribute("viewBox").split(/\s+/).map(Number), h = 24;
      await this.doc.svg(el, { x: M, y: this.y - 6, width: h * vb[2] / vb[3], height: h });
      return true;
    } catch (e) { return false; }
  };

  Pdf.prototype.header = async function () {
    var m = this.meta;
    if (await this.logo()) this.y += 26;
    else {
      this.font(9, true, C.accent);
      this.doc.text("MyJFit", M, this.y + 8);
      this.y += 14;
    }
    var t = this.wrap(m.title || "", CW, 19, true);
    this.y += this.lines(t, M, 19, true, C.text);
    if (m.subtitle) {
      var s = this.wrap(m.subtitle, CW, 10);
      this.y += 1 + this.lines(s, M, 10, false, C.muted);
    }
    this.y += 8;
    this.doc.setDrawColor(C.line);
    this.doc.setLineWidth(0.8);
    this.doc.line(M, this.y, M + CW, this.y);
    this.y += 12;
  };

  Pdf.prototype.footers = function () {
    var n = this.doc.getNumberOfPages();
    for (var i = 1; i <= n; i++) {
      this.doc.setPage(i);
      this.doc.setDrawColor(C.line);
      this.doc.setLineWidth(0.5);
      this.doc.line(M, PAGE_H - 30, M + CW, PAGE_H - 30);
      this.font(7.5, false, C.muted);
      this.doc.text(this.meta.footer || "MyJFit", M, PAGE_H - 19);
      if (n > 1) this.doc.text(i + " / " + n, M + CW, PAGE_H - 19, { align: "right" });
    }
  };

  // ---------- Blocchi ----------

  /* Altezza approssimativa di un blocco: serve per non lasciare un titolo da solo in fondo alla pagina. */
  Pdf.prototype.estimate = function (b) {
    if (!b) return 0;
    if (b.t === "chart") {
      var box = document.querySelector(b.sel);
      var src = !box ? null : box.matches("svg") ? box : box.querySelector("svg.pf-svg") || box.querySelector("svg");
      if (!src) return 0;
      var vb = viewBoxOf(src), w = Math.min(CW, b.width || vb.w);
      return w * vb.h / vb.w + 30;
    }
    if (b.t === "svg") {
      var m = /viewBox="([^"]+)"/.exec(b.markup || "");
      if (!m) return 150;
      var v = m[1].split(/[\s,]+/).map(parseFloat), sw = Math.min(CW, b.width || v[2]);
      return sw * v[3] / v[2] + 30;
    }
    // Una tabella corta non si spezza: il titolo deve andare avanti con tutta la tabella.
    if (b.t === "table") return this.tableHeight(b) + 10;
    return { kv: 62, tips: 40, list: 30, p: 26 }[b.t] || 0;
  };

  /* Altezza di una tabella: intera se è corta (fino a 12 righe, non si spezza), altrimenti intestazione e prime righe. */
  Pdf.prototype.tableHeight = function (b) {
    var cols = b.columns || [];
    var total = cols.reduce(function (s, c) { return s + (c.w || 1); }, 0) || 1;
    var widths = cols.map(function (c) { return CW * (c.w || 1) / total; });
    var pad = 4, size = b.small ? 8 : 9, lh = size * 1.3;
    var hdr = cols.map(function (c, i) { return this.wrap(c.h || "", widths[i] - 2 * pad, 7.5, true).length; }, this);
    var h = (hdr.length ? Math.max.apply(null, hdr) : 1) * 9.75 + 2 * pad - 2;
    var rows = b.rows || [];
    var counted = rows.length <= 12 ? rows : rows.slice(0, 2);
    counted.forEach(function (row) {
      var rowWidths = row.span ? [CW] : widths;
      var cells = (row.span ? (row.c || []).slice(0, 1) : (row.c || []));
      var n = 1;
      cells.forEach(function (cell, i) {
        var c = typeof cell === "string" ? { t: cell } : (cell || { t: "" });
        n = Math.max(n, this.wrap(c.t == null ? "" : c.t, (rowWidths[i] || CW) - 2 * pad, size, c.b || row.b).length);
      }, this);
      h += n * lh + 2 * pad;
    }, this);
    return h;
  };

  Pdf.prototype.h = function (b, next, after) {
    // Il titolo va a pagina nuova insieme all'inizio di quello che segue
    // (un grafico può restringersi fino al 72% per stare nella pagina: vedi svgBlock).
    var isChart = function (x) { return x && (x.t === "chart" || x.t === "svg"); };
    var est = this.estimate(next) * (isChart(next) ? FIT : 1);
    // Riquadri o testo seguiti da un grafico: la sezione resta insieme.
    if (next && (next.t === "kv" || next.t === "p") && isChart(after)) est += this.estimate(after) * FIT;
    this.ensure(Math.min(34 + est, BOTTOM - TOP - 10));
    if (this.y > TOP + 1) this.y += 6;
    var noteW = 0;
    if (b.note) { this.font(8.5, false); noteW = this.doc.getTextWidth(b.note) + 8; }
    var t = this.wrap(b.text, CW - noteW, 12.5, true);
    var used = this.lines(t, M, 12.5, true, C.text);
    if (b.note) {
      this.font(8.5, false, C.muted);
      this.doc.text(b.note, M + CW, this.y + 11.5, { align: "right" });
    }
    this.y += used + 5;
  };

  Pdf.prototype.p = function (b, next) {
    var size = b.small ? 8.5 : 10;
    var color = b.tone ? TONES[b.tone] : (b.muted ? C.muted : C.text);
    var t = this.wrap(b.text, CW, size, b.bold);
    var lh = size * 1.3;
    // Un sottotitolo (keep) non resta da solo in fondo alla pagina: va avanti con l'inizio del blocco dopo.
    if (b.keep) this.ensure(Math.min(t.length * lh + this.estimate(next), BOTTOM - TOP - 10));
    for (var i = 0; i < t.length; i++) {
      this.ensure(lh);
      this.y += this.lines([t[i]], M, size, b.bold, color);
    }
    this.y += b.small ? 4 : 6;
  };

  Pdf.prototype.kv = function (b) {
    var items = b.items || [];
    var cols = Math.max(1, b.cols || 2), gap = 6;
    var w = (CW - gap * (cols - 1)) / cols, pad = 7;
    for (var r = 0; r < items.length; r += cols) {
      var row = items.slice(r, r + cols);
      var shapes = row.map(function (it) {
        var label = this.wrap(it.label || "", w - 2 * pad, 7.5);
        var value = this.wrap(it.value || "—", w - 2 * pad, 13.5, true);
        var note = it.note ? this.wrap(it.note, w - 2 * pad, 7.5) : [];
        var h = pad + label.length * 9.75 + 2 + value.length * 17.5 + (note.length ? 1 + note.length * 9.75 : 0) + pad;
        return { it: it, label: label, value: value, note: note, h: h };
      }, this);
      var h = Math.max.apply(null, shapes.map(function (s) { return s.h; }));
      this.ensure(h + gap);
      var y0 = this.y;
      shapes.forEach(function (s, i) {
        var x = M + i * (w + gap);
        this.doc.setFillColor(s.it.tone === "warn" ? C.warnSoft : C.tile);
        this.doc.roundedRect(x, y0, w, h, 6, 6, "F");
        this.y = y0 + pad;
        this.y += this.lines(s.label, x + pad, 7.5, false, C.muted);
        this.y += 2;
        this.y += this.lines(s.value, x + pad, 13.5, true, C.text);
        if (s.note.length) {
          this.y += 1;
          this.lines(s.note, x + pad, 7.5, false, s.it.tone ? TONES[s.it.tone] : C.muted);
        }
      }, this);
      this.y = y0 + h + gap;
    }
    this.y += 4;
  };

  Pdf.prototype.svgBlock = async function (svg, width, keys, notes) {
    var vb = viewBoxOf(svg);
    var w = Math.min(CW, width || vb.w);
    var h = w * vb.h / vb.w;
    var full = h;
    // Legenda: campioni piccoli + testo, su una o più righe.
    var legend = [], lx = 0, lrows = keys.length ? 1 : 0;
    this.font(8, false);
    keys.forEach(function (k) {
      var tw = this.doc.getTextWidth(k.text) + 20 + 12;
      if (lx > 0 && lx + tw > CW) { lx = 0; lrows++; }
      legend.push({ k: k, x: lx, row: lrows - 1 });
      lx += tw;
    }, this);
    var noteLines = [];
    notes.forEach(function (n) { noteLines = noteLines.concat(this.wrap(n, CW, 7.5)); }, this);
    var extra = lrows * 14 + noteLines.length * 9.75 + 8;
    var avail = BOTTOM - this.y;
    if (h + extra > avail && this.y > TOP + 1) {
      // Se manca poco, il grafico si restringe invece di lasciare mezza pagina vuota.
      if (avail - extra >= full * FIT) { h = avail - extra; w = w * h / full; }
      else this.newPage();
    }
    var x = M + (CW - w) / 2;
    await this.doc.svg(svg, { x: x, y: this.y, width: w, height: h });
    this.y += h + 6;
    for (var i = 0; i < legend.length; i++) {
      var L = legend[i], ly = this.y + L.row * 14;
      if (L.k.svg) await this.doc.svg(L.k.svg, { x: M + L.x, y: ly + 1, width: 16, height: 10 });
      this.font(8, false, C.muted);
      this.doc.text(L.k.text, M + L.x + 20, ly + 9);
    }
    this.y += lrows * 14;
    if (noteLines.length) { this.y += this.lines(noteLines, M, 7.5, false, C.muted); }
    this.y += 8;
  };

  Pdf.prototype.chart = async function (b) {
    var box = document.querySelector(b.sel);
    if (!box) return;
    var src = box.matches("svg") ? box : box.querySelector("svg.pf-svg") || box.querySelector("svg");
    if (!src) return;
    var svg = prepareSvg(src, this.host);
    var keys = [];
    if (b.key !== false) {
      box.querySelectorAll(".pf-key > span").forEach(function (span) {
        var sw = span.querySelector("svg");
        var text = (span.textContent || "").trim();
        if (text) keys.push({ svg: sw ? prepareSvg(sw, this.host, "pf-key") : null, text: text });
      }, this);
    }
    var notes = [];
    if (b.notes !== false) {
      box.querySelectorAll(".pf-chart-note").forEach(function (p) {
        var t = (p.textContent || "").replace(/\s*Tocca[^.]*\.\s*/g, " ").trim();
        if (t) notes.push(t);
      });
    }
    await this.svgBlock(svg, b.width, keys, notes);
  };

  Pdf.prototype.svg = async function (b) {
    var parsed = new DOMParser().parseFromString(b.markup, "image/svg+xml").documentElement;
    if (!parsed || parsed.nodeName.toLowerCase() !== "svg") return;
    var svg = document.importNode(parsed, true);
    this.host.appendChild(svg);
    var ready = prepareSvg(svg, this.host);
    svg.remove();
    await this.svgBlock(ready, b.width, [], b.note ? [b.note] : []);
  };

  Pdf.prototype.table = function (b) {
    var cols = b.columns || [];
    var total = cols.reduce(function (s, c) { return s + (c.w || 1); }, 0);
    var widths = cols.map(function (c) { return CW * (c.w || 1) / total; });
    var pad = 4, size = b.small ? 8 : 9, lh = size * 1.3;
    var drawHeader = function () {
      var hdr = cols.map(function (c, i) { return this.wrap(c.h || "", widths[i] - 2 * pad, 7.5, true); }, this);
      var hh = Math.max.apply(null, hdr.map(function (l) { return l.length; })) * 9.75 + 2 * pad - 2;
      var x = M, y0 = this.y;
      hdr.forEach(function (l, i) {
        this.y = y0 + pad - 1;
        this.lines(l, x + pad, 7.5, true, C.muted, cols[i].a === "r" ? "right" : null, widths[i] - 2 * pad);
        x += widths[i];
      }, this);
      this.y = y0 + hh;
      this.doc.setDrawColor(C.text);
      this.doc.setLineWidth(0.6);
      this.doc.line(M, this.y, M + CW, this.y);
    }.bind(this);

    // Una tabella corta (fino a 12 righe) non si spezza: se non ci sta, va tutta alla pagina dopo.
    this.ensure(Math.min(this.tableHeight(b), BOTTOM - TOP - 10));
    drawHeader();
    (b.rows || []).forEach(function (row) {
      // row.span: una sola cella larga quanto la tabella (per esempio l'intestazione di una settimana).
      var rowWidths = row.span ? [CW] : widths;
      var cells = (row.span ? (row.c || []).slice(0, 1) : (row.c || [])).map(function (cell, i) {
        var c = typeof cell === "string" ? { t: cell } : (cell || { t: "" });
        return { c: c, l: this.wrap(c.t == null ? "" : c.t, rowWidths[i] - 2 * pad, size, c.b || row.b) };
      }, this);
      var rh = Math.max.apply(null, cells.map(function (x) { return x.l.length; })) * lh + 2 * pad;
      if (this.y + rh > BOTTOM) { this.newPage(); drawHeader(); }
      var y0 = this.y;
      if (row.shade) {
        this.doc.setFillColor(row.shade === "warn" ? C.warnSoft : C.tile);
        this.doc.rect(M, y0, CW, rh, "F");
      }
      var x = M;
      cells.forEach(function (x2, i) {
        this.y = y0 + pad;
        var color = x2.c.tone ? TONES[x2.c.tone] : (row.muted ? C.muted : C.text);
        var right = !row.span && cols[i].a === "r";
        this.lines(x2.l, x + pad, size, x2.c.b || row.b, color, right ? "right" : null, rowWidths[i] - 2 * pad);
        x += rowWidths[i];
      }, this);
      this.y = y0 + rh;
      this.doc.setDrawColor(C.line);
      this.doc.setLineWidth(0.5);
      this.doc.line(M, this.y, M + CW, this.y);
    }, this);
    this.y += 10;
  };

  Pdf.prototype.tips = function (b) {
    (b.tips || []).forEach(function (it) {
      var title = it.title ? this.wrap(it.title, CW - 14, 9.5, true) : [];
      var text = it.text ? this.wrap(it.text, CW - 14, 9) : [];
      var h = title.length * 12.35 + text.length * 11.7 + 6;
      this.ensure(h);
      this.doc.setFillColor(TONES[it.tone] || C.accent);
      this.doc.circle(M + 3, this.y + 6, 2.6, "F");
      if (title.length) this.y += this.lines(title, M + 14, 9.5, true, C.text);
      if (text.length) this.y += this.lines(text, M + 14, 9, false, C.text);
      this.y += 6;
    }, this);
    this.y += 2;
  };

  Pdf.prototype.list = function (b) {
    (b.lines || []).forEach(function (t) {
      var l = this.wrap(t, CW - 12, 9.5);
      this.ensure(l.length * 12.35 + 3);
      this.font(9.5, false, C.muted);
      this.doc.text("•", M + 2, this.y + 9);
      this.y += this.lines(l, M + 12, 9.5, false, C.text) + 3;
    }, this);
    this.y += 4;
  };

  Pdf.prototype.run = async function (blocks) {
    await this.header();
    for (var i = 0; i < blocks.length; i++) {
      var b = blocks[i];
      switch (b.t) {
        case "h": this.h(b, blocks[i + 1], blocks[i + 2]); break;
        case "p": this.p(b, blocks[i + 1]); break;
        case "kv": this.kv(b); break;
        case "chart": await this.chart(b); break;
        case "svg": await this.svg(b); break;
        case "table": this.table(b); break;
        case "tips": this.tips(b); break;
        case "list": this.list(b); break;
        case "space": this.y += b.h || 8; break;
        case "break": if (this.y > TOP + 1) this.newPage(); break;
      }
    }
    this.footers();
  };

  window.pfPdf = {
    /* Riceve il rapporto in JSON e restituisce il PDF in base64. */
    render: async function (json) {
      var meta = JSON.parse(json);
      var fonts = await ensureLibs();
      var pdf = new Pdf(window.jspdf.jsPDF, fonts, meta);
      try {
        await pdf.run(meta.blocks || []);
        var out = pdf.doc.output("arraybuffer");
        return toBase64(out);
      } finally {
        pdf.host.remove();
      }
    }
  };
})();
