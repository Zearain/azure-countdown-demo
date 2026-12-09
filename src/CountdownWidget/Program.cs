using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using CountdownWidget;
using CountdownWidget.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddSingleton<Preferences>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<CountdownCalculator>();
builder.Services.AddScoped<TargetStore>();
builder.Services.AddScoped<TargetInput>();

var host = builder.Build();
await host.Services.GetRequiredService<Preferences>().InitializeAsync();
await host.RunAsync();
