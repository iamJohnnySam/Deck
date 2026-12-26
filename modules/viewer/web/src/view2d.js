// The DXF view. dxf-viewer draws; we keep the parsed drawing to snap measurements to real points.
import * as THREE from 'three';
import { DxfViewer } from 'dxf-viewer';

// $INSUNITS codes to millimetres. Unitless drawings are taken to be in millimetres.
const UNIT_MM = { 1: 25.4, 2: 304.8, 3: 1609344, 4: 1, 5: 10, 6: 1000, 7: 1e6, 8: 25.4e-6, 9: 0.0254, 10: 914.4, 13: 0.001, 14: 100 };

export class View2D {
  constructor(container, { background = '#ffffff', accent = '#1583B5', antialias = true, onPick }) {
    this.container = container;
    this.accent = accent;
    this.onPick = onPick;
    this.mode = 'select';
    this.picks = [];
    this.viewer = new DxfViewer(container, {
      clearColor: new THREE.Color(background), autoResize: true, antialias, colorCorrection: true,
      retainParsedDxf: true, pointerMoveEvent: false,
    });
    this.marks = document.createElement('canvas');
    this.marks.className = 'marks';
    container.appendChild(this.marks);
    this.viewer.Subscribe('viewChanged', () => this.drawMarks());
    this.viewer.Subscribe('resized', () => this.drawMarks());
    let down = null;
    this.viewer.Subscribe('pointerdown', e => { down = e.detail.canvasCoord; });
    this.viewer.Subscribe('pointerup', e => {
      const at = e.detail.canvasCoord;
      if (!down || e.detail.domEvent.button !== 0 || Math.hypot(at.x - down.x, at.y - down.y) > 4) return;
      if (this.mode === 'measure') this.click(e.detail.position);
    });
  }

  async load(url, onProgress) {
    onProgress('Reading the drawing');
    await this.viewer.Load({
      url,
      fonts: ['__fonts/arial.ttf', '__fonts/segoeui.ttf'],
      progressCbk: phase => onProgress({ font: 'Loading fonts', fetch: 'Reading the drawing', parse: 'Reading the drawing', prepare: 'Drawing' }[phase] ?? 'Drawing'),
      workerFactory: () => new Worker('dxf-worker.js'),
    });
    const dxf = this.viewer.GetDxf();
    this.unit = UNIT_MM[dxf?.header?.$INSUNITS] ?? 1;
    this.unitKnown = dxf?.header?.$INSUNITS in UNIT_MM;
    this.collectSnaps(dxf);
  }

  /** Every point worth snapping to, and every circle, in scene coordinates. Blocks are followed into, four deep. */
  collectSnaps(dxf) {
    const origin = this.viewer.GetOrigin() ?? { x: 0, y: 0 };
    const points = [], circles = [], textAt = [];
    const walk = (entities, place, depth) => {
      for (const e of entities ?? []) {
        if (e.hidden) continue;
        const p = v => place({ x: v.x, y: v.y });
        switch (e.type) {
          case 'LINE':
            if (e.vertices?.length === 2) {
              const [a, b] = e.vertices.map(p);
              points.push(a, b, { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });
            }
            break;
          case 'LWPOLYLINE': case 'POLYLINE':
            for (const v of e.vertices ?? []) points.push(p(v));
            break;
          case 'CIRCLE': case 'ARC': {
            if (!e.center) break;
            const c = p(e.center), r = e.radius * place.scale;
            points.push(c);
            circles.push({ center: c, radius: r });
            if (e.type === 'ARC') for (const angle of [e.startAngle, e.endAngle]) points.push(p({ x: e.center.x + e.radius * Math.cos(angle), y: e.center.y + e.radius * Math.sin(angle) }));
            break;
          }
          case 'POINT':
            if (e.position) points.push(p(e.position));
            break;
          case 'TEXT': case 'MTEXT': case 'DIMENSION': case 'ATTRIB':
            for (const at of [e.startPoint, e.position, e.endPoint, e.middleOfText]) if (at) textAt.push(p(at));
            break;
          case 'INSERT': {
            const block = dxf.blocks?.[e.name];
            if (!block || depth > 4 || !e.position) break;
            const sx = e.xScale ?? 1, sy = e.yScale ?? sx, angle = ((e.rotation ?? 0) * Math.PI) / 180;
            const base = block.position ?? { x: 0, y: 0 };
            const cos = Math.cos(angle), sin = Math.sin(angle);
            const inner = v => {
              const x = (v.x - base.x) * sx, y = (v.y - base.y) * sy;
              return place({ x: e.position.x + x * cos - y * sin, y: e.position.y + x * sin + y * cos });
            };
            inner.scale = place.scale * Math.abs(sx);
            walk(block.entities, inner, depth + 1);
            break;
          }
        }
      }
    };
    const top = v => ({ x: v.x - origin.x, y: v.y - origin.y });
    top.scale = 1;
    walk(dxf?.entities, top, 0);
    this.points = points;
    this.circles = circles;

    // dxf-viewer's bounds leave out what sits inside blocks, so take in every point found as well.
    const b = this.viewer.GetBounds();
    const box = b ? { minX: b.minX - origin.x, maxX: b.maxX - origin.x, minY: b.minY - origin.y, maxY: b.maxY - origin.y } : { minX: Infinity, maxX: -Infinity, minY: Infinity, maxY: -Infinity };
    for (const p of [...points, ...textAt]) { box.minX = Math.min(box.minX, p.x); box.maxX = Math.max(box.maxX, p.x); box.minY = Math.min(box.minY, p.y); box.maxY = Math.max(box.maxY, p.y); }
    for (const c of circles) { box.minX = Math.min(box.minX, c.center.x - c.radius); box.maxX = Math.max(box.maxX, c.center.x + c.radius); box.minY = Math.min(box.minY, c.center.y - c.radius); box.maxY = Math.max(box.maxY, c.center.y + c.radius); }
    this.extent = Number.isFinite(box.minX) ? box : null;
  }

