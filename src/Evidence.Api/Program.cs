using Evidence.Api.Endpoints;
using Evidence.Api.Infrastructure;
using Evidence.Infrastructure;
using System.Text.Json.Serialization;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddEvidenceInfrastructure();

builder.Services.Configure<UploadOptions>(builder.Configuration.GetSection(UploadOptions.SectionName));
builder.Services.AddProblemDetails();
// Enums (verification status, anchor state...) travel as readable strings.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    await app.MigrateDatabaseAsync();
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapDefaultEndpoints();
app.MapCaseFileEndpoints();
app.MapEvidenceEndpoints();
app.MapVerifyEndpoints();

await app.RunAsync();

// Needed by WebApplicationFactory<Program> in the integration tests.
public partial class Program;
