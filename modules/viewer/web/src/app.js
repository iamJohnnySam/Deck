// Viewer: the page that ties the views, the panel and the Windows host together.
import { View3D, MODEL_EXTENSIONS } from './view3d.js';
import { View2D } from './view2d.js';
import { Markup } from './markup.js';

const $ = id => document.getElementById(id);
const host = window.chrome?.webview;
const send = message => host?.postMessage(message);

// Deck draws the settings window from deck.json; these are its defaults, for when Deck has not written any yet.
const DEFAULTS = { units: 'Millimetres', decimals: 2, quality: 'Balanced', upAxis: 'Y', edges: true, density: 0 };
const state = { settings: {}, theme: 'light', accent: '#1583B5', kind: null, view: null, file: null, selection: new Set(), rows: [], markup: null, measure: null };
const setting = key => state.settings[key] ?? DEFAULTS[key];
const quality = () => ({ 'Fast (slower PCs)': 'fast', Balanced: 'balanced', Detailed: 'detailed' })[setting('quality')] ?? 'balanced';
const inches = () => setting('units') === 'Inches';

function format(value, kind) {
  if (value === null || value === undefined || Number.isNaN(value)) return '—';
  const decimals = Math.max(0, Math.min(6, Math.round(Number(setting('decimals')) || 0)));
  const number = v => v.toLocaleString(undefined, { minimumFractionDigits: decimals, maximumFractionDigits: decimals });
  switch (kind) {
    case 'angle': return `${number(value)}°`;
    case 'area': return inches() ? `${number(value / 645.16)} in²` : `${number(value)} mm²`;
    case 'volume': return inches() ? `${number(value / 16387.064)} in³` : `${number(value)} mm³`;
    case 'mass': return `${number(value)} kg`;
    case 'count': return value.toLocaleString();
    case 'text': return value;
    default: return inches() ? `${number(value / 25.4)} in` : `${number(value)} mm`;
  }
}

// ---- talking to the Windows host

host?.addEventListener('message', ({ data }) => {
  if (data.type === 'init') {
    state.settings = data.settings ?? {};
    state.theme = data.theme === 'dark' ? 'dark' : 'light';
    state.accent = /^#[0-9a-f]{6}$/i.test(data.accent) ? data.accent : state.accent;
    applyTheme();
    refreshNumbers();
  } else if (data.type === 'settings') {
    const before = quality();
    state.settings = data.settings ?? {};
    if (before !== quality()) state.view?.setQuality?.(quality());
    refreshNumbers();
  } else if (data.type === 'file') {
    openFile(data);
  } else if (data.type === 'error') {
    showError(data.message);
  }
});

function applyTheme() {
  const root = document.documentElement;
  root.dataset.theme = state.theme;
  root.style.setProperty('--accent', state.accent);
  state.view?.setColours?.(state.accent, stageColour());
}

const stageColour = () => getComputedStyle(document.documentElement).getPropertyValue('--stage').trim() || '#e9ecf0';

// ---- opening files

