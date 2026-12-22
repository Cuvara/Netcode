namespace Cuvara.Netcode.Social.Nakama
{
    /// <summary>Options copied by <see cref="NakamaChatService"/> at construction.</summary>
    public sealed class NakamaChatOptions
    {
        /// <summary>Creates the default options.</summary>
        public NakamaChatOptions() { }

        /// <summary>Whether a same-game whisper notification joins its sender's room and reads the latest message. Defaults to true.</summary>
        public bool AutoJoinWhispers { get; set; } = true;
    }
}
