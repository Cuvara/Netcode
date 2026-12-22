using System;
using System.Text;
using Cuvara.Netcode.Json;
using Cuvara.Netcode.Protocol;
using Cuvara.Netcode.Protocol.Messages;

namespace Cuvara.Netcode.Codec
{
    /// <summary>
    /// The legacy JSON encoding: <c>{"type":N,"payload":{...}}</c> with
    /// <c>snake_case</c> members, matching the Go struct tags byte for byte.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the only encoding implemented today. Both servers still accept it
    /// and latch per connection, so a JSON client is served correctly by a
    /// Protobuf-default server — but it is the legacy path: it is larger on the
    /// wire and, per the schema, the server never interns entity ids on it.
    /// </para>
    /// <para>
    /// Field presence follows the servers: they omit defaulted fields, and this
    /// codec treats an absent member as its default rather than an error.
    /// </para>
    /// </remarks>
    public sealed class JsonWireCodec : IWireCodec
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public WireEncoding Encoding => WireEncoding.Json;

        public byte[] EncodeBody(MsgType type, IWireMessage payload)
        {
            if (type == MsgType.Unspecified)
            {
                throw new WireCodecException("message type 0 is not a valid wire type");
            }

            var builder = new JsonBuilder();
            builder.BeginObject();
            builder.Number("type", (long)type);
            builder.Raw("payload", WritePayload(payload));
            builder.EndObject();

            return Utf8.GetBytes(builder.ToString());
        }

        public WireFrame DecodeBody(byte[] body)
        {
            if (body == null || body.Length == 0)
            {
                throw new WireCodecException("empty envelope body");
            }

            string text;
            try
            {
                text = Utf8.GetString(body);
            }
            catch (Exception ex)
            {
                throw new WireCodecException("envelope body is not valid UTF-8", ex);
            }

            JsonValue envelope;
            try
            {
                envelope = JsonParser.Parse(text);
            }
            catch (JsonParseException ex)
            {
                throw new WireCodecException("malformed JSON envelope", ex);
            }

            if (envelope.Kind != JsonKind.Object)
            {
                throw new WireCodecException("JSON envelope is not an object");
            }

            var rawType = envelope.GetLong("type");
            if (rawType <= 0 || rawType > byte.MaxValue)
            {
                // Fail closed exactly as both servers do: 0 is not a type, and it
                // is what arbitrary bytes decode to.
                throw new WireCodecException($"invalid message type {rawType}");
            }

            var type = (MsgType)rawType;
            envelope.TryGetMember("payload", out var payload);
            return new WireFrame(type, ReadPayload(type, payload), WireEncoding.Json);
        }

