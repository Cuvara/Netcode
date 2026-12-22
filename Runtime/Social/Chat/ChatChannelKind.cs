namespace Cuvara.Netcode.Social
{
    /// <summary>The four chat channel kinds of ADR-37 decision 2.</summary>
    public enum ChatChannelKind
    {
        /// <summary>Public chat of one map of one game.</summary>
        Zone = 0,
        /// <summary>Chat of one storage party.</summary>
        Party = 1,
        /// <summary>Chat of one guild (a Nakama group).</summary>
        Guild = 2,
        /// <summary>One-to-one chat with another user, scoped to the game.</summary>
        Whisper = 3,
    }
}
