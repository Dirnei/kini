using System.Security.Cryptography;
using System.Text;
using Kini.Api.Audit;
using Kini.Api.Authentication.Identities;
using Kini.Api.Authentication.Sessions;

namespace Kini.Api.Authentication.Recovery;

public static class RedeemRecoveryCode
{
    public sealed record Request(string Email, string Code);

    public static async Task<IResult> Handle(
        Request request,
        IdentitiesCollection identities,
        RecoveryCodesCollection codes,
        IssueSession issueSession,
        AuditLog audit,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return Results.BadRequest(new { code = "missing_fields", message = "Email and code are required." });

        var normalized = request.Code
            .Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal)
            .ToUpperInvariant();

        var identity = await identities.FindByEmail(request.Email, ct);
        if (identity is null)
            return Results.Unauthorized();

        var active = await codes.ActiveForIdentity(identity.Id, ct);

        var inputHash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        RecoveryCode? matched = null;

        foreach (var candidate in active)
        {
            var storedHash = Convert.FromHexString(candidate.CodeHash);
            if (CryptographicOperations.FixedTimeEquals(inputHash, storedHash))
            {
                matched = candidate;
                break;
            }
        }

        if (matched is null)
        {
            await audit.RecordAs(
                identity.OrgId,
                new AuditActor("anonymous", null, request.Email),
                AuditAction.SignInFailed,
                new AuditTarget("identity", identity.Id, identity.Email),
                new Dictionary<string, string> { ["method"] = "recovery" },
                ct);

            return Results.Unauthorized();
        }

        await codes.MarkUsed(matched.Id, ct);

        var (session, token) = await issueSession.ForIdentity(identity, ct);

        await audit.RecordAs(
            identity.OrgId,
            new AuditActor("anonymous", null, request.Email),
            AuditAction.RecoveryUsed,
            new AuditTarget("identity", identity.Id, identity.Email),
            ct: ct);

        return Results.Ok(new
        {
            session.Id,
            session.IdentityId,
            session.OrgId,
            session.CreatedAt,
            session.ExpiresAt,
            session.RevokedAt,
            token,
        });
    }
}
