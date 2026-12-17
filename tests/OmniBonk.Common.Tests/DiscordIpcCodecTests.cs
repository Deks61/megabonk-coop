using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using OmniBonk.Common.Discord;

namespace OmniBonk.Common.Tests;

public sealed class DiscordIpcCodecTests
{
    [Fact]
    public void EncodeAndTryDecodeFrame_HandlesUtf8AndBackToBackFrames()
    {
        var json1 = "{\"cmd\":\"PING\",\"text\":\"Привет 🎮\"}";
        var json2 = "{\"cmd\":\"PONG\"}";

        var f1 = DiscordIpcCodec.EncodeFrame(DiscordIpcOpcode.Frame, json1);
        var f2 = DiscordIpcCodec.EncodeFrame(DiscordIpcOpcode.Pong, json2);

        // Verify exact wire layout: [Int32 LE opcode][Int32 LE utf8ByteCount][UTF-8 bytes]
        Assert.Equal((int)DiscordIpcOpcode.Frame, BinaryPrimitives.ReadInt32LittleEndian(f1.AsSpan(0, 4)));
        var expectedByteCount = Encoding.UTF8.GetByteCount(json1);
        Assert.Equal(expectedByteCount, BinaryPrimitives.ReadInt32LittleEndian(f1.AsSpan(4, 4)));
        Assert.Equal(8 + expectedByteCount, f1.Length);

        // Partial header or partial payload returns false
        Assert.False(DiscordIpcCodec.TryDecodeFrame(f1.AsSpan(0, 7), out _, out _, out _));
        Assert.False(DiscordIpcCodec.TryDecodeFrame(f1.AsSpan(0, f1.Length - 1), out _, out _, out _));

        // Combined buffer decodes both sequentially
        var combined = new byte[f1.Length + f2.Length];
        Buffer.BlockCopy(f1, 0, combined, 0, f1.Length);
        Buffer.BlockCopy(f2, 0, combined, f1.Length, f2.Length);

        Assert.True(DiscordIpcCodec.TryDecodeFrame(combined, out var op1, out var out1, out var consumed1));
        Assert.Equal(DiscordIpcOpcode.Frame, op1);
        Assert.Equal(json1, out1);
        Assert.Equal(f1.Length, consumed1);

        Assert.True(DiscordIpcCodec.TryDecodeFrame(combined.AsSpan(consumed1), out var op2, out var out2, out var consumed2));
        Assert.Equal(DiscordIpcOpcode.Pong, op2);
        Assert.Equal(json2, out2);
        Assert.Equal(f2.Length, consumed2);
    }

