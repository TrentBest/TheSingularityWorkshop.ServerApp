using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ServerApp.Authentication;
using ServerApp.CiAi;
using ServerApp.Host;
using ServerApp.Railway;
using TheSingularityWorkshop.Execution;

var builder = WebApplication.CreateBuilder(args);
var hostOptions = ServerAppHostOptions.FromConfiguration(builder.Configuration);

// Validate the complete identity policy before binding a socket. No provider defaults,
// test issuer, client secret, or public listener is invented by the host.
_ = ServerAppOidcSettings.FromConfiguration(builder.Configuration);
builder.WebHost.UseUrls(hostOptions.ListenUrl);

builder.Services.AddServerAppOidcAuthentication(builder.Configuration);
builder.Services.AddSingleton(hostOptions);
builder.Services.AddSingleton(_ => new RailwaySessionRegistry(hostOptions.RailwaySessionDirectory));
builder.Services.AddSingleton(new JsonlCiAiRequestTaskMappingJournal(hostOptions.RequestTaskMappingJournalPath));
builder.Services.AddSingleton(new JsonlCiAiArtifactNoticeReceiptLedger(hostOptions.NoticeReceiptLedgerPath));
builder.Services.AddSingleton(new ServerAppCiAiNoticeReceiverOptions(
    hostOptions.ReceiverIdentity,
    hostOptions.MaximumArtifactBytes,
    hostOptions.ClockSkew));
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<ServerAppCiAiArtifactNoticeReceiver>();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

// This loopback-only process exposes liveness, the producer receipt boundary,
// and authenticated intent-only railway control. Browser clients never submit train state
// or choose the observation audience; the host assigns Player after human OIDC validation.
app.MapGet("/health/live", () => Results.Ok(new { service = "ServerApp.Host", status = "alive" }));
app.MapServerAppCiAiArtifactNoticeReceiver(
    app.Services.GetRequiredService<ServerAppCiAiArtifactNoticeReceiver>());
app.MapServerAppRailwayController();

await app.RunAsync();