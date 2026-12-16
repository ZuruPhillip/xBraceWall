using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Station.Database;

public static class ColumnNaming
{
    public static string Snake(string name) => Regex.Replace(
        Regex.Replace(name, "([A-Z]+)([A-Z][a-z])", "$1_$2"), "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant();

    public static void Apply(ModelBuilder model)
    {
        foreach (var entity in model.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(Snake(property.GetColumnName()));
    }
}
