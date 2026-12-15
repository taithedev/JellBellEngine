namespace JellBell.Editor;

internal enum StarterScriptLanguage { Lua, CSharp }

internal sealed record StarterScriptTemplate(
    string Id, StarterScriptLanguage Language, string Name, string FileName, string Description, string Source);

internal static class StarterScriptsCatalog
{
    internal static IReadOnlyList<StarterScriptTemplate> All { get; } = Array.AsReadOnly(new StarterScriptTemplate[]
    {
        new("lua-tint-on-start",StarterScriptLanguage.Lua,"Tint on Start","TintOnStart.lua",
            "Change one existing object's color when the preview begins.", """
            -- Uses the demo scene's Jell Cube. Change this to a unique object name.
            -- Colors are red, green and blue, each from 0 to 1.
            function start()
              local target = scene_find("Jell Cube")
              if target then
                scene_color(target, 0.28, 0.70, 1.0)
              end
            end
            """),
        new("lua-spin-on-update",StarterScriptLanguage.Lua,"Spin with Update","SpinWithUpdate.lua",
            "Rotate an existing object on the Y axis at a steady rate.", """
            -- Change Mint Beacon to your target; set the rate in degrees per second.
            -- Use a target whose built-in Spin property is off if you want only this motion.
            function update(dt)
              local target = scene_find("Mint Beacon")
              if target then
                scene_rotate(target, 0, 60 * dt, 0)
              end
            end
            """),
        new("lua-nudge-on-start",StarterScriptLanguage.Lua,"Nudge on Start","NudgeOnStart.lua",
            "Offset a placed object once at the start of a preview.", """
            -- X and Z are horizontal; Y is height. Values are relative offsets.
            -- Start with an existing uniquely named target, then adjust 1.5 and -0.5.
            function start()
              local target = scene_find("Stone Barrier")
              if target then
                scene_translate(target, 1.5, 0, -0.5)
              end
            end
            """),
        new("lua-straight-mover",StarterScriptLanguage.Lua,"Straight-Line Mover","StraightLineMover.lua",
            "Move a placed object at a constant rate during preview.", """
            -- Continuous one-way movement, not a patrol. Stop Preview to reset.
            -- Change the name and speed (units per second). Positive X goes right.
            -- Use on a non-player object without other movement effects.
            function update(dt)
              local target = scene_find("Mint Beacon")
              if target then
                local speed = 0.45
                scene_translate(target, speed * dt, 0, 0)
              end
            end
            """),
        new("lua-route-colors",StarterScriptLanguage.Lua,"Color a Route","ColorRoute.lua",
            "Give three already-placed route markers distinct colors.", """
            -- Place or rename these markers in the editor; Lua does not spawn.
            -- Missing names are skipped. Feel free to change the three palettes.
            function start()
              local entrance = scene_find("Mint Beacon")
              local mid = scene_find("Sun Beacon")
              local finish = scene_find("Blue Beacon")
              if entrance then scene_color(entrance, 0.35, 1, 0.68) end
              if mid then scene_color(mid, 1, 0.67, 0.2) end
              if finish then scene_color(finish, 0.66, 0.47, 1) end
            end
            """),
        new("lua-two-object-motion",StarterScriptLanguage.Lua,"Two-Object Motion","TwoObjectMotion.lua",
            "Counter-rotate two objects without storing state between frames.", """
            -- Update uses only dt and fixed rates so it works when globals reset.
            -- Edit these names and signed rates. Only Y rotation is supported.
            function update(dt)
              local left = scene_find("Mint Beacon")
              local right = scene_find("Sun Beacon")
              if left then scene_rotate(left, 0, 45 * dt, 0) end
              if right then scene_rotate(right, 0, -45 * dt, 0) end
            end
            """),
        new("cs-platform-row",StarterScriptLanguage.CSharp,"Platform Row","PlatformRow.cs",
            "Place five evenly spaced platform cubes in one undoable scene patch.", """
            using System;
            using System.Collections.Generic;
            using System.Text.Json;

            // Change prefix before a second run to avoid duplicate names.
            // Geometric platforms only: set Solid on any cube you want to block movement.
            const string prefix = "Stepping Platform";
            const int count = 5;
            const double spacing = 2.2;
            List<object> commands = new();
            for (int i = 0; i < count; i++)
            {
                commands.Add(new { op = "spawn", name = $"{prefix} {i + 1}", shape = "Cube",
                    color = i % 2 == 0 ? "#9976E9" : "#6F62C8",
                    x = i * spacing, y = 0.5, z = 4.0, scale = 1.0 });
            }
            // The engine accepts exactly one JSON document on stdout.
            Console.WriteLine(JsonSerializer.Serialize(new { commands }));
            """),
        new("cs-blocker-lanes",StarterScriptLanguage.CSharp,"Slalom Blocker Layout","SlalomBlockers.cs",
            "Place alternating barrier geometry along a lane, ready to mark Solid.", """
            using System;
            using System.Collections.Generic;
            using System.Text.Json;

            // Run once in a new scene or change the names before rerunning.
            // Select the placed cubes and enable Solid in the inspector for collisions.
            List<object> commands = new();
            for (int i = 0; i < 6; i++)
            {
                double side = i % 2 == 0 ? -1.4 : 1.4;
                commands.Add(new { op = "spawn", name = $"Slalom Barrier {i + 1}", shape = "Cube",
                    color = "#F28A68", x = side, y = 0.55, z = 1.5 + 2.1 * i, scale = 1.1 });
            }
            Console.WriteLine(JsonSerializer.Serialize(new { commands }));
            """),
        new("cs-route-markers",StarterScriptLanguage.CSharp,"Route Markers","RouteMarkers.cs",
            "Place a color-coded entrance, midpoint and finish marker.", """
            using System;
            using System.Text.Json;

            // These are visual markers. Set Goal in the inspector to make one collectable.
            // Change coordinates or names directly. Object names must be unique.
            var commands = new[]
            {
                new { op = "spawn", name = "Route Entrance", shape = "Pyramid",
                    color = "#55E9AA", x = -3.0, y = 0.35, z = 2.0, scale = 0.7 },
                new { op = "spawn", name = "Route Midpoint", shape = "Pyramid",
                    color = "#FFBE60", x = 0.0, y = 0.35, z = 4.0, scale = 0.7 },
                new { op = "spawn", name = "Route Finish", shape = "Pyramid",
                    color = "#A58AFF", x = 3.0, y = 0.35, z = 6.0, scale = 0.7 }
            };
            Console.WriteLine(JsonSerializer.Serialize(new { commands }));
            """),
        new("cs-edit-object",StarterScriptLanguage.CSharp,"Move, Aim and Paint","MoveAimPaint.cs",
            "Move an existing object, set its yaw, and recolor it in one patch.", """
            using System;
            using System.Text.Json;

            // Change this to one exact, unique name in your scene. No match rejects the whole patch.
            const string target = "Stone Barrier";
            object[] commands =
            {
                // Relative movement on X, Y, Z. X/Z are ground axes.
                new { op = "translate", name = target, x = 1.0, y = 0.0, z = -0.5 },
                // C# patch rotation is absolute yaw in degrees, not a delta.
                new { op = "rotate", name = target, degrees = 45.0 },
                new { op = "color", name = target, color = "#78CFFA" }
            };
            Console.WriteLine(JsonSerializer.Serialize(new { commands }));
            """)
    });

    internal static IEnumerable<StarterScriptTemplate> For(StarterScriptLanguage language) =>
        All.Where(template => template.Language == language);
}
