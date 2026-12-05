// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Common.Encoding;

namespace Starling.Net;

/// <summary>FileReader <c>readyState</c> values.</summary>
public enum FileReaderState : ushort
{
    Empty = 0,
    Loading = 1,
    Done = 2,
}

/// <summary>The read method a <see cref="FileRead"/> packages its bytes for.</summary>
public abstract record FileReadFormat
{
    private FileReadFormat()
    {
    }

    public sealed record ArrayBuffer : FileReadFormat;
    public sealed record BinaryString : FileReadFormat;
    public sealed record DataUrl : FileReadFormat;

    /// <summary><c>readAsText</c>, with the encoding label the page passed, or null.</summary>
    public sealed record Text(string? Encoding) : FileReadFormat;
}

/// <summary>The <c>result</c> of a finished read.</summary>
public abstract record FileReaderResult
{
    private FileReaderResult()
    {
    }

    public sealed record Text(string Value) : FileReaderResult;
    public sealed record Buffer(ReadOnlyMemory<byte> Bytes) : FileReaderResult;
}

/// <summary>One read operation. A reader drops its tasks once it is aborted
/// or replaced.</summary>
public sealed class FileRead
{
    internal FileRead(WebBlob blob, FileReadFormat format)
    {
        Blob = blob;
        Format = format;
    }

    public WebBlob Blob { get; }
    public FileReadFormat Format { get; }

    /// <summary>The byte count that progress events report as total.</summary>
    public int Total => Blob.Size;
}

/// <summary>File API <c>FileReader</c> state (<see href="https://w3c.github.io/FileAPI/#APIASynch"/>).
/// The caller queues the read's events as tasks and checks
/// <see cref="IsCurrent"/> before running each one.</summary>
public sealed class WebFileReader
{
    private FileRead? _read;

    public FileReaderState State { get; private set; }

    /// <summary>The <c>readyState</c> attribute: the numeric <see cref="State"/>.</summary>
    public ushort ReadyState => (ushort)State;

    /// <summary>Null until a read finishes, while one runs, and after an abort.</summary>
    public FileReaderResult? Result { get; private set; }

    /// <summary>"read operation" steps 1 to 3. Returns null when a read is
    /// already loading, where the page gets an <c>InvalidStateError</c>.</summary>
    public FileRead? Start(WebBlob blob, FileReadFormat format)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentNullException.ThrowIfNull(format);
        if (State == FileReaderState.Loading)
        {
            return null;
        }

        State = FileReaderState.Loading;
        Result = null;
        _read = new FileRead(blob, format);
        return _read;
    }

    public bool IsCurrent(FileRead read) => ReferenceEquals(_read, read);

    /// <summary>The task at the end of the read: sets the state to done and
    /// packages the bytes.</summary>
    public void Complete(FileRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (!IsCurrent(read))
        {
            throw new InvalidOperationException("The read is no longer current.");
        }

        _read = null;
        State = FileReaderState.Done;
        Result = Package(read.Blob, read.Format);
    }

    /// <summary><c>abort()</c> steps before its events. Returns the read that
    /// was loading, for which the caller fires <c>abort</c> and maybe
    /// <c>loadend</c>, or null when none was.</summary>
    public FileRead? Abort()
    {
        Result = null;
        var aborted = _read;
        if (State != FileReaderState.Loading)
        {
            return null;
        }

        State = FileReaderState.Done;
        _read = null;
        return aborted;
    }

    /// <summary>File API "package data".</summary>
    public static FileReaderResult Package(WebBlob blob, FileReadFormat format)
    {
        ArgumentNullException.ThrowIfNull(blob);
        var bytes = blob.Bytes.Span;
        return format switch
        {
            FileReadFormat.ArrayBuffer => new FileReaderResult.Buffer(blob.Bytes),
            FileReadFormat.BinaryString => new FileReaderResult.Text(Latin1(bytes)),
            FileReadFormat.DataUrl => new FileReaderResult.Text(
                $"data:{(blob.Type.Length == 0 ? "application/octet-stream" : blob.Type)};base64,{Convert.ToBase64String(bytes)}"),
            FileReadFormat.Text text => new FileReaderResult.Text(WhatwgDecoder.Decode(bytes, TextEncodingName(text.Encoding, blob.Type))),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }

    private static string Latin1(ReadOnlySpan<byte> bytes) => Encoding.Latin1.GetString(bytes);

    private static string TextEncodingName(string? label, string blobType)
    {
        if (label is not null && WhatwgEncodingLabels.TryGetCanonicalName(label) is { } named)
        {
            return named;
        }

        if (MimeTypeRecord.Parse(blobType) is { } mime && mime.Parameters.TryGetValue("charset", out var charset)
            && WhatwgEncodingLabels.TryGetCanonicalName(charset) is { } declared)
        {
            return declared;
        }

        return WhatwgEncodingLabels.Canonical.Utf8;
    }
}
