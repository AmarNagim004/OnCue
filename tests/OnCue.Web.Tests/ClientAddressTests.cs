using System.Net;
using Microsoft.AspNetCore.Http;

namespace OnCue.Web.Tests;

/// <summary>
/// The rate limits count per visitor, also behind a proxy (DECISIONS §39). Requests arrive here the way each host's
/// proxy passes them on; nobody may get a fresh limit by sending an address of their own choice.
/// </summary>
public sealed class ClientAddressTests
{
    private const string Alice = "198.51.100.10";
    private const string Bob = "2001:db8:b0b::1";
    private const string FlyAppAddress = "2a09:8280:1::1:2"; // the app's own address, last in Fly's X-Forwarded-For

    private const int SignInLimit = 3;
    private const string SignIn = "/api/auth/login";
    private const string IcsProxy = "/api/ics/fetch";
    private const string SoundImport = "/api/sounds/import";

    public static TheoryData<string, int> Limits => new()
    {
        { SignIn, SignInLimit },
        { IcsProxy, 30 },
        { SoundImport, 4 },
    };

    /// <summary>The container as the Dockerfile sets it up, on Fly.io or on a VPS behind Caddy.</summary>
    private static ServerFixture Container(bool fly) => new(settings: new Dictionary<string, string>(fly ? [new("FLY_APP_NAME", "oncue")] : [])
    {
        ["ForwardedHeaders_Enabled"] = "true", // ASPNETCORE_FORWARDEDHEADERS_ENABLED
        ["OnCue:AuthRequestsPerMinute"] = SignInLimit.ToString(),
        ["OnCue:Sounds:ImportsPerHour"] = "4",
    });

    /// <summary>
    /// What Fly's proxy makes of a request (checked on https://debug.fly.dev): it replaces any <c>Fly-Client-IP</c>,
    /// and adds the visitor and the app's own address to the <c>X-Forwarded-For</c> that came in.
    /// </summary>
    private static Dictionary<string, string> ViaFly(string visitor, string? forged = null) => new()
    {
        ["Fly-Client-IP"] = visitor,
        ["X-Forwarded-For"] = $"{(forged is null ? "" : forged + ", ")}{visitor}, {FlyAppAddress}",
        ["X-Forwarded-Proto"] = "https",
    };

    /// <summary>What Caddy makes of a request: its own <c>X-Forwarded-For</c>; a header it doesn't know passes through.</summary>
    private static Dictionary<string, string> ViaCaddy(string visitor, string? forged = null)
    {
        var headers = new Dictionary<string, string> { ["X-Forwarded-For"] = visitor, ["X-Forwarded-Proto"] = "https" };
        if (forged is not null)
        {
            headers["Fly-Client-IP"] = forged;
        }

        return headers;
    }

    private static async Task<int> PostAsync(ServerFixture server, string path, Dictionary<string, string> headers, string connectsFrom = "172.18.0.2")
    {
        var context = await server.SendAsync(
            c =>
            {
                c.Connection.RemoteIpAddress = IPAddress.Parse(connectsFrom);
                c.Request.Method = HttpMethods.Post;
                c.Request.Scheme = "http";
                c.Request.Host = new HostString("oncue.test");
                c.Request.Path = path;
                foreach (var (name, value) in headers)
                {
                    c.Request.Headers[name] = value;
                }
            },
            TestContext.Current.CancellationToken);
        return context.Response.StatusCode;
    }

    private static async Task UseUpAsync(ServerFixture server, string path, int limit, Func<int, Dictionary<string, string>> headers)
    {
        for (var i = 0; i < limit; i++)
        {
            Assert.NotEqual(StatusCodes.Status429TooManyRequests, await PostAsync(server, path, headers(i)));
        }
    }

    [Theory]
    [MemberData(nameof(Limits))]
    public async Task On_Fly_every_visitor_has_their_own_limit(string path, int limit)
    {
        using var server = Container(fly: true);

        await UseUpAsync(server, path, limit, _ => ViaFly(Alice));

        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, path, ViaFly(Alice)));
        Assert.NotEqual(StatusCodes.Status429TooManyRequests, await PostAsync(server, path, ViaFly(Bob)));
    }

    [Theory]
    [MemberData(nameof(Limits))]
    public async Task Behind_Caddy_every_visitor_has_their_own_limit(string path, int limit)
    {
        using var server = Container(fly: false);

        await UseUpAsync(server, path, limit, _ => ViaCaddy(Alice));

        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, path, ViaCaddy(Alice)));
        Assert.NotEqual(StatusCodes.Status429TooManyRequests, await PostAsync(server, path, ViaCaddy(Bob)));
    }

    [Fact]
    public async Task On_Fly_a_forged_address_gives_no_new_limit()
    {
        using var server = Container(fly: true);

        await UseUpAsync(server, SignIn, SignInLimit, i => ViaFly(Alice, forged: $"203.0.113.{i}"));

        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaFly(Alice, forged: "203.0.113.99")));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaFly(Alice, forged: Bob)));
        Assert.NotEqual(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaFly(Bob))); // nor uses up someone else's
    }

    [Fact]
    public async Task Behind_Caddy_a_forged_Fly_header_gives_no_new_limit()
    {
        using var server = Container(fly: false);

        await UseUpAsync(server, SignIn, SignInLimit, i => ViaCaddy(Alice, forged: $"203.0.113.{i}"));

        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaCaddy(Alice, forged: "203.0.113.99")));
        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaCaddy(Alice, forged: Bob)));
        Assert.NotEqual(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaCaddy(Bob)));
    }

    /// <summary>Caddy drops a forged <c>X-Forwarded-For</c>. A proxy that keeps it and adds the visitor (nginx) is safe too: the last one counts.</summary>
    [Fact]
    public async Task Behind_a_proxy_that_adds_to_a_forged_list_the_visitor_still_counts()
    {
        using var server = Container(fly: false);

        await UseUpAsync(server, SignIn, SignInLimit, i => ViaCaddy($"203.0.113.{i}, {Alice}"));

        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaCaddy($"203.0.113.99, {Alice}")));
    }

    [Fact]
    public async Task Without_a_proxy_the_headers_count_for_nothing()
    {
        using var server = new ServerFixture(settings: new() { ["OnCue:AuthRequestsPerMinute"] = SignInLimit.ToString() });

        await UseUpAsync(server, SignIn, SignInLimit, i => ViaFly($"203.0.113.{i}"));

        Assert.Equal(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaFly("203.0.113.99")));
        Assert.NotEqual(StatusCodes.Status429TooManyRequests, await PostAsync(server, SignIn, ViaFly("203.0.113.99"), connectsFrom: "192.0.2.7"));
    }
}