async function openFile(file) {
  const extension = file.name.split('.').pop().toLowerCase();
  const kind = MODEL_EXTENSIONS.includes(extension) ? 'model' : extension === 'dxf' ? 'drawing' : extension === 'pdf' ? 'pdf' : null;
  if (!kind) {
    showError(`CAD Viewer does not open .${extension} files. It opens STEP, IGES, BREP, STL, OBJ, 3MF, glTF, DXF and PDF.`);
    return;
  }
  closeView();
  remember(file);
  busy(`Opening ${file.name}`);
  const started = performance.now();
  try {
    const box = document.createElement('div');
    box.className = 'view';
    const inner = document.createElement('div');
    inner.style.cssText = 'width:100%;height:100%';
    box.appendChild(inner);
    $('stage').prepend(box);
    state.box = box;
    state.kind = kind;
    state.file = file;
    if (kind === 'model') {
      const view = state.view = new View3D(inner, {
        quality: quality(), upAxis: setting('upAxis') === 'Z' ? 'z' : 'y', accent: state.accent, background: stageColour(),
        onPick: picked, onChange: refreshTree,
      });
      const tree = await view.load(file.url, extension, busy);
      view.setDisplay(setting('edges') ? 'shaded-edges' : 'shaded');
      showTree(simplify(tree, file.name));
    } else if (kind === 'drawing') {
      const view = state.view = new View2D(inner, { background: stageColour(), accent: state.accent, antialias: quality() !== 'fast', onPick: picked });
      await view.load(file.url, busy);
      showLayers(view.layers());
    } else {
      const frame = document.createElement('iframe');
      frame.src = file.url;
      frame.title = file.name;
      box.replaceChildren(frame);
      state.view = { dispose() {} };
    }
    file.seconds = (performance.now() - started) / 1000;
    $('start').hidden = true;
    send({ type: 'title', text: `${file.name} - CAD Viewer` });
    showToolbar();
    showProperties();
    showStatus();
    // Showing the panel narrows the view; fit again once the window has laid that out.
    requestAnimationFrame(() => requestAnimationFrame(() => state.view?.fit?.()));
  } catch (e) {
    closeView();
    showError(`${file.name} could not be opened. ${e?.message ?? ''}`);
  } finally {
    busy(null);
  }
}

function closeView() {
  endMarkup();
  try { state.view?.dispose(); } catch { /* a half-made view has nothing worth saving */ }
  state.box?.remove();
  Object.assign(state, { view: null, box: null, kind: null, file: null, measure: null, rows: [], solids: false });
  state.selection.clear();
  for (const id of ['section', 'explode', 'measure', 'turntable']) $(id).classList.remove('on');
  showTools();
  showToolbar();
  $('panel').hidden = true;
  $('start').hidden = false;
  $('status').textContent = '';
  send({ type: 'title', text: 'CAD Viewer' });
}

function busy(text) {
  $('busy').hidden = !text;
  if (text) $('busy-text').textContent = text;
}

let errorTimer;
function showError(text) {
  $('error-text').textContent = text;
  $('error').hidden = false;
  clearTimeout(errorTimer);
  errorTimer = setTimeout(() => { $('error').hidden = true; }, 12000);
}
$('error-close').onclick = () => { $('error').hidden = true; };

// ---- recent files

const recent = () => { try { return JSON.parse(localStorage.getItem('recent')) ?? []; } catch { return []; } };

function remember(file) {
  const list = [{ path: file.path, name: file.name }, ...recent().filter(r => r.path.toLowerCase() !== file.path.toLowerCase())].slice(0, 12);
  localStorage.setItem('recent', JSON.stringify(list));
  showRecent();
}

function showRecent() {
  const list = recent();
  const button = r => {
    const b = document.createElement('button');
    b.textContent = r.name;
    b.title = r.path;
    const folder = document.createElement('small');
    folder.textContent = r.path.slice(0, r.path.length - r.name.length - 1).split('\\').slice(-2).join('\\');
    b.append(folder);
    b.onclick = () => { closeMenus(); send({ type: 'open', path: r.path }); };
    return b;
  };
  $('recent-list').replaceChildren(...(list.length ? list.map(button) : [Object.assign(document.createElement('div'), { className: 'empty', textContent: 'Nothing yet' })]));
  const start = $('start-recent');
  start.replaceChildren();
  if (list.length) {
    start.append(Object.assign(document.createElement('h2'), { textContent: 'Recent' }), ...list.slice(0, 6).map(button));
  }
}

// ---- the parts tree and layers

/** STEP files often wrap each body in a node of the same name, and the whole model in a nameless one. Show those as one row. */
function simplify(item, fallback) {
  const children = (item.children ?? []).map(c => simplify(c));
  if (!item.part && !item.name && children.length === 1) return { ...children[0], name: children[0].name || fallback };
  if (!item.part && children.length === 1 && children[0].part && !children[0].children?.length) {
    return { name: item.name || children[0].name || fallback, part: children[0].part, children: [] };
  }
  return { ...item, name: item.name || fallback || 'Model', children };
}

