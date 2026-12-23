using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using MoneyBrain.Web.Resources;

namespace MoneyBrain.Web.Components.Account;

/// <summary>Localizes account form errors without changing Identity's error codes.</summary>
internal sealed class LocalizedIdentityErrors(IStringLocalizer<SharedResource> localizer) : IdentityErrorDescriber
{
    public override IdentityError PasswordRequiresDigit() =>
        Localize(base.PasswordRequiresDigit(), localizer["Auth_PasswordDigit"]);

    public override IdentityError PasswordRequiresLower() =>
        Localize(base.PasswordRequiresLower(), localizer["Auth_PasswordLower"]);

    public override IdentityError PasswordRequiresUpper() =>
        Localize(base.PasswordRequiresUpper(), localizer["Auth_PasswordUpper"]);

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Localize(base.PasswordRequiresNonAlphanumeric(), localizer["Auth_PasswordSymbol"]);

    public override IdentityError PasswordTooShort(int length) =>
        Localize(base.PasswordTooShort(length), localizer["Auth_PasswordMin", length]);

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Localize(base.PasswordRequiresUniqueChars(uniqueChars), localizer["Auth_PasswordUnique", uniqueChars]);

    public override IdentityError PasswordMismatch() =>
        Localize(base.PasswordMismatch(), localizer["Manage_DeleteData_IncorrectPassword"]);

    public override IdentityError InvalidToken() =>
        Localize(base.InvalidToken(), localizer["Auth_InvalidToken"]);

    public override IdentityError DuplicateEmail(string email) =>
        Localize(base.DuplicateEmail(email), localizer["Auth_DuplicateEmail"]);

    public override IdentityError DuplicateUserName(string userName) =>
        Localize(base.DuplicateUserName(userName), localizer["Auth_DuplicateEmail"]);

    public override IdentityError InvalidEmail(string? email) =>
        Localize(base.InvalidEmail(email), localizer["Msg_InvalidEmail"]);

    public override IdentityError InvalidUserName(string? userName) =>
        Localize(base.InvalidUserName(userName), localizer["Msg_InvalidEmail"]);

    private static IdentityError Localize(IdentityError error, string description)
    {
        error.Description = description;
        return error;
    }
}
