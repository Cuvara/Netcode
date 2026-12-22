namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// <see cref="CommandOutcome{T}.Error"/> values raised by the typed command layer itself.
    /// </summary>
    /// <remarks>
    /// Distinct from every server code and from every
    /// <see cref="Client.CommandChannelErrors"/> name. Server codes and channel names pass
    /// through the typed layer unchanged.
    /// </remarks>
    public static class CustomCommandErrors
    {
        /// <summary>
        /// The server answered <c>Ok</c> but the response payload was refused by the command's
        /// response codec. <b>The command executed on the server</b>: do not retry it blindly.
        /// This usually means the client and server disagree on the payload format.
        /// </summary>
        public const string DecodeFailed = "client_decode_failed";
    }
}