const partsOf = item => [...(item.part ? [item.part] : []), ...(item.children ?? []).flatMap(partsOf)];

function showTree(root) {
  $('tree-title').textContent = 'Parts';
  $('part-actions').hidden = false;
  state.rows = [];
  const list = document.createElement('ul');
  list.append(treeItem(root, 0));
  $('tree').replaceChildren(list);
  $('panel').hidden = !$('panel-toggle').classList.contains('on');
  refreshTree();
}

function treeItem(item, depth) {
  const li = document.createElement('li');
  li.setAttribute('role', 'treeitem');
  const row = document.createElement('div');
  row.className = 'item';
  const twisty = document.createElement('span');
  twisty.className = 'twisty';
  const box = document.createElement('input');
  box.type = 'checkbox';
  box.title = 'Show or hide';
  const name = document.createElement('span');
  name.className = 'name';
  name.textContent = item.name;
  name.title = item.name;
  row.append(twisty, box, name);
  li.append(row);
  const parts = partsOf(item);
  state.rows.push({ row, box, parts });
  box.onchange = () => { for (const p of parts) state.view.setVisible(p, box.checked); refreshTree(); };
  row.onclick = e => { if (e.target !== box && e.target !== twisty) select(parts, e.ctrlKey || e.shiftKey); };
  row.ondblclick = () => state.view.isolate(parts);
  if (item.children?.length) {
    twisty.textContent = '▾';
    const ul = document.createElement('ul');
    ul.setAttribute('role', 'group');
    for (const child of item.children) ul.append(treeItem(child, depth + 1));
    li.append(ul);
    if (depth >= 1) { li.classList.add('closed'); twisty.textContent = '▸'; }
    twisty.onclick = () => { const closed = li.classList.toggle('closed'); twisty.textContent = closed ? '▸' : '▾'; };
  }
  return li;
}

function refreshTree() {
  if (state.kind !== 'model') return;
  for (const { row, box, parts } of state.rows) {
    const shown = parts.filter(p => p.visible).length;
    box.checked = shown > 0;
    box.indeterminate = shown > 0 && shown < parts.length;
    row.classList.toggle('hidden-part', shown === 0);
    row.classList.toggle('selected', parts.length > 0 && parts.every(p => state.selection.has(p)));
  }
}

function select(parts, add) {
  if (!add) state.selection.clear();
  const all = parts.every(p => state.selection.has(p));
  for (const p of parts) { if (add && all) state.selection.delete(p); else state.selection.add(p); }
  state.view.highlight([...state.selection]);
  refreshTree();
  showProperties();
}

function showLayers(layers) {
  $('tree-title').textContent = 'Layers';
  $('part-actions').hidden = true;
  const list = document.createElement('ul');
  for (const layer of layers) {
    const li = document.createElement('li');
    const row = document.createElement('div');
    row.className = 'item';
    const box = document.createElement('input');
    box.type = 'checkbox';
    box.checked = layer.visible;
    box.onchange = () => state.view.showLayer(layer.name, box.checked);
    const swatch = document.createElement('span');
    swatch.style.cssText = `width:10px;height:10px;border-radius:2px;flex:none;background:#${layer.color.toString(16).padStart(6, '0')}`;
    const name = document.createElement('span');
    name.className = 'name';
    name.textContent = layer.displayName;
    row.append(box, swatch, name);
    row.onclick = e => { if (e.target !== box) { box.checked = !box.checked; box.onchange(); } };
    li.append(row);
    list.append(li);
  }
  $('tree').replaceChildren(list);
  $('panel').hidden = !$('panel-toggle').classList.contains('on');
}

$('hide').onclick = () => { for (const p of state.selection) state.view.setVisible(p, false); };
$('isolate').onclick = () => state.selection.size && state.view.isolate([...state.selection]);
$('see-through').onclick = () => { const on = ![...state.selection].every(p => p.transparent); for (const p of state.selection) state.view.setTransparent(p, on); };
$('show-all').onclick = () => state.view.showAll();

