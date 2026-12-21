using Chubb.Contracts;
using Chubb.Exposure.Data;
using Chubb.Exposure.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ExposureDb")
                       ?? throw new InvalidOperationException("ConnectionStrings:ExposureDb is not configured.");
builder.Services.AddDbContext<ExposureDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.Configure<ExchangeRateOptions>(builder.Configuration.GetSection(ExchangeRateOptions.SectionName));
builder.Services.Configure<WorkerKafkaOptions>(builder.Configuration.GetSection(WorkerKafkaOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ExposureProcessor>();
builder.Services.AddHostedService<KafkaConsumerService>();

var host = builder.Build();

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ExposureDbContext>();
    await db.Database.MigrateAsync();
    scope.ServiceProvider.GetRequiredService<ILogger<Program>>()
        .LogInformation("Exposure projection database is ready");
}

host.Run();
