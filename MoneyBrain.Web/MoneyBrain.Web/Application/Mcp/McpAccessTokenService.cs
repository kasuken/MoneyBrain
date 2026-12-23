using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyBrain.Web.Data;
using MoneyBrain.Web.Domain.Entities;

namespace MoneyBrain.Web.Application.Mcp;

/// <summary>A token as listed to its owner; never includes the raw value.</summary>
public sealed record McpAccessTokenInfo(
    Guid Id,
    string Name,
    bool AllowWrites,
    DateTime CreatedAt,
    DateTime? ExpiresAt,
    DateTime? LastUsedAt,
    DateTime? RevokedAt);

/// <summary>A newly created token. <see cref="RawToken"/> is available only at this moment.</summary>
public sealed record IssuedMcpAccessToken(Guid Id, string Name, string RawToken, bool AllowWrites, DateTime? ExpiresAt);

/// <summary>The user and access level a presented token resolves to.</summary>
public sealed record McpTokenIdentity(string UserId, bool AllowWrites);

/// <summary>
/// Issues, lists, revokes and validates personal access tokens for MCP clients.
/// Only a SHA-256 hash of each token is stored, so a database leak does not expose working tokens.
/// </summary>
public sealed class McpAccessTokenService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IOptions<McpSettings> settings,
    TimeProvider timeProvider)
{
    /// <summary>Recognizable prefix so leaked tokens are easy to spot and OAuth tokens are never confused with them.</summary>
    public const string TokenPrefix = "mb_mcp_";

    /// <summary>Maximum number of active (not revoked, not expired) tokens per user.</summary>
    public const int MaxActiveTokensPerUser = 20;

    /// <summary>Maximum token name length.</summary>
    public const int MaxNameLength = 100;

    /// <summary>Longest allowed lifetime in days for tokens that expire.</summary>
    public const int MaxLifetimeDays = 366;

    private const int TokenBytes = 32;
    private static readonly TimeSpan LastUsedResolution = TimeSpan.FromMinutes(1);

    /// <summary>Returns whether a bearer value has the shape of a MoneyBrain MCP token.</summary>
    /// <param name="rawToken">The bearer value from the Authorization header.</param>
    /// <returns><c>true</c> when the value carries the token prefix.</returns>
    public static bool HasTokenPrefix(string? rawToken) =>
        rawToken?.StartsWith(TokenPrefix, StringComparison.Ordinal) == true;

    /// <summary>Lists a user's tokens, newest first.</summary>
    /// <param name="userId">The owning user.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The user's tokens without raw values or hashes.</returns>
    public async Task<IReadOnlyList<McpAccessTokenInfo>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tokens = await context.McpAccessTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new McpAccessTokenInfo(t.Id, t.Name, t.AllowWrites, t.CreatedAt, t.ExpiresAt, t.LastUsedAt, t.RevokedAt))
            .ToListAsync(cancellationToken);
        return tokens;
    }

    /// <summary>Creates a token for a user and returns its raw value once.</summary>
    /// <param name="userId">The owning user.</param>
    /// <param name="name">A label identifying the client.</param>
    /// <param name="allowWrites">Whether the token may call tools that change data.</param>
    /// <param name="lifetimeDays">Days until the token expires, or <c>null</c> for no expiry.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The new token including its raw value.</returns>
    /// <exception cref="ArgumentException">The name, lifetime or write request is invalid.</exception>
    /// <exception cref="InvalidOperationException">The user already has the maximum number of active tokens.</exception>
    public async Task<IssuedMcpAccessToken> IssueAsync(string userId, string name, bool allowWrites, int? lifetimeDays,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
            throw new ArgumentException($"The token name must be {MaxNameLength} characters or fewer.", nameof(name));
        if (lifetimeDays is < 1 or > MaxLifetimeDays)
            throw new ArgumentOutOfRangeException(nameof(lifetimeDays), $"The lifetime must be between 1 and {MaxLifetimeDays} days.");
        if (allowWrites && !settings.Value.EnableWrites)
            throw new ArgumentException("This instance does not allow MCP writes.", nameof(allowWrites));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var activeCount = await context.McpAccessTokens.CountAsync(t =>
            t.UserId == userId && t.RevokedAt == null && (t.ExpiresAt == null || t.ExpiresAt > now), cancellationToken);
        if (activeCount >= MaxActiveTokensPerUser)
            throw new InvalidOperationException(
                $"You already have {MaxActiveTokensPerUser} active MCP tokens. Revoke one before creating another.");

        var rawToken = TokenPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(TokenBytes));
        var token = new McpAccessToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = trimmedName,
            TokenHash = Hash(rawToken),
            AllowWrites = allowWrites,
            CreatedAt = now,
            ExpiresAt = lifetimeDays is null ? null : now.AddDays(lifetimeDays.Value)
        };
        context.McpAccessTokens.Add(token);
        await context.SaveChangesAsync(cancellationToken);

        return new IssuedMcpAccessToken(token.Id, token.Name, rawToken, token.AllowWrites, token.ExpiresAt);
    }

    /// <summary>Revokes one of a user's active tokens. Clients using it are rejected on their next request.</summary>
    /// <param name="userId">The owning user; another user's token is never revoked.</param>
    /// <param name="tokenId">The token to revoke.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns><c>false</c> when no active token with that id belongs to the user.</returns>
    public async Task<bool> RevokeAsync(string userId, Guid tokenId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var token = await context.McpAccessTokens.FirstOrDefaultAsync(
            t => t.Id == tokenId && t.UserId == userId && t.RevokedAt == null, cancellationToken);
        if (token is null)
            return false;

        token.RevokedAt = timeProvider.GetUtcNow().UtcDateTime;
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Resolves a presented token to its user, or <c>null</c> when it is malformed, unknown, revoked or expired.</summary>
    /// <param name="rawToken">The bearer value from the Authorization header.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The token's user and access level, or <c>null</c>.</returns>
    public async Task<McpTokenIdentity?> ResolveAsync(string? rawToken, CancellationToken cancellationToken = default)
    {
        if (!IsWellFormed(rawToken))
            return null;

        var hash = Hash(rawToken!);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var token = await context.McpAccessTokens
            .AsNoTracking()
            .Where(t => t.TokenHash == hash && t.RevokedAt == null && (t.ExpiresAt == null || t.ExpiresAt > now))
            .Select(t => new { t.Id, t.UserId, t.AllowWrites, t.LastUsedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (token is null)
            return null;

        // Clients send many requests per session; recording every one would turn reads into writes.
        if (token.LastUsedAt is null || now - token.LastUsedAt.Value >= LastUsedResolution)
        {
            await context.McpAccessTokens
                .Where(t => t.Id == token.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.LastUsedAt, now), cancellationToken);
        }

        return new McpTokenIdentity(token.UserId, token.AllowWrites);
    }

    private static bool IsWellFormed(string? rawToken)
    {
        if (!HasTokenPrefix(rawToken) || rawToken!.Length != TokenPrefix.Length + TokenBytes * 2)
            return false;

        for (var i = TokenPrefix.Length; i < rawToken.Length; i++)
        {
            if (!char.IsAsciiHexDigitLower(rawToken[i]))
                return false;
        }
        return true;
    }

    private static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
}
