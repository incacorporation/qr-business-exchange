using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Qrbound.SignIn;
using Qrbound.SignIn.Server;

namespace Qrbound.POS.Services;

/// <summary>The qrbound account a QR sign-in proved, after the server checked its ID token.</summary>
public sealed record QrboundIdentity(string Subject, string? Email, string? Name);

/// <summary>
/// Staff sign-in by QR code with the QrboundSignIn component (Qrbound.SignIn). The component runs in the
/// server circuit, so it can't set a cookie: once it reports a sign-in, the ID token is validated here
/// (signature against qrbound's published keys, issuer, audience, lifetime), and the page is sent to
/// <see cref="CompletePath"/> with a one-time ticket that signs the staff member in on a normal request.
/// </summary>
public sealed class StaffQrboundSignIn
{
    public const string CompletePath = "/pos/signin/qrbound";
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(60);

    private readonly QrboundTokenValidator? validator;
    private readonly IMemoryCache tickets;

    public StaffQrboundSignIn(IOptions<QrboundPosOptions> options, IHttpClientFactory httpFactory, IMemoryCache tickets)
    {
        this.tickets = tickets;
        var settings = Resolve(options.Value);
        if (settings is null) return;

        var http = httpFactory.CreateClient(QrboundClient.HttpClientName);
        var config = new ConfigurationManager<OpenIdConnectConfiguration>(
            $"{settings.Authority}/.well-known/qr-sso-configuration",
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(http) { RequireHttps = settings.Authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase) });
        validator = new QrboundTokenValidator(config, Options.Create(new QrboundServerOptions
        {
            Authority = settings.Authority,
            ClientId = settings.ClientId,
            RedirectUri = settings.RedirectUri
        }));
        Category = settings.Category;
    }

    /// <summary>Whether "Sign in with qrbound" is offered to staff.</summary>
    public bool Enabled => validator is not null;

    /// <summary>The category the QR sign-in asks for, if any.</summary>
    public string? Category { get; }

    /// <summary>Checks what the QrboundSignIn component reported, on the server, and returns the account.</summary>
    public async Task<QrboundIdentity> VerifyAsync(QrboundSignInResult result, CancellationToken ct = default)
    {
        if (validator is null) throw new PosException("Sign-in with qrbound isn't set up for staff.");
        var idToken = result.Tokens?.IdToken;
        if (string.IsNullOrEmpty(idToken)) throw new PosException("qrbound didn't return a sign-in token. Please try again.");

        ClaimsPrincipal principal;
        try
        {
            // The component already matched the nonce of its own request; here the signature counts.
            principal = await validator.ValidateIdTokenAsync(idToken, expectedNonce: null, ct);
        }
        catch (QrboundTokenException)
        {
            throw new PosException("The qrbound sign-in couldn't be verified. Please try again.");
        }

        var sub = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(sub)) throw new PosException("qrbound didn't say which account this is.");
        return new QrboundIdentity(sub, principal.FindFirst("email")?.Value, principal.FindFirst("name")?.Value);
    }

    /// <summary>A single-use ticket, valid for a minute, that signs <paramref name="staffId"/> in at <see cref="CompletePath"/>.</summary>
    public string IssueTicket(Guid staffId)
    {
        var ticket = RandomNumberGenerator.GetHexString(48, lowercase: true);
        tickets.Set(Key(ticket), staffId, TicketLifetime);
        return ticket;
    }

    private Guid? Redeem(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length != 48) return null;
        if (!tickets.TryGetValue(Key(ticket), out Guid staffId)) return null;
        tickets.Remove(Key(ticket));
        return staffId;
    }

    private static string Key(string ticket) => "qrpos.staff-ticket." + ticket;

    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(CompletePath, async (HttpContext http, string? ticket, string? returnUrl,
            StaffQrboundSignIn signIn, StaffService staff, ILoggerFactory loggers) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var staffId = signIn.Redeem(ticket);
            var member = staffId is { } id ? await staff.GetAsync(id) : null;
            if (member is not { IsActive: true })
            {
                loggers.CreateLogger("Qrbound.POS.StaffSignIn").LogInformation("Expired or unknown staff sign-in ticket");
                return Results.LocalRedirect("~/pos/signin?qrbound=expired");
            }

            await http.SignInAsync(QrboundPosDefaults.AuthenticationScheme, StaffService.ToPrincipal(member));
            return Results.LocalRedirect("~" + CustomerSignIn.SafeReturnUrl(string.IsNullOrEmpty(returnUrl) ? "/pos" : returnUrl));
        });
    }

    internal sealed record Settings(string Authority, string ClientId, string RedirectUri, string PortalBaseUrl, string? Category);

    /// <summary>The effective settings, or null when staff QR sign-in is off or has no application to use.</summary>
    internal static Settings? Resolve(QrboundPosOptions o)
    {
        if (!o.StaffSignIn.Enabled) return null;
        var clientId = o.StaffSignIn.ClientId ?? o.CustomerSignIn.ClientId;
        var redirectUri = o.StaffSignIn.RedirectUri ?? o.CustomerSignIn.RedirectUri
            ?? (string.IsNullOrWhiteSpace(o.PublicBaseUrl) ? null : o.PublicBaseUrl.TrimEnd('/') + CustomerSignIn.CallbackPath);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(redirectUri)) return null;

        var authority = (o.CustomerSignIn.Authority ?? o.Qrbound.ApiBaseUrl).TrimEnd('/');
        return new Settings(authority, clientId, redirectUri, o.CustomerSignIn.PortalBaseUrl, o.StaffSignIn.Category);
    }
}
