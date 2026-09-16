namespace Kini.Api.Authentication.Recovery;

public sealed record RecoveryCode(
    Guid Id,
    Guid IdentityId,
    string CodeHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UsedAt);
