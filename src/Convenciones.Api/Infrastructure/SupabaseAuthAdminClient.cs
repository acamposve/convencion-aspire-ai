using System.Net;
using System.Net.Http.Json;
using Convenciones.Administration;

namespace Convenciones.Api.Infrastructure;

/// <summary>
/// The Supabase Auth Admin API, called from the server with the project key (#146a, ADR-030).
/// </summary>
/// <remarks>
/// <para>
/// The base address and the credential are set once, in <c>Program.cs</c>; this class never sees a
/// secret it was not handed and never logs one. Provider messages are not surfaced: they are mapped to
/// a stable code, because a provider string can carry configuration detail the caller must not read.
/// </para>
/// <para>
/// Only three operations exist because only three are needed: invite, look up a subject by email (to
/// reuse an identity a previous attempt created), and delete (to compensate a failed provisioning).
/// </para>
/// <para>
/// The routes are not uniform and that is not a mistake: the server's base path is
/// <c>{url}/auth/v1/</c>, the invitation is <c>POST /invite</c>, and only the user endpoints carry the
/// <c>admin</c> prefix (<c>/admin/users</c>). Pointing the invite at <c>/admin/invite</c> answers 404,
/// which is exactly what staging did before this was fixed.
/// </para>
/// </remarks>
public sealed class SupabaseAuthAdminClient(HttpClient client) : IAuthAdminClient
{
    public async Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        string redirectTo,
        CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?> { ["email"] = email };

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            payload["data"] = new Dictionary<string, object?> { ["display_name"] = displayName };
        }

        // GoTrue takes the redirect as a query parameter on the invite route, not in the body.
        var route = $"invite?redirect_to={Uri.EscapeDataString(redirectTo)}";

        using var response = await client
            .PostAsJsonAsync(route, payload, cancellationToken)
            .ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            var user = await response
                .Content.ReadFromJsonAsync<SupabaseUser>(cancellationToken)
                .ConfigureAwait(false);

            return user?.Id is { } subject
                ? new AuthInvitation(subject)
                : throw new AuthAdminException(
                    AuthAdminException.ProviderUnavailable,
                    "El proveedor de identidad respondió sin un subject.");
        }

        var code = (int)response.StatusCode;

        if (code is 409 or 422)
        {
            throw new AuthAdminException(
                AuthAdminException.EmailExists,
                "El correo ya está registrado en el proveedor de identidad.");
        }

        throw new AuthAdminException(
            AuthAdminException.ProviderUnavailable,
            $"El proveedor de identidad respondió {code}.");
    }

    public async Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken)
    {
        using var response = await client
            .GetAsync($"admin/users?filter={Uri.EscapeDataString(email)}&per_page=50", cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new AuthAdminException(
                AuthAdminException.ProviderUnavailable,
                $"El proveedor de identidad respondió {(int)response.StatusCode}.");
        }

        var page = await response
            .Content.ReadFromJsonAsync<SupabaseUserPage>(cancellationToken)
            .ConfigureAwait(false);

        // The filter is a search, not an equality: the match is confirmed here so a substring hit never
        // provisions the wrong identity.
        return page?.Users?
            .FirstOrDefault(candidate =>
                string.Equals(candidate.Email, email, StringComparison.OrdinalIgnoreCase))
            ?.Id;
    }

    public async Task DeleteAsync(Guid subject, CancellationToken cancellationToken)
    {
        using var response = await client
            .DeleteAsync($"admin/users/{subject}", cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NotFound)
        {
            return; // already gone: the compensation's intent is satisfied
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new AuthAdminException(
                AuthAdminException.ProviderUnavailable,
                $"El proveedor de identidad respondió {(int)response.StatusCode} al eliminar.");
        }
    }

    private sealed record SupabaseUser(Guid Id, string? Email);

    private sealed record SupabaseUserPage(IReadOnlyList<SupabaseUser>? Users);
}

/// <summary>
/// Used when the deployment has no Admin API credentials. Every call fails with a code the endpoint maps
/// to 503: retrying will not help, and the screen can say so instead of showing a generic error.
/// </summary>
public sealed class NullAuthAdminClient : IAuthAdminClient
{
    public Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        string redirectTo,
        CancellationToken cancellationToken) => throw NotConfigured();

    public Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken) =>
        throw NotConfigured();

    public Task DeleteAsync(Guid subject, CancellationToken cancellationToken) => throw NotConfigured();

    private static AuthAdminException NotConfigured() =>
        new(
            AuthAdminException.NotConfigured,
            "Invitations need Supabase:Url (or Documents:SupabaseUrl) and Supabase:Key "
            + "(or Documents:SupabaseSecretKey) in the API environment.");
}
