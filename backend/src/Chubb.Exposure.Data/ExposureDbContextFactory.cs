using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Chubb.Exposure.Data;

public sealed class ExposureDbContextFactory : IDesignTimeDbContextFactory<ExposureDbContext>
{
    public ExposureDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("CHUBB_EXPOSURE_DB") ??
            "Host=localhost;Port=5433;Database=chubb_exposure;Username=chubb;Password=chubb_dev";

        var options = new DbContextOptionsBuilder<ExposureDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .Options;

        return new ExposureDbContext(options);
    }
}