// ---- properties, measuring and the status bar

function showProperties() {
  const rows = [];
  const add = (label, value, kind = 'text') => rows.push([label, value instanceof Node ? value : format(value, kind)]);
  const file = state.file;
  if (!file) return;
  if (state.kind === 'model') {
    const chosen = [...state.selection];
    let p = state.view.properties(chosen, false);
    // Area and volume take a second or more on big models, which would stall a slow PC right after opening.
    const solids = state.solids || p.triangles < 150000;
    if (solids) p = state.view.properties(chosen, true);
    add(chosen.length ? 'Selected parts' : 'Parts shown', p.count, 'count');
    add('Size X', p.size[0], 'length'); add('Size Y', p.size[1], 'length'); add('Size Z', p.size[2], 'length');
    if (solids) {
      add('Surface area', p.area, 'area');
      add('Volume', p.volume === null ? 'not a closed solid' : p.volume, p.volume === null ? 'text' : 'volume');
      if (p.open && p.volume !== null) add('Left out of volume', `${p.open} open ${p.open === 1 ? 'part' : 'parts'}`);
      if (Number(setting('density')) > 0 && p.volume !== null) add('Mass', (p.volume / 1e6) * Number(setting('density')), 'mass');
    } else {
      const work = Object.assign(document.createElement('button'), { textContent: 'Work out', title: 'Takes a few seconds on a big model' });
      work.onclick = () => { state.solids = true; busy('Working out area and volume'); setTimeout(() => { showProperties(); busy(null); }, 30); };
      add('Area and volume', work);
    }
    add('Triangles', p.triangles, 'count');
  } else if (state.kind === 'drawing') {
    const v = state.view;
    add('Layers', v.layers().length, 'count');
    add('Units', v.unitKnown ? (v.unit === 25.4 ? 'inches' : v.unit === 1 ? 'millimetres' : `${v.unit} mm each`) : 'not set, taken as mm');
    const e = v.extent;
    if (e) { add('Width', (e.maxX - e.minX) * v.unit, 'length'); add('Height', (e.maxY - e.minY) * v.unit, 'length'); }
  }
  add('File size', `${(file.size / 1048576).toFixed(file.size < 1048576 ? 2 : 1)} MB`);
  add('Opened in', `${file.seconds?.toFixed(1)} s`);
  $('properties').replaceChildren(...rows.flatMap(([label, value]) => {
    const dd = document.createElement('dd');
    dd.append(value);
    return [Object.assign(document.createElement('dt'), { textContent: label }), dd];
  }));
}

function showStatus() {
  const f = state.file;
  const bits = [f.path];
  if (state.kind === 'model') bits.push(`${state.view.parts.length.toLocaleString()} parts`);
  if (state.kind !== 'pdf') bits.push(inches() ? 'inches' : 'millimetres');
  $('status').replaceChildren(...bits.map(b => Object.assign(document.createElement('span'), { textContent: b })));
}

function picked(event) {
  if (state.kind === 'model' && 'part' in event) {
    if (event.part) {
      select([event.part], event.add);
      state.rows.find(r => r.parts.length === 1 && r.parts[0] === event.part)?.row.scrollIntoView({ block: 'nearest' });
    } else if (!event.add) select([], false);
    return;
  }
  state.measure = event;
  showMeasure();
}

function describeFace(f) {
  const rows = [];
  const title = { plane: 'Flat face', cylinder: f.arc < 359 ? 'Round face (part of a cylinder)' : 'Hole or shaft', cone: 'Cone or countersink', surface: 'Curved face' }[f.type];
  if (f.type === 'cylinder') {
    rows.push(['Diameter', f.radius * 2, 'length'], ['Radius', f.radius, 'length'], ['Length', f.length, 'length']);
    if (f.arc < 359) rows.push(['Arc', f.arc, 'angle']);
  } else if (f.type === 'cone') {
    rows.push(['Angle', f.angle, 'angle'], ['Large diameter', f.largeRadius * 2, 'length'], ['Small diameter', f.smallRadius * 2, 'length']);
  }
  rows.push(['Area', f.area, 'area']);
  rows.push(['At X', f.point[0], 'length'], ['At Y', f.point[1], 'length'], ['At Z', f.point[2], 'length']);
  return { title: `${title} · ${f.part.name}`, rows };
}

