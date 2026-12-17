using Microsoft.EntityFrameworkCore;
using Station.EntityFrameworkCore;

namespace ProjectManagement;

public sealed class ProjectDbContext(DbContextOptions<ProjectDbContext> options, Station.StationOptions station) : StationDbContext(options)
{
    public override long CurrentStationId => station.Id;
}
