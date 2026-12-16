using Microsoft.EntityFrameworkCore;
using Station.EntityFrameworkCore;

namespace SpliceStation;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : StationDbContext(options)
{
}
