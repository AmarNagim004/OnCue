using Microsoft.AspNetCore.HttpOverrides;

namespace OnCue.Web.Net;

/// <summary>
/// Makes <c>Connection.RemoteIpAddress</c> the visitor's own address behind the host's proxy, which the rate limits
/// count by (DECISIONS §39). The forwarded headers are read by ASP.NET's middleware, switched on in the Dockerfile
/// (<c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c>); this only decides which header holds the visitor.
/// <list type="bullet">
/// <item>Caddy (VPS): the last <c>X-Forwarded-For</c> entry, ASP.NET's default.</item>
/// <item>Fly.io: the last entry there is the app's own address, the same for everyone. Fly puts the visitor in
/// <c>Fly-Client-IP</c> and replaces whatever a client sent in it.</item>
/// </list>
/// Only Fly does that: anywhere else a client can send <c>Fly-Client-IP</c> itself, so it counts on Fly alone.
/// </summary>
public static class ClientAddress
{
    public const string FlyHeader = "Fly-Client-IP";

    /// <summary>An environment variable Fly sets in every machine.</summary>
    public const string FlyAppName = "FLY_APP_NAME";

    public static WebApplicationBuilder AddOnCueClientAddress(this WebApplicationBuilder builder)
    {
        if (!string.IsNullOrEmpty(builder.Configuration[FlyAppName]))
        {
            builder.Services.PostConfigure<ForwardedHeadersOptions>(o => o.ForwardedForHeaderName = FlyHeader);
        }

        return builder;
    }
}
