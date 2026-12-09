# Countdown

A deliberately tiny Blazor WebAssembly app that counts down to a date and time you choose. Its real purpose is to be a **reference example of deploying a containerised app to Azure Container Apps with Bicep and GitHub Actions**, at close to zero cost.

- No backend: the target time is kept in the browser's `localStorage`.
- Installable as a PWA (home screen on Android/iOS, Start menu/taskbar on Windows).
- UI languages: English, Norsk, Svenska, Polski (or follow the browser), with light/dark/system theme.
- Served by non-root nginx in a small container on port 8080.

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build
dotnet test
dotnet dev-certs https --trust          # once, for https://localhost:7268
dotnet watch --project src/CountdownWidget
```

The browser tests use Playwright. Install Chromium once, after the first build:

```bash
pwsh tests/CountdownWidget.BehaviorTests/bin/Debug/net10.0/playwright.ps1 install chromium
```

Run it as a container:

```bash
docker build -t countdownwidget .
docker run --rm -p 8080:8080 countdownwidget      # http://localhost:8080
```

## Repository layout

| Path | Contents |
| --- | --- |
| `src/CountdownWidget/` | The Blazor WebAssembly app |
| `tests/CountdownWidget.Tests/` | xUnit v3 and bUnit tests |
| `tests/CountdownWidget.BehaviorTests/` | xUnit v3 and Playwright browser tests |
| `Dockerfile`, `nginx.conf` | Multi-stage build, then nginx serving the static files |
| `infra/` | Bicep for Azure Container Apps and a one-time OIDC bootstrap script (see [`infra/README.md`](infra/README.md)) |
| `.github/workflows/` | `ci.yml` (pull requests) and `deploy.yml` (push to `main`) |

## Deployment

Pushing to `main` runs the deploy workflow, which signs in to Azure with OIDC (no stored secrets), deploys the Bicep, pushes the image to GitHub Container Registry and updates the Container App.

The setup is built to stay close to $0/month: the Container App scales to zero, Log Analytics has a daily ingestion cap, there is no Azure Container Registry, and an optional budget alert is available. Setup steps, the one-time step of making the container package public, and the cost details are in [`infra/README.md`](infra/README.md).

## Contributing

`main` is protected: changes go in through a pull request that passes CI and is squash-merged.

## Licence

[MIT](LICENSE)
