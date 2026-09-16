using MongoDB.Driver;

namespace Kini.Api.Authentication.Recovery;

public sealed class RecoveryCodesCollection
{
    public RecoveryCodesCollection(IMongoDatabase db)
    {
        Collection = db.GetCollection<RecoveryCode>("recovery_codes");
    }

    public IMongoCollection<RecoveryCode> Collection { get; }

    public Task EnsureIndexes(CancellationToken ct = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<RecoveryCode>(
                Builders<RecoveryCode>.IndexKeys.Ascending(c => c.IdentityId),
                new CreateIndexOptions { Name = "identityId_idx" }),
        };
        return Collection.Indexes.CreateManyAsync(indexes, ct);
    }

    public Task<List<RecoveryCode>> ActiveForIdentity(Guid identityId, CancellationToken ct = default) =>
        Collection
            .Find(c => c.IdentityId == identityId && c.UsedAt == null)
            .ToListAsync(ct);

    public Task MarkUsed(Guid id, CancellationToken ct = default) =>
        Collection.UpdateOneAsync(
            Builders<RecoveryCode>.Filter.Eq(c => c.Id, id),
            Builders<RecoveryCode>.Update.Set(c => c.UsedAt, DateTimeOffset.UtcNow),
            cancellationToken: ct);
}
