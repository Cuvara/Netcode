# Custom commands: typed send and push API

Typed send and typed push subscription for customer-defined commands (ADR-36). The API sits on
top of `GameSessionClient.SendCommandAsync` and `ServerPushReceived`. It does not change the
wire: a typed send is the existing `CommandRequest` plus an encode before and a decode after.

Namespace: `Cuvara.Netcode.Commands`. Source: `Runtime/Commands/`.

## Opcode ranges (ADR-36)

| Direction | Message | Range |
|-----------|---------|-------|
| client to server | `CommandRequest` | 1000-1999 |
| server to client | `ServerPush` | 2000-2999 |

Opcodes below 1000 belong to the platform. `CustomCommandRange` holds the constants
(`FirstCustomerRequest`, `LastCustomerRequest`, `FirstCustomerPush`, `LastCustomerPush`) and
the checks `IsCustomerRequest` and `IsCustomerPush`.

The range limits in ADR-36 are proposed placeholders and can change. The client rejects an
opcode outside its range with `ArgumentOutOfRangeException`. The client does not know which
opcodes the server registered: the server answers `unknown_opcode` for a customer opcode that
has no registered handler.

## Building blocks

### `ICustomPayloadCodec<T>`

Turns one payload type into bytes and back. The package never looks inside a payload; you own
the format and must use the same format on the server.

```csharp
public interface ICustomPayloadCodec<T>
{
    byte[] Encode(T value);                                    // null is sent as an empty payload
    bool TryDecode(ReadOnlySpan<byte> payload, out T value);   // false = not a valid T
}
```

Keep codecs stateless. One instance is shared by every call that uses it. `TryDecode` gets bytes
from the network: return false for bad input. A thrown exception is caught and counts as a
decode failure.

### `CustomCommand<TReq, TRes>`

An immutable descriptor: opcode, request codec, response codec. Build it once and keep it in a
static readonly field. The constructor throws `ArgumentOutOfRangeException` for an opcode outside
1000-1999 and `ArgumentNullException` for a null codec.

### `CommandOutcome<T>`

The typed result. A failure reported by the server or the channel never throws; it is an
outcome with `Ok == false`.

| Member | Meaning |
|--------|---------|
| `Ok` | The server executed the command and the response decoded. |
| `Value` | The decoded response. `default` unless `Ok`. |
| `Error` | The error code when not `Ok`; empty on success. |
| `Seq` | The `CommandRequest.Seq` this answers. |
| `IsLocalFailure` | The server never answered (`CommandChannelErrors.IsLocal`). |
| `IsDecodeFailure` | The server answered Ok but the response did not decode. |

### Error codes

`Error` is one of three kinds.

Server codes pass through unchanged:

| Code | Meaning |
|------|---------|
| `unknown_opcode` | No handler is registered for this opcode on the server. |
| `invalid_payload` | The server's handler refused the request payload. |
| `rate_limited` | The server throttled this client. |
| `unavailable` | The server cannot serve the command now. |

A command can also return its own opcode-specific code.

Local codes (`CommandChannelErrors`), raised when the server never answered:

| Code | Meaning |
|------|---------|
| `client_not_connected` | No gameplay connection. The command was not sent. |
| `client_protocol_too_old` | The server has no command channel (wire version below 3). The command was not sent. |
| `client_connection_closed` | The connection ended while the command was in flight. The command may or may not have run. Add an idempotency key to the payload before you retry. |

Typed-layer code (`CustomCommandErrors.DecodeFailed`):

| Code | Meaning |
|------|---------|
| `client_decode_failed` | The server answered Ok but the response codec refused the payload. The command did execute: do not retry blindly. Usually client and server disagree on the payload format. |

## Sending

`SendCommandAsync<TReq, TRes>` is an extension method on `GameSessionClient` and on
`NetworkClient` (`TypedCommandsExtensions`).

```csharp
CommandOutcome<TRes> outcome = await client.SendCommandAsync(command, request, ct);
```

- It encodes the request, calls the existing `SendCommandAsync(uint, byte[], CancellationToken)`
  and decodes an Ok response.
