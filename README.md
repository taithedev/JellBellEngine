# JellBell Engine

JellBell is a native Windows game-building toolkit. The first playable release includes a project Hub, a 3D editor with a top-down view, a controllable collect-the-beacons demo, and local Windows export.

## Start here

1. Install the **x64 .NET 10 Desktop Runtime** from [Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).
2. Extract the Windows ZIP from [Releases](https://github.com/taithedev/JellBellEngine/releases).
3. Open `JellBell.Hub.exe` to create/open a project and manage assets, or start `JellBell.Editor.exe` directly to open the demo.
4. In the editor, choose **Run Game**, move with WASD or the arrow keys, and collect the three beacons. Press R to restart or Esc to exit. Add cubes, pyramids and planes, change transforms and colors in the Inspector, and give objects Player, Solid, or Goal roles.
5. Use **Export Game** for a portable local game folder. The game launches with `Play.cmd` and uses the same desktop runtime.

Projects store their editable scene in `scene.jellbell.json`. The Hub validates downloaded archive size and SHA-256 and imports only vetted asset files. No third-party package code is executed. The asset store and collaboration website live on the [Website branch](https://github.com/taithedev/JellBellEngine/tree/Website). Team Workspace supports shared scene saves, access roles and revision history, not live co-editing.

## Build

On Windows with the .NET 10 SDK:

```powershell
dotnet run --project engine/JellBell.Editor.Tests
dotnet run --project hub-tests
dotnet build engine/JellBell.Editor -c Release
dotnet build hub -c Release
```

This is the first playable slice, not a drop-in replacement for Unity or an importer for Unity projects.