        private static string WritePayload(IWireMessage payload)
        {
            var b = new JsonBuilder();

            switch (payload)
            {
                case null:
                case ResyncRequest _:
                    // Both servers accept an empty object here; the Go decoder also
                    // accepts null, but "{}" is what every current sender emits.
                    return "{}";

                case AuthRequest m:
                    b.BeginObject().String("token", m.Token);
                    // Omitted when 0, matching proto3's default-is-absent behaviour so the
                    // two encodings carry the same information: absent means "did not
                    // advertise", never "version zero".
                    if (m.ProtocolVersion > 0) b.Number("protocol_version", (long)m.ProtocolVersion);
                    b.EndObject();
                    return b.ToString();

                case EnterWorldRequest m:
                    b.BeginObject().String("map_id", m.MapId);
                    // Omitted when empty, matching the backend's `omitempty`: a map entry
                    // then produces the SAME bytes a pre-party client produced, so the field
                    // is additive in JSON and not only in Protobuf.
                    if (!string.IsNullOrEmpty(m.PartyId)) b.String("party_id", m.PartyId);
                    // Same omitempty rule as party_id: an empty character id (the account's
                    // default character) produces the bytes a pre-slot client produced.
                    if (!string.IsNullOrEmpty(m.CharacterId)) b.String("character_id", m.CharacterId);
                    // `sgl_id,omitempty` and `engine_contract,omitempty` on the backend: a client
                    // that advertises neither produces the bytes a client predating both did.
                    if (!string.IsNullOrEmpty(m.SglId)) b.String("sgl_id", m.SglId);
                    if (!string.IsNullOrEmpty(m.EngineContract)) b.String("engine_contract", m.EngineContract);
                    b.EndObject();
                    return b.ToString();

                case JoinTokenRequest m:
                    b.BeginObject().String("token", m.Token);
                    if (m.ProtocolVersion > 0) b.Number("protocol_version", (long)m.ProtocolVersion);
                    // `sgl_id,omitempty` on the backend: an empty id produces the bytes a
                    // client predating the field produced, so it is additive in JSON too.
                    if (!string.IsNullOrEmpty(m.SglId)) b.String("sgl_id", m.SglId);
                    b.EndObject();
                    return b.ToString();

                case InputMessage m:
                    b.BeginObject()
                        .Number("tick", m.Tick)
                        .Number("move_x", m.MoveX)
                        .Number("move_y", m.MoveY);
                    if (!string.IsNullOrEmpty(m.AttackTargetId))
                    {
                        b.String("attack_target_id", m.AttackTargetId);
                    }

                    // Written only when set, mirroring how proto3 elides a zero and an empty
                    // string. The two encodings must reach the same InputData on the server;
                    // writing an explicit 0 would decode the same but put bytes on the wire
                    // the encoding this mirrors does not.
                    if (m.AbilityId != 0)
                    {
                        b.Number("ability_id", m.AbilityId);
                    }

                    if (!string.IsNullOrEmpty(m.AbilityTargetId))
                    {
                        b.String("ability_target_id", m.AbilityTargetId);
                    }

                    if (m.AimX != 0f) b.Number("aim_x", m.AimX);
                    if (m.AimY != 0f) b.Number("aim_y", m.AimY);

                    // Protocol version 3, each omitted when zero exactly as the Go struct tags
                    // (`omitempty`) and proto3 elision do.
                    if (m.AimZ != 0f) b.Number("aim_z", m.AimZ);
                    if (m.RenderTick != 0UL) b.Number("render_tick", (long)m.RenderTick);
                    if (m.RenderAlpha != 0f) b.Number("render_alpha", m.RenderAlpha);
                    if (m.Jump) b.Bool("jump", true);
                    if (m.SpawnSeq != 0) b.Number("spawn_seq", m.SpawnSeq);

                    b.EndObject();
                    return b.ToString();

                case CommandRequest m:
                    // Go marshals []byte as padded standard base64, and that is the shape the
                    // backend's struct tags (`payload,omitempty`) decode.
                    b.BeginObject()
                        .Number("seq", m.Seq)
                        .Number("opcode", m.Opcode);
                    if (m.Payload != null && m.Payload.Length > 0)
                    {
                        b.String("payload", Convert.ToBase64String(m.Payload));
                    }

                    b.EndObject();
                    return b.ToString();

                case PingMessage m:
                    b.BeginObject().Number("timestamp", m.Timestamp).EndObject();
                    return b.ToString();

                case PongMessage m:
                    b.BeginObject()
                        .Number("timestamp", m.Timestamp)
                        .Number("server_time", m.ServerTime)
                        .EndObject();
                    return b.ToString();

                case DisconnectMessage m:
                    b.BeginObject();
                    if (!string.IsNullOrEmpty(m.Reason))
                    {
                        b.String("reason", m.Reason);
                    }

                    b.EndObject();
                    return b.ToString();

                default:
                    throw new WireCodecException(
                        $"no JSON encoder for payload type {payload.GetType().Name}");
            }
        }

