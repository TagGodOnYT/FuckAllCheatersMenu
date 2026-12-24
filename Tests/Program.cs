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

    private static void CheckText(string name, string expected, string actual)
    {
        if (actual == expected)
        {
            Console.WriteLine("PASS " + name);
        }
        else
        {
            Console.Error.WriteLine("FAIL " + name + ": expected '" + expected +
                "', got '" + actual + "'");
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

        // Cosmetic-based staff awareness is advisory and identity-free.
        Check("stick cosmetic recognized", true,
            (StaffCosmeticClassifier.Classify("LBAAK.") & StaffCosmeticClassifier.Stick) != 0);
        Check("admin badge recognized", true,
            (StaffCosmeticClassifier.Classify("LBAAD.") & StaffCosmeticClassifier.AdminBadge) != 0);
        Check("guide/Twig indicator recognized", true,
            (StaffCosmeticClassifier.Classify("LMAPY.") & StaffCosmeticClassifier.ForestGuide) != 0);
        Check("combined cosmetic string", true,
            StaffCosmeticClassifier.Classify("LBAAK.LBAAD.LMAPY.") == 7);
        Check("cosmetics set supported", true,
            StaffCosmeticClassifier.Classify(new[] { "LBAAK", "LMAPY", "LBAAD" }) == 7);
        Check("AA badge alone does not qualify", true,
            StaffCosmeticClassifier.Classify(new[] { "AA BADGE", "LBADE" }) == 0);
        Check("cosmetic code prefix collision ignored", true,
            StaffCosmeticClassifier.Classify("LBAAKX.") == 0);

        StreamerPrivacy.Enabled = false;
        CheckText("IDs masked even with streamer mode OFF", "ID: 1C******E4",
            StreamerPrivacy.SafeText("ID: 1C3464ADE74B69E4"));
        CheckText("unlabeled IDs masked while streamer mode OFF",
            "Selected JIM | 1C******E4",
            StreamerPrivacy.SafeText("Selected JIM | 1C3464ADE74B69E4"));
        CheckText("ID helper always shortens full ID", "1C******E4",
            StreamerPrivacy.UserId("1C3464ADE74B69E4"));
        CheckText("short ID is fully hidden", "[HIDDEN]",
            StreamerPrivacy.UserId("A6"));
        CheckText("masked identifier is stable for repeated rendering", "1C******E4",
            StreamerPrivacy.SafeText("ID: " +
                StreamerPrivacy.UserId("1C3464ADE74B69E4")).Substring(4));
        CheckText("future folder/clip prefix cannot contain a full ID", "1C______E4",
            StreamerPrivacy.UserId("1C3464ADE74B69E4").Replace('*', '_'));
        CheckText("room remains visible when streamer mode OFF", "Room: HWY5",
            StreamerPrivacy.SafeText("Room: HWY5"));
        StreamerPrivacy.Enabled = true;
        CheckText("mask 16-digit PlayFab ID", "ID: 1C******E4",
            StreamerPrivacy.SafeText("ID: 1C3464ADE74B69E4"));
        CheckText("mask ID in status without label", "Selected JIM | 1C******E4",
            StreamerPrivacy.SafeText("Selected JIM | 1C3464ADE74B69E4"));
        CheckText("mask labeled nonhex ID", "UserId: ab******mo",
            StreamerPrivacy.SafeText("UserId: abC_123-demo"));
        CheckText("mask room in inspector", "Room: [PRIVATE]   Actor: 3",
            StreamerPrivacy.SafeText("Room: HWY5   Actor: 3"));
        CheckText("mask room in notification", "4 infections | Room [PRIVATE]",
            StreamerPrivacy.SafeText("4 infections | Room HWY5"));
        CheckText("mask player ID in note", "NOTE: player 1C******E4 teleported",
            StreamerPrivacy.SafeText("NOTE: player 1C3464ADE74B69E4 teleported"));
        CheckText("mask ID in clip completion filename",
            "OBS CLIP SAVED: 1C******E4_20261223.mp4",
            StreamerPrivacy.SafeText("OBS CLIP SAVED: 1C3464ADE74B69E4_20261223.mp4"));
        string alreadyRedacted = StreamerPrivacy.SafeText(
            "ID: 1C3464ADE74B69E4 | Room: HWY5");
        CheckText("redaction is idempotent", alreadyRedacted,
            StreamerPrivacy.SafeText(alreadyRedacted));
        CheckText("ID helper returns a stable masked suffix", "1C******E4",
            StreamerPrivacy.UserId("1C3464ADE74B69E4"));
        StreamerPrivacy.Enabled = false;
        CheckText("turning streamer OFF never reveals full IDs", "ID: 1C******E4",
            StreamerPrivacy.SafeText("ID: 1C3464ADE74B69E4"));

        return _failed == 0 ? 0 : 1;
    }
}
