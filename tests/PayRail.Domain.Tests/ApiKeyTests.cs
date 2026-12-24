using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class ApiKeyTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);
    private static readonly string Hash = new('a', 64);

    [Fact]
    public void A_key_acts_as_its_service_account_and_stores_an_upper_case_hash()
    {
        var account = new UserFactory().CreateServiceAccount(Guid.NewGuid(), "export", [UserRole.Viewer], Now);

        var key = new ApiKeyFactory().Issue(account, "export", Hash, "prk_abcdefgh", createdByUserId: null, Now);

        Assert.Equal(account.Id, key.UserId);
        Assert.Equal(account.TenantId, key.TenantId);
        Assert.Equal(new string('A', 64), key.KeySha256);
        Assert.True(ApiKeyStateService.IsActive(key));
    }

    [Fact]
    public void A_key_cannot_act_as_a_person()
    {
        var person = new UserFactory().CreatePerson(Guid.NewGuid(), "a@b.co", "A", [UserRole.Uploader], "hash", Now);

        Assert.Throws<DomainException>(() => new ApiKeyFactory().Issue(person, "k", Hash, "prk_abcdefgh", null, Now));
    }

    [Fact]
    public void A_key_is_revoked_once_and_for_good()
    {
        var account = new UserFactory().CreateServiceAccount(Guid.NewGuid(), "export", [UserRole.Viewer], Now);
        var key = new ApiKeyFactory().Issue(account, "export", Hash, "prk_abcdefgh", null, Now);

        ApiKeyStateService.Revoke(key, Now);

        Assert.False(ApiKeyStateService.IsActive(key));
        Assert.Equal(Now, key.RevokedOnUtc);
        Assert.Throws<DomainException>(() => ApiKeyStateService.Revoke(key, Now));
    }
}