        private static IWireMessage ReadPayload(MsgType type, JsonValue payload)
        {
            switch (type)
            {
                case MsgType.AuthResp:
                    return new AuthResponse
                    {
                        Ok = payload.GetBool("ok"),
                        UserId = payload.GetString("user_id"),
                        Error = payload.GetString("error"),
                        // Absent leaves 0, which WireProtocolVersion reads as "this
                        // gateway does not advertise" — the same meaning as an elided
                        // proto3 field, so both encodings agree without a second rule.
                        ProtocolVersion = payload.GetUInt("protocol_version")
                    };

                case MsgType.EnterWorldResp:
                    return new EnterWorldResponse
                    {
                        ServerAddr = payload.GetString("server_addr"),
                        JoinToken = payload.GetString("join_token"),
                        Transport = payload.GetString("transport"),
                        Error = payload.GetString("error"),
                        // Base64 on this path, because Go marshals []byte that way. A JSON
                        // gateway in front of a signing server is a real combination: the
                        // encoding rule is per-hop, and only the GAMEPLAY hop refuses JSON.
                        ServerPublicKey = payload.GetBytes("server_public_key"),
                        // Absent = a gateway or server that does not advertise them (empty).
                        ServerSglId = payload.GetString("server_sgl_id"),
                        ServerEngineContract = payload.GetString("server_engine_contract")
                    };

                case MsgType.JoinTokenResp:
                    return new JoinTokenResponse
                    {
                        Ok = payload.GetBool("ok"),
                        UserId = payload.GetString("user_id"),
                        Error = payload.GetString("error"),
                        TickRate = payload.GetUInt("tick_rate"),
                        ProtocolVersion = payload.GetUInt("protocol_version"),
                        CharacterId = payload.GetString("character_id"),
                        // Absent = an old server that does not advertise its id (empty).
                        SglId = payload.GetString("sgl_id")
                    };

                case MsgType.CommandResult:
                    return new CommandResult
                    {
                        Seq = payload.GetUInt("seq"),
                        Ok = payload.GetBool("ok"),
                        Error = payload.GetString("error"),
                        Payload = payload.GetBytes("payload")
                    };

                case MsgType.ServerPush:
                    return new ServerPush
                    {
                        Opcode = payload.GetUInt("opcode"),
                        Payload = payload.GetBytes("payload")
                    };

                case MsgType.Command:
                    return new CommandRequest
                    {
                        Seq = payload.GetUInt("seq"),
                        Opcode = payload.GetUInt("opcode"),
                        Payload = payload.GetBytes("payload")
                    };

                case MsgType.Snapshot:
                    return ReadSnapshot(payload);

                case MsgType.Disconnect:
                    return new DisconnectMessage { Reason = payload.GetString("reason") };

                case MsgType.Kick:
                    return new KickMessage { Reason = payload.GetString("reason") };

                case MsgType.Ping:
                    return new PingMessage { Timestamp = payload.GetLong("timestamp") };

                case MsgType.Pong:
                    return new PongMessage
                    {
                        Timestamp = payload.GetLong("timestamp"),
                        ServerTime = payload.GetLong("server_time")
                    };

                default:
                    // A type this client does not model. Not an error: the servers
                    // log and ignore unknown types from us, and we do the same.
                    return null;
            }
        }

        private static float DecodeJsonSpeed(JsonValue item)
        {
            // JSON cannot carry NaN, so NaN from the fallback means the key was absent.
            var raw = item.GetFloat("speed", float.NaN);
            return EntitySnapshot.DecodeSpeed(!float.IsNaN(raw), raw, item.GetUInt("changed_fields"));
        }

