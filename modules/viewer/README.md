# CAD Viewer

A light 3D and 2D file viewer for [Deck](https://github.com/iamJohnnySam/Deck), made to run on modest PCs.

- **3D:** STEP, IGES, BREP, STL, OBJ, 3MF, glTF. Parts tree, hide and show only, see-through, section, explode, views and display styles, spin.
- **Measure:** click faces for hole and shaft diameters, cone angles and distances between faces; size, surface area, volume and mass of what is shown.
- **2D:** DXF with layers and snapping measurement; PDF in the built-in Edge viewer.
- **Markup:** pen, arrow, box and text over a picture of the view; save it or print it.

## Build

Needs Node.js and the .NET 10 SDK. From the root of the Deck repository:

```powershell
.\modules\viewer\build.ps1
```

This makes `modules\viewer\out\Viewer` and `modules\viewer\out\Viewer.zip`. The program is self-contained, so the PCs it runs on need nothing but Windows and the WebView2 runtime that Windows 10 and 11 already have.

## Add it to Deck

In Deck, open Settings, Apps, and add `out\Viewer` or `out\Viewer.zip`. Deck's settings for it hold units, decimals, quality, up axis, edges and material density.

To open files from Explorer, use the app's **Offer CAD Viewer for CAD files in Explorer** action once.

## Quality

The **Fast (slower PCs)** quality draws coarser meshes without smoothing, which suits older PCs and big assemblies. Area and volume of big models are worked out only when asked.
