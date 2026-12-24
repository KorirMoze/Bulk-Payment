using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using PayRail.Api.Contracts.Identity;
using PayRail.Application.Identity;
using PayRail.Domain.Enums;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Api;

/// <summary>
/// Users, roles, sign-in, API keys and the audit log (§11.6.2) through the real API host: who may call, what their
/// roles allow, and that every admin action leaves an append-only audit row.
/// </summary>
public sealed class AuthApiTests(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Email(string who) => $"{who}-{Guid.NewGuid():N}@example.com";

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, Ct);

    [Fact]
    public async Task Sign_in_returns_a_token_that_identifies_the_user_and_their_permissions()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var email = Email("uploader");
        var userId = await factory.SeedUserAsync(PayRailApiFactory.TenantA, email, UserRole.Uploader);

        using var client = await factory.SignedInClientAsync(email.ToUpperInvariant());
        var me = (await client.GetFromJsonAsync<CurrentUserResponse>("/api/v1/me", Json, Ct))!;

        Assert.Equal(userId, me.UserId);
        Assert.Equal(PayRailApiFactory.TenantA, me.TenantId);
        Assert.Equal(email, me.Email);
        Assert.Equal(["Uploader"], me.Roles);
        Assert.Equal(["ViewPayouts", "CreateBatches"], me.Permissions);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var email = Email("someone");
        await factory.SeedUserAsync(PayRailApiFactory.TenantA, email, UserRole.Viewer);
        using var client = factory.CreateClient();

        using var wrongPassword = await SignInAsync(client, email, "not the password at all");
        using var unknownEmail = await SignInAsync(client, Email("nobody"), "not the password at all");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var a = await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        var b = await unknownEmail.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        Assert.Equal(SignInHandler.FailureMessage, a!.Detail);
        Assert.Equal(a.Detail, b!.Detail);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_against_the_right_password()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var email = Email("target");
        var userId = await factory.SeedUserAsync(PayRailApiFactory.TenantA, email, UserRole.Viewer);
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            using var wrong = await SignInAsync(client, email, "wrong password " + i);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var right = await SignInAsync(client, email, PayRailApiFactory.UserPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, right.StatusCode);

        var lockouts = await postgres.ScalarAsync<long>(
            $"SELECT count(*) FROM audit_log WHERE target_id = '{userId}' AND action = 'user.locked_out'", factory.Db);
        Assert.Equal(1, lockouts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-jwt")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl")]
    public async Task Requests_without_valid_credentials_get_401(string? bearer)
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        using var client = factory.CreateClient();
        if (bearer is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        using var response = await client.GetAsync("/api/v1/payout-batches", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Handlers_enforce_roles()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var viewer = Email("viewer");
        var admin = Email("admin");
        await factory.SeedUserAsync(PayRailApiFactory.TenantA, viewer, UserRole.Viewer);
        await factory.SeedUserAsync(PayRailApiFactory.TenantA, admin, UserRole.Admin);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        using var viewerClient = await factory.SignedInClientAsync(viewer);
        using var adminClient = await factory.SignedInClientAsync(admin);

        // A viewer can read but not upload; an admin manages people but cannot upload either.
        Assert.Equal(HttpStatusCode.OK, (await viewerClient.GetAsync("/api/v1/payout-batches", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostBatchAsync(viewerClient, accountId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/v1/users", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostBatchAsync(adminClient, accountId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/users", Ct)).StatusCode);
    }

    [Fact]
    public async Task An_admin_manages_people_and_every_change_is_audited()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var admin = Email("admin");
        var adminId = await factory.SeedUserAsync(PayRailApiFactory.TenantA, admin, UserRole.Admin);
        using var adminClient = await factory.SignedInClientAsync(admin);
        var email = Email("new-approver");

        using var created = await adminClient.PostAsJsonAsync(
            "/api/v1/users", new { email, displayName = "New Approver", roles = new[] { "approver" }, initialPassword = PayRailApiFactory.UserPassword }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var user = (await created.Content.ReadFromJsonAsync<UserResponse>(Json, Ct))!;
        Assert.Equal(["Approver"], user.Roles);

        using var duplicate = await adminClient.PostAsJsonAsync(
            "/api/v1/users", new { email, displayName = "Again", roles = new[] { "Viewer" }, initialPassword = PayRailApiFactory.UserPassword }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var badRole = await adminClient.PostAsJsonAsync(
            "/api/v1/users", new { email = Email("x"), displayName = "X", roles = new[] { "Superuser" }, initialPassword = PayRailApiFactory.UserPassword }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);

        // The new person signs in, then loses access the moment they are deactivated.
        using var userClient = await factory.SignedInClientAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await userClient.GetAsync("/api/v1/me", Ct)).StatusCode);

        using var roles = await adminClient.PutAsJsonAsync($"/api/v1/users/{user.Id}/roles", new { roles = new[] { "Approver", "Viewer" } }, Ct);
        Assert.Equal(HttpStatusCode.OK, roles.StatusCode);
        var me = (await userClient.GetFromJsonAsync<CurrentUserResponse>("/api/v1/me", Json, Ct))!;
        Assert.Equal(["Approver", "Viewer"], me.Roles);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/v1/users/{user.Id}/deactivate", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await userClient.GetAsync("/api/v1/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateClient(), email, PayRailApiFactory.UserPassword)).StatusCode);

        // Admins cannot lock themselves out.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await adminClient.PostAsync($"/api/v1/users/{adminId}/deactivate", null, Ct)).StatusCode);
        using var dropOwnAdmin = await adminClient.PutAsJsonAsync($"/api/v1/users/{adminId}/roles", new { roles = new[] { "Viewer" } }, Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dropOwnAdmin.StatusCode);

        var actions = await postgres.ScalarAsync<string>(
            $"SELECT string_agg(action, ',' ORDER BY occurred_on_utc, id) FROM audit_log WHERE target_id = '{user.Id}' AND actor_id = '{adminId}'", factory.Db);
        Assert.Equal("user.created,user.roles_changed,user.deactivated", actions);
        var rolesAfter = await postgres.ScalarAsync<string>(
            $"SELECT after::text FROM audit_log WHERE target_id = '{user.Id}' AND action = 'user.roles_changed'", factory.Db);
        Assert.Contains("\"Viewer\"", rolesAfter, StringComparison.Ordinal);

        await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"UPDATE audit_log SET action = 'x' WHERE target_id = '{user.Id}'", factory.Db));
        await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"DELETE FROM audit_log WHERE target_id = '{user.Id}'", factory.Db));
    }

    [Fact]
    public async Task An_issued_api_key_acts_with_its_roles_until_revoked()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var admin = Email("admin");
        await factory.SeedUserAsync(PayRailApiFactory.TenantA, admin, UserRole.Admin);
        using var adminClient = await factory.SignedInClientAsync(admin);

        using var approverKey = await adminClient.PostAsJsonAsync("/api/v1/api-keys", new { name = "robot", roles = new[] { "Approver" } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, approverKey.StatusCode);

        using var created = await adminClient.PostAsJsonAsync("/api/v1/api-keys", new { name = "payroll export", roles = new[] { "Viewer" } }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var key = (await created.Content.ReadFromJsonAsync<CreatedApiKeyResponse>(Json, Ct))!;
        Assert.StartsWith(ApiKeyHash.Prefix, key.Key, StringComparison.Ordinal);
        Assert.StartsWith(key.ApiKey.KeyPrefix, key.Key, StringComparison.Ordinal);

        using var keyClient = factory.ClientFor(key.Key);
        Assert.Equal(HttpStatusCode.OK, (await keyClient.GetAsync("/api/v1/payout-batches", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await keyClient.GetAsync("/api/v1/api-keys", Ct)).StatusCode);

        var listed = (await adminClient.GetFromJsonAsync<List<ApiKeyResponse>>("/api/v1/api-keys", Json, Ct))!;
        Assert.Contains(listed, k => k.Id == key.ApiKey.Id && k.RevokedOnUtc is null);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/v1/api-keys/{key.ApiKey.Id}/revoke", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await keyClient.GetAsync("/api/v1/payout-batches", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await adminClient.PostAsync($"/api/v1/api-keys/{key.ApiKey.Id}/revoke", null, Ct)).StatusCode);

        var keyHashStored = await postgres.ScalarAsync<string>($"SELECT key_sha256 FROM api_keys WHERE id = '{key.ApiKey.Id}'", factory.Db);
        Assert.Equal(ApiKeyHash.Compute(key.Key), keyHashStored);
    }

    [Fact]
    public async Task An_admin_cannot_see_or_change_another_tenants_people()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var adminB = Email("admin-b");
        var userA = await factory.SeedUserAsync(PayRailApiFactory.TenantA, Email("user-a"), UserRole.Uploader);
        await factory.SeedUserAsync(PayRailApiFactory.TenantB, adminB, UserRole.Admin);
        using var client = await factory.SignedInClientAsync(adminB);

        var users = (await client.GetFromJsonAsync<List<UserResponse>>("/api/v1/users", Json, Ct))!;
        Assert.DoesNotContain(users, u => u.Id == userA);

        using var roles = await client.PutAsJsonAsync($"/api/v1/users/{userA}/roles", new { roles = new[] { "Admin" } }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, roles.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/v1/users/{userA}/deactivate", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_person_changes_their_own_password()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var email = Email("viewer");
        await factory.SeedUserAsync(PayRailApiFactory.TenantA, email, UserRole.Viewer);
        using var client = await factory.SignedInClientAsync(email);
        const string newPassword = "a brand new passphrase";

        using var wrongCurrent = await client.PostAsJsonAsync("/api/v1/me/password", new { currentPassword = "nope", newPassword }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);
        using var tooShort = await client.PostAsJsonAsync("/api/v1/me/password", new { currentPassword = PayRailApiFactory.UserPassword, newPassword = "short" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);

        using var changed = await client.PostAsJsonAsync("/api/v1/me/password", new { currentPassword = PayRailApiFactory.UserPassword, newPassword }, Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateClient(), email, PayRailApiFactory.UserPassword)).StatusCode);
        using var _ = await factory.SignedInClientAsync(email, newPassword);
    }

    private static Task<HttpResponseMessage> PostBatchAsync(HttpClient client, Guid accountId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches")
        {
            Content = JsonContent.Create(new
            {
                sourceAccountId = accountId,
                currency = "KES",
                fileName = "payroll.csv",
                items = new[] { new { recipientIdentifier = "254700000001", amount = 100m } },
            }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return client.SendAsync(request, Ct);
    }
}