function showMeasure() {
  const m = state.measure;
  const blocks = [];
  if (m && state.kind === 'model') {
    for (const f of m.measure ?? []) blocks.push(describeFace(f));
  } else if (m && state.kind === 'drawing') {
    for (const p of m.picks ?? []) blocks.push({ title: p.title, rows: p.rows.map(r => [r.label, r.value, r.kind]) });
  }
  if (m?.between) blocks.push({ title: 'Between them', rows: m.between.map(r => [r.label, r.value, r.kind]) });
  const out = [];
  for (const b of blocks) {
    out.push(Object.assign(document.createElement('div'), { className: 'result-title', textContent: b.title }));
    const dl = document.createElement('dl');
    for (const [label, value, kind] of b.rows) {
      dl.append(Object.assign(document.createElement('dt'), { textContent: label }), Object.assign(document.createElement('dd'), { textContent: format(value, kind === 'coordinate' ? 'length' : kind) }));
    }
    out.push(dl);
  }
  $('measure-result').replaceChildren(...out);
}

function refreshNumbers() {
  if (!state.file) return;
  showProperties();
  showMeasure();
  showStatus();
}

// ---- toolbar

function showToolbar() {
  for (const group of document.querySelectorAll('.toolbar .group')) {
    group.hidden = !state.kind || !group.dataset.for.split(' ').includes(state.kind);
  }
}

function showTools() {
  const on = id => $(id).classList.contains('on');
  $('section-tools').hidden = !on('section');
  $('explode-tools').hidden = !on('explode');
  $('measure-tools').hidden = !on('measure');
  $('tools-section').hidden = !(on('section') || on('explode') || on('measure'));
  $('measure-hint').textContent = state.kind === 'drawing'
    ? 'Click a line end, a corner or a circle. Clicks snap to the nearest point within 10 pixels. Click a second one to measure between them.'
    : 'Click a face, a hole or a cone. Click a second one to measure between them. A third click starts again.';
}

const toggle = id => { const on = $(id).classList.toggle('on'); showTools(); return on; };

$('open').onclick = $('start-open').onclick = () => send({ type: 'pick' });
$('fit').onclick = () => state.view?.fit();
$('section').onclick = () => {
  if (state.kind !== 'model') return;
  state.view.setSection({ enabled: toggle('section') });
};
$('section-offset').oninput = e => state.view.setSection({ offset: Number(e.target.value) });
$('section-flip').onchange = e => state.view.setSection({ flip: e.target.checked });
for (const radio of document.querySelectorAll('input[name="axis"]')) radio.onchange = e => state.view.setSection({ axis: e.target.value });
$('explode').onclick = () => {
  if (state.kind !== 'model') return;
  state.view.setExplode(toggle('explode') ? Number($('explode-amount').value) : 0);
};
$('explode-amount').oninput = e => state.view.setExplode(Number(e.target.value));
$('measure').onclick = () => {
  const on = toggle('measure');
  state.measure = null;
  showMeasure();
  state.view?.setMode(on ? 'measure' : 'select');
  if (on && state.kind === 'model') { state.selection.clear(); state.view.highlight([]); refreshTree(); }
  if (on) { $('panel').hidden = false; $('panel-toggle').classList.add('on'); }
};
$('turntable').onclick = () => state.view.turntable(toggle('turntable'));
$('stage').addEventListener('pointerdown', () => $('turntable').classList.remove('on'));
$('panel-toggle').onclick = () => { $('panel').hidden = !toggle('panel-toggle'); };
$('picture').onclick = () => savePicture(state.view.snapshot());
$('print').onclick = () => printPicture(state.view.snapshot());
for (const b of document.querySelectorAll('[data-view]')) b.onclick = () => { closeMenus(); state.view.setView(b.dataset.view); };
for (const b of document.querySelectorAll('[data-display]')) b.onclick = () => { closeMenus(); state.view.setDisplay(b.dataset.display); };

