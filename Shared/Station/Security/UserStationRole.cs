using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Station.Security;

[Table("user_station_role"), PrimaryKey(nameof(UserId), nameof(StationId))]
public sealed class UserStationRole
{
    [Column("user_id")] public long UserId { get; set; }
    [Column("station_id")] public long StationId { get; set; }
    [Column("role_id")] public WorkstationRole Role { get; set; }
    public AppUser User { get; set; } = null!;
}
