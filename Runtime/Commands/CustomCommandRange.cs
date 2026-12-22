namespace Cuvara.Netcode.Commands
{
    /// <summary>
    /// The opcode ranges reserved for customer-defined commands and pushes (ADR-36).
    /// </summary>
    /// <remarks>
    /// Mirrors the <c>GameplayOpcodes</c> customer ranges in Shared.GameLogic on purpose as
    /// local constants, so this package does not depend on a Shared.GameLogic version that
    /// has them. Customer requests (client to server) use 1000-1999 and customer pushes
    /// (server to client) use 2000-2999; everything below 1000 belongs to the platform. The
    /// wire format is unchanged: both ranges ride the existing <c>CommandRequest</c> and
    /// <c>ServerPush</c> messages.
    /// </remarks>
    public static class CustomCommandRange
    {
        /// <summary>First opcode a customer may use for a request (inclusive).</summary>
        public const uint FirstCustomerRequest = 1000;

        /// <summary>Last opcode a customer may use for a request (inclusive).</summary>
        public const uint LastCustomerRequest = 1999;

        /// <summary>First opcode a customer may use for a server push (inclusive).</summary>
        public const uint FirstCustomerPush = 2000;

        /// <summary>Last opcode a customer may use for a server push (inclusive).</summary>
        public const uint LastCustomerPush = 2999;

        /// <summary>Whether <paramref name="opcode"/> is in the customer request range.</summary>
        public static bool IsCustomerRequest(uint opcode) =>
            opcode >= FirstCustomerRequest && opcode <= LastCustomerRequest;

        /// <summary>Whether <paramref name="opcode"/> is in the customer push range.</summary>
        public static bool IsCustomerPush(uint opcode) =>
            opcode >= FirstCustomerPush && opcode <= LastCustomerPush;
    }
}