const baseName = () => (state.file?.name ?? 'view').replace(/\.[^.]+$/, '');
const savePicture = data => send({ type: 'saveImage', data, name: `${baseName()}.png` });

function printPicture(data) {
  const image = $('print-image');
  image.onload = () => { window.print(); image.onload = null; };
  image.src = data;
}

// ---- markup

$('markup').onclick = () => {
  if (state.markup) { endMarkup(); return; }
  $('markup').classList.add('on');
  state.markup = new Markup($('stage'), state.view.snapshot());
  $('markup-bar').hidden = false;
};
for (const b of document.querySelectorAll('[data-tool]')) b.onclick = () => {
  state.markup.tool = b.dataset.tool;
  for (const o of document.querySelectorAll('[data-tool]')) o.classList.toggle('on', o === b);
};
for (const b of document.querySelectorAll('[data-colour]')) b.onclick = () => {
  state.markup.colour = b.dataset.colour;
  for (const o of document.querySelectorAll('[data-colour]')) o.classList.toggle('on', o === b);
};
$('markup-undo').onclick = () => state.markup.undo();
$('markup-clear').onclick = () => state.markup.clear();
$('markup-save').onclick = () => savePicture(state.markup.picture());
$('markup-print').onclick = () => printPicture(state.markup.picture());
$('markup-done').onclick = () => endMarkup();

function endMarkup() {
  state.markup?.close();
  state.markup = null;
  $('markup').classList.remove('on');
  $('markup-bar').hidden = true;
}

// ---- menus, keys and dropping files

function closeMenus() { for (const m of document.querySelectorAll('.menu.open')) m.classList.remove('open'); }
for (const menu of document.querySelectorAll('.menu')) {
  menu.firstElementChild.onclick = e => { const open = !menu.classList.contains('open'); closeMenus(); menu.classList.toggle('open', open); e.stopPropagation(); };
}
document.addEventListener('click', e => { if (!e.target.closest('.menu')) closeMenus(); });

document.addEventListener('keydown', e => {
  if (e.target.matches('input[type="text"], input:not([type])')) return;
  const key = e.key.toLowerCase();
  if (e.ctrlKey && key === 'o') { e.preventDefault(); send({ type: 'pick' }); return; }
  if (e.ctrlKey && key === 'p') { e.preventDefault(); if (state.view?.snapshot) printPicture(state.markup ? state.markup.picture() : state.view.snapshot()); return; }
  if (e.ctrlKey || e.altKey || !state.view || state.kind === 'pdf') return;
  if (key === 'escape') { if (state.markup) endMarkup(); else if ($('measure').classList.contains('on')) $('measure').click(); closeMenus(); }
  else if (key === 'f') state.view.fit();
  else if (key === 'm') $('measure').click();
  else if (key === 's' && state.kind === 'model') $('section').click();
  else if (key === 'e' && state.kind === 'model') $('explode').click();
});

const stage = $('stage');
document.addEventListener('dragover', e => e.preventDefault());
document.addEventListener('drop', e => e.preventDefault());
stage.addEventListener('dragover', e => { e.preventDefault(); stage.classList.add('dragging'); });
stage.addEventListener('dragleave', e => { if (!stage.contains(e.relatedTarget)) stage.classList.remove('dragging'); });
stage.addEventListener('drop', e => {
  e.preventDefault();
  stage.classList.remove('dragging');
  const file = e.dataTransfer.files[0];
  if (file) host?.postMessageWithAdditionalObjects({ type: 'dropped' }, [file]);
});

showToolbar();
showRecent();
send({ type: 'ready' });

// For looking into the page with developer tools.
window.viewerState = state;
