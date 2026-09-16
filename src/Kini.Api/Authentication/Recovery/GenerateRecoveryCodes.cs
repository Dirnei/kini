using System.Security.Cryptography;
using System.Text;
using Kini.Api.Audit;
using Kini.Api.Authentication.Identities;
using Kini.Api.Authentication.Sessions;
using MongoDB.Driver;

namespace Kini.Api.Authentication.Recovery;

public static class GenerateRecoveryCodes
{
    private const string Alphabet = "ABCDEFGHJKMNPQRTUVWXYZ2346789";
    private const int CodeLength = 8;
    private const int CodeCount = 8;

    public static async Task<IResult> Handle(
        HttpContext context,
        IdentitiesCollection identities,
        RecoveryCodesCollection codes,
        AuditLog audit,
        CancellationToken ct)
    {
        var session = context.GetSession();
        var identity = await identities.FindById(session.IdentityId, ct);
        if (identity is null)
            return Results.Unauthorized();

        await codes.Collection.DeleteManyAsync(
            Builders<RecoveryCode>.Filter.Eq(c => c.IdentityId, identity.Id),
            cancellationToken: ct);

        var plaintextCodes = new string[CodeCount];
        var records = new RecoveryCode[CodeCount];
        var now = DateTimeOffset.UtcNow;

        for (var i = 0; i < CodeCount; i++)
        {
            var code = GenerateCode();
            plaintextCodes[i] = $"{code[..4]}-{code[4..]}";

            var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(code)));

            records[i] = new RecoveryCode(
                Id: Guid.NewGuid(),
                IdentityId: identity.Id,
                CodeHash: hash,
                CreatedAt: now,
                UsedAt: null);
        }

        await codes.Collection.InsertManyAsync(records, cancellationToken: ct);

        await audit.RecordAs(
            session.OrgId,
            new AuditActor("user", session.IdentityId, identity.Email),
            AuditAction.RecoveryGenerated,
            new AuditTarget("identity", identity.Id, identity.Email),
            ct: ct);

        return Results.Ok(new { codes = plaintextCodes });
    }

    private static string GenerateCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(CodeLength);
        return string.Create(CodeLength, bytes, static (span, rng) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = Alphabet[rng[i] % Alphabet.Length];
        });
    }
}
