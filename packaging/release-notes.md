For Autodesk Revit 2024, 2025, 2026 and 2027 (Windows, 64-bit).

Turns a vehicle swept path drawn in a linked DWG into 3D shapes that sit on the floors and ramps and follow
their slope.

## Install

Close Revit first. Then use one of the two downloads below:

- **SweptPath2Dto3D-Setup-x.y.z.exe**: run it and click through. Installs for the current Windows user,
  with no administrator rights needed. Remove it later in Windows Settings > Apps.
- **SweptPath2Dto3D-x.y.z.zip**: unzip the whole folder, then double-click `Install.cmd`
  (`Uninstall.cmd` removes it). Use this when your computer blocks unsigned setup programs.

Then start Revit. The button is on the **Pnyx Tools** tab, **Vehicle** panel.

The setup program is not code-signed, so Windows SmartScreen may show "Windows protected your PC".
Click **More info** > **Run anyway**, or use the zip.

To update later, close Revit and run the new installer: it replaces the old version.

## How to use

1. Open a plan view where the swept path DWG is linked.
2. Click **Swept Path 2D to 3D**, then click the swept path lines one by one. Each picked line turns
   orange (outline, a closed line) or blue (centreline, an open line). Click a picked line again to
   remove it. Press **Esc** when done.
3. Check the level, enter the vehicle height (and the width for centrelines), then click **Create**.

For issues, contact **pynxsg@gmail.com**.
