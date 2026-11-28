namespace Convenciones.Administration;

/// <summary>
/// The Supabase Auth Admin API, as the provisioning path needs it (#146a, ADR-030).
/// </summary>
/// <remarks>
/// The interface lives here, in the application module, and the HTTP implementation lives in the API
/// host: the orchestration below is testable with a stub, and the privileged key never appears outside
/// the process that already holds it.
/// </remarks>
public interface IAuthAdminClient
{
    /// <summary>Invites an identity, which creates it if needed and sends the email.</summary>
    /// <exception cref="AuthAdminException">
    /// With <c>email_exists</c> when the identity already exists, or <c>provider_unavailable</c> when the
    /// provider fails, so the caller can tell "reuse it" from "retry later".
    /// </exception>
    Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        string redirectTo,
        CancellationToken cancellationToken);

    /// <summary>The subject of an existing identity, or null when there is none.</summary>
    Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Deletes an identity. Used only to compensate a failed provisioning.</summary>
    Task DeleteAsync(Guid subject, CancellationToken cancellationToken);
}

/// <summary>What the provider returned for an invitation: the subject it belongs to.</summary>
public sealed record AuthInvitation(Guid Subject);

/// <summary>
/// A failure of the identity provider, carrying a stable code rather than a provider message.
/// </summary>
public sealed class AuthAdminException : Exception
{
    public const string EmailExists = "email_exists";
    public const string ProviderUnavailable = "provider_unavailable";
    public const string NotConfigured = "not_configured";

    public AuthAdminException(string code, string message, Exception? innerException = null)
        : base(message, innerException) => Code = code;

    /// <summary>One of the constants above. Never a provider-specific string.</summary>
    public string Code { get; }
}
