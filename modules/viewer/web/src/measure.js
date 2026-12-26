// Measuring on triangle meshes. Plain arrays in, plain numbers out, so it runs and tests without three.js.
// A CAD face arrives as a run of triangles; from those we recognise flat faces and cylinders (holes, shafts).

const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const scale = (a, s) => [a[0] * s, a[1] * s, a[2] * s];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const length = a => Math.hypot(a[0], a[1], a[2]);
const unit = a => { const l = length(a) || 1; return scale(a, 1 / l); };
const vertex = (array, i) => [array[3 * i], array[3 * i + 1], array[3 * i + 2]];
const DEGREE = Math.PI / 180;
// Points within a micrometre are the same point (and -0 is 0).
const pointKey = p => p.map(x => Math.round(x * 1000) || 0).join();

export const vec = { sub, add, scale, dot, cross, length, unit };

/** Eigenvalues and vectors of a symmetric 3x3 matrix (Jacobi), smallest first. */
export function eigen3(m) {
  const a = m.map(r => r.slice());
  const v = [[1, 0, 0], [0, 1, 0], [0, 0, 1]];
  for (let sweep = 0; sweep < 50; sweep++) {
    let off = 0;
    for (let p = 0; p < 3; p++) for (let q = p + 1; q < 3; q++) off += a[p][q] * a[p][q];
    if (off < 1e-20) break;
    for (let p = 0; p < 3; p++) for (let q = p + 1; q < 3; q++) {
      if (Math.abs(a[p][q]) < 1e-30) continue;
      const theta = (a[q][q] - a[p][p]) / (2 * a[p][q]);
      const t = Math.sign(theta || 1) / (Math.abs(theta) + Math.sqrt(theta * theta + 1));
      const c = 1 / Math.sqrt(t * t + 1), s = t * c;
      for (let k = 0; k < 3; k++) {
        const akp = a[k][p], akq = a[k][q];
        a[k][p] = c * akp - s * akq; a[k][q] = s * akp + c * akq;
      }
      for (let k = 0; k < 3; k++) {
        const apk = a[p][k], aqk = a[q][k];
        a[p][k] = c * apk - s * aqk; a[q][k] = s * apk + c * aqk;
      }
      for (let k = 0; k < 3; k++) {
        const vkp = v[k][p], vkq = v[k][q];
        v[k][p] = c * vkp - s * vkq; v[k][q] = s * vkp + c * vkq;
      }
    }
  }
  return [0, 1, 2].map(i => ({ value: a[i][i], vector: [v[0][i], v[1][i], v[2][i]] })).sort((x, y) => x.value - y.value);
}

/** Least-squares circle through 2D points (Kasa fit). */
export function fitCircle(points) {
  let mx = 0, my = 0;
  for (const [x, y] of points) { mx += x; my += y; }
  mx /= points.length; my /= points.length;
  let suu = 0, svv = 0, suv = 0, suuu = 0, svvv = 0, suvv = 0, svuu = 0;
  for (const [x, y] of points) {
    const u = x - mx, v = y - my;
    suu += u * u; svv += v * v; suv += u * v;
    suuu += u * u * u; svvv += v * v * v; suvv += u * v * v; svuu += v * u * u;
  }
  const det = suu * svv - suv * suv;
  if (Math.abs(det) < 1e-18) return null;
  const bu = (suuu + suvv) / 2, bv = (svvv + svuu) / 2;
  const uc = (bu * svv - bv * suv) / det, vc = (bv * suu - bu * suv) / det;
  const cx = uc + mx, cy = vc + my;
  let r = 0, worst = 0;
  for (const [x, y] of points) r += Math.hypot(x - cx, y - cy);
  r /= points.length;
  for (const [x, y] of points) worst = Math.max(worst, Math.abs(Math.hypot(x - cx, y - cy) - r));
  return { center: [cx, cy], radius: r, error: worst };
}

/**
 * What kind of face triangles first..last are: a plane, a cylinder, or some other surface.
 * position and normal are flat xyz arrays; index is the triangle index array.
 */
