using Microsoft.EntityFrameworkCore;
using Serilog;
using BoostIt.Worker.Configuration;
using BoostIt.Worker.Data;
using BoostIt.Worker.Services;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .WriteTo.File(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BoostIt", "Logs", "boostit-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30)
    .CreateLogger();

try
{
    Log.Information("Starting BoostIt Engagement Service");

    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddSerilog();

    // Configuration sections
    builder.Services.Configure<InstagramSettings>(
        builder.Configuration.GetSection(InstagramSettings.SectionName));
    builder.Services.Configure<SchedulerSettings>(
        builder.Configuration.GetSection(SchedulerSettings.SectionName));
    builder.Services.Configure<NicheSettings>(
        builder.Configuration.GetSection(NicheSettings.SectionName));
    builder.Services.Configure<RateLimitSettings>(
        builder.Configuration.GetSection(RateLimitSettings.SectionName));

    // SQLite database
    var dbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BoostIt", "boostit.db");
    Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

    builder.Services.AddDbContext<BoostItDbContext>(options =>
        options.UseSqlite($"Data Source={dbPath}"));

    // Services
    builder.Services.AddSingleton<RateLimiter>();
    builder.Services.AddTransient<NicheMatcherService>();
    builder.Services.AddTransient<InstagramClientService>();

    // Background worker
    builder.Services.AddHostedService<EngagementWorker>();

    var host = builder.Build();

    // Auto-migrate database on startup
    using (var scope = host.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<BoostItDbContext>();
        db.Database.EnsureCreated();
    }

    host.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}
