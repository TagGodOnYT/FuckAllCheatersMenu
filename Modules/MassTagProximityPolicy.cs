using System;
using System.Collections.Generic;

namespace FuckAllCheatersMenu.Modules
{
    // Pure reachability calculation. An infected cluster can tag several
    // nearby people in the same observation window without an anomaly.
    // This does NOT infer who actually performed a tag.
    internal static class MassTagProximityPolicy
    {
        internal static HashSet<string> FindUnexplained(
            IEnumerable<string> alreadyInfected,
            IEnumerable<string> newlyInfected,
            Func<string, string, bool> couldHaveContact)
        {
            var reachable = new HashSet<string>(alreadyInfected);
            var candidates = new HashSet<string>(newlyInfected);

            bool added;
            do
            {
                added = false;
                foreach (string candidate in candidates)
                {
                    if (reachable.Contains(candidate))
                    {
                        continue;
                    }

                    bool connected = false;
                    foreach (string existing in reachable)
                    {
                        if (couldHaveContact(candidate, existing))
                        {
                            connected = true;
                            break;
                        }
                    }

                    if (connected)
                    {
                        reachable.Add(candidate);
                        added = true;
                    }
                }
            }
            while (added);

            candidates.ExceptWith(reachable);
            return candidates;
        }
    }
}
