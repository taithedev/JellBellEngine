# Trusted local C# scripts

Install the official [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) separately, then select its local `dotnet.exe` in the editor. The Desktop Runtime runs JellBell itself but cannot compile scripts. Write a single UTF-8 `.cs` file in the active project's `Scripts` folder. For example, copy the included `scatter-platforms.cs` there.

Use the editor's explicit trusted C# command and read the warning before compiling. Compilation uses a fresh disposable console project, no packages or feeds, offline restore, and a separate subprocess. The resulting code is never loaded into the editor, imported from downloads, bundled into game exports, or executed automatically. It runs with your operating-system account's permissions. A separate process, a temp folder and time limits do **not** make C# safe to run from other people. Native interop, network and file access are possible from trusted C# code. Do not run community scripts or paste unreviewed code. The editor does not inspect a file's provenance.

For scene editing, stdout must be exactly one JSON document with a `commands` array containing 1 to 128 items. Do not print debugging text to stdout. Example:

    {"commands":[{"op":"spawn","name":"New Piece","shape":"Cube","color":"#BA9CFF","x":1,"y":0.5,"z":0,"scale":1}]}

Use a previously existing, uniquely named object for `translate` (relative `x`, `y`, `z` offsets), `rotate` (absolute `degrees`), or `color` (a new `#RRGGBB` `color`). Both the response and resulting scene must pass validation before application. The subprocess receives no project files or stdin; develop scripts around explicit authored data and the JSON contract.

Run the standalone regression test with `dotnet run --project engine/scripting/tests -- <absolute-dotnet-host> <absolute-path-to-scatter-platforms.cs>`. It compiles and executes only its temporary original/trusted fixtures.
