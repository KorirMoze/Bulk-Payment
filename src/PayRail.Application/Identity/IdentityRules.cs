using System.Net.Mail;
using PayRail.Application.Common;

namespace PayRail.Application.Identity;

/// <summary>Input rules shared by the user and API-key handlers.</summary>
public static class IdentityRules
{
    public const int MinPasswordLength = 12;
    public const int MaxPasswordLength = 128;
    public const int MaxEmailLength = 254;
    public const int MaxNameLength = 100;

    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static void ValidatePassword(string? password, string field, IDictionary<string, string[]> errors)
    {
        if (password is null || password.Length < MinPasswordLength || password.Length > MaxPasswordLength)
        {
            errors[field] = [$"Password must be {MinPasswordLength} to {MaxPasswordLength} characters."];
        }
    }

    public static void ValidateEmail(string normalizedEmail, IDictionary<string, string[]> errors)
    {
        if (normalizedEmail.Length is 0 or > MaxEmailLength
            || !MailAddress.TryCreate(normalizedEmail, out var parsed)
            || !string.Equals(parsed.Address, normalizedEmail, StringComparison.Ordinal))
        {
            errors["email"] = ["A valid email address is required."];
        }
    }

    public static void ValidateName(string? name, string field, IDictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            errors[field] = [$"Required, at most {MaxNameLength} characters."];
        }
    }

    public static void ThrowIfAny(IDictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }
    }
}
