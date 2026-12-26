// Reads STEP, IGES and BREP files with OpenCascade, away from the page so the window never freezes.
// The page starts one of these for each file and ends it afterwards, which hands all its memory back.
importScripts('occt-import-js.js');

onmessage = async ({ data }) => {
  try {
    const occt = await occtimportjs({ locateFile: name => name });
    const result = occt.ReadFile(data.format, new Uint8Array(data.buffer), data.params);
    if (!result.success) throw new Error('This file could not be read. It may be damaged, or not really a ' + data.format.toUpperCase() + ' file.');
    const transfer = [];
    const meshes = result.meshes.map(m => {
      const position = new Float32Array(m.attributes.position.array);
      const normal = m.attributes.normal ? new Float32Array(m.attributes.normal.array) : null;
      const index = new Uint32Array(m.index.array);
      transfer.push(position.buffer, index.buffer);
      if (normal) transfer.push(normal.buffer);
      return { name: m.name, color: m.color ?? null, faces: m.brep_faces, position, normal, index };
    });
    postMessage({ root: result.root, meshes }, transfer);
  } catch (e) {
    postMessage({ error: e?.message ?? String(e) });
  }
};
