using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Monitoring.Backend.Auth;
using Monitoring.Backend.Data;
using Monitoring.Backend.Endpoints;
using Monitoring.Backend.Enrollment;
using Monitoring.Backend.Hosts;
using Monitoring.Backend.Ingest;
using Monitoring.Backend.Metrics;
using Npgsql;
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => NpgsqlDataSource.Create(
    sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.")));
builder.Services.AddDbContext<MonitoringDbContext>((sp, options) =>
    options.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), MonitoringDbContext.ConfigureNpgsql));
builder.Services.AddSingleton<SampleWriter>();
builder.Services.AddScoped<IngestService>();
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<HostService>();
builder.Services.AddSingleton<HostQueryService>();
builder.Services.AddSingleton<MetricQueryService>();

builder.Services.AddMonitoringAuth();

// Enroll rate limit per client IP (ARCHITECTURE.md section 2).
var enrollPermits = builder.Configuration.GetValue("Enrollment:RateLimitPerMinute", 10);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AgentEndpoints.EnrollRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = enrollPermits, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
    await db.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseSpaFallback();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapAgentEndpoints();
if (app.Environment.IsDevelopment())
{
    app.MapDevelopmentHostEndpoints();
    app.MapDevelopmentHostReadEndpoints();
    app.MapDevelopmentMetricEndpoints();
}

app.Run();

public partial class Program;
