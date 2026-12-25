using System.IO.Compression;
using System.Text;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Services;

/// <summary>
/// Tests for <see cref="DeflateCompressionProvider"/> (Task08): the in-project port of the
/// built-in deflate provider that was removed from the ASP.NET Core 10 shared framework.
/// </summary>
public class DeflateCompressionProviderTests
{
    /// <summary>
    /// Verifies the negotiated content-encoding token and flush support.
    /// </summary>
    [Fact]
    public void Provider_negotiates_deflate_and_supports_flush()
    {
        var provider = new DeflateCompressionProvider();

        Assert.Equal("deflate", provider.EncodingName);
        Assert.True(provider.SupportsFlush);
    }

    /// <summary>
    /// Verifies that data written through the provider's stream decompresses back to the
    /// original bytes, and that disposing the compression stream leaves the output stream
    /// open (<c>leaveOpen</c> parity with the removed built-in provider).
    /// </summary>
    [Fact]
    public void CreateStream_compresses_and_leaves_the_output_stream_open()
    {
        var provider = new DeflateCompressionProvider();
        var payload = Encoding.UTF8.GetBytes("""{ "IdpDescription": "deflate round trip" }""");
        using var output = new MemoryStream();

        using (var compressionStream = provider.CreateStream(output))
        {
            compressionStream.Write(payload);
        }

        Assert.True(output.CanWrite);

        output.Position = 0;
        using var decompressor = new DeflateStream(output, CompressionMode.Decompress);
        using var decompressed = new MemoryStream();
        decompressor.CopyTo(decompressed);

        Assert.Equal(payload, decompressed.ToArray());
    }

    /// <summary>
    /// Verifies the null-argument guard on
    /// <see cref="DeflateCompressionProvider.CreateStream"/>.
    /// </summary>
    [Fact]
    public void CreateStream_throws_for_null_output_stream()
    {
        var provider = new DeflateCompressionProvider();

        Assert.Throws<ArgumentNullException>(() => provider.CreateStream(null!));
    }
}