using CncWallStation.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CncWallStation.Services.Application;

internal static class WallLookup
{
    public static async Task<WallEntity?> FindAsync(IQueryable<WallEntity> query, string code, string? project = null)
    {
        var separator = code.IndexOf('/');
        if (project == null && separator > 0)
        {
            project = code[..separator].Trim();
            code = code[(separator + 1)..].Trim();
        }
        var matches = await query.Where(w => w.WallId == code && (project == null || w.ProjectName == project))
            .Take(2).ToListAsync();
        if (matches.Count > 1) throw new InvalidOperationException("墙体编码重复，请输入 项目名/墙体编码。");
        return matches.SingleOrDefault();
    }
}
