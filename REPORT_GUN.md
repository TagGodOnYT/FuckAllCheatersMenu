# Report Gun (v0.8.9)

The opt-in `Player Tools > Report Gun (Draft)` selects a **visible remote rig** using the same explicit opposite-hand trigger and limited-range ray test as Profile Gun. Only one targeting mode is active at once.

Selecting someone opens a prefilled `MANUAL_SELECTION` case in the wrist review page. You can type a note using the VR keyboard, then confirm or dismiss in a **separate YES/NO step**. The resulting record is a local manual assessment in `FACM-Reports.jsonl` and includes their observed ID and room code. **This does not automatically send a Gorilla Tag report** or alter the game's native reporting UI. Use the game's official report interface separately when appropriate. No silent, repeated, or bulk reporting is performed.
