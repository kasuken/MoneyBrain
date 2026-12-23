using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace MoneyBrain.Web.Application.Mcp;

/// <summary>
/// Authenticates MCP requests that carry a MoneyBrain personal access token (<c>mb_mcp_…</c>).
/// Other bearer values are left to the OAuth scheme. The resulting identity uses the same
/// subject and scope claims as OAuth tokens, so tools authorize both the same way.
/// </summary>
internal sealed class McpTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<McpSettings> mcpSettings) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme name.</summary>
    internal const string SchemeName = "MoneyBrainMcpToken";

    private const string BearerPrefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var rawToken = header[BearerPrefix.Length..].Trim();
        if (!McpAccessTokenService.HasTokenPrefix(rawToken))
            return AuthenticateResult.NoResult();

        var tokens = Context.RequestServices.GetRequiredService<McpAccessTokenService>();
        var token = await tokens.ResolveAsync(rawToken, Context.RequestAborted);
        if (token is null)
            return AuthenticateResult.Fail("The MCP access token is invalid, expired or revoked.");

        var identity = new ClaimsIdentity(SchemeName);
        identity.SetClaim(OpenIddictConstants.Claims.Subject, token.UserId);
        identity.SetScopes(token.AllowWrites ? [McpAccess.ReadScope, McpAccess.WriteScope] : [McpAccess.ReadScope]);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        // With OAuth enabled the MCP scheme writes the RFC 9728 challenge; without it, announce bearer tokens.
        if (!mcpSettings.Value.IsOAuthEnabled)
            Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }
}
