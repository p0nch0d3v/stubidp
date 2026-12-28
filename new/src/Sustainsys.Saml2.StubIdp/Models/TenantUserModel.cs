namespace Sustainsys.Saml2.StubIdp.Models;

/// <summary>
/// A single pre-filled user entry of a tenant's <c>UserList</c> configuration, backing the
/// user picker of the assertion form on the home page. The legacy application consumed these
/// entries directly from the <c>Manage/CurrentConfiguration</c> JSON in
/// <c>Scripts/ViewIndex.js</c> (select2 + mustache); the Blazor user picker binds them through
/// this model instead.
/// </summary>
public class TenantUserModel
{
    /// <summary>
    /// Gets or sets the display name of the user shown in the picker list.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// Gets or sets the description shown below the picker when the user is selected.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the assertion values (NameId and attribute statements) filled into the
    /// form when the user is selected.
    /// </summary>
    public AssertionModel? Assertion { get; set; }
}
