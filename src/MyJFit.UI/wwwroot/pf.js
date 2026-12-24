/* MyJFit: funzioni di supporto per l'interfaccia.
   Animazioni degli esercizi: motore a figura stilizzata ripreso dalla pagina "Esercizi animati". */
(function () {
  "use strict";
  var NS = "http://www.w3.org/2000/svg";
  var L = { torso: 46, neck: 13, headR: 9, upper: 27, fore: 26, thigh: 38, shin: 37, foot: 11 };

  function rad(d) { return d * Math.PI / 180; }
  function dir(d) { return [Math.cos(rad(d)), -Math.sin(rad(d))]; }
  function add(p, v, s) { return [p[0] + v[0] * s, p[1] + v[1] * s]; }
  function lerp(a, b, t) { return a + (b - a) * t; }
  function lerp2(a, b, t) { return [lerp(a[0], b[0], t), lerp(a[1], b[1], t)]; }
  function ease(x) { return 0.5 - 0.5 * Math.cos(Math.PI * x); }

  /* Inverse kinematics for a two-bone limb, in SVG coordinates (y down). */
  function ik(root, target, a, b, bend) {
    var dx = target[0] - root[0], dy = target[1] - root[1];
    var d = Math.hypot(dx, dy);
    var end = target;
    var maxd = a + b - 0.001;
    if (d > maxd) { end = [root[0] + dx / d * maxd, root[1] + dy / d * maxd]; d = maxd; }
    var mind = Math.abs(a - b) + 0.001;
    if (d < mind) d = mind;
    var base = Math.atan2(end[1] - root[1], end[0] - root[0]);
    var c = (a * a + d * d - b * b) / (2 * a * d);
    c = Math.max(-1, Math.min(1, c));
    var ang = base + bend * Math.acos(c);
    return { joint: [root[0] + a * Math.cos(ang), root[1] + a * Math.sin(ang)], end: end };
  }
  function limb(root, s, a, b) {
    if (s.t) {
      var r = ik(root, s.t, a, b, s.b === undefined ? -1 : s.b);
      return [root, r.joint, r.end];
    }
    var j = add(root, dir(s.a[0]), a);
    return [root, j, add(j, dir(s.a[1]), b)];
  }
  function solve(p) {
    var hip = p.hip;
    var sh = add(hip, dir(p.torso), L.torso);
    var head = add(sh, dir(p.torso + (p.neck || 0)), L.neck);
    var out = { hip: hip, sh: sh, head: head, arms: [], legs: [] };
    for (var i = 0; i < 2; i++) {
      out.arms[i] = limb(sh, p.arms[i], L.upper, L.fore);
      var ls = p.legs[i];
      var lg = limb(hip, ls, L.thigh, L.shin);
      var toe = ls.tp ? ls.tp : add(lg[2], dir(ls.toe || 0), L.foot);
      out.legs[i] = [lg[0], lg[1], lg[2], toe];
    }
    return out;
  }
  function lerpLimb(a, b, t) {
    var o = {};
    if (a.t && b.t) { o.t = lerp2(a.t, b.t, t); o.b = b.b === undefined ? -1 : b.b; }
    else if (a.a && b.a) { o.a = [lerp(a.a[0], b.a[0], t), lerp(a.a[1], b.a[1], t)]; }
    else return t < 0.5 ? a : b;
    o.toe = lerp(a.toe || 0, b.toe || 0, t);
    if (a.tp && b.tp) o.tp = lerp2(a.tp, b.tp, t);
    return o;
  }
  function lerpPose(p, q, t) {
    return {
      hip: lerp2(p.hip, q.hip, t),
      torso: lerp(p.torso, q.torso, t),
      neck: lerp(p.neck || 0, q.neck || 0, t),
      arms: [lerpLimb(p.arms[0], q.arms[0], t), lerpLimb(p.arms[1], q.arms[1], t)],
      legs: [lerpLimb(p.legs[0], q.legs[0], t), lerpLimb(p.legs[1], q.legs[1], t)]
    };
  }
  function cycle(keys) { return keys.reduce(function (s, k) { return s + k.m + k.h; }, 0); }
  /* Keys loop: each key is reached after k.m seconds of movement, then held k.h seconds.
     The first key's movement comes from the last key. */
  function poseAt(keys, time) {
    var total = cycle(keys);
    var t = ((time % total) + total) % total;
    for (var i = 0; i < keys.length; i++) {
      var k = keys[i], prev = keys[(i - 1 + keys.length) % keys.length];
      if (t < k.m) return lerpPose(prev.p, k.p, ease(t / k.m));
      t -= k.m;
      if (t < k.h) return k.p;
      t -= k.h;
    }
    return keys[0].p;
  }
  function keyTime(keys, idx) {
    var t = 0;
    for (var i = 0; i <= idx; i++) { t += keys[i].m; if (i < idx) t += keys[i].h; }
    return t;
  }

  /* Pose helpers */
  function T(x, y, b, toe, tp) { var o = { t: [x, y], b: b === undefined ? -1 : b, toe: toe || 0 }; if (tp) o.tp = tp; return o; }
  function A(u, f, toe) { return { a: [u, f], toe: toe || 0 }; }
  function P(hip, torso, neck, arms, legs) { return { hip: hip, torso: torso, neck: neck, arms: arms, legs: legs }; }
  function K(p, m, h) { return { p: p, m: m, h: h }; }

  var EX = {};
  var STAND_ARMS = [A(-84, -80), A(-96, -92)];

  (function () { /* Squat */
    var up = P([150, 103], 90, 0, STAND_ARMS, [T(153, 176), T(147, 176)]);
    var dn = P([127, 141], 55, 10, [A(2, 2), A(-3, -3)], [T(153, 176), T(147, 176)]);
    EX.squat = { search: "bodyweight squat", props: [], still: 1, keys: [K(up, 1.0, 0.5), K(dn, 1.3, 0.3)] };
  })();
  (function () { /* Piegamenti */
    var legs = [T(80, 170, -1, -55), T(80, 170, -1, -55)];
    var arms = [T(193, 179, 1), T(190, 179, 1)];
    var up = P([149.9, 142.8], 21.3, 0, arms, legs);
    var dn = P([154.7, 163.8], 4.74, 0, arms, legs);
    EX.piegamenti = { search: "push-up", props: ["mat"], still: 1, keys: [K(up, 1.0, 0.4), K(dn, 1.3, 0.2)] };
  })();
  (function () { /* Piegamenti a V */
    var legs = [T(101, 172, -1, -60), T(101, 172, -1, -60)];
    var arms = [T(210, 178, -1), T(207, 178, -1)];
    var up = P([140, 109], -45, 0, arms, legs);
    var dn = P([152, 116], -62, 0, arms, legs);
    EX.pike = { search: "pike push-up", props: ["mat"], still: 1, keys: [K(up, 1.0, 0.4), K(dn, 1.3, 0.2)] };
  })();
  (function () { /* Ponte glutei */
    var arms = [A(-3, -1), A(-1, 0)];
    var legs = [T(160, 174, -1, 0), T(157, 175, -1, 0)];
    var dn = P([126, 170], 180, 0, arms, legs);
    var up = P([119, 145.6], 212, -32, arms, legs);
    EX.ponte = { search: "glute bridge", props: ["mat"], still: 1, keys: [K(dn, 1.2, 0.5), K(up, 1.0, 1.0)] };
  })();
  (function () { /* Plank */
    var legs = [T(80, 170, -1, -55), T(80, 170, -1, -55)];
    var arms = [T(226, 176, 1), T(222, 176, 1)];
    var a = P([154, 157.6], 9.5, 0, arms, legs);
    var b = P([154, 158.4], 9.3, 0, arms, legs);
    EX.plank = { search: "forearm plank", props: ["mat"], still: 0, keys: [K(a, 1.4, 0.3), K(b, 1.4, 0.3)] };
  })();
  (function () { /* Tocchi alle spalle */
    var legs = [T(80, 170, -1, -55), T(80, 170, -1, -55)];
    var base = P([149.9, 142.8], 21.3, 0, [T(193, 180, -1), T(190, 180, -1)], legs);
    var tn = P([149.9, 142.8], 21.3, 0, [T(189, 131, -1), T(190, 180, -1)], legs);
    var tf = P([149.9, 142.8], 21.3, 0, [T(193, 180, -1), T(189, 131, -1)], legs);
    EX.tocchi = { search: "plank shoulder taps", props: ["mat"], still: 1, keys: [K(base, 0.5, 0.25), K(tn, 0.55, 0.3), K(base, 0.5, 0.25), K(tf, 0.55, 0.3)] };
  })();
  (function () { /* Affondi indietro */
    var arms = [A(-88, -86), A(-92, -90)];
    var st = P([150, 103], 90, 0, arms, [T(151, 176), T(149, 176)]);
    var mf = P([138, 110], 90, 0, arms, [T(151, 176), T(116, 162, -1, -20)]);
    var df = P([112, 137], 90, 0, arms, [T(151, 176), T(75, 171, -1, -50)]);
    var mn = P([137, 110], 90, 0, arms, [T(115, 162, -1, -20), T(149, 176)]);
    var dn = P([110, 137], 90, 0, arms, [T(73, 171, -1, -50), T(149, 176)]);
    EX.affondi = { search: "reverse lunge", props: [], still: 2, keys: [K(st, 0.5, 0.4), K(mf, 0.45, 0), K(df, 0.7, 0.35), K(mf, 0.7, 0), K(st, 0.45, 0.4), K(mn, 0.45, 0), K(dn, 0.7, 0.35), K(mn, 0.7, 0)] };
  })();
  (function () { /* Dip sulla sedia */
    var arms = [T(99, 141, 1), T(96, 141, 1)];
    var legs = [T(152, 176), T(149, 176)];
    var up = P([105, 135], 92, 0, arms, legs);
    var dn = P([106, 159], 92, 0, arms, legs);
    EX.dip = { search: "chair dip", props: ["chair"], still: 1, keys: [K(up, 1.0, 0.4), K(dn, 1.2, 0.2)] };
  })();
  (function () { /* Polpacci */
    var ld = [{ t: [146, 168], b: -1, tp: [156, 164] }, { t: [144, 168], b: -1, tp: [154, 164] }];
    var lu = [{ t: [151, 154], b: -1, tp: [156, 164] }, { t: [149, 154], b: -1, tp: [154, 164] }];
    var dn = P([146, 93], 90, 0, [T(192, 66, 1), A(-92, -90)], ld);
    var up = P([151, 79], 90, 0, [T(192, 58, 1), A(-92, -90)], lu);
    EX.polpacci = { search: "calf raise on step", props: ["step"], still: 1, keys: [K(dn, 1.1, 0.4), K(up, 0.8, 0.6)] };
  })();
  (function () { /* Superman */
    var dn = P([140, 170], 0, 0, [A(-1, -1), A(0, 0)], [A(181, 181, 190), A(180, 180, 190)]);
    var up = P([140, 170], 12, 6, [A(16, 16), A(15, 15)], [A(171, 169, 182), A(172, 170, 182)]);
    EX.superman = { search: "superman exercise", props: ["mat"], still: 1, keys: [K(dn, 1.0, 0.6), K(up, 1.0, 1.0)] };
  })();
  (function () { /* Dead bug */
    var b0 = P([136, 170], 180, 0, [A(88, 88), A(92, 92)], [A(92, 2, 80), A(88, -2, 80)]);
    var b1 = P([136, 170], 180, 0, [A(174, 174), A(92, 92)], [A(92, 2, 80), A(8, 6, 30)]);
    var b2 = P([136, 170], 180, 0, [A(88, 88), A(176, 176)], [A(8, 6, 30), A(88, -2, 80)]);
    EX.deadbug = { search: "dead bug exercise", props: ["mat"], still: 1, keys: [K(b0, 1.0, 0.35), K(b1, 1.2, 0.4), K(b0, 1.0, 0.35), K(b2, 1.2, 0.4)] };
  })();
  (function () { /* Plank laterale, vista frontale */
    var legs = [T(69.4, 173, -1, 75), T(69.4, 173, -1, 75)];
    var a = P([143, 159], 11.7, 0, [A(-90, -2), A(90, 90)], legs);
    var b = P([143, 159.3], 11.7, 0, [A(-90, -2), A(90, 90)], legs);
    EX.plankLat = { search: "side plank", props: ["mat"], still: 0, keys: [K(a, 1.5, 0.4), K(b, 1.5, 0.4)] };
  })();
  (function () { /* Marcia con ginocchia alte */
    var nu = P([150, 101], 90, 0, [A(-120, -40), A(-60, 30)], [A(2, -88, -15), A(-88, -92, 0)]);
    var mm = P([150, 102], 90, 0, [A(-95, -60), A(-85, -40)], [A(-88, -92, 0), A(-90, -90, 0)]);
    var fu = P([150, 101], 90, 0, [A(-60, 30), A(-120, -40)], [A(-88, -92, 0), A(2, -88, -15)]);
    EX.marcia = { search: "high knees march", props: [], still: 0, keys: [K(nu, 0.35, 0.12), K(mm, 0.3, 0), K(fu, 0.3, 0.12), K(mm, 0.35, 0)] };
  })();
  (function () { /* Burpee senza salto */
    var hands = [T(182, 178, 1), T(179, 178, 1)];
    var s1 = P([150, 103], 90, 0, [T(157, 110, 1), T(146, 110, 1)], [T(153, 176), T(147, 176)]);
    var s2 = P([128, 150], 28, 10, hands, [T(153, 176), T(147, 176)]);
    var s2b = P([140, 132], 8, 0, hands, [T(153, 176), T(147, 176)]);
    var s3 = P([140, 132], 8, 0, hands, [T(105, 166, -1, -40), T(147, 176)]);
    var s4 = P([136, 142], 15, 0, hands, [T(70, 171, -1, -55), T(147, 176)]);
    var s5 = P([139, 136], 11, 0, hands, [T(70, 171, -1, -55), T(104, 160, -1, -40)]);
    var s6 = P([136, 143], 21, 0, hands, [T(66, 170, -1, -55), T(66, 170, -1, -55)]);
    EX.burpee = { search: "no jump burpee", props: ["mat"], still: 4, keys: [
      K(s1, 0.8, 0.3), K(s2, 0.9, 0.1), K(s2b, 0.35, 0), K(s3, 0.3, 0), K(s4, 0.3, 0.1), K(s5, 0.3, 0), K(s6, 0.3, 0.5),
      K(s5, 0.3, 0), K(s4, 0.3, 0.1), K(s3, 0.3, 0), K(s2b, 0.3, 0), K(s2, 0.35, 0.1)] };
  })();
  (function () { /* Mountain climber lenti */
    var hands = [T(193, 180, 1), T(190, 180, 1)];
    var cb = P([149.9, 142.8], 21.3, 0, hands, [T(80, 170, -1, -55), T(80, 170, -1, -55)]);
    var nm = P([149.9, 134], 10, 0, hands, [T(118, 158, -1, -40), T(82, 166, -1, -60)]);
    var ni = P([149.9, 134], 10, 0, hands, [T(152, 166, -1, -70), T(82, 166, -1, -60)]);
    var fm = P([149.9, 134], 10, 0, hands, [T(82, 166, -1, -60), T(118, 158, -1, -40)]);
    var fi = P([149.9, 134], 10, 0, hands, [T(82, 166, -1, -60), T(152, 166, -1, -70)]);
    EX.climber = { search: "slow mountain climber", props: ["mat"], still: 2, keys: [
      K(cb, 0.5, 0.2), K(nm, 0.35, 0), K(ni, 0.35, 0.25), K(nm, 0.35, 0), K(cb, 0.35, 0.2), K(fm, 0.35, 0), K(fi, 0.35, 0.25), K(fm, 0.35, 0)] };
  })();
  (function () { /* Crunch a bicicletta */
    var b1 = P([140, 170], 158, -20, [T(88, 134, 1), T(84, 140, 1)], [A(14, 14, 20), A(118, 8, 40)]);
    var b2 = P([140, 170], 158, -20, [T(84, 140, 1), T(88, 134, 1)], [A(118, 8, 40), A(14, 14, 20)]);
    EX.bici = { search: "bicycle crunch", props: ["mat"], still: 0, keys: [K(b1, 0.8, 0.25), K(b2, 0.8, 0.25)] };
  })();


  /* SVG building */
  function sv(tag, attrs, parent) {
    var e = document.createElementNS(NS, tag);
    for (var k in attrs) e.setAttribute(k, attrs[k]);
    if (parent) parent.appendChild(e);
    return e;
  }
  function drawProps(svg, props) {
    sv("line", { x1: 8, y1: 180, x2: 312, y2: 180, "class": "ground" }, svg);
    props.forEach(function (p) {
      if (p === "mat") sv("rect", { x: 24, y: 176.5, width: 272, height: 3.5, rx: 1.75, "class": "mat" }, svg);
      if (p === "chair") {
        sv("line", { x1: 46, y1: 30, x2: 46, y2: 180, "class": "prop" }, svg);
        sv("rect", { x: 56, y: 141, width: 46, height: 5, rx: 1.5, "class": "propfill" }, svg);
        sv("line", { x1: 99, y1: 146, x2: 99, y2: 180, "class": "prop" }, svg);
        sv("line", { x1: 60, y1: 146, x2: 60, y2: 180, "class": "prop" }, svg);
        sv("line", { x1: 60, y1: 141, x2: 60, y2: 94, "class": "prop" }, svg);
      }
      if (p === "step") {
        sv("rect", { x: 148, y: 165, width: 44, height: 15, rx: 1.5, "class": "propfill" }, svg);
        sv("line", { x1: 196, y1: 24, x2: 196, y2: 180, "class": "prop" }, svg);
      }
    });
  }
  function makeFigure(svg) {
    var g = sv("g", {}, svg);
    function seg(cls, w) { return sv("line", { "class": cls, "stroke-width": w }, g); }
    var f = {};
    f.fl = [seg("far", 9), seg("far", 7), seg("far", 5)];
    f.fa = [seg("far", 7), seg("far", 6)];
    f.torso = seg("near", 13);
    f.neck = seg("near", 6);
    f.head = sv("circle", { r: L.headR, "class": "headc" }, g);
    f.nl = [seg("near", 9), seg("near", 7), seg("near", 5)];
    f.na = [seg("near", 7), seg("near", 6)];
    return f;
  }
  function setL(l, a, b) {
    l.setAttribute("x1", a[0].toFixed(1)); l.setAttribute("y1", a[1].toFixed(1));
    l.setAttribute("x2", b[0].toFixed(1)); l.setAttribute("y2", b[1].toFixed(1));
  }
  function draw(f, s) {
    var fl = s.legs[1], nl = s.legs[0], fa = s.arms[1], na = s.arms[0];
    setL(f.fl[0], fl[0], fl[1]); setL(f.fl[1], fl[1], fl[2]); setL(f.fl[2], fl[2], fl[3]);
    setL(f.fa[0], fa[0], fa[1]); setL(f.fa[1], fa[1], fa[2]);
    setL(f.torso, s.hip, s.sh); setL(f.neck, s.sh, s.head);
    f.head.setAttribute("cx", s.head[0].toFixed(1)); f.head.setAttribute("cy", s.head[1].toFixed(1));
    setL(f.nl[0], nl[0], nl[1]); setL(f.nl[1], nl[1], nl[2]); setL(f.nl[2], nl[2], nl[3]);
    setL(f.na[0], na[0], na[1]); setL(f.na[1], na[1], na[2]);
  }
  function stillPose(ex) { return ex.keys[ex.still].p; }

  var mounted = [];
  var speed = 1;
  var reduce = false;
  try { reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches; } catch (e) {}
  var io = ("IntersectionObserver" in window) ? new IntersectionObserver(function (entries) {
    entries.forEach(function (en) {
      for (var i = 0; i < mounted.length; i++) if (mounted[i].svg === en.target) mounted[i].visible = en.isIntersecting;
    });
  }, { rootMargin: "80px" }) : null;

  function find(svg) { for (var i = 0; i < mounted.length; i++) if (mounted[i].svg === svg) return mounted[i]; return null; }

  function mount(svg, id, playing) {
    if (!svg || !EX[id]) return false;
    unmount(svg);
    while (svg.firstChild) svg.removeChild(svg.firstChild);
    svg.setAttribute("viewBox", "0 0 320 200");
    var ex = EX[id];
    drawProps(svg, ex.props);
    var fig = makeFigure(svg);
    var m = { svg: svg, ex: ex, fig: fig, playing: playing !== false && !reduce, visible: true, t: keyTime(ex.keys, ex.still) };
    draw(fig, solve(stillPose(ex)));
    mounted.push(m);
    if (io) io.observe(svg);
    return m.playing;
  }
  function unmount(svg) {
    var m = find(svg);
    if (!m) return;
    if (io) io.unobserve(svg);
    mounted.splice(mounted.indexOf(m), 1);
  }
  function toggle(svg) {
    var m = find(svg);
    if (!m) return false;
    m.playing = !m.playing;
    return m.playing;
  }
  function setPlaying(svg, on) { var m = find(svg); if (m) m.playing = !!on; }

  var last = null;
  function loop(now) {
    if (last === null) last = now;
    var dt = Math.min(0.1, (now - last) / 1000);
    last = now;
    for (var i = 0; i < mounted.length; i++) {
      var c = mounted[i];
      if (!c.playing || !c.visible) continue;
      if (!c.svg.isConnected) { mounted.splice(i, 1); i--; continue; }
      c.t += dt * speed;
      draw(c.fig, solve(poseAt(c.ex.keys, c.t)));
    }
    requestAnimationFrame(loop);
  }
  requestAnimationFrame(loop);

  window.PF = window.PF || {};
  window.PF.ex = {
    mount: mount,
    unmount: unmount,
    toggle: toggle,
    setPlaying: setPlaying,
    setSpeed: function (v) { speed = v; },
    ids: function () { return Object.keys(EX); }
  };

  window.PF.scrollTop = function () { try { window.scrollTo(0, 0); } catch (e) {} };
})();
