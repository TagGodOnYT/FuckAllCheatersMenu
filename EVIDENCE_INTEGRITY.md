# Evidence and room-history integrity checks (v0.8.13)

The room code is captured in each queued observation, rather than resolved when it is eventually logged. This avoids misattributing an event to a different room after the user switches lobbies. A callback coming from a network hook reads a cached room string, without dereferencing a Photon/Unity object on that hook.

Legacy `FACM-Evidence.tsv` files have five columns and the new format has six: `UTC, Kind, UserID, Player, Reason, RoomCode`. Existing files are migrated in the background writer before appending the new records. JSONL evidence already includes `roomCode`.

On leaving a room, the current snapshot count is persisted. Historical player counts remain **last observed**, not live. The only live population known is the currently joined room.
