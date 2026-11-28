using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Convenciones.Administration;
using Convenciones.Api.Infrastructure;
using Shouldly;
using Xunit;

namespace Convenciones.IntegrationTests;

/// <summary>
/// The HTTP client that talks to the Supabase Auth Admin API (#146a).
/// </summary>
/// <remarks>
/// These tests pin the two things that are easy to get wrong and expensive to discover in staging: where
/// the redirect goes (a query parameter, not a body field — otherwise the invitation link lands nowhere),
/// and how a provider answer becomes a stable code, because a provider message can carry configuration
/// detail the caller must never read.
/// </remarks>
public sealed class SupabaseAuthAdminClientTests
{
    [Fact]
    public async Task Invite_sends_the_redirect_as_a_query_parameter_and_returns_the_subject()
    {
        var subject = Guid.NewGuid();
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, $$"""{"id":"{{subject}}","email":"a@b.test"}"""));
        using var client = Client(handler);

        var invitation = await new SupabaseAuthAdminClient(client)
            .InviteAsync("a@b.test", "Persona", "https://app.test/auth/set-password", CancellationToken.None);

        invitation.Subject.ShouldBe(subject);

        var request = handler.Requests[0];
        request.Method.ShouldBe(HttpMethod.Post);
        // The full path, not just the suffix: /auth/v1/admin/invite answers 404 (staging proved it).
        request.PathAndQuery.ShouldStartWith("/auth/v1/invite?redirect_to=");
        request.PathAndQuery.ShouldContain(Uri.EscapeDataString("https://app.test/auth/set-password"));
        request.Body.ShouldContain("a@b.test");
        request.Body.ShouldContain("display_name");
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task An_existing_email_is_reported_as_email_exists(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => Empty(status));
        using var client = Client(handler);

        var failure = await Should.ThrowAsync<AuthAdminException>(
            () => new SupabaseAuthAdminClient(client)
                .InviteAsync("dup@b.test", null, "https://app.test/auth/set-password", CancellationToken.None));

        failure.Code.ShouldBe(AuthAdminException.EmailExists);
    }

    [Fact]
    public async Task A_provider_error_is_reported_as_unavailable_without_its_message()
    {
        // A provider body can quote configuration; the exception must not carry it.
        var handler = new StubHandler(_ => Json(HttpStatusCode.InternalServerError, "{\"msg\":\"db password wrong\"}"));
        using var client = Client(handler);

        var failure = await Should.ThrowAsync<AuthAdminException>(
            () => new SupabaseAuthAdminClient(client)
                .InviteAsync("x@b.test", null, "https://app.test/auth/set-password", CancellationToken.None));

        failure.Code.ShouldBe(AuthAdminException.ProviderUnavailable);
        failure.Message.ShouldNotContain("password");
    }

    [Fact]
    public async Task A_404_from_the_provider_is_a_failure_not_a_silent_success()
    {
        // This is what staging did when the client called /auth/v1/admin/invite: the route does not
        // exist, so the provider answers 404. It must surface, and it must not look like an invitation.
        var handler = new StubHandler(_ => Empty(HttpStatusCode.NotFound));
        using var client = Client(handler);

        var failure = await Should.ThrowAsync<AuthAdminException>(
            () => new SupabaseAuthAdminClient(client)
                .InviteAsync("x@b.test", null, "https://app.test/auth/set-password", CancellationToken.None));

        failure.Code.ShouldBe(AuthAdminException.ProviderUnavailable);
        failure.Message.ShouldContain("404");
    }

    [Fact]
    public async Task The_subject_lookup_requires_an_exact_email_match()
    {
        var wanted = Guid.NewGuid();
        var other = Guid.NewGuid();

        var handler = new StubHandler(_ => Json(
            HttpStatusCode.OK,
            $$"""
            {"users":[
                {"id":"{{other}}","email":"ana@b.test"},
                {"id":"{{wanted}}","email":"ana.maria@b.test"}
            ]}
            """));

        using var client = Client(handler);

        var found = await new SupabaseAuthAdminClient(client)
            .FindSubjectByEmailAsync("ana.maria@b.test", CancellationToken.None);

        found.ShouldBe(wanted);
        handler.Requests[0].PathAndQuery.ShouldStartWith("/auth/v1/admin/users?");
    }

    [Fact]
    public async Task The_subject_lookup_returns_null_when_there_is_no_match()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "{\"users\":[{\"id\":\"" + Guid.NewGuid() + "\",\"email\":\"otra@b.test\"}]}"));
        using var client = Client(handler);

        var found = await new SupabaseAuthAdminClient(client)
            .FindSubjectByEmailAsync("nadie@b.test", CancellationToken.None);

        found.ShouldBeNull();
    }

    [Fact]
    public async Task Deleting_an_identity_that_is_already_gone_is_success()
    {
        var handler = new StubHandler(_ => Empty(HttpStatusCode.NotFound));
        using var client = Client(handler);

        await new SupabaseAuthAdminClient(client).DeleteAsync(Guid.NewGuid(), CancellationToken.None);

        handler.Requests[0].Method.ShouldBe(HttpMethod.Delete);
        handler.Requests[0].PathAndQuery.ShouldStartWith("/auth/v1/admin/users/");
    }

    [Fact]
    public async Task Deleting_an_identity_that_fails_raises_so_the_caller_can_report_an_orphan()
    {
        var handler = new StubHandler(_ => Empty(HttpStatusCode.InternalServerError));
        using var client = Client(handler);

        var failure = await Should.ThrowAsync<AuthAdminException>(
            () => new SupabaseAuthAdminClient(client).DeleteAsync(Guid.NewGuid(), CancellationToken.None));

        failure.Code.ShouldBe(AuthAdminException.ProviderUnavailable);
    }

    private static HttpClient Client(StubHandler handler) =>
        new(handler) { BaseAddress = new Uri("https://project.test/auth/v1/") };

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Empty(HttpStatusCode status) => new(status) { Content = new StringContent(string.Empty) };

    private sealed record CapturedRequest(HttpMethod Method, string PathAndQuery, string Body);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add(new CapturedRequest(request.Method, request.RequestUri!.PathAndQuery, body));

            return responder(request);
        }
    }
}
