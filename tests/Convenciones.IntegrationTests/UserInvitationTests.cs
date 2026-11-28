using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Convenciones.Administration;
using Shouldly;
using Xunit;

namespace Convenciones.IntegrationTests;

/// <summary>
/// Inviting a user from the application (#146a, ADR-030): the API creates the identity, the user sets
/// the password, and nothing in the path accepts, generates or returns a credential.
/// </summary>
/// <remarks>
/// Every case runs against a stubbed provider, so no test reaches a real Supabase project. The
/// interesting ones are the failures: a compensating delete that runs, one that does not, and a provider
/// that already has the email.
/// </remarks>
[Collection(IdentityCollection.Name)]
public sealed class UserInvitationTests(IdentityFixture fixture)
{
    private const string SiteUrl = "https://invitations.test";

    // From IdentityFixture: an administrator of the first company, with user.manage.
    private static readonly Guid InviterId = new("a1000000-0000-0000-0000-000000000001");
    private static readonly Guid InviterCompany = new("a2000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherCompany = new("a2000000-0000-0000-0000-000000000002");

    [Fact]
    public async Task Invitation_provisions_the_account_with_the_subject_from_the_provider()
    {
        var auth = new FakeAuthAdminClient();
        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"invited-{Guid.NewGuid():N}@example.test",
                "Invited Person",
                null,
                InviterCompany,
                ["editor"],
                null,
                null));

        response.StatusCode.ShouldBe(
            HttpStatusCode.Created,
            await response.Content.ReadAsStringAsync());

        var created = await response.Content.ReadFromJsonAsync<InvitationResponse>();
        created.ShouldNotBeNull();
        created!.Invitation.ShouldBe("sent");
        created.User.Id.ShouldBe(auth.NextSubject);
        created.User.CompanyId.ShouldBe(InviterCompany);
        created.User.Roles.ShouldContain("editor");

