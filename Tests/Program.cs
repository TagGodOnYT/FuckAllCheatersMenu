using System;
using System.Collections.Generic;
using FuckAllCheatersMenu;
using FuckAllCheatersMenu.Modules;

internal static class Program
{
    private static int _failed;

    private static void Check(string name, bool expected, bool actual)
    {
        if (actual == expected)
        {
            Console.WriteLine("PASS " + name);
        }
        else
        {
            Console.Error.WriteLine("FAIL " + name);
            _failed++;
        }
    }

    private static int Main()
    {
        const double now = 1000.0;
        const float step = 1f / 30f;
        const int interval = 15;

        Check("fresh snapshot", true, ArcadeSnapshotBudget.Allows(now, now, 100, step, interval));
        Check("normal settled anchor", true, ArcadeSnapshotBudget.Allows(now, now - 2, 100, step, interval));
        Check("delayed but ordinary synchronization", true, ArcadeSnapshotBudget.Allows(now, now - 8, 100, step, interval));
        Check("small clock lead", true, ArcadeSnapshotBudget.Allows(now, now + 0.05, 100, step, interval));
        Check("initial frame with clock lead", true, ArcadeSnapshotBudget.Allows(now, now + 0.05, 0, step, interval));
        Check("out-of-window snapshot", false, ArcadeSnapshotBudget.Allows(now, now - 11, 100, step, interval));
        Check("out-of-window future snapshot", false, ArcadeSnapshotBudget.Allows(now, now + 11, 100, step, interval));
        Check("non-finite snapshot time", false, ArcadeSnapshotBudget.Allows(now, double.NaN, 100, step, interval));
        Check("non-finite clock", false, ArcadeSnapshotBudget.Allows(double.PositiveInfinity, now, 100, step, interval));
        Check("negative frame", false, ArcadeSnapshotBudget.Allows(now, now, -1, step, interval));
        Check("overflow of frame progression", false, ArcadeSnapshotBudget.Allows(now, now, int.MaxValue, step, interval));
        Check("invalid frame duration", false, ArcadeSnapshotBudget.Allows(now, now, 100, 0f, interval));
        Check("invalid anchor interval", false, ArcadeSnapshotBudget.Allows(now, now, 100, step, 0));
        Check("bounded frame workload even with shorter steps", false, ArcadeSnapshotBudget.Allows(now, now - 2, 100, 0.001f, interval));

        // Isolated proximity graph tests. These do not require Unity or
        // the live game's network/round logic.
        var positions = new Dictionary<string, float>
        {
            { "A", 0f },
            { "B", 4f },
            { "C", 9f },
            { "D", 30f },
            { "E", 32f },
            { "F", 50f },
            { "G", 52f }
        };
        bool Near(string a, string b) =>
            Math.Abs(positions[a] - positions[b]) <= 6f;

        Check("cluster near infected is normal", true,
            MassTagProximityPolicy.FindUnexplained(
                new[] { "A" }, new[] { "B", "C" }, Near).Count == 0);
        Check("far cluster is unexplained", true,
            MassTagProximityPolicy.FindUnexplained(
                new[] { "A" }, new[] { "D", "E" }, Near)
                .SetEquals(new[] { "D", "E" }));
        Check("mixed contact does not accuse nearby player", true,
            MassTagProximityPolicy.FindUnexplained(
                new[] { "A" }, new[] { "B", "D" }, Near)
                .SetEquals(new[] { "D" }));
        Check("two separate legitimate infection groups", true,
            MassTagProximityPolicy.FindUnexplained(
                new[] { "A", "F" }, new[] { "B", "G" }, Near).Count == 0);
        Check("partly reachable group leaves only distant cases", true,
            MassTagProximityPolicy.FindUnexplained(
                new[] { "A" }, new[] { "B", "D", "E" }, Near)
                .SetEquals(new[] { "D", "E" }));

        return _failed == 0 ? 0 : 1;
    }
}
