using Microsoft.EntityFrameworkCore;
using Station.EntityFrameworkCore;

namespace XBraceStation;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, Station.StationOptions station) : StationDbContext(options)
{
    public override long CurrentStationId => station.Id;
}
