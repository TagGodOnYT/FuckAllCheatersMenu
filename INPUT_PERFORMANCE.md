# FACM v0.8.5: periodic SteamVR reflection hitch fix

The optional native SteamVR joystick-click fallback previously ran a
Harmony AccessTools.TypeByName scan on the game thread every 2 seconds
whenever the SteamVR action was unavailable, even on Oculus PC.

Native SteamVR input is now OFF by default and only probed when explicitly
enabled through Settings > Native SteamVR Input or config
`[Input] EnableNativeSteamVRInput = true`.
Standard Unity XR, Input System, Gorilla Tag poller, hold Y/B, grip+trigger,
and F8 inputs remain unchanged.

When enabled, native SteamVR type resolution only checks explicit type
names in the relevant assemblies; it will not enumerate all assembly types.
An unavailable action is retried at most twice with 30 seconds between
attempts, instead of every 2 seconds forever.

This matches the exact two-second symptom but remains a hypothesis until
the updated build is compiled and tested in game. No anti-crash guards,
logging data, or backend-report paths have been altered.