- A channel failure does not throw. See the local codes above. On `NetworkClient` without a
  session the outcome is `client_not_connected`.
- Cancelling the token stops the wait and throws `OperationCanceledException`. The command can
  still execute on the server.
- A request that the codec cannot encode throws from the call, before anything is sent.

## Receiving pushes

`CustomPushRouter` routes `ServerPush` messages with opcodes 2000-2999 to typed handlers.

```csharp
var router = new CustomPushRouter(log);                          // log: INetLog
IDisposable sub = router.Subscribe(opcode, codec, handler);      // Action<T> handler
IDisposable link = client.AttachPushes(router);                  // GameSessionClient or NetworkClient
```

- `Subscribe` throws `ArgumentOutOfRangeException` for an opcode outside 2000-2999. Dispose the
  returned subscription to unsubscribe.
- `AttachPushes` feeds every `ServerPushReceived` of the client to the router. Dispose the
  result to detach. `NetworkClient` re-raises the pushes of its sessions, so one attachment
  stays valid across reconnects and transfers.
- Without `AttachPushes`, call `router.Dispatch(push)` from your own `ServerPushReceived`
  handler.
- `Dispatch` returns true when the opcode has subscribers. It returns false, and ignores the
  push, for an opcode outside the push range or without subscribers.
- One opcode has one payload type and one codec. The router decodes the payload once per push
  and hands the value to every handler.
- `CustomPushRouter` refuses a second subscription on one opcode unless it uses the same codec
  instance. A different payload type or a different codec instance throws
  `InvalidOperationException`. Keep one static codec instance per opcode and pass it to every
  `Subscribe` call.
- A payload that the codec refuses (or the codec throws on) is logged as a warning, dropped and
  counted in `CustomPushRouter.DecodeFailures`.
- A throwing handler is logged and does not stop the other handlers or unwind into the client's
  receive path.

## Threading

`ServerPushReceived` is raised on the Unity main thread, so handlers run there.
`CustomPushRouter` is main-thread only: `Subscribe`, disposing a subscription and `Dispatch` are
not thread-safe. A handler can subscribe or dispose while it runs: the handler list is
copy-on-write and the dispatch in progress is not affected. Await `SendCommandAsync` on the
main thread like any other `UniTask`.

## Allocation notes

