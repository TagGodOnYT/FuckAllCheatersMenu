# FACM v0.8.16: review editor corrections

Review notes are now isolated by case: selecting a different player clears the prior note, rather than silently reusing it. The side panel hides on the queue page, reducing accidental confusion between users. The VR A-Z/0-9/space/delete keyboard still works; when the desktop's legacy Input Manager is available, actual keyboard typing, backspace and Enter are also accepted **only while the review keyboard is open**. No additional input work runs in normal gameplay.

The manifest version and startup log now match the installed code. All previous feature commits remain reversible as separate Git checkpoints.
