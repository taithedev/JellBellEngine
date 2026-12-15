using System.Text.Json;

// Copy this single file to your project's Scripts directory.
// The JellBell editor treats stdout as scene commands, not as code to load.
var commands = Enumerable.Range(1, 5).Select(index => new
{
    op = "spawn",
    name = $"Script Platform {index}",
    shape = "Cube",
    x = -2.8 + index * 0.9,
    y = 0.35,
    z = Math.Cos(index * 0.7) * 2.1,
    scale = 0.6,
    color = index % 2 == 0 ? "#66DBBB" : "#BA9CFF"
});
Console.WriteLine(JsonSerializer.Serialize(new { commands }));
