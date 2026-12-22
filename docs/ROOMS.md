<!-- Canonical recent rooms and quick-join guide. Source: ../Core/RecentRooms.cs -->

# Recent Rooms, phase 1 (v0.8.11)

FACM remembers up to 20 rooms the local player **actually joined**, persisted in the BepInEx config under `[RecentRooms] Visited`. HOME > Recent Rooms shows the codes in newest-first order, with **live** count only for the room you are *currently* in and **last observed** count otherwise. It never enumerates private rooms or fabricates occupancy.

Select a room to inspect its code, population freshness and last-visited UTC timestamp. A Delete History Entry action removes that code from your personal history only. Rooms > Arm Clear History > Confirm Clear History removes the entire list.

Room quick-join is a separate checkpoint. There is no remote room-existence query in this phase. For private rooms, not being on a public room list is not evidence that a room no longer exists.

## v0.8.12: Explicit quick join, no accidental room creation

Choose a saved room and `Quick Join (No Create)`. FACM invokes the game's official room-join controller and narrowly patches its `TryCreateRoom` fallback **only while your explicitly requested recent-room join is active**. This is needed because the normal custom-room join path sets `createIfMissing=true`. If the guard cannot install on the current game build, the quick join is unavailable and won't attempt an unsafe create.

A full room remains in history. The entry is removed only when **each configured region** explicitly returned Photon code `32758` (room not found), no other join failure was observed, and the create fallback was blocked. Timeouts, connection issues, full rooms and private/unlisted rooms are not treated as nonexistent. Counts from past rooms are still labeled last observed, never live. This mode does not enumerate other rooms or repeatedly auto-join.
