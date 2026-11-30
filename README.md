# OnCue

A calendar and alarm app: load your school or work calendar, see what's next and where to go, and get woken up in
time for your first class. One shared Blazor UI runs as a .NET MAUI app on **Android and iOS** and as a **web app**.

> Status: milestone 2 (import & sync, brand kit applied). See `CHANGELOG.md` and the plan in `DECISIONS.md`.

## Projects

| Project | What |
|---|---|
| `src/OnCue.Core` | Platform-free logic and service interfaces (unit-tested) |
| `src/OnCue.UI` | Razor Class Library: every page, component, design token, string and JS module |
| `src/OnCue.App` | .NET MAUI Blazor Hybrid head (Android + iOS) |
| `src/OnCue.Web` + `src/OnCue.Web.Client` | Blazor Web App host + WebAssembly client |
| `tests/OnCue.Core.Tests` | xUnit v3 tests |


## Run

```powershell
dotnet run --project src/OnCue.Web --launch-profile https
```

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android
```

```powershell
dotnet test --project tests/OnCue.Core.Tests
```

iOS builds need a Mac (Pair to Mac or a macOS build agent). On Windows the iOS target only compiles.

## Docs

- `DECISIONS.md`: architecture and product decisions
- `BRANDING.md`: where the brand-kit assets live and how to swap them (`branding/BRAND-GUIDE.md` is the kit guide)
- `docs/test-checklists/`: manual device test checklists per milestone
- `THIRD-PARTY-NOTICES.md`: font and icon licences
