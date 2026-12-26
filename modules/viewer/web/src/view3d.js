// The 3D view: STEP, IGES and BREP through OpenCascade; STL, OBJ, 3MF and glTF through three.js.
// It draws only when something changes, so an idle window costs nothing on a slow PC.
import * as THREE from 'three';
import { ArcballControls } from 'three/examples/jsm/controls/ArcballControls.js';
import { STLLoader } from 'three/examples/jsm/loaders/STLLoader.js';
import { OBJLoader } from 'three/examples/jsm/loaders/OBJLoader.js';
import { ThreeMFLoader } from 'three/examples/jsm/loaders/3MFLoader.js';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { analyzeFace, between, smoothRegion, volumeAndArea } from './measure.js';

const QUALITY = {
  fast: { deflection: 0.003, angle: 0.5, antialias: false, pixelRatio: 1 },
  balanced: { deflection: 0.0015, angle: 0.35, antialias: true, pixelRatio: Math.min(devicePixelRatio, 1.5) },
  detailed: { deflection: 0.0006, angle: 0.2, antialias: true, pixelRatio: devicePixelRatio },
};

export const MODEL_EXTENSIONS = ['step', 'stp', 'igs', 'iges', 'brep', 'stl', 'obj', '3mf', 'glb', 'gltf'];

export class View3D {
  constructor(container, { quality = 'balanced', upAxis = 'y', accent = '#1583B5', background = '#ffffff', onPick, onChange }) {
    this.container = container;
    this.quality = QUALITY[quality] ?? QUALITY.balanced;
    this.upAxis = upAxis;
    this.onPick = onPick;
    this.onChange = onChange;
    this.parts = [];
    this.mode = 'select';
    this.display = 'shaded-edges';
    this.picks = [];
    this.overlays = new THREE.Group();

    this.renderer = new THREE.WebGLRenderer({ antialias: this.quality.antialias, powerPreference: 'low-power' });
    this.renderer.setPixelRatio(this.quality.pixelRatio);
    this.renderer.localClippingEnabled = false;
    container.appendChild(this.renderer.domElement);

    this.scene = new THREE.Scene();
    this.camera = new THREE.OrthographicCamera(-1, 1, 1, -1, 0.1, 100);
    this.scene.add(this.camera);
    this.scene.add(new THREE.HemisphereLight(0xffffff, 0x8a8a8a, 2.2));
    const light = new THREE.DirectionalLight(0xffffff, 1.6);
    light.position.set(0.4, 0.6, 1);
    this.camera.add(light);
    this.scene.add(this.overlays);
    this.model = new THREE.Group();
    this.scene.add(this.model);
    this.setColours(accent, background);

    this.controls = new ArcballControls(this.camera, this.renderer.domElement, this.scene);
    this.controls.setGizmosVisible(false);
    this.controls.enableAnimations = false;
    this.controls.cursorZoom = true;
    this.controls.setMouseAction('ROTATE', 1);
    this.controls.addEventListener('change', () => this.render());

    this.section = { plane: new THREE.Plane(), enabled: false, axis: 'x', offset: 0.5, flip: false };
    this.explode = 0;

    this.resizer = new ResizeObserver(() => this.resize());
    this.resizer.observe(container);
    this.listenForClicks();
  }

  setColours(accent, background) {
    this.accent = new THREE.Color(accent);
    this.background = new THREE.Color(background);
    this.scene.background = this.background;
    const dark = this.background.getHSL({}).l < 0.5;
    this.edgeColour = new THREE.Color(dark ? 0x0a0a0a : 0x202020);
    for (const part of this.parts) part.edges.material.color.copy(this.edgeColour);
    this.render();
  }

  setQuality(name) {
    this.quality = QUALITY[name] ?? QUALITY.balanced;
    this.renderer.setPixelRatio(this.quality.pixelRatio);
    this.resize();
  }

  // ---- loading

  async load(url, extension, onProgress) {
    onProgress('Reading the file');
    const response = await fetch(url);
    if (!response.ok) throw new Error('The file could not be read.');
    const buffer = await response.arrayBuffer();
    let tree;
    if (['step', 'stp', 'igs', 'iges', 'brep'].includes(extension)) {
      onProgress(extension === 'brep' ? 'Building the model' : 'Building the model. Large assemblies can take a minute');
      tree = this.fromOcct(await readCad(buffer, extension === 'stp' ? 'step' : extension === 'igs' ? 'iges' : extension, this.quality));
    } else {
      onProgress('Building the model');
      tree = this.fromThree(await readMesh(buffer, extension, url));
    }
    onProgress('Drawing edges');
    for (const part of this.parts) this.addEdges(part);
    this.measureModel();
    this.setView('iso');
    return tree;
  }