        auth.InvitedEmails.Count.ShouldBe(1);
        auth.Redirects[0].ShouldBe($"{SiteUrl}/auth/set-password");
    }

    [Fact]
    public async Task Invitation_is_bounded_to_the_callers_company()
    {
        var auth = new FakeAuthAdminClient();
        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                "foreign@example.test",
                "Foreign",
                null,
                OtherCompany,
                ["editor"],
                null,
                null));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadCodeAsync(response)).ShouldBe("forbidden");
        auth.InvitedEmails.ShouldBeEmpty();
    }

    [Fact]
    public async Task Invitation_without_a_company_is_rejected_before_creating_an_identity()
    {
        var auth = new FakeAuthAdminClient();
        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest("no-company@example.test", "No Company", null, null, ["editor"], null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadCodeAsync(response)).ShouldBe("validation_failed");
        auth.InvitedEmails.ShouldBeEmpty();
    }

    [Fact]
    public async Task Invitation_reuses_an_identity_the_provider_already_has()
    {
        var auth = new FakeAuthAdminClient { InviteThrowsEmailExists = true };
        var email = $"existing-{Guid.NewGuid():N}@example.test";
        auth.Existing[email] = Guid.NewGuid();

        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(email, "Existing", null, InviterCompany, ["editor"], null, null));

        response.StatusCode.ShouldBe(
            HttpStatusCode.Created,
            await response.Content.ReadAsStringAsync());

        var created = await response.Content.ReadFromJsonAsync<InvitationResponse>();
        created!.User.Id.ShouldBe(auth.Existing[email]);

        // An identity this call did not create is never deleted.
        auth.Deleted.ShouldBeEmpty();
    }

    [Fact]
    public async Task Failed_provisioning_removes_the_identity_it_just_created()
    {
        var auth = new FakeAuthAdminClient();
        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"unknown-role-{Guid.NewGuid():N}@example.test",
                "Unknown Role",
                null,
                InviterCompany,
                ["ghost"],
                null,
                null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadCodeAsync(response)).ShouldBe("validation_failed");

        auth.Deleted.ShouldBe([auth.NextSubject]);
    }

    [Fact]
    public async Task Failed_compensation_is_reported_as_an_orphan_not_as_success()
    {
        var auth = new FakeAuthAdminClient { DeleteThrows = true };
        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"orphan-{Guid.NewGuid():N}@example.test",
                "Orphan",
                null,
                InviterCompany,
                ["ghost"],
                null,
                null));

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        (await ReadCodeAsync(response)).ShouldBe("provisioning_failed");
        auth.Deleted.ShouldBe([auth.NextSubject]);
    }

    [Fact]
    public async Task Invitation_answers_409_when_the_subject_is_already_provisioned()
    {
        var auth = new FakeAuthAdminClient();
        using var client = Client(InviterId, auth);

        // Same subject the provider will return: the account already exists.
        var first = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"twice-{Guid.NewGuid():N}@example.test",
                "Twice",
                null,
                InviterCompany,
                ["editor"],
                null,
                null));
        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());

        var second = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"twice-2-{Guid.NewGuid():N}@example.test",
                "Twice Again",
                null,
                InviterCompany,
                ["editor"],
                null,
                null));

        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadCodeAsync(second)).ShouldBe("conflict");
    }

    [Fact]
    public async Task Provider_outage_is_a_502_and_creates_no_account()
    {
        var auth = new FakeAuthAdminClient { InviteThrowsUnavailable = true };
        using var client = Client(InviterId, auth);

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"outage-{Guid.NewGuid():N}@example.test",
                "Outage",
                null,
                InviterCompany,
                ["editor"],
                null,
                null));

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        (await ReadCodeAsync(response)).ShouldBe("identity_provider_unavailable");
        auth.Deleted.ShouldBeEmpty();
    }

    [Fact]
    public async Task Invitation_without_a_site_url_is_not_configured()
    {
        var auth = new FakeAuthAdminClient();
        using var factory = new ApiFactory(fixture.ConnectionString, auth: auth);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestAuth.Token(InviterId));

        var response = await client.PostAsJsonAsync(
            new Uri("/users/invitations", UriKind.Relative),
            new InviteUserRequest(
                $"unconfigured-{Guid.NewGuid():N}@example.test",
                "Unconfigured",
                null,
                InviterCompany,
                ["editor"],
                null,
                null));

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ReadCodeAsync(response)).ShouldBe("identity_not_configured");
        auth.InvitedEmails.ShouldBeEmpty();
    }

    private HttpClient Client(Guid subject, IAuthAdminClient auth)
    {
        var factory = new ApiFactory(
            fixture.ConnectionString,
            auth: auth,
            settings: new Dictionary<string, string> { ["Supabase:SiteUrl"] = SiteUrl });

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestAuth.Token(subject));

        return client;
    }

    private static async Task<string?> ReadCodeAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        return problem is not null && problem.TryGetValue("code", out var code)
            ? code?.ToString()
            : null;
    }
}

/// <summary>
/// The provider, stubbed. Keeps no secrets and reaches no network: what the tests assert is the
/// orchestration's behaviour around each answer.
/// </summary>
internal sealed class FakeAuthAdminClient : IAuthAdminClient
{
    public List<string> InvitedEmails { get; } = [];

    public List<string> Redirects { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public Dictionary<string, Guid> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Guid NextSubject { get; } = Guid.NewGuid();

    public bool InviteThrowsEmailExists { get; init; }

    public bool InviteThrowsUnavailable { get; init; }

    public bool DeleteThrows { get; init; }

    public Task<AuthInvitation> InviteAsync(
        string email,
        string? displayName,
        string redirectTo,
        CancellationToken cancellationToken)
    {
        InvitedEmails.Add(email);
        Redirects.Add(redirectTo);

        if (InviteThrowsUnavailable)
        {
            throw new AuthAdminException(AuthAdminException.ProviderUnavailable, "stubbed outage");
        }

        if (InviteThrowsEmailExists)
        {
            throw new AuthAdminException(AuthAdminException.EmailExists, "stubbed duplicate");
        }

        Existing[email] = NextSubject;
        return Task.FromResult(new AuthInvitation(NextSubject));
    }

    public Task<Guid?> FindSubjectByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Existing.TryGetValue(email, out var subject) ? subject : (Guid?)null);

    public Task DeleteAsync(Guid subject, CancellationToken cancellationToken)
    {
        Deleted.Add(subject);

        return DeleteThrows
            ? throw new AuthAdminException(AuthAdminException.ProviderUnavailable, "stubbed delete failure")
            : Task.CompletedTask;
    }
}
