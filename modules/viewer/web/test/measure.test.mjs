// node test/measure.test.mjs — fails loudly if the measuring maths breaks.
import assert from 'node:assert/strict';
import { analyzeFace, between, smoothRegion, volumeAndArea } from '../src/measure.js';

const close = (actual, expected, tolerance, what) => assert.ok(Math.abs(actual - expected) <= tolerance, `${what}: ${actual} is not ${expected}`);

// A 10 mm diameter hole, 20 mm deep, along a tilted axis, as a CAD kernel would triangulate it.
function cylinder(radius, height, segments, axis, origin) {
  const [ax, ay, az] = axis.map(v => v / Math.hypot(...axis));
  const u = (() => { const c = [ay * 0 - az * 1, az * 0 - ax * 0, ax * 1 - ay * 0]; const l = Math.hypot(...c); return c.map(v => v / l); })();
  const v = [ay * u[2] - az * u[1], az * u[0] - ax * u[2], ax * u[1] - ay * u[0]];
  const position = [], normal = [], index = [];
  for (let i = 0; i <= segments; i++) {
    const t = (i / segments) * 2 * Math.PI, c = Math.cos(t), s = Math.sin(t);
    const n = [u[0] * c + v[0] * s, u[1] * c + v[1] * s, u[2] * c + v[2] * s];
    for (const h of [0, height]) {
      position.push(origin[0] + n[0] * radius + ax * h, origin[1] + n[1] * radius + ay * h, origin[2] + n[2] * radius + az * h);
      normal.push(...n);
    }
  }
  for (let i = 0; i < segments; i++) { const a = 2 * i; index.push(a, a + 2, a + 1, a + 1, a + 2, a + 3); }
  return { position, normal, index, last: index.length / 3 - 1 };
}

const hole = cylinder(5, 20, 48, [0, 1, 1], [3, 4, 5]);
const face = analyzeFace(hole.position, hole.normal, hole.index, 0, hole.last);
assert.equal(face.type, 'cylinder');
close(face.radius * 2, 10, 0.01, 'hole diameter');
close(face.length, 20, 0.01, 'hole depth');
close(face.arc, 360, 0, 'whole hole');

const second = cylinder(3, 20, 48, [0, 1, 1], [3, 4 + 30, 5 - 30]);
const rows = between(face, analyzeFace(second.position, second.normal, second.index, 0, second.last));
close(rows.find(r => r.label === 'Centre distance').value, Math.hypot(30, 30), 0.01, 'centre distance of parallel holes');

// A 90 degree countersink from 6 mm to 12 mm across.
{
  const position = [], normal = [], index = [], s = Math.SQRT1_2;
  for (let i = 0; i <= 48; i++) {
    const t = (i / 48) * 2 * Math.PI, c = Math.cos(t), si = Math.sin(t);
    position.push(3 * c, 3 * si, 0, 6 * c, 6 * si, 3);
    normal.push(c * s, si * s, -s, c * s, si * s, -s);
  }
  for (let i = 0; i < 48; i++) { const a = 2 * i; index.push(a, a + 2, a + 1, a + 1, a + 2, a + 3); }
  const sink = analyzeFace(position, normal, index, 0, index.length / 3 - 1);
  assert.equal(sink.type, 'cone');
  close(sink.angle, 90, 0.01, 'countersink angle');
  close(sink.largeRadius * 2, 12, 0.01, 'countersink diameter');
}

// Two parallel faces 7 mm apart, and one at 90 degrees.
const quad = (z, n) => ({ position: [0, 0, z, 1, 0, z, 1, 1, z, 0, 1, z], normal: Array(4).fill(n).flat(), index: [0, 1, 2, 0, 2, 3] });
const bottom = quad(0, [0, 0, 1]), top = quad(7, [0, 0, -1]);
const a = analyzeFace(bottom.position, bottom.normal, bottom.index, 0, 1), b = analyzeFace(top.position, top.normal, top.index, 0, 1);
assert.equal(a.type, 'plane');
close(between(a, b).find(r => r.label === 'Distance').value, 7, 1e-9, 'face distance');
const side = analyzeFace([0, 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1], Array(4).fill([1, 0, 0]).flat(), [0, 1, 2, 0, 2, 3], 0, 1);
close(between(a, side).find(r => r.label === 'Angle').value, 90, 1e-9, 'face angle');

// A closed 2 x 3 x 4 box has volume 24 and area 52; with a face missing it has no volume.
const box = { position: [0, 0, 0, 2, 0, 0, 2, 3, 0, 0, 3, 0, 0, 0, 4, 2, 0, 4, 2, 3, 4, 0, 3, 4], index: [0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7] };
const solid = volumeAndArea(box.position, box.index);
close(solid.volume, 24, 1e-9, 'box volume');
close(solid.area, 52, 1e-9, 'box area');
assert.equal(volumeAndArea(box.position, box.index.slice(6)).volume, null);
// A zero-size triangle, as kernels leave at cone tips, does not make a closed box look open.
close(volumeAndArea(box.position, [...box.index, 0, 0, 1]).volume, 24, 1e-9, 'box volume with a sliver');

// An STL has no CAD faces: growing over smooth surface from one triangle of a bore finds the whole bore, and not the end face.
{
  const bore = cylinder(5, 20, 48, [0, 0, 1], [0, 0, 0]);
  const sideTriangles = bore.index.length / 3;
  const centre = bore.position.length / 3;
  bore.position.push(0, 0, 0);
  for (let i = 0; i < 48; i++) bore.index.push(centre, 2 * (i + 1), 2 * i);
  const region = smoothRegion(new Float32Array(bore.position), new Uint32Array(bore.index), 5);
  assert.equal(region.length / 3, sideTriangles, 'the bore and nothing else');
  const face = analyzeFace(bore.position, null, region, 0, region.length / 3 - 1);
  assert.equal(face.type, 'cylinder');
  close(face.radius * 2, 10, 0.01, 'bore diameter from an STL');
}

console.log('measure: all checks passed');
