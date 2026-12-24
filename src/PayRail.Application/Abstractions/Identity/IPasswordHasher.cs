namespace PayRail.Application.Abstractions.Identity;

/// <summary>Hashes and checks passwords. Implemented by <c>Pbkdf2PasswordHasher</c> in PayRail.Infrastructure.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    PasswordVerification Verify(string passwordHash, string password);
}
