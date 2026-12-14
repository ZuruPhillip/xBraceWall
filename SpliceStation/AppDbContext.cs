using Microsoft.EntityFrameworkCore;
using XBrace.Station.EntityFrameworkCore;

namespace SpliceStation;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : StationDbContext(options)
{
}
