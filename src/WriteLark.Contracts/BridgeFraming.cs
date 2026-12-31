using System.Buffers.Binary;

namespace WriteLark.Contracts;

/// <summary>4-byte little-endian length followed by UTF-8 JSON, on stdio as well as on the pipe.</summary>
public static class BridgeFraming
{
    public const int MaxMessageBytes = 1024 * 1024;

    /// <summary>
    /// Returns null when the stream ends between two messages. Throws InvalidDataException for an empty,
    /// oversized or truncated frame; the stream cannot be resynchronised after that and must be closed.
    /// </summary>
    public static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        var got = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got == 0) return null;
        if (got < 4) throw new InvalidDataException("Truncated frame header.");

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length is 0 or > MaxMessageBytes) throw new InvalidDataException($"Invalid frame length {length}.");

        var body = new byte[length];
        got = await stream.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got < body.Length) throw new InvalidDataException("Truncated frame body.");
        return body;
    }

    public static async Task WriteAsync(Stream stream, ReadOnlyMemory<byte> message, CancellationToken ct)
    {
        if (message.Length is 0 or > MaxMessageBytes) throw new InvalidDataException($"Invalid frame length {message.Length}.");
        // One write, so that a frame is never interleaved with another one.
        var frame = new byte[4 + message.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)message.Length);
        message.CopyTo(frame.AsMemory(4));
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
