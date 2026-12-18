# Swept Path 2D to 3D

Revit add-in (Revit 2024, 2025, 2026 and 2027) that turns a vehicle swept path drawn in a linked DWG into
3D shapes. The shapes sit on the floors and ramps under the path and follow their slope, so a path can run
up a ramp from one basement level to the next.

**Download:** [latest release](https://github.com/noddlesskcho/SweptPath-2D-to-3D/releases/latest)
(setup .exe, or a zip with `Install.cmd`).

## How it works

1. Click **Pnyx Tools › Vehicle › Swept Path 2D to 3D**, then click the swept path lines in the DWG one by
   one. Each picked line turns **orange** (outline: a closed line) or **blue** (centreline: an open line).
   Click a picked line again to remove it. Press **Esc** when done.
2. Check the level the path starts on (read from the DWG link), and enter the vehicle height. Centrelines
   also need the vehicle width.
3. The add-in finds the floors and ramps under the path, in this model and in loaded Revit links, and
   builds one Generic Model per path, rising by the vehicle height measured straight up from the floor.

- Outlines and centrelines are told apart automatically: closed lines are outlines, open lines are
  centrelines. Loose lines, arcs and polylines are joined end to end.
- Picking the same line again later replaces its old shape.
- Where no floor is found under part of the path (an opening or a slab edge), that part gets the height of
  the part next to it. The report lists those points.
- The shapes use the material *Pnyx Swept Path*; Comments record the DWG, layer, size and level. They export
  to IFC with Revit's standard IFC export.
- Each run is one undo step. A report of the last run is written to
  `%APPDATA%\Pnyx\SweptPath2Dto3D\last-run.txt`.

## Build

Needs the .NET 10 SDK. Revit is not needed to build: the Revit API comes from the
[Nice3point.Revit.Api](https://github.com/Nice3point/RevitApi) reference packages.

```powershell
dotnet test tests/SweptPath.Tests
powershell -ExecutionPolicy Bypass -File install.ps1                  # build and install for this user
powershell -ExecutionPolicy Bypass -File packaging\build-package.ps1  # zip and setup .exe in artifacts\
```

The setup .exe needs [Inno Setup 6](https://jrsoftware.org/isinfo.php). Pushing a tag such as `v1.0.3`
builds and publishes a release with GitHub Actions.

| Revit | Target framework |
|-------|------------------|
| 2024 | .NET Framework 4.8 |
| 2025, 2026 | .NET 8 |
| 2027 | .NET 10 |

`src/SweptPath/Core` holds the Revit-free geometry (joining lines, meshing, following the floor heights) and
is covered by the tests in `tests/SweptPath.Tests`.

## Support

pynxsg@gmail.com
