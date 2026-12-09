# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Purpose

A deliberately tiny Blazor WebAssembly SPA that counts down to a user-chosen date/time. Its real job is to be a **reference example of deploying a containerised app to Azure Container Apps with Bicep and GitHub Actions**. Keep the app itself simple: complexity belongs in the deployment story, not the UI.

Status: the app, its unit, bUnit and Playwright tests, `Dockerfile`, `nginx.conf`, `infra/` (see `infra/README.md`) and `.github/workflows/` all exist.

## How work is done in this repo

- **Plans are orchestration documents.** A plan breaks the work into independent, well-scoped tasks (goal, files touched, acceptance check) and sets the order and dependencies between them. It does not hold the implementation itself.
- **Implementation is subagent-driven.** Carry out plans with the `superpowers:subagent-driven-development` skill: send each task to a fresh subagent with a self-contained brief, review its result before starting the next task, and run independent tasks in parallel. The main session coordinates and verifies; it doesn't write the feature code itself.

## Target layout

- `src/CountdownWidget/`: Blazor WebAssembly standalone app (.NET 10), configured as a PWA
- `tests/CountdownWidget.Tests/`: xUnit v3 + bUnit tests
- `tests/CountdownWidget.BehaviorTests/`: xUnit v3 + Playwright browser tests (run `playwright.ps1 install chromium` once, from the build output: `pwsh tests/CountdownWidget.BehaviorTests/bin/Debug/net10.0/playwright.ps1 install chromium`)
- `Dockerfile`, `nginx.conf`: multi-stage build (SDK publish, then `nginxinc/nginx-unprivileged:alpine`, non-root on port 8080, serving `wwwroot`)
- `infra/`: Bicep (`main.bicep` + `modules/`, parameters in `main.bicepparam`), `bootstrap/setup-github-oidc.ps1` (one-time OIDC setup, optional `-BudgetEmail`) and `bootstrap/budget.bicep`
- `.github/workflows/`: `ci.yml` (PRs) and `deploy.yml` (push to `main`)

## Commands

```bash
dotnet build
dotnet test
dotnet test --filter-class "*CountdownCalculatorTests"                  # single class (xUnit v3 on Microsoft.Testing.Platform)
pwsh tests/CountdownWidget.BehaviorTests/bin/Debug/net10.0/playwright.ps1 install chromium   # once, after build
dotnet dev-certs https --trust                                           # once, for https://localhost:7268
dotnet watch --project src/CountdownWidget                               # dev server with hot reload; run/watch default to HTTPS (https://localhost:7268)

docker build -t countdownwidget .
docker run --rm -p 8080:8080 countdownwidget                             # http://localhost:8080

az bicep build --file infra/main.bicep                                   # lint/compile Bicep
az bicep build-params --file infra/main.bicepparam                       # compile the parameters file
az deployment group what-if -g <rg> -f infra/main.bicep -p infra/main.bicepparam
```

## Testing notes

bUnit classes that touch the process-wide culture go in `[Collection("Culture")]`. Behaviour tests use `[Collection(AppCollection.Name)]` (shared published-app fixture, serial).

## Architecture

**App (no backend).** All state lives in the browser. The target time is saved to `localStorage` (key `countdown.target`, ISO 8601 UTC string) through a small JS-interop service, and read back on startup. There is no server API; don't add one unless asked.

**Countdown logic** sits in a pure C# service that takes a `TimeProvider`, so tests can use `FakeTimeProvider` instead of the real clock. The component ticks once a second (`PeriodicTimer`) and calls `InvokeAsync(StateHasChanged)`; dispose the timer in `IAsyncDisposable`. Store and compare in UTC, and convert to local time only for display.

