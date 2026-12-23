using System.ComponentModel.DataAnnotations;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Auth;

public class ApiKey
{
    [MaxLength(8)]
    public string Id { get; init; } = string.Empty;       // keyUnique

    [MaxLength(64)]
    public string SecretHash { get; init; } = string.Empty; // SHA-256 as hex

    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; init; }
    public string CreatedById { get; init; } = string.Empty;
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    [MaxLength(8)]
    public string? ReplacesKeyId { get; init; }

    public OosUser? User { get; set; }
}