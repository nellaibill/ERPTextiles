using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Scalar.AspNetCore;
using Serilog;
using AllBiz.Licensing;
using AllBiz.Licensing.Web;
using TextileErp.Api.Infrastructure;
using TextileErp.Api.Infrastructure.Licensing;
using TextileErp.Application;
using TextileErp.Infrastructure;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // When installed as a Windows Service the working folder is System32, so anchor to the app folder.
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : default,
});

builder.Services.AddWindowsService(o => o.ServiceName = "TextileErp");
builder.Services.AddSerilog((_, lc) => lc
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(builder.Environment.ContentRootPath, "logs", "erp-.log"),
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddSecurity(builder.Configuration, builder.Environment.ContentRootPath)
    .AddLicensing(builder.Configuration, builder.Environment);

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// Request logging wraps the exception handler, so a refused request is logged with the status the client got (400, not 500).
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();
// Routing must come after static files: otherwise the React fallback below claims /assets/*.js before they are served.
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<PasswordChangeGate>();
// Features outside the plan, and saving anything once the licence has ended, are refused here (reading still works).
app.UseMiddleware<LicenceGate>();

// The API reference is for developers. A shop's server doesn't show it to everyone on the network.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference("/api/docs");
}
app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow })).AllowAnonymous();
app.MapControllers();
// The React app handles every non-API route that is not a file (a missing /assets/x.js gets a 404, not the page).
app.MapFallbackToFile("{*path:nonfile:regex(^(?!api/).*$)}", "index.html");

await app.Services.InitialiseDatabaseAsync(app.Configuration);
var licenceState = app.Services.GetRequiredService<LicenceService>().Current;
app.Logger.LogInformation("Licence: {Status}, {Plan}, machine code {Machine}. {Banner}", licenceState.Status, licenceState.PlanName,
    licenceState.MachineCode, licenceState.Banner?.Text ?? licenceState.Problem ?? "");
await app.RunAsync();

public partial class Program;
