# JellBellEngine Hub

Native Windows Forms launcher. The Hub creates/opens `project.jellbell.json` projects, pins recent paths locally, and starts `JellBell.Editor.exe --project "<absolute project directory>"`. Put the editor next to the Hub or choose it in Settings. Team Workspace opens the configured storefront's `/workspace.html` in a browser; the Hub does not collect an account password or copy a website session token.

```sh
dotnet run --project hub-tests/JellBell.Hub.Tests.csproj
dotnet build hub/JellBell.Hub.csproj -c Release
dotnet publish hub/JellBell.Hub.csproj -c Release -r win-x64 --self-contained true
```

Settings persist in `%LOCALAPPDATA%/JellBellEngine/hub.json`; removing a project from Recents does not delete it. The store is optional. Use its exact HTTPS origin and, for off-origin signed object redirects, the exact HTTPS storage hostname. Loopback HTTP is allowed for local testing. Downloads must match the catalog size and SHA-256 before any payload reaches an active project package folder.

Packages are **data only**. The Hub never executes scripts or binary programs. Verified packages are installed atomically as `Packages/<id>/<version>/` with no overwrite. Offline ZIP imports require an independently supplied expected SHA-256; a matching hash does not vouch for an untrusted publisher. Test coverage exercises the core and a fixture store transport; release approval should also include a real Windows UI smoke and a deployed store download.

### Editor versions

Use **Editor versions → Register editor** to add an official/trusted version you have already extracted. Pick that release's `JellBell.Editor.exe` and enter its release number. The app does not download or auto-run installers, and a manual version label is not a publisher verification. Existing preferences for a custom editor are still recognized as unversioned.

Select a version and choose **Set default** for new or unpinned projects. On **Projects**, select a project and use **Editor version…** to pin its version number or return it to the Hub default. The pin travels with `project.jellbell.json` and never contains an executable path. If a pinned version is missing, the Hub stops instead of launching a different version. Removing a registration removes it only from the list, not from disk.

The published ZIP's `editor/JellBell.Editor.exe` is the bundle's version. When building a different release, publish the Hub with `-p:BundledEditorVersion=x.y.z` to keep that label aligned with the included executable.

Use **Editor versions → Get editors…** to install an official stable Windows x64 editor directly from JellBellEngine's public GitHub releases. The Hub uses GitHub's SHA-256 asset digest or the selected release's SHA256SUMS.txt, installs only the editor files side by side under your local app data, and does not launch anything automatically. An existing directory is reused only when its files exactly match the verified release; a conflicting directory is left unchanged.
