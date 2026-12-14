using Microsoft.EntityFrameworkCore;

namespace XBrace.Station.EntityFrameworkCore;

public sealed class StationDbContextFactory<TDbContext>(IDbContextFactory<TDbContext> factory)
    : IDbContextFactory<StationDbContext> where TDbContext : StationDbContext
{
    public StationDbContext CreateDbContext() => factory.CreateDbContext();

    public async Task<StationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
        await factory.CreateDbContextAsync(cancellationToken);
}
