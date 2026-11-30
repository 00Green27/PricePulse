using PricePulse.Core;
using PricePulse.Core.Data;
using PricePulse.Web.Components;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddPricePulseCore(builder.Configuration);
builder.Services.AddHostedService<PricePulse.Web.Services.PriceMonitorWorker>();
builder.Services.AddHostedService<PricePulse.Web.Services.TelegramBotWorker>();
builder.Services.AddHostedService<PricePulse.Web.Services.TelegramNotificationConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PricePulseDbContext>();
    db.Database.EnsureCreated();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Ensure Playwright Chromium is provisioned
_ = Task.Run(() => PricePulse.Core.Scraping.PlaywrightOzonBrowserService.EnsureChromiumInstalled());

app.Run();
