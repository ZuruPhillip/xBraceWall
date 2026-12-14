using Microsoft.EntityFrameworkCore;
using XBrace.Station.EntityFrameworkCore;

namespace ModuleSmokeStation;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : StationDbContext(options)
{
}