- A typed send adds one `byte[]` (the codec's `Encode` result) and the outcome struct to the
  existing send path. Return a cached array from `Encode` when the payload is constant.
  `CommandOutcome<T>` is a struct, so no extra object is allocated for the result.
- Build `CustomCommand` and codecs once. Do not create them per send.
- A push costs no allocation beyond what the codec's `TryDecode` allocates. `Subscribe` and
  dispose allocate (copy-on-write list); do them at setup, not per frame.

## Assembly layout

`TypedCommandsExtensions.cs` is the only UniTask-bound file. The codec interface, descriptor,
outcome, errors, ranges, `CustomPushRouter` and `TypedCommandCore` (encode and result mapping)
have no UniTask or Unity dependency, so the headless test project compiles them.

## Sample: a "buy item" command and a "price changed" push

Request opcode 1001 sends an item id and a count. The response is the new balance. Push opcode
2001 tells the client that a price changed. The byte layouts below are an example; use any
format that both sides share.

```csharp
using System;
using System.Buffers.Binary;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Commands;
using Cuvara.Netcode.Diagnostics;

public readonly struct BuyRequest
{
    public BuyRequest(uint itemId, ushort count) { ItemId = itemId; Count = count; }
    public uint ItemId { get; }
    public ushort Count { get; }
}

public readonly struct BuyResponse
{
    public BuyResponse(int balance) { Balance = balance; }
    public int Balance { get; }
}

public readonly struct PriceChanged
{
    public PriceChanged(uint itemId, int price) { ItemId = itemId; Price = price; }
    public uint ItemId { get; }
    public int Price { get; }
}

// Codecs: stateless, shared, little-endian fixed layout.
public sealed class BuyRequestCodec : ICustomPayloadCodec<BuyRequest>
{
    public static readonly BuyRequestCodec Instance = new BuyRequestCodec();

    public byte[] Encode(BuyRequest value)
    {
        var bytes = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value.ItemId);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), value.Count);
        return bytes;
    }

    public bool TryDecode(ReadOnlySpan<byte> payload, out BuyRequest value)
    {
        value = default;
        if (payload.Length != 6) return false;
        value = new BuyRequest(
            BinaryPrimitives.ReadUInt32LittleEndian(payload),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(4)));
        return true;
    }
}

public sealed class BuyResponseCodec : ICustomPayloadCodec<BuyResponse>
{
    public static readonly BuyResponseCodec Instance = new BuyResponseCodec();

    public byte[] Encode(BuyResponse value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value.Balance);
        return bytes;
    }

    public bool TryDecode(ReadOnlySpan<byte> payload, out BuyResponse value)
    {
        value = default;
        if (payload.Length != 4) return false;
        value = new BuyResponse(BinaryPrimitives.ReadInt32LittleEndian(payload));
        return true;
    }
}

public sealed class PriceChangedCodec : ICustomPayloadCodec<PriceChanged>
{
    public static readonly PriceChangedCodec Instance = new PriceChangedCodec();

    public byte[] Encode(PriceChanged value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value.ItemId);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), value.Price);
        return bytes;
    }

    public bool TryDecode(ReadOnlySpan<byte> payload, out PriceChanged value)
    {
        value = default;
        if (payload.Length != 8) return false;
        value = new PriceChanged(
            BinaryPrimitives.ReadUInt32LittleEndian(payload),
            BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4)));
        return true;
    }
}

public static class ShopCommands
{
    // Descriptor: built once.
    public static readonly CustomCommand<BuyRequest, BuyResponse> Buy =
        new CustomCommand<BuyRequest, BuyResponse>(1001, BuyRequestCodec.Instance, BuyResponseCodec.Instance);

    public const uint PriceChangedPush = 2001;
}

public sealed class ShopClient : IDisposable
{
    private readonly GameSessionClient _client;
    private readonly CustomPushRouter _router;
    private readonly IDisposable _attachment;
    private readonly IDisposable _priceSubscription;

    public ShopClient(GameSessionClient client, INetLog log)
    {
        _client = client;
        _router = new CustomPushRouter(log);

        // Push subscription: opcode + the one codec instance for that opcode.
        _priceSubscription = _router.Subscribe(
            ShopCommands.PriceChangedPush,
            PriceChangedCodec.Instance,
            p => UnityEngine.Debug.Log($"item {p.ItemId} now costs {p.Price}"));

        _attachment = client.AttachPushes(_router);
    }

    public async Cysharp.Threading.Tasks.UniTask BuyAsync(uint itemId, ushort count, System.Threading.CancellationToken ct)
    {
        CommandOutcome<BuyResponse> outcome =
            await _client.SendCommandAsync(ShopCommands.Buy, new BuyRequest(itemId, count), ct);

        if (outcome.Ok)
        {
            UnityEngine.Debug.Log($"bought, balance {outcome.Value.Balance}");
            return;
        }

        switch (outcome.Error)
        {
            case "rate_limited":
            case "unavailable":
                // Server refused for now. Safe to retry later: the command did not run.
                break;
            case "unknown_opcode":
                // The server has no handler for 1001: a client and server build mismatch.
                break;
            case CustomCommandErrors.DecodeFailed:
                // The purchase ran. Do not resend; refresh the balance another way.
                break;
            default:
                if (outcome.IsLocalFailure)
                {
                    // client_not_connected, client_protocol_too_old or client_connection_closed.
                }
                break;
        }
    }

    public void Dispose()
    {
        _attachment.Dispose();
        _priceSubscription.Dispose();
    }
}
```

On the server, register a handler for opcode 1001 that reads the same 6-byte layout and answers
with the same 4-byte layout, and send pushes with opcode 2001 and the 8-byte layout.
Without that registration the server answers `unknown_opcode`.
