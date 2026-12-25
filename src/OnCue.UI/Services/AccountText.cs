using Microsoft.Extensions.Localization;
using OnCue.Core.Accounts;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>Localised account messages.</summary>
public static class AccountText
{
    private static readonly HashSet<string> ServerCodes =
        ["GoogleEmailInUse", "GoogleInUse", "GoogleUnavailable", "Expired", "LockedOut", "NotAllowed", "Google", "MailLimit"];

    public static string Error(AccountException e, IStringLocalizer<Strings> L) =>
        e.Code is { } code && ServerCodes.Contains(code) ? L[$"AccountError_{code}"] : Error(e.Kind, L);

    public static string Error(AccountErrorKind kind, IStringLocalizer<Strings> L) => L[$"AccountError_{kind}"];

    /// <summary>A code the server put on the web's return address after a Google round trip.</summary>
    public static string? FromCode(string? code, IStringLocalizer<Strings> L) => code switch
    {
        null or "ok" or "linked" => null,
        _ when ServerCodes.Contains(code) => L[$"AccountError_{code}"].Value,
        _ => L["AccountError_Google"].Value,
    };
}