  fromOcct({ root, meshes }) {
    const build = node => {
      const item = { name: node.name, children: [] };
      for (const i of node.meshes) item.children.push(this.addPart(meshes[i]));
      for (const child of node.children) item.children.push(build(child));
      return item;
    };
    return build(root);
  }

  fromThree(object) {
    object.updateMatrixWorld(true);
    const children = [];
    object.traverse(o => {
      if (!o.isMesh) return;
      const geometry = o.geometry.clone().applyMatrix4(o.matrixWorld);
      const index = geometry.index ? geometry.index.array : Uint32Array.from({ length: geometry.attributes.position.count }, (_, i) => i);
      if (!geometry.attributes.normal) geometry.computeVertexNormals();
      const material = Array.isArray(o.material) ? o.material[0] : o.material;
      const colour = material?.color ? [material.color.r, material.color.g, material.color.b] : null;
      children.push(this.addPart({
        name: o.name || `Body ${children.length + 1}`, color: colour, faces: null,
        position: geometry.attributes.position.array, normal: geometry.attributes.normal.array, index,
      }));
    });
    return { name: 'Model', children };
  }

  addPart({ name, color, faces, position, normal, index }) {
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.BufferAttribute(position, 3));
    if (normal) geometry.setAttribute('normal', new THREE.BufferAttribute(normal, 3));
    else geometry.computeVertexNormals();
    geometry.setIndex(new THREE.BufferAttribute(index, 1));
    geometry.computeBoundingBox();
    geometry.computeBoundingSphere();

    // Faces with their own colour (a painted face in the CAD model) become vertex colours: one draw call per part.
    const base = new THREE.Color(...(color ?? [0.72, 0.74, 0.77]));
    const coloured = faces?.some(f => f.color);
    if (coloured) {
      const colours = new Float32Array(position.length);
      for (let i = 0; i < colours.length; i += 3) { colours[i] = base.r; colours[i + 1] = base.g; colours[i + 2] = base.b; }
      for (const f of faces) {
        if (!f.color) continue;
        for (let t = f.first; t <= f.last; t++) for (let k = 0; k < 3; k++) colours.set(f.color, 3 * index[3 * t + k]);
      }
      geometry.setAttribute('color', new THREE.BufferAttribute(colours, 3));
    }
    const material = new THREE.MeshPhongMaterial({
      color: coloured ? 0xffffff : base, vertexColors: !!coloured, side: THREE.DoubleSide, shininess: 25,
      polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1,
    });
    cutFacesInColour(material, this);

