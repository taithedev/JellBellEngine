# JellBell starter scripts
Copy `StarterScriptsCatalog.cs` into the native editor project. Initialize the editor picker from `StarterScriptsCatalog.For(language)` or `All`. Save `Source` into the current project's local Scripts folder under `FileName`; keep the existing file-overwrite and explicit review/launch safeguards.

- Lua examples target unique names from the demo scene. Edit them for your scene. Start/Update are JellBell hooks, not Unity MonoBehaviour methods. The straight-line mover is one-way (no persistent state or position query); stop the preview to reset.
- C# examples print one reviewed scene patch. Spawned rows/barriers/markers are ordinary geometry; set Solid or Goal in the inspector where needed. The one-time patch does not run every frame. Review C# before compiling it: it runs as your Windows user, not in the Lua restrictions.
- The smoke project links the checked-out editor's actual Lua and C# runners. Run `dotnet run --project tests -- /absolute/path/to/dotnet` with .NET 10. It verifies output using the actual patch parser and scene applier.
