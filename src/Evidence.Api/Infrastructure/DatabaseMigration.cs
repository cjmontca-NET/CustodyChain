using Evidence.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Evidence.Api.Infrastructure;

internal static class DatabaseMigration
{
    /// <summary>Applies pending EF Core migrations. Called in Development only.</summary>
    public static async Task MigrateDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EvidenceDbContext>();
        await db.Database.MigrateAsync();
    }
}
