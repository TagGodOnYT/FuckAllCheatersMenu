# Player Targeting Beams (v0.8.15)

The Profile Gun and Report Gun now draw a local aiming beam from the opposite controller while selected. **Blue/cyan** indicates profile inspection; **yellow** indicates local report drafting. The line is allocated once, updated at most 20 times per second and disabled when targeting is off or outside a room. It is not networked and does not modify any other player's state. The matching target-selection check still only runs on an explicit trigger press. Materials and the beam GameObject are destroyed when FACM unloads.

The beam uses the controller's forward vector. It is an aiming guide rather than a guarantee that a selected target is visible, because selection still checks range, head alignment and static-world occlusion.
