using System.Globalization;
using Microsoft.IdentityModel.Tokens.Saml2;
using Sustainsys.Saml2;
using Sustainsys.Saml2.Saml2P;

namespace Sustainsys.Saml2.StubIdp.Services;

/// <summary>
/// Builds the SOAP <c>ArtifactResponse</c> envelope for a resolved SAML artifact. Port of the
/// response construction in the legacy <c>ArtifactResolveController</c>
/// (<c>legacy/Sustainsys.Saml2.StubIdp/Controllers/ArtifactResolveController.cs</c>): the
/// pending message is serialized with <see cref="ISaml2Message.ToXml"/>, optionally signed with
/// its own signing certificate, and wrapped in the exact legacy response envelope.
/// </summary>
/// <remarks>
/// The embedded message XML is inserted verbatim (never normalized or reformatted) and the
/// issuer literal <c>https://idp.example.com</c> is preserved for character-for-character
/// parity with the legacy output.
/// </remarks>
public class ArtifactResponseBuilder
{
    private const string ResponseFormatString =
@"<SOAP-ENV:Envelope
    xmlns:SOAP-ENV=""http://schemas.xmlsoap.org/soap/envelope/"">
    <SOAP-ENV:Body>
        <samlp:ArtifactResponse
            xmlns:samlp=""urn:oasis:names:tc:SAML:2.0:protocol""
            xmlns=""urn:oasis:names:tc:SAML:2.0:assertion""
            ID=""{0}"" Version=""2.0""
            InResponseTo = ""{1}""
            IssueInstant = ""{2}"">
            <Issuer>https://idp.example.com</Issuer>
            <samlp:Status>
                <samlp:StatusCode Value = ""urn:oasis:names:tc:SAML:2.0:status:Success"" />
            </samlp:Status>
            {3}
        </samlp:ArtifactResponse>
    </SOAP-ENV:Body>
</SOAP-ENV:Envelope>";

    /// <summary>
    /// Builds the <c>ArtifactResponse</c> SOAP envelope for the given resolved message.
    /// </summary>
    /// <param name="message">The resolved SAML message to embed in the response.</param>
    /// <param name="requestId">The ID of the incoming <c>ArtifactResolve</c> request, echoed as
    /// the <c>InResponseTo</c> attribute.</param>
    /// <returns>The complete SOAP envelope XML.</returns>
    /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
    public string Create(ISaml2Message message, string requestId)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(requestId);

        var xml = message.ToXml();

        if (message.SigningCertificate != null)
        {
            var xmlDoc = XmlHelpers.XmlDocumentFromString(xml);
            xmlDoc.Sign(message.SigningCertificate, true);
            xml = xmlDoc.OuterXml;
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            ResponseFormatString,
            new Saml2Id().Value,
            requestId,
            DateTime.UtcNow.ToSaml2DateTimeString(),
            xml);
    }
}
