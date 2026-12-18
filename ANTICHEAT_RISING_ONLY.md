# FACM v0.8.18: rising anti-cheat observations only

The game's `MonkeAgent.SendReport` postfix provides **local observed call events**, not a backend count or proof the game accepted a report. FACM now establishes a per-player baseline on the **first** call and **does not queue an incident** for that baseline.

Later calls create a review signal only if the local observed count rose above the previous emitted count and the existing 15-second event throttle has elapsed. A stale/non-rising count is never emitted just because another frame or UI poll happened. The review reason includes the new observed-call total, explicitly labeled as a local count.

Movement anomalies remain independent. Neither rising count nor manual confirmation means cheating was established by the server.

Rollback: `72f344eb7b486903d972ca2f43b4f9960d728d91`.
