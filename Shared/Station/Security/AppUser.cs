using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Station.Security;

[Table("workstation_user")]
[Index(nameof(NormalizedUsername), Name = "IX_WorkstationUser_NormalizedUsername", IsUnique = true)]
public sealed class AppUser
{
    public long Id { get; set; }
    [MaxLength(64)] public string Username { get; set; } = string.Empty;
    [MaxLength(64)] public string NormalizedUsername { get; set; } = string.Empty;
    [MaxLength(128)] public string DisplayName { get; set; } = string.Empty;
    [MaxLength(512)] public string PasswordHash { get; set; } = string.Empty;
    [NotMapped] public WorkstationRole Role { get; set; }
    public bool Enabled { get; set; } = true;
    public bool MustChangePassword { get; set; } = true;
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public long SessionVersion { get; set; }
    [ConcurrencyCheck] public long Revision { get; set; }

    public WorkstationIdentity Identity() => new(Id, Username, DisplayName, Role, SessionVersion, MustChangePassword);
}
