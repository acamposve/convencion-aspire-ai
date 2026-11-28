using Microsoft.EntityFrameworkCore;

namespace Convenciones.Administration;

/// <summary>
/// Provisioning a user through an invitation (#146a, ADR-030): identity first, platform rows second,
/// with a compensating delete when the second step fails.
/// </summary>
/// <remarks>
/// <para>
/// The order is forced: the platform rows need the subject, and the subject comes from the provider.
/// That leaves a window where an identity exists without an account; the compensation closes it, and if
/// the compensation itself fails, the subject is reported so the endpoint can log it as
/// <c>identity_orphan</c> instead of pretending nothing happened.
/// </para>
/// <para>
/// A subject that already existed is never deleted: this handler removes only what it created.
/// </para>
/// <para>
/// No password is accepted, generated or returned. The user sets it in the application after opening
/// the invitation.
/// </para>
/// </remarks>
public sealed class InviteUserHandler(IAuthAdminClient auth, CreateUserHandler createUser)
{
    public async Task<InvitationResult> HandleAsync(
        InviteUserRequest request,
        Guid actorId,
        Guid? actorCompanyId,
        string redirectTo,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CompanyId is not { } companyId)
        {
            return new InvitationResult(
                InvitationOutcome.CompanyRequired,
                Detail: "companyId is required.");
        }

        // Bounded by the caller's own company, for every role: user.manage administers accounts, not
        // tenancy (ADR-030).
        if (actorCompanyId != companyId)
        {
            return new InvitationResult(
                InvitationOutcome.CompanyNotAllowed,
                Detail: "You can only invite users into your own company.");
        }

        var email = request.Email?.Trim();
        var displayName = request.DisplayName?.Trim();

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(displayName))
        {
            return new InvitationResult(
                InvitationOutcome.Validation,
                Detail: "Email and display name are required.");
        }

        Guid subject;
        var createdHere = false;

        try
        {
            var invitation = await auth
                .InviteAsync(email, displayName, redirectTo, cancellationToken)
                .ConfigureAwait(false);

            subject = invitation.Subject;
            createdHere = true;
        }
        catch (AuthAdminException failure) when (failure.Code == AuthAdminException.EmailExists)
        {
            // The identity exists but may not have an account: reuse it instead of failing the operator
            // for a retry that already half-happened.
            var existing = await auth
                .FindSubjectByEmailAsync(email, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not { } found)
            {
                return new InvitationResult(
                    InvitationOutcome.ProviderUnavailable,
                    Detail: "The identity already exists but its subject could not be read.");
            }

            subject = found;
        }
        catch (AuthAdminException failure) when (failure.Code == AuthAdminException.NotConfigured)
        {
            return new InvitationResult(
                InvitationOutcome.IdentityNotConfigured,
                Detail: "Invitations are not configured in this deployment.");
        }
        catch (AuthAdminException failure)
        {
            return new InvitationResult(
                InvitationOutcome.ProviderUnavailable,
                Detail: failure.Message);
        }

        AdministrationCommandResult provisioned;

        try
        {
            provisioned = await createUser
                .HandleAsync(
                    new CreateUserRequest(
                        subject,
                        email,
                        displayName,
                        request.Phone,
                        companyId,
                        request.RoleKeys,
                        request.IsBlocked,
                        request.ExpiresOn),
                    actorId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new InvitationResult(
                InvitationOutcome.AlreadyProvisioned,
                Detail: "That subject is already provisioned.");
        }

        if (provisioned.Status is AdministrationCommandStatus.Created && provisioned.User is not null)
        {
            return new InvitationResult(InvitationOutcome.Invited, provisioned.User);
        }

        if (provisioned.Status is AdministrationCommandStatus.Conflict)
        {
            return new InvitationResult(
                InvitationOutcome.AlreadyProvisioned,
                Detail: provisioned.Detail ?? "That subject is already provisioned.");
        }

        if (createdHere)
        {
            try
            {
                await auth.DeleteAsync(subject, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Not swallowed: the caller must know an identity is loose in the provider.
                return new InvitationResult(
                    InvitationOutcome.ProvisioningFailed,
                    Detail:
                        "The identity was created, the account was not, and the identity could not be "
                        + "removed. An operator has to reconcile it.",
                    OrphanSubject: subject);
            }
        }

        return new InvitationResult(
            InvitationOutcome.Validation,
            Detail: provisioned.Detail ?? "The account could not be provisioned.");
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException { SqlState: "23505" };
}