    const mesh = new THREE.Mesh(geometry, material);
    mesh.name = name;
    this.model.add(mesh);
    const part = { id: this.parts.length, name: name || `Part ${this.parts.length + 1}`, mesh, faces, visible: true, transparent: false };
    part.center = geometry.boundingBox.getCenter(new THREE.Vector3());
    mesh.userData.part = part;
    this.parts.push(part);
    return { name: part.name, part };
  }

  addEdges(part) {
    const edges = new THREE.LineSegments(new THREE.EdgesGeometry(part.mesh.geometry, 25), new THREE.LineBasicMaterial({ color: this.edgeColour }));
    edges.raycast = () => {};
    part.mesh.add(edges);
    part.edges = edges;
    this.applyDisplay(part);
  }

  clear() {
    for (const part of this.parts) {
      part.mesh.geometry.dispose();
      part.mesh.material.dispose();
      part.edges?.geometry.dispose();
      part.edges?.material.dispose();
    }
    this.model.clear();
    this.parts = [];
    this.clearPicks();
    this.render();
  }

  dispose() {
    this.clear();
    this.resizer.disconnect();
    this.controls.dispose();
    this.renderer.dispose();
    this.renderer.domElement.remove();
  }

  // ---- drawing

  render() {
    if (this.pending) return;
    this.pending = requestAnimationFrame(() => {
      this.pending = 0;
      this.renderer.render(this.scene, this.camera);
    });
  }

  renderNow() {
    cancelAnimationFrame(this.pending);
    this.pending = 0;
    this.renderer.render(this.scene, this.camera);
  }

  resize() {
    const { clientWidth: w, clientHeight: h } = this.container;
    if (!w || !h) return;
    this.renderer.setSize(w, h);
    const half = this.halfHeight ?? 1;
    Object.assign(this.camera, { left: -half * w / h, right: half * w / h, top: half, bottom: -half });
    this.camera.updateProjectionMatrix();
    this.render();
  }

  measureModel() {
    const box = new THREE.Box3();
    for (const part of this.parts) if (part.visible) box.expandByObject(part.mesh);
    if (box.isEmpty()) box.setFromCenterAndSize(new THREE.Vector3(), new THREE.Vector3(1, 1, 1));
    this.box = box;
    this.center = box.getCenter(new THREE.Vector3());
    this.radius = Math.max(box.getSize(new THREE.Vector3()).length() / 2, 1e-6);
  }

  /** Front, back, top, bottom, left, right or iso, seen from the side that matches the model's up direction. */
  setView(name) {
    const zUp = this.upAxis === 'z';
    const up = zUp ? new THREE.Vector3(0, 0, 1) : new THREE.Vector3(0, 1, 0);
    const views = zUp
      ? { front: [0, -1, 0], back: [0, 1, 0], top: [0, 0, 1], bottom: [0, 0, -1], left: [-1, 0, 0], right: [1, 0, 0], iso: [1, -1, 1] }
      : { front: [0, 0, 1], back: [0, 0, -1], top: [0, 1, 0], bottom: [0, -1, 0], left: [-1, 0, 0], right: [1, 0, 0], iso: [1, 1, 1] };
    const direction = new THREE.Vector3(...(views[name] ?? views.iso)).normalize();
    const cameraUp = name === 'top' ? (zUp ? new THREE.Vector3(0, 1, 0) : new THREE.Vector3(0, 0, -1))
      : name === 'bottom' ? (zUp ? new THREE.Vector3(0, -1, 0) : new THREE.Vector3(0, 0, 1)) : up;
    this.measureModel();
    this.place(direction, cameraUp);
  }

  fit() {
    this.measureModel();
    this.place(this.camera.position.clone().sub(this.controls.target).normalize(), this.camera.up.clone());
  }

  place(direction, up) {
    const r = this.radius;
    this.camera.zoom = 1;
    this.camera.near = r * 0.1;
    this.camera.far = r * 30;
    this.camera.up.copy(up);
    this.camera.position.copy(this.center).addScaledVector(direction, r * 12);
    this.camera.lookAt(this.center);
    this.camera.updateMatrixWorld();
    // Fit the box's outline as seen from here, not a sphere around it, so the model fills the window.
    const aspect = this.container.clientWidth / Math.max(this.container.clientHeight, 1) || 1;
    const toCamera = this.camera.matrixWorldInverse;
    let half = 0;
    for (const x of [this.box.min.x, this.box.max.x]) for (const y of [this.box.min.y, this.box.max.y]) for (const z of [this.box.min.z, this.box.max.z]) {
      const p = new THREE.Vector3(x, y, z).applyMatrix4(toCamera);
      half = Math.max(half, Math.abs(p.y), Math.abs(p.x) / aspect);
    }
    this.halfHeight = (half || r) * 1.08;
    this.controls.target.copy(this.center);
    this.resize();
    this.controls.setCamera(this.camera);
    this.controls.update();
    this.render();
  }

  // ---- how parts look

  setDisplay(mode) {
    this.display = mode;
    for (const part of this.parts) this.applyDisplay(part);
    this.render();
  }

  applyDisplay(part) {
    const m = part.mesh.material;
    part.mesh.visible = part.visible;
    m.colorWrite = this.display !== 'hidden-lines';
    m.visible = this.display !== 'wireframe';
    const seeThrough = part.transparent || this.display === 'transparent';
    m.transparent = seeThrough;
    m.opacity = seeThrough ? 0.3 : 1;
    m.depthWrite = !seeThrough;
    if (part.edges) part.edges.visible = this.display !== 'shaded';
    m.needsUpdate = true;
  }

  setVisible(part, visible) { part.visible = visible; this.applyDisplay(part); this.render(); this.onChange?.(); }

  setTransparent(part, transparent) { part.transparent = transparent; this.applyDisplay(part); this.render(); }

  isolate(parts) {
    const keep = new Set(parts);
    for (const part of this.parts) { part.visible = keep.has(part); this.applyDisplay(part); }
    this.render();
    this.onChange?.();
  }

  showAll() {
    for (const part of this.parts) { part.visible = true; part.transparent = false; this.applyDisplay(part); }
    this.render();
    this.onChange?.();
  }

  highlight(parts) {
    const on = new Set(parts);
    for (const part of this.parts) {
      const m = part.mesh.material;
      m.emissive.copy(on.has(part) ? this.accent : new THREE.Color(0)).multiplyScalar(on.has(part) ? 0.45 : 0);
    }
    this.render();
  }

  // ---- section and explode

  setSection({ enabled, axis, offset, flip }) {
    Object.assign(this.section, Object.fromEntries(Object.entries({ enabled, axis, offset, flip }).filter(([, v]) => v !== undefined)));
    const s = this.section;
    if (!this.box) return;
    const normal = new THREE.Vector3(s.axis === 'x' ? 1 : 0, s.axis === 'y' ? 1 : 0, s.axis === 'z' ? 1 : 0);
    const min = this.box.min.dot(normal), max = this.box.max.dot(normal);
    const at = min + (max - min) * s.offset;
    if (s.flip) s.plane.set(normal, -at); else s.plane.set(normal.negate(), at);
    this.renderer.clippingPlanes = s.enabled ? [s.plane] : [];
    this.render();
  }

  setExplode(amount) {
    this.explode = amount;
    const middle = new THREE.Vector3();
    for (const part of this.parts) middle.add(part.center);
    middle.divideScalar(Math.max(this.parts.length, 1));
    for (const part of this.parts) part.mesh.position.copy(part.center).sub(middle).multiplyScalar(amount * 1.5);
    this.clearPicks();
    this.render();
  }

  // ---- picking and measuring

  listenForClicks() {
    const canvas = this.renderer.domElement;
    let down = null;
    canvas.addEventListener('pointerdown', e => { down = { x: e.clientX, y: e.clientY }; this.stopTurntable(); });
    canvas.addEventListener('pointerup', e => {
      if (!down || e.button !== 0 || Math.hypot(e.clientX - down.x, e.clientY - down.y) > 4) return;
      this.click(e);
    });
  }

  hit(event) {
    const rect = this.renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(((event.clientX - rect.left) / rect.width) * 2 - 1, -((event.clientY - rect.top) / rect.height) * 2 + 1);
    const ray = new THREE.Raycaster();
    ray.setFromCamera(ndc, this.camera);
    const targets = this.parts.filter(p => p.visible && this.display !== 'wireframe').map(p => p.mesh);
    const cut = this.section.enabled ? this.section.plane : null;
    return ray.intersectObjects(targets, false).find(h => !cut || cut.distanceToPoint(h.point) >= 0);
  }

  click(event) {
    const hit = this.hit(event);
    if (this.mode === 'select') {
      this.onPick?.({ part: hit?.object.userData.part ?? null, add: event.ctrlKey || event.shiftKey });
      return;
    }
    if (!hit) { this.clearPicks(); this.onPick?.({ measure: [] }); return; }
    const part = hit.object.userData.part;
    const face = this.faceAt(part, hit.faceIndex);
    const g = part.mesh.geometry;
    const analysis = shift(analyzeFace(g.attributes.position.array, g.attributes.normal?.array, face, 0, face.length / 3 - 1), part.mesh.position);
    analysis.point = hit.point.toArray();
    analysis.part = part;
    if (this.picks.length >= 2) this.clearPicks();
    this.picks.push(analysis);
    this.markFace(part, face);
    if (this.picks.length === 2) this.markLine(this.picks[0].point, this.picks[1].point);
    this.onPick?.({ measure: this.picks, between: this.picks.length === 2 ? between(this.picks[0], this.picks[1]) : null });
    this.render();
  }

  /** The triangles (as an index array) of the CAD face holding a triangle. Meshes from STL and the like have no faces, so one is grown over smooth surface. */
  faceAt(part, triangle) {
    const index = part.mesh.geometry.index.array;
    const faces = part.faces;
    if (!faces?.length) return smoothRegion(part.mesh.geometry.attributes.position.array, index, triangle, part.regions ??= {});
    let lo = 0, hi = faces.length - 1;
    while (lo < hi) {
      const mid = (lo + hi + 1) >> 1;
      if (faces[mid].first <= triangle) lo = mid; else hi = mid - 1;
    }
    return index.subarray(3 * faces[lo].first, 3 * faces[lo].last + 3);
  }

  markFace(part, face) {
    const source = part.mesh.geometry;
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', source.attributes.position);
    geometry.setIndex(new THREE.BufferAttribute(face, 1));
    const mark = new THREE.Mesh(geometry, new THREE.MeshBasicMaterial({
      color: this.accent, transparent: true, opacity: 0.65, side: THREE.DoubleSide, depthTest: true,
      polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2,
    }));
    mark.position.copy(part.mesh.position);
    mark.raycast = () => {};
    this.overlays.add(mark);
  }

  markLine(a, b) {
    const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(...a), new THREE.Vector3(...b)]),
      new THREE.LineBasicMaterial({ color: this.accent, depthTest: false }));
    line.renderOrder = 10;
    this.overlays.add(line);
  }

  clearPicks() {
    this.picks = [];
    for (const o of this.overlays.children) { o.geometry.dispose(); o.material.dispose(); }
    this.overlays.clear();
    this.render();
  }

  setMode(mode) {
    this.mode = mode;
    this.clearPicks();
  }

  /** Size, area and volume of some parts, or of everything shown. */
  /** Size of some parts, or of everything shown, and with solids also their area and volume, which take a moment on big models. */
  properties(parts, solids) {
    const chosen = parts?.length ? parts : this.parts.filter(p => p.visible);
    const box = new THREE.Box3();
    let area = 0, volume = 0, open = 0, triangles = 0;
    for (const part of chosen) {
      box.expandByObject(part.mesh);
      const g = part.mesh.geometry;
      triangles += g.index.count / 3;
      if (!solids) continue;
      part.solid ??= volumeAndArea(g.attributes.position.array, g.index.array);
      area += part.solid.area;
      if (part.solid.volume === null) open++; else volume += part.solid.volume;
    }
    const size = box.getSize(new THREE.Vector3());
    return { count: chosen.length, size: size.toArray(), triangles, ...(solids && { area, volume: open < chosen.length ? volume : null, open }) };
  }

  // ---- extras

  turntable(on) {
    this.stopTurntable();
    if (!on) return;
    const axis = this.upAxis === 'z' ? new THREE.Vector3(0, 0, 1) : new THREE.Vector3(0, 1, 0);
    let last = performance.now();
    const step = now => {
      const angle = ((now - last) / 1000) * 0.6;
      last = now;
      this.camera.position.sub(this.controls.target).applyAxisAngle(axis, angle).add(this.controls.target);
      this.camera.up.applyAxisAngle(axis, angle);
      this.camera.lookAt(this.controls.target);
      this.renderer.render(this.scene, this.camera);
      this.spin = requestAnimationFrame(step);
    };
    this.spin = requestAnimationFrame(step);
  }

  stopTurntable() {
    if (!this.spin) return;
    cancelAnimationFrame(this.spin);
    this.spin = 0;
    this.controls.setCamera(this.camera);
  }

  /** The view as it is now, as a PNG data URL. */
  snapshot() {
    this.renderNow();
    return this.renderer.domElement.toDataURL('image/png');
  }
}

