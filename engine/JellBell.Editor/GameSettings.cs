using System.IO;
using System.Text.Json;

namespace JellBell.Editor;

public sealed record GameSettings(string Title = "JellBell Game", int Width = 1050, int Height = 710, double PlayerSpeed = 3.2)
{
    public const string FileName = "game.jellbell.json";
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    public GameSettings Validate()
    {
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 80 || Title.Any(char.IsControl) ||
            Width is < 640 or > 3840 || Height is < 400 or > 2160 ||
            !double.IsFinite(PlayerSpeed) || PlayerSpeed is < 0.5 or > 12)
            throw new InvalidDataException("Use a title of 1–80 characters, 640–3840 × 400–2160, and speed from 0.5 to 12.");
        return this with { Title = Title.Trim() };
    }

    public static GameSettings Load(string? project)
    {
        if (string.IsNullOrWhiteSpace(project)) return new();
        var path = Path.Combine(project, FileName);
        if (!File.Exists(path)) return new();
        var info = new FileInfo(path);
        if (info.Length > 32_768 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Game settings must be an ordinary file of at most 32 KB.");
        try { return (JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(path), Json) ??
                      throw new InvalidDataException("Game settings are empty.")).Validate(); }
        catch (JsonException e) { throw new InvalidDataException("Game settings are not valid JellBell JSON.", e); }
    }

    public void Save(string project)
    {
        var settings = Validate();
        Directory.CreateDirectory(project);
        var path = Path.Combine(project, FileName);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Game settings cannot point to another file.");
        var staging = Path.Combine(project, "." + Guid.NewGuid().ToString("N") + ".game-settings.tmp");
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, Json); stream.Flush(flushToDisk:true);
            }
            File.Move(staging, path, overwrite:true);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}
