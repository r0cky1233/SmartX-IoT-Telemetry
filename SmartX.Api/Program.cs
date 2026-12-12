using System.Text.Json.Serialization;
using SmartX.Api.Services;
using SmartX.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddOpenApi();

// One shared engine for the whole API (queues, dictionaries, stack, sets, predictive engine).
builder.Services.AddSingleton<TelemetryEngine>();
// Background worker that drains the priority queue first, then the standard queue.
builder.Services.AddHostedService<TelemetryProcessorWorker>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Serves the frontend (wwwroot/index.html) from the same origin as the API.
// API pipeline configured
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();

app.Run();
