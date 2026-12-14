using Microsoft.EntityFrameworkCore;
using XBrace.Station.EntityFrameworkCore;

namespace XBraceStation;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : StationDbContext(options)
{
}
