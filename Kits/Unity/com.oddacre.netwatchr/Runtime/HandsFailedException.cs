using System;

namespace OddAcre.NetWatchr
{
    /// <summary>The hands couldn't do what a player would have: what was in the way, in plain words.</summary>
    public sealed class HandsFailedException : Exception
    {
        public HandsFailedException(string message) : base(message)
        {
        }
    }
}