export function analyzeFace(position, normal, index, first, last) {
  const used = new Set();
  let area = 0;
  let centroid = [0, 0, 0];
  for (let t = first; t <= last; t++) {
    const ia = index[3 * t], ib = index[3 * t + 1], ic = index[3 * t + 2];
    used.add(ia); used.add(ib); used.add(ic);
    const a = vertex(position, ia), b = vertex(position, ib), c = vertex(position, ic);
    const triangleArea = length(cross(sub(b, a), sub(c, a))) / 2;
    area += triangleArea;
    centroid = add(centroid, scale(add(add(a, b), c), triangleArea / 3));
  }
  centroid = area > 0 ? scale(centroid, 1 / area) : vertex(position, index[3 * first]);
  // A seam repeats vertices at the same place; counting them twice pulls circle fits off centre.
  const seen = new Set();
  const distinct = [...used].filter(i => { const k = pointKey(vertex(position, i)); return !seen.has(k) && seen.add(k); });
  const points = distinct.map(i => vertex(position, i));
  const normals = normal ? distinct.map(i => unit(vertex(normal, i))) : faceNormals(position, index, first, last);

  let mean = [0, 0, 0];
  for (const n of normals) mean = add(mean, n);
  mean = unit(mean);
  if (normals.every(n => dot(n, mean) > Math.cos(DEGREE))) {
    return { type: 'plane', normal: mean, point: centroid, area, centroid };
  }

  // A cylinder's or cone's normals all make the same angle with its axis: their tips lie on one plane
  // (through the origin for a cylinder), and the axis is that plane's normal.
  const m = [[0, 0, 0], [0, 0, 0], [0, 0, 0]];
  const tip = scale(normals.reduce(add, [0, 0, 0]), 1 / normals.length);
  for (const n of normals) {
    const d = sub(n, tip);
    for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) m[i][j] += d[i] * d[j];
  }
  const [smallest, middle] = eigen3(m);
  const axis = unit(smallest.vector);
  const along = dot(tip, axis);
  const turning = middle.value > 1e-4 * normals.length;
  if (turning && points.length >= 4 && normals.every(n => Math.abs(dot(n, axis) - along) < 0.03)) {
    const u = unit(Math.abs(axis[0]) < 0.9 ? cross(axis, [1, 0, 0]) : cross(axis, [0, 1, 0]));
    const v = cross(axis, u);
    const circle = fitCircle(points.map(p => [dot(p, u), dot(p, v)]));
    if (circle) {
      const heights = points.map(p => dot(p, axis));
      const min = Math.min(...heights), max = Math.max(...heights);
      const center = add(add(scale(u, circle.center[0]), scale(v, circle.center[1])), scale(axis, (min + max) / 2));
      const arc = arcAngle(points.map(p => Math.atan2(dot(p, v) - circle.center[1], dot(p, u) - circle.center[0])));
      if (Math.abs(along) < 0.03 && circle.error < Math.max(0.02 * circle.radius, 1e-4)) {
        return { type: 'cylinder', axis, center, radius: circle.radius, length: max - min, arc, area, centroid };
      }
      if (Math.abs(along) >= 0.03) {
        const radii = points.map(p => Math.hypot(dot(p, u) - circle.center[0], dot(p, v) - circle.center[1]));
        return { type: 'cone', axis, center, angle: 2 * Math.asin(Math.min(1, Math.abs(along))) / DEGREE, smallRadius: Math.min(...radii), largeRadius: Math.max(...radii), arc, area, centroid };
      }
    }
  }
  return { type: 'surface', area, centroid };
}

function faceNormals(position, index, first, last) {
  const result = [];
  for (let t = first; t <= last; t++) {
    const a = vertex(position, index[3 * t]), b = vertex(position, index[3 * t + 1]), c = vertex(position, index[3 * t + 2]);
    result.push(unit(cross(sub(b, a), sub(c, a))));
  }
  return result;
}

/** How much of a full turn a set of angles covers, in degrees: 360 for a whole hole, less for a fillet. */
function arcAngle(angles) {
  const sorted = angles.map(a => (a + 2 * Math.PI) % (2 * Math.PI)).sort((a, b) => a - b);
  let gap = 2 * Math.PI - sorted[sorted.length - 1] + sorted[0];
  for (let i = 1; i < sorted.length; i++) gap = Math.max(gap, sorted[i] - sorted[i - 1]);
  return gap < 25 * DEGREE ? 360 : (2 * Math.PI - gap) / DEGREE;
}

const angleBetween = (a, b) => Math.acos(Math.min(1, Math.abs(dot(unit(a), unit(b))))) / DEGREE;
const parallel = (a, b) => angleBetween(a, b) < 0.5;
const pointToLine = (p, origin, direction) => { const d = sub(p, origin); return length(sub(d, scale(direction, dot(d, direction)))); };

/**
 * What can be said between two picked things. Each pick is a face analysis plus the point clicked.
 * Returns rows of { label, value, kind } where kind is 'length' or 'angle'.
 */
