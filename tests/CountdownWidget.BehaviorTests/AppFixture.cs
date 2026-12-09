using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

/// <summary>One published app and browser shared by every behaviour test class (parallel publishes would clash on obj/).</summary>
[CollectionDefinition(Name)]
public sealed class AppCollection : ICollectionFixture<AppFixture>
{
    public const string Name = "App";
}

/// <summary>
/// Publishes the app once, serves it from an in-process Kestrel host (static files, SPA fallback,
/// .wasm MIME) and owns a headless Chromium instance shared by all tests.
/// </summary>
public sealed class AppFixture : IAsyncLifetime
{
    private readonly string _publishDir = Path.Combine(Path.GetTempPath(), "countdown-behavior-" + Guid.NewGuid().ToString("N"));
    private WebApplication? _host;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public string BaseUrl { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await PublishAppAsync();

        var files = new PhysicalFileProvider(Path.Combine(_publishDir, "wwwroot"));
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".wasm"] = "application/wasm";

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _host = builder.Build();
        _host.UseStaticFiles(new StaticFileOptions { FileProvider = files, ContentTypeProvider = contentTypes, ServeUnknownFileTypes = true });
        _host.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = files });
        await _host.StartAsync();
        BaseUrl = _host.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new() { Headless = true });
    }

    /// <summary>A fresh context per call gives each test clean localStorage.</summary>
    public Task<IBrowserContext> NewContextAsync(ColorScheme colorScheme = ColorScheme.Light, string locale = "en-US") =>
        _browser!.NewContextAsync(new()
        {
            ColorScheme = colorScheme,
            TimezoneId = "Europe/Oslo",
            Locale = locale,
            ServiceWorkers = ServiceWorkerPolicy.Block,
        });

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_browser is not null) await _browser.DisposeAsync();
        }
        finally
        {
            try
            {
                _playwright?.Dispose();
            }
            finally
            {
                try
                {
                    if (_host is not null) await _host.DisposeAsync();
                }
                finally
                {
                    try { Directory.Delete(_publishDir, recursive: true); } catch (Exception) { }
                }
            }
        }
    }

    private async Task PublishAppAsync()
    {
        var project = Path.Combine(FindRepoRoot(), "src", "CountdownWidget");
        var psi = new ProcessStartInfo("dotnet", ["publish", project, "-c", "Release", "-o", _publishDir, "--nologo", "-v", "q"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"dotnet publish failed:{Environment.NewLine}{await output}{await error}");
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CountdownWidget.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (CountdownWidget.slnx) not found.");
    }
}
