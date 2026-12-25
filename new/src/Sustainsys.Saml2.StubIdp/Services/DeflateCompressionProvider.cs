using System.IO.Compression;
using Microsoft.AspNetCore.ResponseCompression;

namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// Deflate response-compression provider for the ASP.NET Core Response Compression
/// middleware (Task08). In-project port of the built-in <c>DeflateCompressionProvider</c>
/// that was removed from the ASP.NET Core 10 shared framework, preserving the deflate
/// support of the legacy <c>CompressAttribute</c>
/// (<c>legacy/Sustainsys.Saml2.StubIdp/CompressAttribute.cs</c>). Uses only shared-framework
/// APIs (<see cref="ICompressionProvider"/> and <see cref="DeflateStream"/>); no new package.
/// </summary>
/// <remarks>
/// The compression level is fixed to <see cref="CompressionLevel.Optimal"/>, the default of
/// the removed built-in provider and the equivalent of the legacy
/// <c>CompressionMode.Compress</c> streams.
/// </remarks>
public class DeflateCompressionProvider : ICompressionProvider
{
    /// <summary>
    /// Gets the content-encoding token negotiated through <c>Accept-Encoding</c>:
    /// <c>deflate</c>.
    /// </summary>
    public string EncodingName => "deflate";

    /// <summary>
    /// Gets a value indicating whether the compression stream supports flushing.
    /// <see cref="DeflateStream"/> does, so this is <see langword="true"/>.
    /// </summary>
    public bool SupportsFlush => true;

    /// <summary>
    /// Creates a deflate compression stream wrapping <paramref name="outputStream"/>. The
    /// output stream is left open when the compression stream is disposed, like the removed
    /// built-in provider.
    /// </summary>
    /// <param name="outputStream">The response body stream to compress into.</param>
    /// <returns>A writable <see cref="DeflateStream"/> over
    /// <paramref name="outputStream"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outputStream"/> is
    /// <see langword="null"/>.</exception>
    public Stream CreateStream(Stream outputStream)
    {
        ArgumentNullException.ThrowIfNull(outputStream);

        return new DeflateStream(outputStream, CompressionLevel.Optimal, leaveOpen: true);
    }
}