**Culture and input.** Supported cultures: `pl` -> pl-PL, `en` (incl. en-US) -> en-GB, `nb` and `no` -> nb-NO, `sv` -> sv-SE; `nn` and everything else -> en-GB. `Services/Preferences.cs` is a singleton initialised in `Program.cs` before `RunAsync`; it applies `DefaultThreadCurrent(UI)Culture`, `<html lang>` and `data-theme`, persists choices, and raises `Changed`. Two more `localStorage` keys: `countdown.language` (culture name, e.g. `nb-NO`; absent = Auto, follows the browser language) and `countdown.theme` (`light`/`dark`; absent = System). Language changes live without a reload; components must format with `Prefs.Culture`/`Prefs.Texts` explicitly (`CurrentCulture` is async-local) and unsubscribe from `Changed` on dispose. `Components/Settings.razor` (native radio segmented controls: Auto/English/Norsk/Svenska/Polski and System/Light/Dark) sits below the target line. UI text lives in `Services/Texts.cs` (a record, no resx). Colour tokens in `app.css` use `light-dark()`; `:root[data-theme]` only sets `color-scheme`. `js/theme-init.js` must stay before the stylesheets in `<head>` so there is no flash of the wrong theme. The flag band is duplicated on purpose in `index.html` (inside `#app`, so it paints before Blazor boots); `Layout/MainLayout.razor` must stay in sync. The `<meta name="theme-color">` tags still follow the OS only (known gap). `<BlazorWebAssemblyLoadAllGlobalizationData>` is required for nb/sv/pl formats, and tests assert ICU-formatted strings, so never run them with invariant globalization. The typed field parses leniently with the current culture and displays in the "g" format; clicking or focusing the field (or the calendar button) opens `Components/DatePickerPopup.razor`, an own Material 3 docked date + time picker (culture-driven month names and week start, 24-hour time, Cancel/OK; OK goes through `TargetInput.TryCombine`), with `wwwroot/js/picker.js` (`window.pickerDismiss`) handling outside-click dismissal and arrow-key scroll prevention; quick-pick chips set common targets. Values are stored and compared in UTC; local time is only for display and parsing.

**PWA / "widget".** Installable through `manifest.webmanifest` + `service-worker.published.js` (Blazor PWA template). That is the cross-platform "widget": home screen on Android/iOS, Start menu/taskbar on Windows. The manifest may also declare a Windows 11 `widgets` entry (Adaptive Card template), which only Edge supports. Native widgets (MAUI/WidgetKit) are out of scope.

**Container.** nginx serves static files on port **8080** (non-root). `nginx.conf` must: fall back to `index.html` for SPA routes, serve `.wasm` as `application/wasm`, cache fingerprinted `_framework/*` assets long-term (and only those: `js/picker.js` and `js/theme-init.js` are not fingerprinted, so they must not be cached long-term), and send `no-cache` for `index.html`, `service-worker*.js` and the manifest, so PWA updates get through.

**Azure (Bicep).** Resource group scope: Log Analytics workspace (daily ingestion cap `logDailyQuotaGb`, default 0.1 GB), Container Apps environment and the Container App (external HTTPS ingress, target port 8080, scale 0 to `maxReplicas`, default 1). There is no Azure Container Registry and no managed identity: the image lives in GHCR (`ghcr.io/<owner>/<repo>`) and the app pulls it anonymously, so the package must be made **Public** once in the GitHub UI after the first push (new packages are private). Cost goal is about $0/month. `main.bicepparam` reads the image from the `CONTAINER_IMAGE` env var (default: a public placeholder image); the deploy workflow passes the live image so a re-run never reverts the app to the placeholder.

**Bootstrap.** `infra/bootstrap/setup-github-oidc.ps1` (run once, idempotent, supports `-WhatIf`) creates the resource group, registers the required resource providers (`Microsoft.App`, `Microsoft.OperationalInsights`), the Entra app + federated credential for the `main` branch, and gives the service principal `Contributor` on the resource group (its only role). With `-BudgetEmail` (and `-BudgetAmount`, default 5) it also deploys `infra/bootstrap/budget.bicep` (monthly budget `budget-<rg>`, skipped if it exists, a failure is only a warning). It prints the four values to store as repo variables.

**CI/CD (GitHub Actions).**
- `ci.yml` (pull requests): `dotnet build`, `dotnet test`, `docker build` (no push), `az bicep build` and `az bicep build-params`.
- `deploy.yml` (push to `main` + `workflow_dispatch`): `azure/login` with **OIDC federated credentials** (no client secrets), read the live image, deploy Bicep with it as `CONTAINER_IMAGE`, build and push the image to GHCR tagged with the commit SHA (`GITHUB_TOKEN`), check it can be pulled anonymously (fails with instructions until the package is public), update the Container App to that tag, then smoke test.
- Required repo **variables** (not secrets): `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP`; workflow needs `permissions: id-token: write, contents: read, packages: write`.
