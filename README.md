# Exile Nah

A Windows desktop app for customizing visual effects and game-data settings in **Path of Exile** and **Path of Exile 2**. Exile Nah lets you choose visual changes, apply them to your game data, and restore backed-up files from the app.

The goal is to give players more control over visual clutter and presentation. Reducing effects may help performance in some situations, but FPS gains depend on the game, hardware, and selected settings and are not guaranteed.

**[Download the latest release](https://github.com/antiantidev/exile-nah/releases/latest)** · [Report an issue](https://github.com/antiantidev/exile-nah/issues)

## Features

- **Visual settings:** adjust camera zoom and minimap appearance; customize map-mod colors, monster icons, and monster life bars. Available options vary by game.
- **Effects and environment:** configure changes to particles, effects, cosmetics, lighting, shadows, weather, screen filters, corpses, loading screens, and Delirium visuals. Some options include folders to keep when applying a broad effect change.
- **Apply and restore:** review and enable settings individually or from the sidebar, then apply them together. The app backs up affected original files and displays progress for Apply and Restore.
- **Game Explorer:** browse known game-data paths in a separate, on-demand window. Preview supported text, images, DDS textures, and limited metadata information without changing game data.
- **English and Vietnamese:** change the interface language in the app. Settings are saved separately for each game.
- **Signed updates:** check for new versions in **About and updates** and choose when to install them.

Exile Nah changes files inside the selected game installation; it is not just changing settings in the app. Depending on the selected patch, it can replace the contents of effect files or edit metadata and other game resources. Broad effect settings can also hide visual cues needed during gameplay. The app does not currently offer a per-skill effect picker or an editor for game files.

## Getting started

1. Download the Windows installer from [Releases](https://github.com/antiantidev/exile-nah/releases/latest) and install the app.
2. Close Path of Exile or Path of Exile 2 before applying or restoring changes.
3. Open Exile Nah and select **PoE 1** or **PoE 2**.
4. Open **Game file** and select the game data file:
   - Standalone installation: `Content.ggpk`.
   - Steam or Epic installation: `Bundles2/_.index.bin`.
5. Enable and configure the settings you want, then select **Apply changes**. Wait until the operation finishes before starting the game.
6. To undo applied changes, close the game and select **Restore backup**.

Settings can be reset in **Reset settings**. Resetting selections does **not** restore changes already applied to the game; use **Restore backup** for that.

Keep the backup files if you plan to restore your changes. Game updates may replace modified files or change the resources targeted by a setting, so results can differ between game versions. The restore engine checks recorded file hashes where available to avoid overwriting files replaced by the game.

## Game Explorer

Game Explorer opens only when you request it and uses a separate window. It browses known paths from the game index, with pagination and filtering. It is currently **read-only**: editing, importing, extracting, and replacing files are not supported.

- Text previews support UTF-8 and UTF-16 and are limited to 256 KB.
- PNG and JPEG previews are limited to 256 KB. Supported DDS images are limited to 32 MB and 2048 × 2048 pixels; unsupported variants fall back to a hexadecimal sample.
- DATC64 previews show verified table layout and a hexadecimal sample of up to 20 rows. Interpreting typed columns requires a matching schema.
- Other binary data is displayed as a hexadecimal sample.

The first index load can take time and use substantial memory. Closing Explorer, or starting Apply/Restore, releases its worker; an in-progress read may need to finish first.

## Backups and cache

New installations store backups in `%LOCALAPPDATA%\Exile Nah\Backups`. Existing installations using the previous backup directory continue to use it when no new backup directory exists. Keep these files to retain the ability to restore.

An on-demand SQLite cache in `%LOCALAPPDATA%\Exile Nah\Cache` stores directory listings and paths used by supported folder-based patches. The game index fingerprint is checked when a session opens, and stale paths are invalidated when the index changes. Actual file contents and backup decisions still come from the game data and backup. If the cache is missing or unavailable, the app falls back to reading the index. The initial scan may be slower; cached data is disposable.

## Development

The desktop UI uses **Tauri 2**, **React**, and **Rust**. A self-contained **.NET 10 C# sidecar** provides the game-data engine, using LibGGPK3/LibBundle3 and SQLite. Game Explorer is read-only; Apply and Restore write through the engine.

### Prerequisites

- Windows with the [Tauri 2 prerequisites](https://v2.tauri.app/start/prerequisites/), including WebView2 and the Microsoft C++ build tools.
- Node.js and npm, Rust with the Windows MSVC toolchain, and the .NET 10 SDK.

From the repository root:

```powershell
npm ci
./scripts/build-sidecar.ps1
npm run tauri dev
```

Run `build-sidecar.ps1` again after changing the C# engine or sidecar. For a signed release build, the Tauri signing key and password must be available; see **Releases and updates** below.

### Tests and benchmarks

```powershell
npm test
dotnet test engine/ExileNah.Tests/ExileNah.Tests.csproj
dotnet test integration-tests/IntegrationTests.csproj
```

Publish the sidecar with `./scripts/build-sidecar.ps1` before running the integration tests. The integration suite uses synthetic game files and an isolated backup directory.

To benchmark Apply and Restore without changing an installed game:

```powershell
dotnet run -c Release --project benchmarks/Benchmarks.csproj -- src-tauri/binaries/sidecar/ExileNah.Sidecar.exe 5
```

Add `nocache` after the run count to compare without the cache. This benchmark uses a disposable synthetic installation, so it does not predict the performance of a real game installation.

## Releases and updates

The app checks the public GitHub Releases update manifest. It verifies the update signature before installation and restarts to finish. An older build without the updater must be installed manually once before it can use in-app updates.

For maintainers, set the same version in `package.json`, `src-tauri/tauri.conf.json`, and `src-tauri/Cargo.toml`, update the lockfiles, and commit the changes. Pushing a matching `v`-prefixed tag builds and publishes the Windows installer, signature, and `latest.json`. Builds on `main` warm the Rust cache without publishing a release.

GitHub Actions uses the repository secrets `TAURI_SIGNING_PRIVATE_KEY` and `TAURI_SIGNING_PRIVATE_KEY_PASSWORD`. Keep a secure backup of the signing key and password outside the repository: existing installations cannot trust updates signed with a different key.

## Credits and licensing

Developed by **Nhat Linh Nguyen**.

The engine incorporates MIT-licensed code, copyright © 2026 Gineticus; see [engine/LICENSE](engine/LICENSE). Dependencies, including LibGGPK3 and the bundled Oodle DLL, have their own terms that must be reviewed before redistribution.
