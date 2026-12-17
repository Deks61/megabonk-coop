using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OmniBonk.Common.Discord
{
    public enum DiscordIpcOpcode : int
    {
        Handshake = 0,
        Frame = 1,
        Close = 2,
        Ping = 3,
        Pong = 4
    }

    public static class DiscordIpcCodec
    {
        public const int HeaderSize = 8;
        public const int MaxPayloadBytes = 16 * 1024 * 1024;

        public static byte[] EncodeFrame(DiscordIpcOpcode opcode, string jsonPayload)
        {
            if (jsonPayload == null)
            {
                throw new ArgumentNullException(nameof(jsonPayload));
            }

            var payloadBytes = Encoding.UTF8.GetBytes(jsonPayload);
            var frame = new byte[HeaderSize + payloadBytes.Length];
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), (int)opcode);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), payloadBytes.Length);
            Buffer.BlockCopy(payloadBytes, 0, frame, HeaderSize, payloadBytes.Length);
            return frame;
        }

        public static bool TryDecodeFrame(
            ReadOnlySpan<byte> buffer,
            out DiscordIpcOpcode opcode,
            out string jsonPayload,
            out int bytesConsumed)
        {
            if (buffer.Length < HeaderSize)
            {
                opcode = default;
                jsonPayload = string.Empty;
                bytesConsumed = 0;
                return false;
            }

            var rawOpcode = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(0, 4));
            var length = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(4, 4));
            if (length < 0 || length > MaxPayloadBytes)
            {
                throw new InvalidDataException($"Invalid Discord IPC frame payload length: {length}.");
            }

            if (buffer.Length - HeaderSize < length)
            {
                opcode = default;
                jsonPayload = string.Empty;
                bytesConsumed = 0;
                return false;
            }

            opcode = (DiscordIpcOpcode)rawOpcode;
            jsonPayload = Encoding.UTF8.GetString(buffer.Slice(HeaderSize, length));
            bytesConsumed = HeaderSize + length;
            return true;
        }

        public static async Task<(DiscordIpcOpcode Opcode, string Json)?> ReadFrameAsync(
            Stream stream,
            CancellationToken ct = default)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            var header = new byte[HeaderSize];
            var firstRead = await stream.ReadAsync(header.AsMemory(0, HeaderSize), ct).ConfigureAwait(false);
            if (firstRead == 0)
            {
                return null;
            }

            var headerRead = firstRead;
            while (headerRead < HeaderSize)
            {
                var read = await stream.ReadAsync(header.AsMemory(headerRead, HeaderSize - headerRead), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("Unexpected end of stream while reading Discord IPC frame header.");
                }

                headerRead += read;
            }

            var rawOpcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
            if (length < 0 || length > MaxPayloadBytes)
            {
                throw new InvalidDataException($"Invalid Discord IPC frame payload length: {length}.");
            }

            var payload = new byte[length];
            var payloadRead = 0;
            while (payloadRead < length)
            {
                var read = await stream.ReadAsync(payload.AsMemory(payloadRead, length - payloadRead), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("Unexpected end of stream while reading Discord IPC frame payload.");
                }

                payloadRead += read;
            }

            var json = Encoding.UTF8.GetString(payload);
            return ((DiscordIpcOpcode)rawOpcode, json);
        }

        public static async Task WriteFrameAsync(
            Stream stream,
            DiscordIpcOpcode opcode,
            string jsonPayload,
            CancellationToken ct = default)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            var frame = EncodeFrame(opcode, jsonPayload);
            await stream.WriteAsync(frame.AsMemory(0, frame.Length), ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        public static string BuildHandshakeJson(string clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId))
            {
                throw new ArgumentException("Discord client ID cannot be null or whitespace.", nameof(clientId));
            }

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteNumber("v", 1);
                writer.WriteString("client_id", clientId);
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public static string BuildSetActivityJson(
            int pid,
            string details,
            string state,
            long? startTimestampUnix,
            int? partySize,
            int? partyMax,
            string? partyId,
            string? buttonLabel,
            string? buttonUrl,
            string nonce)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("cmd", "SET_ACTIVITY");

                writer.WriteStartObject("args");
                writer.WriteNumber("pid", pid);

                writer.WriteStartObject("activity");
                if (!string.IsNullOrWhiteSpace(details))
                {
                    writer.WriteString("details", details);
                }

                if (!string.IsNullOrWhiteSpace(state))
                {
                    writer.WriteString("state", state);
                }

                if (startTimestampUnix.HasValue)
                {
                    writer.WriteStartObject("timestamps");
                    writer.WriteNumber("start", startTimestampUnix.Value);
                    writer.WriteEndObject();
                }

                if (partySize.HasValue && partyMax.HasValue && partyMax.Value > 0)
                {
                    var effectivePartyId = string.IsNullOrWhiteSpace(partyId)
                        ? "omnibonk-party"
                        : partyId;
                    writer.WriteStartObject("party");
                    writer.WriteString("id", effectivePartyId);
                    writer.WriteStartArray("size");
                    writer.WriteNumberValue(partySize.Value);
                    writer.WriteNumberValue(partyMax.Value);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                if (!string.IsNullOrWhiteSpace(buttonLabel) && !string.IsNullOrWhiteSpace(buttonUrl))
                {
                    writer.WriteStartArray("buttons");
                    writer.WriteStartObject();
                    writer.WriteString("label", buttonLabel);
                    writer.WriteString("url", buttonUrl);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                }

                writer.WriteEndObject(); // activity
                writer.WriteEndObject(); // args

                writer.WriteString("nonce", string.IsNullOrWhiteSpace(nonce) ? "1" : nonce);
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
}
