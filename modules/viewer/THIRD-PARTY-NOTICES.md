# Third-party notices

Viewer ships these libraries unchanged. Their licence texts are in the `web/licenses` folder of the app.

| Library | Version | Licence | Used for |
|---|---|---|---|
| [three.js](https://github.com/mrdoob/three.js), with its bundled fflate | 0.186.0 | MIT | Drawing in 3D, and reading STL, OBJ, 3MF and glTF |
| [dxf-viewer](https://github.com/vagran/dxf-viewer) | 1.0.51 | MPL-2.0 | Reading and drawing DXF files |
| opentype.js, earcut, loglevel (used by dxf-viewer) | 1.3.4, 3.3.0, 1.9.2 | MIT, ISC, MIT | Text and filled areas in DXF files |
| [occt-import-js](https://github.com/kovacsv/occt-import-js) | 0.0.23 | LGPL-2.1 | Reading STEP, IGES and BREP files |
| [Open CASCADE Technology](https://dev.opencascade.org), inside occt-import-js | | LGPL-2.1 with the Open CASCADE exception | The CAD kernel behind occt-import-js |
| .NET runtime | 10 | MIT | The Windows program |
| Microsoft Edge WebView2 SDK | 1.0.4402.50 | Microsoft's WebView2 SDK licence | Showing the viewer page in a window |

occt-import-js and Open CASCADE are separate files in the app, `web/occt-import-js.js` and `web/occt-import-js.wasm`, which you may replace with your own build of the same library. Their source is at the links above.

DXF text is drawn with fonts already on the PC (Arial, Segoe UI), read from the Windows Fonts folder. Viewer does not ship them.
