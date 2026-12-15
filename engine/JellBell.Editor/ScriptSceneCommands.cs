using System.IO;
using System.Text;
using System.Text.Json;

namespace JellBell.Editor;

internal enum ScriptSceneOp { Spawn, Translate, Rotate, Color }
internal sealed record ScriptSceneCommand(ScriptSceneOp Op, string Name, string? Shape = null, string? Color = null,
    double X = 0, double Y = 0, double Z = 0, double Scale = 1, double Degrees = 0);

internal static class ScriptSceneCommands
{
    internal const int Limit = 128;
    private const int MaxBytes = 64 * 1024;
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal) { "op", "name" };
    private static readonly HashSet<string> Spawn = new(Common, StringComparer.Ordinal) { "shape","color","x","y","z","scale" };
    private static readonly HashSet<string> Translate = new(Common, StringComparer.Ordinal) { "x","y","z" };
    private static readonly HashSet<string> Rotate = new(Common, StringComparer.Ordinal) { "degrees" };
    private static readonly HashSet<string> Color = new(Common, StringComparer.Ordinal) { "color" };

    internal static IReadOnlyList<ScriptSceneCommand> Parse(string json)
    {
        if (json.Length == 0 || Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidDataException("Script result must be a JSON document under 64 KiB.");
        using var data = JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth = 5, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
        var root = data.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1 ||
            !root.TryGetProperty("commands",out var commands) || commands.ValueKind != JsonValueKind.Array ||
            commands.GetArrayLength() is <1 or >Limit)
            throw new InvalidDataException("Script result must contain exactly one commands array with 1 to 128 commands.");
        var result = new List<ScriptSceneCommand>(commands.GetArrayLength());
        foreach (var row in commands.EnumerateArray()) result.Add(ParseCommand(row));
        return result.AsReadOnly();
    }

    private static ScriptSceneCommand ParseCommand(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Each script command must be a JSON object.");
        string op = Text(row,"op",12);
        var fields = op switch
        {
            "spawn" => Spawn, "translate" => Translate, "rotate" => Rotate, "color" => Color,
            _ => throw new InvalidDataException("Unknown script command. Use spawn, translate, rotate, or color.")
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in row.EnumerateObject())
            if (!fields.Contains(property.Name) || !seen.Add(property.Name))
                throw new InvalidDataException("A script command contains duplicate or unexpected fields.");
        if (seen.Count != fields.Count)
            throw new InvalidDataException($"The {op} script command is missing one or more fields.");
        string name = Text(row,"name",100);
        switch (op)
        {
            case "spawn":
                string shape = Text(row,"shape",7);
                if (shape is not ("Cube" or "Plane" or "Pyramid"))
                    throw new InvalidDataException("Spawn shape must be Cube, Plane, or Pyramid.");
                return new(ScriptSceneOp.Spawn,name,shape,Paint(row),Coordinate(row,"x"),Coordinate(row,"y"),
                    Coordinate(row,"z"),Number(row,"scale",0.01,512));
            case "translate": return new(ScriptSceneOp.Translate,name,X:Coordinate(row,"x"),Y:Coordinate(row,"y"),Z:Coordinate(row,"z"));
            case "rotate": return new(ScriptSceneOp.Rotate,name,Degrees:Number(row,"degrees",-3600,3600));
            case "color": return new(ScriptSceneOp.Color,name,Color:Paint(row));
            default: throw new InvalidDataException("Unknown script command.");
        }
    }

    private static double Coordinate(JsonElement value,string key) => Number(value,key,-100000,100000);

    private static double Number(JsonElement row,string key,double min,double max)
    {
        if (!row.TryGetProperty(key,out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var n)
            || !double.IsFinite(n) || n < min || n > max)
            throw new InvalidDataException($"Script command field {key} requires a finite number in its supported range.");
        return n;
    }

    private static string Text(JsonElement row,string key,int maximum)
    {
        if (!row.TryGetProperty(key,out var v) || v.ValueKind != JsonValueKind.String || v.GetString() is not { } text ||
            text.Length == 0 || text.Length > maximum || text != text.Trim() || text.Any(char.IsControl))
            throw new InvalidDataException($"Script command field {key} must be nonempty text of at most {maximum} characters.");
        return text;
    }

    private static string Paint(JsonElement value)
    {
        string color=Text(value,"color",7);
        if (color.Length != 7 || color[0]!='#' || !color.Skip(1).All(Uri.IsHexDigit))
            throw new InvalidDataException("Script color must be a six-digit hex color (#RRGGBB).");
        return color;
    }
}
