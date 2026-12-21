using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Chubb.Claims.Api.Data;

public sealed class ClaimsDbContextFactory : IDesignTimeDbContextFactory<ClaimsDbContext>
{
    public ClaimsDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("CHUBB_CLAIMS_DB") ??
            "Host=localhost;Port=5433;Database=chubb_claims;Username=chubb;Password=chubb_dev";

        var options = new DbContextOptionsBuilder<ClaimsDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new ClaimsDbContext(options);
    }
}
