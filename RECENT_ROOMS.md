# Recent Rooms, phase 1 (v0.8.11)

FACM remembers up to 20 rooms the local player **actually joined**, persisted in the BepInEx config under `[RecentRooms] Visited`. HOME > Recent Rooms shows the codes in newest-first order, with **live** count only for the room you are *currently* in and **last observed** count otherwise. It never enumerates private rooms or fabricates occupancy.

Select a room to inspect its code, population freshness and last-visited UTC timestamp. A Delete History Entry action removes that code from your personal history only. Rooms > Arm Clear History > Confirm Clear History removes the entire list.

Room quick-join is a separate checkpoint. There is no remote room-existence query in this phase. For private rooms, not being on a public room list is not evidence that a room no longer exists.
