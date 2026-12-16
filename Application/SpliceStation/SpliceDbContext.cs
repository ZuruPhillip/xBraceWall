using Microsoft.EntityFrameworkCore;
using Station.EntityFrameworkCore;

namespace SpliceStation;

public sealed class SpliceDbContext(DbContextOptions<SpliceDbContext> options, Station.StationOptions station) : StationDbContext(options)
{
    public override long CurrentStationId => station.Id;
}