        private static SnapshotMessage ReadSnapshot(JsonValue payload)
        {
            var snapshot = new SnapshotMessage
            {
                Tick = payload.GetLong("tick"),
                AckTick = payload.GetLong("ack_tick"),
                // Absent (protocol 2, older server) reads as 0, the "not sent" value.
                AckAppliedTick = payload.GetLong("ack_applied_tick"),
                Full = payload.GetBool("full")
            };

            foreach (var item in payload.GetArray("entities"))
            {
                var entity = new EntitySnapshot
                {
                    Id = item.GetString("id"),
                    Type = item.GetString("type"),
                    X = item.GetFloat("x"),
                    Y = item.GetFloat("y"),
                    Hp = item.GetInt("hp"),
                    MaxHp = item.GetInt("max_hp"),

                    // The JSON encoding never interns; the member is read anyway so
                    // that a server which starts sending it is handled by the same
                    // resolution path rather than silently dropping to id-only.
                    Handle = item.GetUInt("handle"),


                    // Absent leaves 0, which both fields define as "not sent" — so the
                    // two encodings agree here without a second rule. Note this is the
                    // one place JSON does NOT write a zero the way it does for speed:
                    // zero is a reserved value for these, not a legitimate reading.
                    FacingBrad = item.GetUInt("facing_brad"),
                    Action = (Shared.GameLogic.Components.EntityAction)item.GetInt("action"),

                    // Read here for the reason the whole field exists: a JSON client drives
                    // the same animator from the same level-triggered action field and hits
                    // the same repeated-attack problem. Leaving it out of one encoding would
                    // make retriggering work on Protobuf and silently not on JSON.
                    ActionSeq = item.GetUInt("action_seq"),

                    // Absent leaves 0, "every field present" -- the same reading a server that
                    // never sends a partial update needs, so no second rule.
                    ChangedFields = item.GetUInt("changed_fields"),

                    // A present zero means immobile; an absent key means not sent. JSON
                    // writes "speed" on every entity, partials included, so on a partial
                    // the changed_fields bit 0x0020 decides, exactly as for protobuf.
                    Speed = DecodeJsonSpeed(item),

                    // Protocol version 3. Names are wire.proto's snake_case, identical to the Go
                    // struct tags. owner_id is the JSON twin of the interned `owner` handle: this
                    // encoding never interns, so the server names the owner outright.
                    Z = item.GetFloat("z"),
                    VelX = item.GetFloat("vel_x"),
                    VelY = item.GetFloat("vel_y"),
                    VelZ = item.GetFloat("vel_z"),
                    Owner = item.GetUInt("owner"),
                    OwnerId = item.GetString("owner_id"),
                    SpawnSeq = item.GetUInt("spawn_seq")
                };

                foreach (var stat in item.GetArray("stats"))
                {
                    entity.Stats.Add(new StatValue(stat.GetUInt("stat_id"), stat.GetInt("value")));
                }

                foreach (var id in item.GetArray("stats_removed"))
                {
                    entity.StatsRemoved.Add(ReadUInt(id));
                }

                foreach (var status in item.GetArray("statuses"))
                {
                    entity.Statuses.Add(new StatusEffect(
                        status.GetUInt("effect_id"),
                        status.GetUInt("stacks"),
                        (ulong)System.Math.Max(0L, status.GetLong("expires_tick")),
                        status.GetUInt("source")));
                }

                foreach (var id in item.GetArray("statuses_removed"))
                {
                    entity.StatusesRemoved.Add(ReadUInt(id));
                }

                snapshot.Entities.Add(entity);
            }

            foreach (var removed in payload.GetArray("removed"))
            {
                var id = removed.AsString();
                if (!string.IsNullOrEmpty(id))
                {
                    snapshot.Removed.Add(id);
                }
            }

            foreach (var item in payload.GetArray("events"))
            {
                snapshot.Events.Add(new GameEvent
                {
                    Type = (GameEventType)item.GetInt("type"),
                    // A JSON connection never interns, so the server fills the ids and
                    // leaves the handles at zero. Both are read regardless: a server that
                    // started interning on this encoding would then be handled by the same
                    // resolution path rather than silently dropping to id-only, exactly as
                    // the entity `handle` member already is above.
                    Source = item.GetUInt("source"),
                    Target = item.GetUInt("target"),
                    SourceId = item.GetString("source_id"),
                    TargetId = item.GetString("target_id"),
                    Amount = item.GetInt("amount"),
                    AbilityId = item.GetUInt("ability_id"),
                    Flags = (GameEventFlags)item.GetUInt("flags"),
                    EffectId = item.GetUInt("effect_id"),
                });
            }

            return snapshot;
        }

        /// <summary>
        /// A bare number inside an array (<c>stats_removed</c>, <c>statuses_removed</c>). A
        /// negative, fractional-overflow or non-number element reads as 0, which no content id
        /// uses (ids are allocated from 1), so it can never remove a real entry.
        /// </summary>
        private static uint ReadUInt(JsonValue value)
        {
            if (value == null || value.Kind != JsonKind.Number)
            {
                return 0u;
            }

            double n = value.AsNumber();
            return n < 0d || n > uint.MaxValue ? 0u : (uint)n;
        }
    }
}
