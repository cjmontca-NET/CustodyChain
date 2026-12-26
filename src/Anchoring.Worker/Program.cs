using Anchoring.Worker;
using Evidence.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddEvidenceDatabase();
builder.AddAnchoring();
builder.Services.AddHostedService<AnchoringWorker>();

await builder.Build().RunAsync();
