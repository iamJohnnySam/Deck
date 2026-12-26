// Builds the page into dist/: two bundles, the OpenCascade reader, and the licences of everything shipped.
import { build } from 'esbuild';
import { cpSync, mkdirSync, rmSync } from 'node:fs';

const out = 'dist';
rmSync(out, { recursive: true, force: true });
mkdirSync(`${out}/licenses`, { recursive: true });

const common = { bundle: true, minify: true, format: 'iife', target: 'chrome110', legalComments: 'none', logLevel: 'warning' };
await build({ ...common, entryPoints: ['src/app.js'], outfile: `${out}/app.js` });
await build({ ...common, entryPoints: ['src/dxf-worker.js'], outfile: `${out}/dxf-worker.js` });

for (const file of ['index.html', 'style.css', 'occt-worker.js']) cpSync(`src/${file}`, `${out}/${file}`);
for (const file of ['occt-import-js.js', 'occt-import-js.wasm']) cpSync(`node_modules/occt-import-js/dist/${file}`, `${out}/${file}`);
cpSync('node_modules/occt-import-js/dist/license.occt-import-js.txt', `${out}/licenses/occt-import-js.txt`);
cpSync('node_modules/occt-import-js/dist/license.occt.txt', `${out}/licenses/opencascade.txt`);
cpSync('node_modules/three/LICENSE', `${out}/licenses/three.js.txt`);
cpSync('node_modules/dxf-viewer/LICENSE', `${out}/licenses/dxf-viewer.txt`);
console.log('web built into', out);
