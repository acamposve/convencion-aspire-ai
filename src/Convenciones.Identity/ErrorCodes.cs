namespace Convenciones.Identity;

/// <summary>
/// The API contract's error codes (<c>docs/architecture/api-contracts.md §2</c>).
/// </summary>
/// <remarks>
/// Fixed here rather than invented per handler: a contract where each endpoint names its own failures
/// is not a contract, it is a set of conventions that drift apart.
/// </remarks>
public static class ErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string MalformedRequest = "malformed_request";
    public const string PayloadTooLarge = "payload_too_large";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string NoProfile = "no_profile";
    public const string AccountInactive = "account_inactive";
    public const string NotFound = "not_found";

    /// <summary>
    /// The document exists and is visible to the caller, but it has no processing run yet. Distinct from
    /// <see cref="NotFound"/> so a client can tell "start the work" from "this document is not yours".
    /// </summary>
    public const string RunNotFound = "run_not_found";
    public const string Conflict = "conflict";
    public const string InvalidState = "invalid_state";
    public const string ConcurrentModification = "concurrent_modification";
    public const string InternalError = "internal_error";

    /// <summary>
    /// The identity provider could not be reached or answered with a server error (#146a). The caller
    /// may retry; nothing was created on this side.
    /// </summary>
    public const string IdentityProviderUnavailable = "identity_provider_unavailable";

    /// <summary>
    /// The identity was created but the platform rows were not, and the compensating delete failed too.
    /// The subject is logged; the operator reconciles it. Never reported as success.
    /// </summary>
    public const string ProvisioningFailed = "provisioning_failed";

    /// <summary>
    /// Invitations are not configured in this deployment (no Supabase Admin API credentials). Distinct
    /// from <see cref="IdentityProviderUnavailable"/>: retrying will not help.
    /// </summary>
    public const string IdentityNotConfigured = "identity_not_configured";
}
