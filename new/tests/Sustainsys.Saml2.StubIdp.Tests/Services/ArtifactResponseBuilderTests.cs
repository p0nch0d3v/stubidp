using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.IdentityModel.Tokens.Saml2;
using Sustainsys.Saml2;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.StubIdp.Services;

namespace Sustainsys.Saml2.StubIdp.Tests.Services;

/// <summary>
/// Tests for <see cref="ArtifactResponseBuilder"/>: the SOAP <c>ArtifactResponse</c> envelope
/// built from a resolved pending message, with the signed and unsigned branches exercised
/// independently of the HTTP pipeline.
/// </summary>
public class ArtifactResponseBuilderTests
{
    private const string RequestId = "_artifact-resolve-request-id";
    private const string SigningCertificateFile = "App_Data/stubidp.sustainsys.com.pfx";

    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    private static readonly Regex Saml2Timestamp = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$",
        RegexOptions.CultureInvariant);

    private readonly ArtifactResponseBuilder builder = new();

    private static Saml2LogoutResponse CreateMessage(X509Certificate2? signingCertificate = null) =>
        new(Saml2StatusCode.Success)
        {
            InResponseTo = new Saml2Id("_embedded-message-id"),
            Issuer = new EntityId("https://idp.example.com/issuer"),
            SigningCertificate = signingCertificate,
        };

    private static X509Certificate2 LoadSigningCertificate() =>
        X509CertificateLoader.LoadPkcs12FromFile(
            Path.Combine(AppContext.BaseDirectory, SigningCertificateFile),
            null,
            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);

    private static XElement ArtifactResponse(string envelope)
    {
        var root = XDocument.Parse(envelope).Root!;
        Assert.Equal(Saml2Namespaces.SoapEnvelope, root.Name.Namespace);
        Assert.Equal("Envelope", root.Name.LocalName);
        return root.Element(Saml2Namespaces.SoapEnvelope + "Body")!
            .Element(Saml2Namespaces.Saml2P + "ArtifactResponse")!;
    }

    /// <summary>
    /// Verifies the legacy envelope structure: a SOAP <c>Envelope</c> wrapping a protocol
    /// <c>ArtifactResponse</c> with the assertion namespace as its default namespace, the
    /// fixed <c>Issuer</c> literal and a success <c>Status</c>.
    /// </summary>
    [Fact]
    public void Create_produces_the_legacy_soap_envelope_structure()
    {
        var response = ArtifactResponse(builder.Create(CreateMessage(), RequestId));

        Assert.Equal(Saml2Namespaces.Saml2PName, response.Name.NamespaceName);
        Assert.Equal(
            "https://idp.example.com",
            response.Element(Saml2Namespaces.Saml2 + "Issuer")!.Value);
        Assert.Equal(
            "urn:oasis:names:tc:SAML:2.0:status:Success",
            response.Element(Saml2Namespaces.Saml2P + "Status")!
                .Element(Saml2Namespaces.Saml2P + "StatusCode")!
                .Attribute("Value")!.Value);
    }

    /// <summary>
    /// Verifies that each response carries a fresh, non-empty response ID.
    /// </summary>
    [Fact]
    public void Create_uses_a_fresh_response_id()
    {
        var first = ArtifactResponse(builder.Create(CreateMessage(), RequestId)).Attribute("ID")!.Value;
        var second = ArtifactResponse(builder.Create(CreateMessage(), RequestId)).Attribute("ID")!.Value;

        Assert.False(string.IsNullOrEmpty(first));
        Assert.False(string.IsNullOrEmpty(second));
        Assert.NotEqual(first, second);
    }

    /// <summary>
    /// Verifies that the request ID is echoed as <c>InResponseTo</c>.
    /// </summary>
    [Fact]
    public void Create_echoes_the_request_id_as_in_response_to()
    {
        var response = ArtifactResponse(builder.Create(CreateMessage(), RequestId));

        Assert.Equal(RequestId, response.Attribute("InResponseTo")!.Value);
    }

    /// <summary>
    /// Verifies that the <c>IssueInstant</c> uses the SAML 2.0 timestamp form (UTC, whole
    /// seconds) and is close to the current time.
    /// </summary>
    [Fact]
    public void Create_uses_the_saml_timestamp_form()
    {
        var response = ArtifactResponse(builder.Create(CreateMessage(), RequestId));
        var issueInstant = response.Attribute("IssueInstant")!.Value;

        Assert.Matches(Saml2Timestamp, issueInstant);

        var parsed = XmlConvert.ToDateTime(issueInstant, XmlDateTimeSerializationMode.Utc);
        Assert.InRange(parsed, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
    }

    /// <summary>
    /// Verifies that the resolved message XML is embedded verbatim inside the envelope.
    /// </summary>
    [Fact]
    public void Create_embeds_the_message_xml_verbatim()
    {
        var message = CreateMessage();

        var envelope = builder.Create(message, RequestId);

        Assert.Contains(message.ToXml(), envelope);
    }

    /// <summary>
    /// Verifies that a message without a signing certificate is embedded unsigned.
    /// </summary>
    [Fact]
    public void Create_does_not_sign_when_no_certificate_is_set()
    {
        var envelope = builder.Create(CreateMessage(), RequestId);

        Assert.DoesNotContain("Signature", envelope);
    }

    /// <summary>
    /// Verifies the signing branch: a message with a signing certificate is embedded with a
    /// valid enveloped XML signature referencing the message root through its ID.
    /// </summary>
    [Fact]
    public void Create_signs_when_a_certificate_is_set()
    {
        using var certificate = LoadSigningCertificate();
        var message = CreateMessage(certificate);

        var envelope = builder.Create(message, RequestId);

        var response = ArtifactResponse(envelope);
        var messageElement = response.Element(Saml2Namespaces.Saml2P + "LogoutResponse")!;
        Assert.NotNull(messageElement);

        var signature = messageElement.Element(Ds + "Signature")!;
        Assert.NotNull(signature);

        var signedInfo = signature.Element(Ds + "SignedInfo")!;
        Assert.Equal(
            SignedXml.XmlDsigRSASHA256Url,
            signedInfo.Element(Ds + "SignatureMethod")!.Attribute("Algorithm")?.Value);
        Assert.Equal(
            "#" + messageElement.Attribute("ID")!.Value,
            signedInfo.Element(Ds + "Reference")!.Attribute("URI")?.Value);
        Assert.Equal(
            Convert.ToBase64String(certificate.RawData),
            signature.Descendants(Ds + "X509Certificate").Single().Value);

        // Verify the signature actually validates against the signing certificate.
        var doc = XmlHelpers.XmlDocumentFromString(envelope);
        var signedElement = doc.DocumentElement!["Body", Saml2Namespaces.SoapEnvelopeName]!
            ["ArtifactResponse", Saml2Namespaces.Saml2PName]!
            ["LogoutResponse", Saml2Namespaces.Saml2PName]!;
        var signedXml = new SignedXmlWithIdFix(signedElement);
        signedXml.LoadXml(signedElement["Signature", SignedXml.XmlDsigNamespaceUrl]!);
        Assert.True(signedXml.CheckSignature(certificate, verifySignatureOnly: true));
    }

    /// <summary>
    /// Verifies the null-argument guards.
    /// </summary>
    [Fact]
    public void Create_throws_for_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => builder.Create(null!, RequestId));
        Assert.Throws<ArgumentNullException>(() => builder.Create(CreateMessage(), null!));
    }
}
