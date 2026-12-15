using System.Text.RegularExpressions;

namespace JellBell.HubCore;

public sealed record EditorInstall(string Version, string Executable);
public sealed record EditorChoice(string? Version, string Executable, string Source, bool Available)
{
    public string Label => (Version is null ? "Unversioned" : "v" + Version)
        + " · " + Source + (Available ? "" : " · missing");
}

public static partial class EditorVersions
{
    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    public static bool IsVersion(string? version) => version is not null && VersionPattern().IsMatch(version);

    public static string ParseVersion(string text)
    {
        var value = text.Trim();
        if (value.StartsWith('v')) value = value[1..];
        return IsVersion(value) ? value : throw new ArgumentException("Enter a version in major.minor.patch form (for example 0.1.0).");
    }

    private static string ValidatePath(string executable)
    {
        if (!Path.IsPathFullyQualified(executable) || !string.Equals(Path.GetFileName(executable), Projects.EditorName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose the installed JellBell.Editor.exe by its full path.");
        string full = Path.GetFullPath(executable);
        Paths.RequireRegularFile(full);
        return full;
    }

    private static bool Available(string executable)
    {
        try { ValidatePath(executable); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public static List<EditorInstall> Normalize(IEnumerable<EditorInstall>? input) =>
        (input ?? []).Where(x => x is not null && IsVersion(x.Version) && !string.IsNullOrWhiteSpace(x.Executable))
            .DistinctBy(x => x.Version, StringComparer.Ordinal).Take(100).ToList();

    public static HubState Register(HubState state, string version, string executable)
    {
        version = ParseVersion(version);
        executable = ValidatePath(executable);
        var installed = Normalize(state.Editors);
        installed.RemoveAll(x => x.Version == version);
        if (installed.Count >= 100) throw new InvalidOperationException("Remove a registration before adding another version.");
        if (installed.Any(x => string.Equals(x.Executable, executable, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("That editor path is already registered for a different version.");
        installed.Add(new(version, executable));
        return state with { Editors = installed };
    }

    public static HubState Unregister(HubState state, string version)
    {
        var installed = Normalize(state.Editors);
        installed.RemoveAll(x => x.Version == version);
        return state with { Editors = installed, DefaultEditorVersion = state.DefaultEditorVersion == version ? null : state.DefaultEditorVersion };
    }

    public static IReadOnlyList<EditorChoice> Discover(HubState state, string bundleRoot, string bundledVersion)
    {
        if (!IsVersion(bundledVersion)) throw new ArgumentException("Invalid bundled editor version.");
        var nested = Path.Combine(bundleRoot, "editor", Projects.EditorName);
        var adjacent = Path.Combine(bundleRoot, Projects.EditorName);
        // The published ZIP places its matching version under editor/. The adjacent
        // unversioned layout stays usable without pretending its version is known.
        var options = new List<EditorChoice> { new(bundledVersion, nested, "Bundled", Available(nested)) };
        options.AddRange(Normalize(state.Editors).OrderByDescending(x => Version.Parse(x.Version))
            .Select(x => new EditorChoice(x.Version, x.Executable, "Registered", Available(x.Executable))));
        if (!string.IsNullOrWhiteSpace(state.EditorPath))
            options.Add(new(null, state.EditorPath, "Previous setting", Available(state.EditorPath)));
        if (File.Exists(adjacent) && !string.Equals(adjacent, state.EditorPath, StringComparison.OrdinalIgnoreCase))
            options.Add(new(null, adjacent, "Beside the Hub", Available(adjacent)));
        return options;
    }

    public static EditorChoice Resolve(LocalProject project, HubState state, string bundleRoot, string bundledVersion)
    {
        var template=ProjectTemplates.Find(project.Info.TemplateId);
        var options = Discover(state, bundleRoot, bundledVersion)
            .Where(choice=>template is null || ProjectTemplates.IsCompatible(template,choice.Version)).ToArray();
        if (project.Info.EditorVersion is { } pin)
        {
            if (template is not null && !ProjectTemplates.IsCompatible(template,pin))
                throw new FileNotFoundException($"{template.Name} requires editor v{template.MinimumEditorVersion} or newer. Change the project pin.");
            return FindVersion(pin) ?? throw new FileNotFoundException($"This project requires editor v{pin}. Register that version or change its pin on the Projects tab.");
        }
        if (state.DefaultEditorVersion is { } saved)
            return FindVersion(saved) ?? throw new FileNotFoundException($"Default editor v{saved} is unavailable. Change the default on the Editor versions tab.");
        return options.FirstOrDefault(x => x.Available && x.Source == "Previous setting")
            ?? options.FirstOrDefault(x => x.Available && x.Source == "Bundled")
            ?? options.FirstOrDefault(x => x.Available && x.Source == "Beside the Hub")
            ?? options.FirstOrDefault(x => x.Available)
            ?? throw new FileNotFoundException(template is null
                ? "No editor is available. Register an installed editor on the Editor versions tab."
                : $"{template.Name} requires editor v{template.MinimumEditorVersion} or newer. Install a compatible version on the Editor versions tab.");

        EditorChoice? FindVersion(string version) => options.FirstOrDefault(x => x.Available && x.Version == version);
    }
}
