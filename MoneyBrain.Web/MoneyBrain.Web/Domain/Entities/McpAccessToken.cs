using System.ComponentModel.DataAnnotations;
using MoneyBrain.Web.Application.Common.Interfaces;
using MoneyBrain.Web.Data;

namespace MoneyBrain.Web.Domain.Entities;

/// <summary>
/// A personal access token that lets an MCP client (Codex, Claude Code, VS Code and similar)
/// call the MCP endpoint on behalf of one user. Only a SHA-256 hash of the token is stored;
/// the raw value is shown once when it is created. Revoked tokens are kept for the audit trail.
/// </summary>
public class McpAccessToken : IUserOwnedEntity
{
    /// <summary>Unique identifier of the token record.</summary>
    public Guid Id { get; init; }

    /// <summary>The user the token acts for.</summary>
    [Required]
    public required string UserId { get; init; }

    /// <summary>Navigation property to the owning user.</summary>
    public ApplicationUser? User { get; set; }

    /// <summary>User-supplied label identifying the client, for example "Codex".</summary>
    [Required]
    [MaxLength(100)]
    public required string Name { get; init; }

    /// <summary>Hex-encoded SHA-256 hash of the raw token.</summary>
    [Required]
    [MaxLength(64)]
    public required string TokenHash { get; init; }

    /// <summary>Whether the token may call tools that change data (still subject to instance settings and confirmation).</summary>
    public bool AllowWrites { get; init; }

    /// <summary>When the token was created (UTC).</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>When the token stops working (UTC), or <c>null</c> when it does not expire.</summary>
    public DateTime? ExpiresAt { get; init; }

    /// <summary>When the token last authenticated a request (UTC), recorded at most once a minute.</summary>
    public DateTime? LastUsedAt { get; set; }

    /// <summary>When the user revoked the token (UTC); a revoked token never authenticates again.</summary>
    public DateTime? RevokedAt { get; set; }
}
