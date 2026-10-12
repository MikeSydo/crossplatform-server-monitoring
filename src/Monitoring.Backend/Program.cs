using Microsoft.EntityFrameworkCore;
using Monitoring.Backend.Data;
using Monitoring.Backend.Endpoints;
using Monitoring.Backend.Hosts;
using Monitoring.Backend.Ingest;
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

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
    await db.Database.MigrateAsync();

    // TODO(phase 2): remove the dev host seeding together with the open ingest endpoints.
    if (app.Environment.IsDevelopment())
    {
        await DevHostSeeder.SeedAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>());
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.MapAgentEndpoints();

app.Run();

public partial class Program;
