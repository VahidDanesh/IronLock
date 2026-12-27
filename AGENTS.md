# IronLock Agent Workflow

Follow this workflow in every session working on this repository.

## Development & Release Batching

- Use **trunk-based development with release batching**.
- Keep adding small, tested commits (features, bug fixes, UI tweaks) directly on `main` or short branches **without bumping `<Version>` or publishing a GitHub release** after every change.
- Use Conventional Commit prefixes where practical (`feat:`, `fix:`, `chore:`, `docs:`, `test:`). Keep commit messages, changelog entries, and reports short.
- Record user-facing changes under `## Unreleased` in `CHANGELOG.md` so release notes are ready when it is time to ship.
- **Single source of truth for version:** keep `<Version>` only in `Directory.Build.props`. Do not add `<Version>` overrides to individual `.csproj` files. `build.ps1` reads it and passes `/DAppVersion=` to Inno Setup.

## Testing Unreleased Changes (Dogfooding)

- **UI, dialogs, timers, logic:** run `dotnet run --project src\IronLock.App -- --local-dev` (fast in-memory simulation; no UAC, does not touch active locks).
- **Desktop-only changes (`IronLock.App`):** run `.\build.ps1 -DesktopOnly`.
- **Service, `hosts`, or browser policy changes:** run `.\build.ps1` (runs unit tests, simulation smoke test, and compiles `artifacts\IronLock-Setup-x64.exe`), or download the `IronLock-dev-installer` artifact produced by GitHub Actions CI on every push to `main`.
- **GUI verification:** when operating or visually checking the Windows GUI, use `cua-driver` (MCP tools `apps`, `computer`, `browser`, or CLI fallback).

## When Cutting a Release (Only When Requested)

1. Confirm all tests and live verification pass (for UI or enforcement changes, test via `build.ps1` and `cua-driver`).
2. Bump `<Version>` in `Directory.Build.props` only.
3. Move entries from `## Unreleased` in `CHANGELOG.md` into the new `## <version>` section.
4. Commit and push `main`.
5. Tag `v<version>` and push the tag (`git tag -a v<version> -m "IronLock <version>"` and `git push origin v<version>`).
6. `.github/workflows/release.yml` verifies the tag matches `Directory.Build.props`, runs `build.ps1 -SkipSmoke`, and publishes the GitHub release with `IronLock-Setup-x64.exe`, `SHA256SUMS.txt`, and `Install-IronLock.ps1`.
