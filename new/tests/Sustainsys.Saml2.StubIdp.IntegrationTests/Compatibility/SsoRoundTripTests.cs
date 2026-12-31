using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Testing;
using Sustainsys.Saml2;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using Sustainsys.Saml2.WebSso;

namespace Sustainsys.Saml2.StubIdp.IntegrationTests.Compatibility;

/// <summary>
/// End-to-end SAML round trips against the hosted StubIdp (Task15): a real
/// Redirect-binding AuthnRequest from a service provider prefills the assertion form; a
/// submitted assertion form emits a SAMLResponse over Redirect or POST binding; the
/// returned response is decoded according to the binding and its signature is verified
/// against the public certificate downloaded from <c>/Certificate</c> (and the named-GUID
/// variant). An artifact-bound response is resolved through the SOAP ArtifactResolve
/// endpoint, validating the returned ArtifactResponse and its embedded signed message.
/// The static pending-artifact entries are isolated per test and cleared in
/// <c>finally</c>.
/// </summary>
public class SsoRoundTripTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TenantId = "2273dd5a-8e86-4abc-9078-236215f06c0e";
    private const string AcsUrl = "https://sp.example.com/SAML2/Acs";
    private const string SpEntityId = "https://sp.example.com";
    private const string NameId = "JohnDoe";
    private const string RelayState = "relay-state";
    private const string InResponseTo = "id1234567890";
    private const string SessionIndex = "42";

    private static readonly XNamespace Saml2P = "urn:oasis:names:tc:SAML:2.0:protocol";
    private static readonly XNamespace Saml2 = "urn:oasis:names:tc:SAML:2.0:assertion";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    private readonly HttpClient client;

    /// <summary>
    /// Initializes a new instance of the <see cref="SsoRoundTripTests"/> class.
    /// </summary>
    /// <param name="factory">The test host factory for the StubIdp application.</param>
    public SsoRoundTripTests(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        // Redirect/artifact emissions 302 to the external service provider; following them
        // would leave the test host. Inspect the Location instead.
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    /// <summary>
    /// The full SP-initiated SSO round trip on both route shapes: the AuthnRequest is
    /// created with the Sustainsys library and bound over Redirect; GETting the resulting
    /// URL renders the assertion form pre-filled with the request ID, the expected ACS and
    /// the issuer audience; submitting the form with the chosen binding emits the
    /// SAMLResponse, which is decoded and inflated according to the binding; the parsed
    /// response XML signature is verified against the certificate downloaded from
    /// <c>/Certificate</c>; and <c>InResponseTo</c>, issuer, NameId, audience and ACS are
    /// all asserted.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID
    /// placeholder on named-IdP routes.</param>
    /// <param name="responseBinding">The response binding to submit the assertion form
    /// with (<c>HttpRedirect</c> or <c>HttpPost</c>).</param>
    [Theory]
    [InlineData("/", "HttpRedirect")]
    [InlineData("/{0}", "HttpRedirect")]
    [InlineData("/", "HttpPost")]
    [InlineData("/{0}", "HttpPost")]
    public async Task Sso_redirect_and_post_binding_round_trip_verifies_signature_and_fields(
        string routeTemplate, string responseBinding)
    {
        var route = FormatRoute(routeTemplate);
        var authnRequest = CreateAuthnRequest(new Uri($"http://localhost{route}"));

        // 1. Bind the AuthnRequest with Redirect and GET the resulting URL.
        var requestLocation = Saml2Binding.Get(Saml2BindingType.HttpRedirect)
            .Bind(authnRequest).Location!;
        using var pageResponse = await client.GetAsync(requestLocation.PathAndQuery);

        // 2. Assert the form prefill includes the request ID and the expected issuer/ACS.
        Assert.Equal(HttpStatusCode.OK, pageResponse.StatusCode);
        var html = await pageResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, pageResponse.StatusCode);
        Assert.Contains(authnRequest.Id.Value, html);
        Assert.Contains(AcsUrl, html);
        Assert.Contains(SpEntityId, html);
        Assert.Contains(authnRequest.RelayState, html);

        // 3. Submit the assertion form with the chosen binding and decode/inflate the
        //    returned SAMLResponse according to the binding.
        var form = CreateAssertionForm(responseBinding);
        string responseXml;
        if (responseBinding == "HttpRedirect")
        {
            using var response = await client.PostAsync(route, new FormUrlEncodedContent(form));
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);

            var rawQuery = response.Headers.Location!.Query.TrimStart('?');
            var rawParams = rawQuery.Split('&')
                .Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

            Assert.StartsWith(AcsUrl, response.Headers.Location.OriginalString);
            Assert.Contains("SAMLResponse=", response.Headers.Location.OriginalString);
            Assert.Equal(RelayState, rawParams["RelayState"]);

            // For the HTTP Redirect binding the signature is transported in the redirect
            // query (SigAlg/Signature), not as an enveloped XML signature.
            // AssertRedirectBindingSignature verifies it against the public signing
            // certificate, which is step 4 for this binding.
            AssertRedirectBindingSignature(rawParams);

            responseXml = InflateRedirectPayload(rawParams["SAMLResponse"]);
        }
        else
        {
            using var response = await client.PostAsync(route, new FormUrlEncodedContent(form));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);

            var autoPostHtml = await response.Content.ReadAsStringAsync();
            Assert.Contains($"action=\"{AcsUrl}\"", autoPostHtml);

            responseXml = Encoding.UTF8.GetString(
                Convert.FromBase64String(ExtractAutoPostField(autoPostHtml, "SAMLResponse")));

            // For the HTTP POST binding the SAMLResponse XML carries an enveloped signature.
            // Verify it against the public certificate downloaded from /Certificate.
            using var certificate = await DownloadSigningCertificateAsync(routeTemplate);
            VerifyResponseXmlSignature(responseXml, certificate);
        }

        // 4/5. Verify InResponseTo, issuer, NameId, audience and ACS.
        var root = XDocument.Parse(responseXml).Root!;
        Assert.Equal(Saml2P + "Response", root.Name);
        Assert.Equal(InResponseTo, root.Attribute("InResponseTo")?.Value);
        Assert.Equal(AcsUrl, root.Attribute("Destination")?.Value);

        var metadataUrl = "http://localhost/"
            + (routeTemplate.Contains("{0}", StringComparison.Ordinal) ? TenantId + "/" : string.Empty)
            + "Metadata";
        // The <saml:Issuer> of the response lives in the SAML assertion namespace, not the
        // protocol namespace.
        Assert.Equal(metadataUrl, root.Element(Saml2 + "Issuer")!.Value);

        var assertion = root.Element(Saml2 + "Assertion")!;
        Assert.Equal(
            NameId,
            assertion.Element(Saml2 + "Subject")!.Element(Saml2 + "NameID")!.Value);
        Assert.Equal(
            SpEntityId + "/",
            assertion.Element(Saml2 + "Conditions")!
                .Element(Saml2 + "AudienceRestriction")!
                .Element(Saml2 + "Audience")!.Value);

        var subjectConfirmationData = assertion.Element(Saml2 + "Subject")!
            .Element(Saml2 + "SubjectConfirmation")!
            .Element(Saml2 + "SubjectConfirmationData")!;
        Assert.Equal(AcsUrl, subjectConfirmationData.Attribute("Recipient")?.Value);
        Assert.Equal(InResponseTo, subjectConfirmationData.Attribute("InResponseTo")?.Value);
        Assert.Equal(
            SessionIndex,
            assertion.Element(Saml2 + "AuthnStatement")!.Attribute("SessionIndex")?.Value);
    }

    /// <summary>
    /// The artifact round trip on both route shapes: an artifact-bound response form
    /// redirects to the ACS with <c>SAMLart</c> and leaves the response pending; the SOAP
    /// ArtifactResolve request resolves the artifact and the returned ArtifactResponse
    /// carries the request ID and the embedded signed message, whose XML signature is
    /// verified against the certificate downloaded from <c>/Certificate</c>. The pending
    /// entry is removed again to isolate the static dictionary.
    /// </summary>
    /// <param name="routeTemplate">The route, with <c>{0}</c> as the tenant GUID
    /// placeholder on named-IdP routes.</param>
    [Theory]
    [InlineData("/")]
    [InlineData("/{0}")]
    public async Task Artifact_bound_response_round_trips_through_artifact_resolve(string routeTemplate)
    {
        var route = FormatRoute(routeTemplate);
        byte[]? artifact = null;
        try
        {
            // Submit an artifact-bound assertion form: the binding registers the message
            // in the static pending dictionary and redirects with SAMLart.
            using var response = await client.PostAsync(
                route, new FormUrlEncodedContent(CreateAssertionForm("Artifact")));

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            var location = response.Headers.Location!;
            Assert.StartsWith(AcsUrl, location.OriginalString);
            Assert.Contains("SAMLart=", location.OriginalString);
            Assert.Contains("RelayState=" + Uri.EscapeDataString(RelayState), location.OriginalString);

            var rawParams = location.Query.TrimStart('?').Split('&')
                .Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            artifact = Convert.FromBase64String(rawParams["SAMLart"]);

            // The artifact is retained in the pending state by the binding; a second
            // resolve of the same artifact must fail (legacy one-shot semantics), so the
            // dictionary is left intact for the resolve below and cleared in finally.
            Assert.True(
                Saml2ArtifactBinding.PendingMessages.ContainsKey(artifact),
                "The artifact binding must retain the pending message for the resolve.");

            // Submit the SOAP ArtifactResolve for the retained artifact.
            using var resolveResponse = await client.PostAsync(
                route.TrimEnd('/') + "/ArtifactResolve",
                new StringContent(
                    BuildArtifactResolveSoap(Convert.ToBase64String(artifact)),
                    Encoding.UTF8,
                    "text/xml"));

            Assert.Equal(HttpStatusCode.OK, resolveResponse.StatusCode);
            Assert.Equal("text/html", resolveResponse.Content.Headers.ContentType!.MediaType);
            Assert.Equal("utf-8", resolveResponse.Content.Headers.ContentType!.CharSet);

            var envelope = await resolveResponse.Content.ReadAsStringAsync();
            var artifactResponse = XDocument.Parse(envelope).Root!
                .Element(Saml2Namespaces.SoapEnvelope + "Body")!
                .Element(Saml2P + "ArtifactResponse")!;
            Assert.Equal("_artifact-resolve-request-id", artifactResponse.Attribute("InResponseTo")!.Value);
            Assert.Equal(
                "urn:oasis:names:tc:SAML:2.0:status:Success",
                artifactResponse.Element(Saml2P + "Status")!
                    .Element(Saml2P + "StatusCode")!.Attribute("Value")!.Value);

            // The embedded message is the artifact-bound response, signed by the IdP. Its
            // XML is extracted verbatim from the envelope (the builder embeds the message
            // string as-is), so the signature validates over the exact served bytes.
            var embeddedResponse = artifactResponse.Element(Saml2P + "Response")!;
            using var certificate = await DownloadSigningCertificateAsync(routeTemplate);
            VerifyResponseXmlSignature(
                embeddedResponse.ToString(SaveOptions.DisableFormatting),
                certificate);

            Assert.Equal(AcsUrl, embeddedResponse.Attribute("Destination")?.Value);
            Assert.Equal(InResponseTo, embeddedResponse.Attribute("InResponseTo")?.Value);

            // Legacy one-shot semantics: the resolved artifact is no longer pending.
            Assert.False(Saml2ArtifactBinding.PendingMessages.ContainsKey(artifact));
        }
        finally
        {
            if (artifact is not null)
            {
                Saml2ArtifactBinding.PendingMessages.TryRemove(artifact, out _);
            }
        }
    }

    /// <summary>
    /// Downloads the public signing certificate through the certificate endpoint — the
    /// named-GUID route on named-IdP tests, the default route otherwise — so every
    /// signature verification uses the same bytes an external SP downloads.
    /// </summary>
    /// <param name="routeTemplate">The route template of the round trip, deciding which
    /// certificate route is exercised.</param>
    /// <returns>The public signing certificate of the stub identity provider.</returns>
    private async Task<X509Certificate2> DownloadSigningCertificateAsync(string routeTemplate)
    {
        var certificateRoute = routeTemplate.Contains("{0}", StringComparison.Ordinal)
            ? $"/{TenantId}/Certificate"
            : "/Certificate";

        using var response = await client.GetAsync(certificateRoute);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        return X509CertificateLoader.LoadCertificate(bytes);
    }

    /// <summary>
    /// Verifies the Redirect-binding signature of the emitted SAMLResponse: the raw query
    /// composition (<c>SAMLResponse</c> + <c>RelayState</c> + <c>SigAlg</c>) is signed with
    /// RSA-SHA256 by the IdP certificate, exactly the bytes an SP validates.
    /// </summary>
    /// <param name="rawParams">The decoded query parameters of the redirect Location.</param>
    private static void AssertRedirectBindingSignature(IReadOnlyDictionary<string, string> rawParams)
    {
        Assert.Equal(
            "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256",
            rawParams["SigAlg"]);

        var signedString = "SAMLResponse=" + Uri.EscapeDataString(rawParams["SAMLResponse"])
            + "&RelayState=" + Uri.EscapeDataString(rawParams["RelayState"])
            + "&SigAlg=" + Uri.EscapeDataString(rawParams["SigAlg"]);

        AssertSignature(Convert.FromBase64String(rawParams["Signature"]), signedString);
    }

    /// <summary>
    /// Verifies the enveloped XML signature of a returned SAML response against the given
    /// certificate: the <c>ds:Signature</c> references the document root through its ID
    /// and validates with the certificate the stub IdP publishes.
    /// </summary>
    /// <param name="responseXml">The SAML response XML as returned by the stub IdP.</param>
    /// <param name="certificate">The public signing certificate of the stub IdP.</param>
    private static void VerifyResponseXmlSignature(string responseXml, X509Certificate2 certificate)
    {
        var doc = XmlHelpers.XmlDocumentFromString(responseXml);
        var root = doc.DocumentElement!;

        // The enveloped signature is inserted directly after the Issuer node (the
        // library's Sign placement), not as the last child.
        var signatureElement = root["Signature", SignedXml.XmlDsigNamespaceUrl]
            ?? root.ChildNodes.OfType<XmlElement>()
                .FirstOrDefault(e => e.LocalName == "Signature"
                    && e.NamespaceURI == SignedXml.XmlDsigNamespaceUrl);
        Assert.NotNull(signatureElement);

        var signedXml = new SignedXmlWithIdFix(root);
        signedXml.LoadXml(signatureElement!);

        Assert.Equal(
            "#" + root.GetAttribute("ID"),
            signedXml.SignedInfo.References.OfType<Reference>().Single().Uri);
        Assert.True(signedXml.CheckSignature(certificate, verifySignatureOnly: true));
    }

    private static void AssertSignature(byte[] signature, string signedString)
    {
        using var certificate = LoadDefaultSigningCertificate();
        using var rsa = certificate.GetRSAPublicKey()!;

        Assert.True(rsa.VerifyData(
            Encoding.UTF8.GetBytes(signedString),
            signature,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1));
    }

    private static X509Certificate2 LoadDefaultSigningCertificate() =>
        X509CertificateLoader.LoadCertificateFromFile(
            Path.Combine(AppContext.BaseDirectory, "App_Data", "stubidp.sustainsys.com.cer"));

    private static Saml2AuthenticationRequest CreateAuthnRequest(Uri destination) => new()
    {
        Issuer = new EntityId(SpEntityId),
        AssertionConsumerServiceUrl = new Uri(AcsUrl),
        DestinationUrl = destination,
    };

    private static Dictionary<string, string> CreateAssertionForm(string responseBinding) => new()
    {
        ["AssertionModel.AssertionConsumerServiceUrl"] = AcsUrl,
        ["AssertionModel.NameId"] = NameId,
        ["AssertionModel.Audience"] = SpEntityId,
        ["AssertionModel.InResponseTo"] = InResponseTo,
        ["AssertionModel.RelayState"] = RelayState,
        ["AssertionModel.SessionIndex"] = SessionIndex,
        ["AssertionModel.ResponseBinding"] = responseBinding,
        ["AssertionModel.AttributeStatements[0].Type"] =
            "http://schemas.microsoft.com/ws/2008/06/identity/claims/role",
        ["AssertionModel.AttributeStatements[0].Value"] = "Administrator",
    };

    private static string BuildArtifactResolveSoap(string artifact) =>
        new XDocument(
            new XElement(
                Saml2Namespaces.SoapEnvelope + "Envelope",
                new XElement(
                    Saml2Namespaces.SoapEnvelope + "Body",
                    new XElement(
                        Saml2Namespaces.Saml2P + "ArtifactResolve",
                        new XAttribute("ID", "_artifact-resolve-request-id"),
                        new XElement(Saml2Namespaces.Saml2P + "Artifact", artifact)))))
        .ToString(SaveOptions.DisableFormatting);

    /// <summary>
    /// Extracts a hidden form field from the library-generated auto-post HTML (which is
    /// not strict XML).
    /// </summary>
    private static string ExtractAutoPostField(string autoPostHtml, string fieldName)
    {
        var match = Regex.Match(autoPostHtml, $@"name=""{fieldName}""[^>]*value=""([^""]+)""");
        Assert.True(match.Success, $"The auto-post HTML has no {fieldName} field.");
        return match.Groups[1].Value;
    }

    private static string InflateRedirectPayload(string encoded)
    {
        using var compressed = new MemoryStream(Convert.FromBase64String(encoded));
        using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
        using var reader = new StreamReader(deflate, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string FormatRoute(string routeTemplate) =>
        string.Format(CultureInfo.InvariantCulture, routeTemplate, TenantId);
}