  layers() { return this.viewer.GetLayers(true); }

  showLayer(name, visible) { this.viewer.ShowLayer(name, visible); }

  fit() {
    const e = this.extent;
    if (!e) return;
    this.viewer.FitView(e.minX, e.maxX, e.minY, e.maxY);
    this.viewer.Render(); // FitView moves the camera but does not draw.
  }

  setMode(mode) { this.mode = mode; this.clearPicks(); }

  setBackground(colour) {
    this.viewer.SetClearColor(new THREE.Color(colour));
    this.viewer.Render();
  }

  click(position) {
    const reach = this.pixels(10);
    let best = null, bestDistance = reach;
    for (const p of this.points) {
      const d = Math.hypot(p.x - position.x, p.y - position.y);
      if (d < bestDistance) { best = p; bestDistance = d; }
    }
    let pick;
    if (best) pick = { type: 'point', at: best, snapped: true };
    else {
      const circle = this.circles.find(c => Math.abs(Math.hypot(c.center.x - position.x, c.center.y - position.y) - c.radius) < reach);
      pick = circle ? { type: 'circle', at: circle.center, radius: circle.radius } : { type: 'point', at: position, snapped: false };
    }
    if (this.picks.length >= 2) this.picks = [];
    this.picks.push(pick);
    this.drawMarks();
    this.onPick?.({ picks: this.picks.map(p => this.describe(p)), between: this.picks.length === 2 ? this.between(...this.picks) : null });
  }

  describe(pick) {
    const o = this.viewer.GetOrigin() ?? { x: 0, y: 0 };
    const rows = [];
    if (pick.type === 'circle') {
      rows.push({ label: 'Diameter', value: pick.radius * 2 * this.unit, kind: 'length' }, { label: 'Radius', value: pick.radius * this.unit, kind: 'length' });
    }
    rows.push({ label: pick.type === 'circle' ? 'Centre X' : 'X', value: (pick.at.x + o.x) * this.unit, kind: 'coordinate' },
      { label: pick.type === 'circle' ? 'Centre Y' : 'Y', value: (pick.at.y + o.y) * this.unit, kind: 'coordinate' });
    return { title: pick.type === 'circle' ? 'Circle' : pick.snapped ? 'Point' : 'Point (not on a line end)', rows };
  }

  between(a, b) {
    const dx = b.at.x - a.at.x, dy = b.at.y - a.at.y;
    const rows = [{ label: 'Distance', value: Math.hypot(dx, dy) * this.unit, kind: 'length' },
      { label: 'dX', value: Math.abs(dx) * this.unit, kind: 'length' }, { label: 'dY', value: Math.abs(dy) * this.unit, kind: 'length' },
      { label: 'Angle', value: ((Math.atan2(dy, dx) * 180) / Math.PI + 360) % 180, kind: 'angle' }];
    if (a.type === 'circle' && b.type === 'circle') {
      const d = Math.hypot(dx, dy);
      rows.splice(1, 0, { label: 'Gap between circles', value: Math.max(0, d - a.radius - b.radius) * this.unit, kind: 'length' });
    }
    return rows;
  }

  clearPicks() { this.picks = []; this.drawMarks(); }

  /** How far a number of screen pixels reaches in the drawing at the current zoom. */
  pixels(n) {
    const a = this.viewer.CanvasToSceneCoord(0, 0), b = this.viewer.CanvasToSceneCoord(n, 0);
    return Math.abs(b.x - a.x);
  }

  drawMarks() {
    const canvas = this.marks, ratio = devicePixelRatio;
    const w = this.container.clientWidth, h = this.container.clientHeight;
    if (canvas.width !== w * ratio || canvas.height !== h * ratio) { canvas.width = w * ratio; canvas.height = h * ratio; }
    const g = canvas.getContext('2d');
    g.setTransform(ratio, 0, 0, ratio, 0, 0);
    g.clearRect(0, 0, w, h);
    g.strokeStyle = g.fillStyle = this.accent;
    g.lineWidth = 2;
    const screen = this.picks.map(p => ({ ...this.viewer.SceneToCanvasCoord(p.at.x, p.at.y), p }));
    for (const s of screen) {
      if (s.p.type === 'circle') {
        const r = s.p.radius / this.pixels(1);
        g.beginPath(); g.arc(s.x, s.y, r, 0, 2 * Math.PI); g.stroke();
      }
      g.beginPath(); g.arc(s.x, s.y, 4, 0, 2 * Math.PI); g.fill();
    }
    if (screen.length === 2) { g.beginPath(); g.moveTo(screen[0].x, screen[0].y); g.lineTo(screen[1].x, screen[1].y); g.stroke(); }
  }

  snapshot() {
    this.viewer.Render();
    const out = document.createElement('canvas');
    const src = this.viewer.GetCanvas();
    out.width = src.width; out.height = src.height;
    const g = out.getContext('2d');
    g.drawImage(src, 0, 0);
    g.drawImage(this.marks, 0, 0, out.width, out.height);
    return out.toDataURL('image/png');
  }

  dispose() {
    this.viewer.Destroy();
    this.marks.remove();
  }
}
