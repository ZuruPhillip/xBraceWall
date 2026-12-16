using Microsoft.EntityFrameworkCore;
using Station.EntityFrameworkCore;

namespace XBraceStation;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : StationDbContext(options)
{
}
