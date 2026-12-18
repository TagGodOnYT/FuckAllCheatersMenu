# Profile Gun (v0.8.8)

Enable `Player Tools > Profile Gun` in the wrist menu. Aim the opposite-hand controller toward a visible remote player's head and press that controller's trigger to select the player. The tool **only reads local Photon/rig information**, never sends an RPC or modifies another player.

The side panel attached next to the wrist menu shows the observed nickname, Photon user ID, actor number, current room code and population, distance at selection, and player stats (when provided by the rig cache). If the available stats are stale or unavailable, do not interpret them as verified. The selection algorithm scans rigs **only on trigger press**, with a 45 m range and one static-world line-of-sight check for plausible targets. It makes no continuous network requests.

When the menu is on the right wrist, the left controller becomes the selector. Otherwise the right controller selects. Profile Gun is toggled separately from the upcoming Report Gun.

The user can hide the profile pane with `Hide Side Panel` on the home menu. The side pane also displays full incident details and editable notes in the incident-review workflow.
