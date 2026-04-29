using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MyBlazorApp;
using MyBlazorApp.Services;
using Microsoft.Extensions.Logging;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Logging.SetMinimumLevel(LogLevel.Debug);
// Application services
builder.Services.AddScoped<EventDataService>();
builder.Services.AddScoped<PriorityTaskScheduler>();
builder.Services.AddScoped<RegistrationService>();
builder.Services.AddScoped<UserSessionService>();

await builder.Build().RunAsync();
