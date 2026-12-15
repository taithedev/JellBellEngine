# JellBell Engine

JellBell is a native Windows game-building toolkit. The first playable release includes a project Hub, a 3D editor with a top-down view, a controllable collect-the-beacons demo, and local Windows export.

## Start here

1. Install the **x64 .NET 10 Desktop Runtime** from [Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).
2. Extract the Windows ZIP from [Releases](https://github.com/taithedev/JellBellEngine/releases).
3. Open `JellBell.Hub.exe` to create/open a project and manage assets, or start `JellBell.Editor.exe` directly to open the demo.
4. In the editor, choose **Run Game**, move with WASD or the arrow keys, and collect the three beacons. Press R to restart or Esc to exit. Add cubes, pyramids and planes, change transforms and colors in the Inspector, and give objects Player, Solid, or Goal roles.
5. Use **Export Game** for a portable local game folder. The game launches with `Play.cmd` and uses the same desktop runtime.

## Editor versions

The Hub ships with the matching editor. To keep **0.1.0** alongside **0.2.0**, extract each release into a separate folder and use **Editor versions** to register the older release's executable from its editor folder. In 0.3, the **Get editors** button installs official releases directly, without replacing your Hub or automatically launching the editor. Choose the default editor or pin a project to one version. A missing pin is reported instead of silently switching versions.

The editor supports Undo/Redo, Duplicate, and **File → Import Scene** (Ctrl+I). In **2D Top**, drag an object to move it. Hold Shift to snap or press Esc to cancel. After saving a project, use **File → Game Settings** to set the title, window size, and movement speed for your game. Import the **Starter Arenas** package from the Hub to get three game templates; importing a scene is undoable and is only saved when you choose Save.

Projects store their editable scene in `scene.jellbell.json`. The Hub validates downloaded archive size and SHA-256 and imports only vetted asset files. No third-party package code is executed. The asset store and collaboration website live on the [Website branch](https://github.com/taithedev/JellBellEngine/tree/Website). Team Workspace supports shared scene saves, access roles and revision history, not live co-editing.

## Engine and scripting

Player movement, wall collision, arena bounds, and goal detection run in the C++17 library under engine/native. The native Windows editor and Hub are C#. For a Lua preview, use Game → Create Lua Example, edit it in Game → Edit Local Lua, then use Game → Run With Local Lua. Only explicitly selected, reviewed scripts in the project's Scripts directory can run. The Lua environment exposes a few scene commands, not the filesystem or operating system, and doesn't carry script state from one callback to the next. Normal Play and game exports don't include or run scripts.

## Script and example tools

- **C#:** use Game → New C# Scene Script, then Game → Review and Apply C# (one undoable edit) or Review C# and Preview Game. The editor requires the .NET 10 SDK to compile C# scripts. Only run trusted code that you wrote or reviewed: native C# runs as your Windows user. Regular Play and game export never run C# source.
- **Lua:** in the Project pane's Scripts folder, create or edit a script and use Review & Run. Saving a Lua file does not execute it. Reviewed Lua is limited to the current play session.
- **Examples:** File → Browse Examples opens the embedded library. Use [examples/](examples/) to browse all 1,000 complete projects (25 layout families) as source.

## Components and starter scripts

Select an object in the Hierarchy and open **Inspector → Add Component**. Spin rotates, Bob oscillates vertically, Patrol moves along a path, and Pick Up makes the object a collectible. Configure each component on the object and use ordinary Play or Export Game to try it. Components are saved in the scene. Earlier scene files need no migration, but older editors do not run new components.

Open **Game → Starter Scripts** for six Lua and four C# templates. Creating a script writes a new project-local file in Scripts and opens it for editing; existing files are not overwritten and scripts do not run automatically.

## Create projects from templates

Choose Hub → **New Project**, then select an installed editor, a compatible template, a name, and a parent folder. JellBell prepares the project folders, scene, settings, and editor pin; you do not have to create those yourself. The editor also supports **Project → New Folder** and **File → Save Scene Copy**. See [project workflow research and differences from Unity](docs/project-workflow.md).

## Build

On Windows with the .NET 10 SDK, Visual Studio C++ build tools, and CMake:

```powershell
cmake -S engine/native -B native-build -A x64
cmake --build native-build --config Release
ctest --test-dir native-build -C Release --output-on-failure
python tools/build-example-browser-archive.py examples engine/JellBell.Editor/ExampleCatalog.zip
dotnet build engine/JellBell.Editor.Tests -c Release
Copy-Item native-build/Release/jellbell_physics.dll engine/JellBell.Editor.Tests/bin/Release/net10.0/
dotnet run --project engine/JellBell.Editor.Tests -c Release --no-build
dotnet run --project hub-tests
dotnet build engine/JellBell.Editor -c Release
dotnet build hub -c Release
Copy-Item native-build/Release/jellbell_physics.dll engine/JellBell.Editor/bin/Release/net10.0-windows/
Copy-Item docs/licenses/MoonSharp.txt engine/JellBell.Editor/bin/Release/net10.0-windows/MoonSharp-NOTICE.txt
```

This is the first playable slice, not a drop-in replacement for Unity or an importer for Unity projects.
