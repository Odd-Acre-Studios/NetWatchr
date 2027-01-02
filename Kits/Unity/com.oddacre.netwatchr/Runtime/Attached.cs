#if NETWATCHR_ATTACHED
using System;
using System.Collections.Generic;
using UnityEngine;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// The kit beside a release that knows nothing of it. Only NetWatchr compiles this, for the copy of a release that it plays: no game's own build has it.
    /// The game tells it nothing, so there are no events and no commands but the kit's.
    /// </summary>
    internal static class Attached
    {
        /// <summary>NetWatchr names this one in the copy's list of what Unity runs at the start.</summary>
        private static void Begin()
        {
            string[] given = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(given, "-saveFolder");
            if (GameKit.RunFolder == null || at < 0 || at + 1 >= given.Length)
            {
                return;
            }
            GameKit.Start(new KitGame("local", given[at + 1], Array.Empty<TelemetryCommand>(), (name, _) => TelemetryCommandOutcome.Refused("a release has no command " + name)) { Label = "player1" });
        }
    }
}
#endif