export function between(a, b) {
  const rows = [];
  const pa = a.point ?? a.centroid, pb = b.point ?? b.centroid;
  const pair = [a.type, b.type].sort().join('+');
  if (pair === 'plane+plane') {
    const angle = angleBetween(a.normal, b.normal);
    if (angle < 0.5) rows.push({ label: 'Distance', value: Math.abs(dot(sub(b.centroid, a.centroid), a.normal)), kind: 'length' });
    else rows.push({ label: 'Angle', value: angle, kind: 'angle' });
  } else if (pair === 'cylinder+cylinder') {
    if (parallel(a.axis, b.axis)) {
      const d = pointToLine(b.center, a.center, a.axis);
      rows.push({ label: 'Centre distance', value: d, kind: 'length' });
      if (d < 1e-3 * Math.max(a.radius, b.radius)) {
        rows.push({ label: 'Difference in diameter', value: Math.abs(a.radius - b.radius) * 2, kind: 'length' });
      } else {
        rows.push({ label: 'Nearest', value: Math.max(0, d - a.radius - b.radius), kind: 'length' });
        rows.push({ label: 'Furthest', value: d + a.radius + b.radius, kind: 'length' });
      }
    } else {
      rows.push({ label: 'Angle between axes', value: angleBetween(a.axis, b.axis), kind: 'angle' });
    }
  } else if (pair === 'cylinder+plane') {
    const plane = a.type === 'plane' ? a : b, cylinder = a.type === 'plane' ? b : a;
    if (Math.abs(dot(plane.normal, cylinder.axis)) < Math.sin(0.5 * DEGREE)) {
      const d = Math.abs(dot(sub(cylinder.center, plane.centroid), plane.normal));
      rows.push({ label: 'Centre distance', value: d, kind: 'length' });
      rows.push({ label: 'Nearest', value: Math.max(0, d - cylinder.radius), kind: 'length' });
      rows.push({ label: 'Furthest', value: d + cylinder.radius, kind: 'length' });
    } else {
      rows.push({ label: 'Angle to axis', value: 90 - angleBetween(plane.normal, cylinder.axis), kind: 'angle' });
    }
  }
  const d = sub(pb, pa);
  rows.push({ label: 'Point to point', value: length(d), kind: 'length' });
  rows.push({ label: 'dX', value: Math.abs(d[0]), kind: 'length' }, { label: 'dY', value: Math.abs(d[1]), kind: 'length' }, { label: 'dZ', value: Math.abs(d[2]), kind: 'length' });
  return rows;
}

/** Volume and surface area of a closed mesh. Open meshes give a meaningless volume, so it is reported as null. */
export function volumeAndArea(position, index) {
  let volume = 0, area = 0;
  const edges = new Map();
  for (let t = 0; t < index.length; t += 3) {
    const a = vertex(position, index[t]), b = vertex(position, index[t + 1]), c = vertex(position, index[t + 2]);
    volume += dot(a, cross(b, c)) / 6;
    area += length(cross(sub(b, a), sub(c, a))) / 2;
    // Kernels leave zero-size triangles at cone tips and poles. They hold no surface, so they do not count as edges either.
    const keys = [pointKey(a), pointKey(b), pointKey(c)];
    if (keys[0] === keys[1] || keys[1] === keys[2] || keys[0] === keys[2]) continue;
    for (const [i, j] of [[0, 1], [1, 2], [2, 0]]) {
      const k = keys[i] < keys[j] ? keys[i] + '|' + keys[j] : keys[j] + '|' + keys[i];
      edges.set(k, (edges.get(k) ?? 0) + 1);
    }
  }
  // ponytail: closed means every edge is shared by exactly two triangles; a mesh with gaps of under a micrometre passes.
  const closed = [...edges.values()].every(n => n === 2);
  return { volume: closed ? Math.abs(volume) : null, area };
}

/**
 * For meshes without CAD faces (STL, OBJ...): the triangles reachable from one triangle without crossing a fold sharper
 * than 30 degrees, as a triangle index array. A hole or a flat side comes out as one face; a fillet merges into its neighbours.
 * cache keeps the neighbour lists between calls on the same mesh.
 */
export function smoothRegion(position, index, start, cache = {}) {
  const count = index.length / 3;
  if (!cache.neighbours) {
    cache.normals = new Float32Array(count * 3);
    const edges = new Map();
    for (let t = 0; t < count; t++) {
      const a = vertex(position, index[3 * t]), b = vertex(position, index[3 * t + 1]), c = vertex(position, index[3 * t + 2]);
      cache.normals.set(unit(cross(sub(b, a), sub(c, a))), 3 * t);
      const keys = [pointKey(a), pointKey(b), pointKey(c)];
      for (const [i, j] of [[0, 1], [1, 2], [2, 0]]) {
        const k = keys[i] < keys[j] ? keys[i] + '|' + keys[j] : keys[j] + '|' + keys[i];
        const list = edges.get(k);
        if (list) list.push(t); else edges.set(k, [t]);
      }
    }
    cache.neighbours = Array.from({ length: count }, () => []);
    for (const list of edges.values()) for (const t of list) for (const u of list) if (t !== u) cache.neighbours[t].push(u);
  }
  const n = cache.normals, limit = Math.cos(30 * DEGREE);
  const seen = new Uint8Array(count);
  const queue = [start], region = [];
  seen[start] = 1;
  while (queue.length) {
    const t = queue.pop();
    region.push(t);
    for (const u of cache.neighbours[t]) {
      if (seen[u]) continue;
      if (n[3 * t] * n[3 * u] + n[3 * t + 1] * n[3 * u + 1] + n[3 * t + 2] * n[3 * u + 2] < limit) continue;
      seen[u] = 1;
      queue.push(u);
    }
  }
  const out = new Uint32Array(region.length * 3);
  region.forEach((t, i) => out.set(index.subarray ? index.subarray(3 * t, 3 * t + 3) : index.slice(3 * t, 3 * t + 3), 3 * i));
  return out;
}
