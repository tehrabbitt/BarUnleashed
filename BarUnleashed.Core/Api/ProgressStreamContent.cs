// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;

namespace BarUnleashed.Core.Api;

/// <summary>
/// Raw upload body with a fixed Content-Length (the device does not support chunked encoding) and progress reporting.
/// </summary>
public sealed class ProgressStreamContent : HttpContent
{
    private readonly Stream _source;
    private readonly long _length;
    private readonly IProgress<long>? _progress;
    private readonly int _bufferSize;
    private long _written;

    public ProgressStreamContent(Stream source, long length, IProgress<long>? progress = null, int bufferSize = 16 * 1024)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _source = source;
        _length = length;
        _progress = progress;
        _bufferSize = Math.Max(512, bufferSize);
        Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        Headers.ContentLength = length;
    }

    public long Length => _length;
    public long BytesWritten => Interlocked.Read(ref _written);
    public bool Completed => BytesWritten == _length;

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        var buffer = new byte[(int)Math.Min(_bufferSize, Math.Max(1, _length))];
        var remaining = _length;
        while (remaining > 0)
        {
            var read = await _source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new IOException($"Upload source ended after {_length - remaining} of {_length} declared bytes.");
            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            remaining -= read;
            var total = Interlocked.Add(ref _written, read);
            _progress?.Report(total);
        }
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _length;
        return true;
    }
}