    [Fact]
    public void TryDecodeFrame_NegativeLength_ThrowsInvalidDataException()
    {
        var bad = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(0, 4), (int)DiscordIpcOpcode.Frame);
        BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(4, 4), -5);

        Assert.Throws<InvalidDataException>(() =>
            DiscordIpcCodec.TryDecodeFrame(bad, out _, out _, out _));
    }

    [Fact]
    public async Task WriteAndReadFrameAsync_RoundTripsAndDetectsCleanEof()
    {
        using var stream = new MemoryStream();
        await DiscordIpcCodec.WriteFrameAsync(stream, DiscordIpcOpcode.Handshake, DiscordIpcCodec.BuildHandshakeJson("123456"));
        await DiscordIpcCodec.WriteFrameAsync(stream, DiscordIpcOpcode.Frame, "{\"ok\":true}");

        stream.Position = 0;

        var first = await DiscordIpcCodec.ReadFrameAsync(stream);
        Assert.NotNull(first);
        Assert.Equal(DiscordIpcOpcode.Handshake, first!.Value.Opcode);
        Assert.Equal("{\"v\":1,\"client_id\":\"123456\"}", first.Value.Json);

        var second = await DiscordIpcCodec.ReadFrameAsync(stream);
        Assert.NotNull(second);
        Assert.Equal(DiscordIpcOpcode.Frame, second!.Value.Opcode);
        Assert.Equal("{\"ok\":true}", second.Value.Json);

        var eof = await DiscordIpcCodec.ReadFrameAsync(stream);
        Assert.Null(eof);
    }

    [Fact]
    public void BuildSetActivityJson_IncludesNonEmptyPartyIdWhenPartySizeSet()
    {
        var json = DiscordIpcCodec.BuildSetActivityJson(
            pid: 4321,
            details: "В забеге — Forest",
            state: "В лобби",
            startTimestampUnix: 1700000000L,
            partySize: 2,
            partyMax: 4,
            partyId: "",
            buttonLabel: "Присоединиться",
            buttonUrl: "megabonkcoop://join/K7P9Q2",
            nonce: "nonce-1");

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("SET_ACTIVITY", root.GetProperty("cmd").GetString());
        Assert.Equal("nonce-1", root.GetProperty("nonce").GetString());

        var args = root.GetProperty("args");
        Assert.Equal(4321, args.GetProperty("pid").GetInt32());

        var activity = args.GetProperty("activity");
        Assert.Equal("В забеге — Forest", activity.GetProperty("details").GetString());
        Assert.Equal("В лобби", activity.GetProperty("state").GetString());
        Assert.Equal(1700000000L, activity.GetProperty("timestamps").GetProperty("start").GetInt64());

        var party = activity.GetProperty("party");
        Assert.False(string.IsNullOrWhiteSpace(party.GetProperty("id").GetString()));
        Assert.Equal(2, party.GetProperty("size")[0].GetInt32());
        Assert.Equal(4, party.GetProperty("size")[1].GetInt32());

        var button = Assert.Single(activity.GetProperty("buttons").EnumerateArray());
        Assert.Equal("Присоединиться", button.GetProperty("label").GetString());
        Assert.Equal("megabonkcoop://join/K7P9Q2", button.GetProperty("url").GetString());
    }

    [Fact]
    public async Task ReadFrameAsync_SingleByteChunksWithMultiByteCyrillicAndEmoji_DecodesExactPayload()
    {
        var payload = "{\"details\":\"Привет мир 🎮🚀 — проверка UTF-8 байтов\"}";
        Assert.True(Encoding.UTF8.GetByteCount(payload) > payload.Length);

        var frameBytes = DiscordIpcCodec.EncodeFrame(DiscordIpcOpcode.Frame, payload);
        Assert.Equal(Encoding.UTF8.GetByteCount(payload), BinaryPrimitives.ReadInt32LittleEndian(frameBytes.AsSpan(4, 4)));

        using var chunkedStream = new SingleByteReadStream(frameBytes);
        var decoded = await DiscordIpcCodec.ReadFrameAsync(chunkedStream);

        Assert.NotNull(decoded);
        Assert.Equal(DiscordIpcOpcode.Frame, decoded!.Value.Opcode);
        Assert.Equal(payload, decoded.Value.Json);

        // Next read at EOF returns null
        Assert.Null(await DiscordIpcCodec.ReadFrameAsync(chunkedStream));
    }

    [Fact]
    public void TryDecodeFrame_HandlesEmptyPayloadAndRejectsOversizedOrIncompleteFrames()
    {
        // Empty buffer / partial header
        Assert.False(DiscordIpcCodec.TryDecodeFrame(ReadOnlySpan<byte>.Empty, out _, out _, out var consumed0));
        Assert.Equal(0, consumed0);

        // Zero-length payload is valid
        var pingFrame = DiscordIpcCodec.EncodeFrame(DiscordIpcOpcode.Ping, string.Empty);
        Assert.Equal(8, pingFrame.Length);
        Assert.True(DiscordIpcCodec.TryDecodeFrame(pingFrame, out var pingOp, out var pingJson, out var pingConsumed));
        Assert.Equal(DiscordIpcOpcode.Ping, pingOp);
        Assert.Equal(string.Empty, pingJson);
        Assert.Equal(8, pingConsumed);

        // Oversized length (> MaxPayloadBytes) throws InvalidDataException
        var oversized = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(oversized.AsSpan(0, 4), (int)DiscordIpcOpcode.Frame);
        BinaryPrimitives.WriteInt32LittleEndian(oversized.AsSpan(4, 4), DiscordIpcCodec.MaxPayloadBytes + 1);
        Assert.Throws<InvalidDataException>(() =>
            DiscordIpcCodec.TryDecodeFrame(oversized, out _, out _, out _));
    }

    [Fact]
    public async Task ReadFrameAsync_TruncatedHeaderOrPayloadOrOversized_ThrowsExpectedExceptions()
    {
        // Truncated header (4 bytes then EOF) -> EndOfStreamException
        using var truncatedHeader = new MemoryStream(new byte[] { 1, 0, 0, 0 });
        await Assert.ThrowsAsync<EndOfStreamException>(() => DiscordIpcCodec.ReadFrameAsync(truncatedHeader));

        // Truncated payload (claims 10 bytes, only 4 present) -> EndOfStreamException
        var truncatedPayloadBytes = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(truncatedPayloadBytes.AsSpan(0, 4), (int)DiscordIpcOpcode.Frame);
        BinaryPrimitives.WriteInt32LittleEndian(truncatedPayloadBytes.AsSpan(4, 4), 10);
        using var truncatedPayload = new MemoryStream(truncatedPayloadBytes);
        await Assert.ThrowsAsync<EndOfStreamException>(() => DiscordIpcCodec.ReadFrameAsync(truncatedPayload));

        // Oversized payload length -> InvalidDataException
        var oversizedHeader = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(oversizedHeader.AsSpan(0, 4), (int)DiscordIpcOpcode.Frame);
        BinaryPrimitives.WriteInt32LittleEndian(oversizedHeader.AsSpan(4, 4), DiscordIpcCodec.MaxPayloadBytes + 1);
        using var oversizedStream = new MemoryStream(oversizedHeader);
        await Assert.ThrowsAsync<InvalidDataException>(() => DiscordIpcCodec.ReadFrameAsync(oversizedStream));
    }

    private sealed class SingleByteReadStream : Stream
    {
        private readonly byte[] _data;
        private int _pos;

        public SingleByteReadStream(byte[] data) => _data = data;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position
        {
            get => _pos;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _data.Length || count <= 0)
            {
                return 0;
            }

            buffer[offset] = _data[_pos++];
            return 1;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_pos >= _data.Length || buffer.Length <= 0)
            {
                return ValueTask.FromResult(0);
            }

            buffer.Span[0] = _data[_pos++];
            return ValueTask.FromResult(1);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Read(buffer, offset, count));
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
