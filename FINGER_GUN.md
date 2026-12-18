# FACM v0.8.17: index-finger aiming

Both Profile Gun and Report Gun now originate from the **distal index finger bone** on the hand opposite the wrist menu. Their aiming direction follows the index finger from its middle bone to the distal bone, with a 12 mm fingertip extension, matching the wrist menu's existing fingertip pointer geometry.

The same finger ray is used for the visual beam (20 Hz) and actual player selection (only on an explicit trigger press). If the game's local finger bones are unavailable, the gun hides instead of falling back to a misleading controller-forward beam. There are no added scan loops or network calls. Oculus and SteamVR controllers use the game's own VRRig index bones; finger availability must be verified on both runtimes.

**Rollback:** prior commit `d449413547388184b6d279395a9045eba32f7ef5`.
