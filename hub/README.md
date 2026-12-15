# JellBellEngine Hub

Native Windows Forms launcher. The Hub creates/opens `project.jellbell.json` projects, pins recent paths locally, and starts `JellBell.Editor.exe --project "<absolute project directory>"`. Put the editor next to the Hub or choose it in Settings. Team Workspace opens the configured storefront's `/workspace.html` in a browser; the Hub does not collect an account password or copy a website session token.

```sh
dotnet run --project hub-tests/JellBell.Hub.Tests.csproj
dotnet build hub/JellBell.Hub.csproj -c Release
dotnet publish hub/JellBell.Hub.csproj -c Release -r win-x64 --self-contained true
```

Settings persist in `%LOCALAPPDATA%/JellBellEngine/hub.json`; removing a project from Recents does not delete it. The store is optional. Use its exact HTTPS origin and, for off-origin signed object redirects, the exact HTTPS storage hostname. Loopback HTTP is allowed for local testing. Downloads must match the catalog size and SHA-256 before any payload reaches an active project package folder.

Packages are **data only**. The Hub never executes scripts or binary programs. Verified packages are installed atomically as `Packages/<id>/<version>/` with no overwrite. Offline ZIP imports require an independently supplied expected SHA-256; a matching hash does not vouch for an untrusted publisher. Test coverage exercises the core and a fixture store transport; release approval should also include a real Windows UI smoke and a deployed store download.
