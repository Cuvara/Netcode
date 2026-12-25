namespace Cuvara.Netcode.Social
{
    /// <summary>What a chat filter decided about a text.</summary>
    public enum ChatFilterVerdict
    {
        /// <summary>The text is sent as it is.</summary>
        Allowed = 0,
        /// <summary>The text is sent with the masked text of the result.</summary>
        Masked = 1,
        /// <summary>The text is not sent.</summary>
        Rejected = 2,
    }

    /// <summary>Result of <see cref="IChatFilter.Filter"/>.</summary>
    public readonly struct ChatFilterResult
    {
        /// <summary>Creates a result.</summary>
        public ChatFilterResult(ChatFilterVerdict verdict, string text)
        {
            Verdict = verdict;
            Text = text;
        }

        /// <summary>The decision.</summary>
        public ChatFilterVerdict Verdict { get; }

        /// <summary>The text to send. For <see cref="ChatFilterVerdict.Masked"/> it has the same length as the input.</summary>
        public string Text { get; }
    }

    /// <summary>
    /// Client-side chat filter seam. It is advisory: the Nakama hook filters every send
    /// again (ADR-37 decision 6). The default is <see cref="PassThroughChatFilter"/>; the
    /// client binds the Shared.GameLogic <c>ChatHooks</c> filter here.
    /// </summary>
    public interface IChatFilter
    {
        /// <summary>Checks and masks <paramref name="text"/>.</summary>
        ChatFilterResult Filter(string text);
    }

    /// <summary>Default filter: allows every text unchanged.</summary>
    public sealed class PassThroughChatFilter : IChatFilter
    {
        /// <summary>Shared instance.</summary>
        public static readonly PassThroughChatFilter Instance = new PassThroughChatFilter();

        private PassThroughChatFilter()
        {
        }

        /// <inheritdoc />
        public ChatFilterResult Filter(string text) => new ChatFilterResult(ChatFilterVerdict.Allowed, text);
    }
}