/** Faces cut open by a section are drawn in the accent colour, so the cut reads as solid material. */
function cutFacesInColour(material, view) {
  material.onBeforeCompile = shader => {
    shader.uniforms.cutColour = { get value() { return view.accent; } };
    shader.fragmentShader = shader.fragmentShader
      .replace('void main() {', 'uniform vec3 cutColour;\nvoid main() {')
      .replace(/}\s*$/, '  if (!gl_FrontFacing) gl_FragColor = linearToOutputTexel(vec4(cutColour, gl_FragColor.a));\n}');
  };
}

function shift(face, offset) {
  if (!offset.lengthSq()) return face;
  const move = p => p && [p[0] + offset.x, p[1] + offset.y, p[2] + offset.z];
  return { ...face, point: move(face.point), centroid: move(face.centroid), center: move(face.center) };
}

function readCad(buffer, format, quality) {
  return new Promise((resolve, reject) => {
    const worker = new Worker('occt-worker.js');
    const done = () => worker.terminate();
    worker.onmessage = ({ data }) => { done(); data.error ? reject(new Error(data.error)) : resolve(data); };
    worker.onerror = e => { done(); reject(new Error(e.message || 'The CAD reader stopped. The file may be too big for this PC.')); };
    worker.postMessage({
      format, buffer,
      params: { linearUnit: 'millimeter', linearDeflectionType: 'bounding_box_ratio', linearDeflection: quality.deflection, angularDeflection: quality.angle },
    }, [buffer]);
  });
}

async function readMesh(buffer, extension, url) {
  const base = url.slice(0, url.lastIndexOf('/') + 1);
  switch (extension) {
    case 'stl': {
      const geometry = new STLLoader().parse(buffer);
      // Many exporters write zero normals, which draw black; work them out from the triangles instead.
      geometry.deleteAttribute('normal');
      geometry.computeVertexNormals();
      const material = geometry.hasColors ? new THREE.MeshPhongMaterial({ vertexColors: true }) : new THREE.MeshPhongMaterial();
      return new THREE.Mesh(geometry, material);
    }
    case 'obj': return new OBJLoader().parse(new TextDecoder().decode(buffer));
    case '3mf': return new ThreeMFLoader().parse(buffer);
    default: return new Promise((resolve, reject) => new GLTFLoader().parse(buffer, base, gltf => resolve(gltf.scene), reject));
  }
}
