using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnCue.Core.Accounts;

namespace OnCue.Web.Accounts;

/// <summary>
/// A session (cookie or token) counts only while it carries the account's current security stamp. Identity itself
/// checks that every 30 minutes for cookies and when a token is refreshed (each hour); after a password reset
/// everyone else has to be out at once (DECISIONS §41). One lookup by key per signed-in request.
/// A browser tab also says which account it's in (<see cref="AccountApi.AccountHeader"/>): when the cookie is of
/// another one, because someone else signed in in another tab, the call counts as signed out (§43).
/// </summary>
public static class CurrentSessions
{
    /// <summary>
    /// Goes between authentication and authorization. An ended session is made anonymous, so it gets the 401 that
    /// makes the apps ask to sign in again. Endpoints read <c>HttpContext.User</c>, never a scheme of their own choice:
    /// that would skip this check.
    /// </summary>
    public static IApplicationBuilder UseCurrentSessions(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var claims = context.RequestServices.GetRequiredService<IOptions<IdentityOptions>>().Value.ClaimsIdentity;
            var user = context.User.FindFirstValue(claims.UserIdClaimType);
            var stamp = context.User.FindFirstValue(claims.SecurityStampClaimType);
            var current = await context.RequestServices.GetRequiredService<OnCueDb>().Users
                .Where(u => u.Id == user).Select(u => u.SecurityStamp).SingleOrDefaultAsync(context.RequestAborted);
            var meant = context.Request.Headers[AccountApi.AccountHeader];
            if (stamp is null || stamp != current || (meant.Count > 0 && meant != user))
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
            }
        }

        await next(context);
    });
}
