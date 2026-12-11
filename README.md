# Exile Nah

A Windows desktop prototype with a Tauri 2 UI and the PoeRedux C# core. The upstream checkout in `PoeRedux/` is currently at commit `9048ffa01f01110f53db97e51bbe73fc05807b00`.

## Run locally

Prerequisites: Node.js, Rust with the Windows MSVC toolchain, .NET 10 SDK, and the Tauri Windows prerequisites (including WebView2).

```powershell
npm install
./scripts/build-sidecar.ps1
npm run tauri dev
```

Build the installer with `npm run tauri build` after publishing the sidecar. Re-run `build-sidecar.ps1` whenever the C# core changes.

The application offers patch settings for camera, minimap, mod colors, switches, retained folders, and monster icons. Settings are saved per game in the app. It uses PoeRedux's original backup directory, format, and apply/restore engine. Close the game before applying or restoring. The interface has not yet been validated against every upstream feature or a live game; test with a disposable copy first.

Game Explorer opens in a separate window only when requested. It opens the bundle index in read-only mode. Folder contents are paginated and filtering covers all entries with known paths. Text previews support UTF-8 and UTF-16, including common BOM-less UTF-16 LE metadata, up to 256 KB. PNG/JPEG previews are limited to 256 KB. Supported DDS textures are decoded using BCnEncoder, limited to 32 MB and 2048 × 2048 pixels. Unsupported DDS variants fall back to a hex sample. DATC64 previews show verified table layout and a hex sample of up to 20 rows, not typed columns; a matching schema is needed to interpret fields. Other binary files show a hex sample. The index is loaded once per Explorer session and kept in memory while browsing; the worker is closed when the Explorer window closes or before Apply/Restore. An in-progress read may need to finish before the worker is released. If the selected index file's size or modification time changes, the next request reopens it. The first load can take several seconds and the in-memory index can be large. Editing, extracting and replacing files are not supported.

An on-demand SQLite cache in `%LOCALAPPDATA%/Exile Nah/Cache` stores browsed directory listings and file paths for folder-sweep patches. The SHA-256 of the complete compressed game index (the internal `_.index.bin` for GGPK, not the whole GGPK) is checked when opening a session. A changed index invalidates cached paths; a successful Apply/Restore refreshes the fingerprint while the index remains locked, since these operations only replace existing records. File bytes, sizes, offsets and backup decisions always come from the live game and its backup. Missing or damaged cache data falls back to parsing the game index. Apply can use cached scopes when every selected patch is a folder sweep; mixed patch types still use the normal tree. The first visit or scope selection is slower because it builds that portion of the cache. Cache files are disposable.

Run integration tests after publishing the sidecar: `dotnet test integration-tests/IntegrationTests.csproj`. These tests use synthetic game files and an isolated backup directory. The upstream suite is available with `dotnet test PoeRedux/PoeRedux.Tests/PoeRedux.Tests.csproj`.

To benchmark apply and restore without modifying an installed game, publish the sidecar and run `dotnet run -c Release --project benchmarks/Benchmarks.csproj -- src-tauri/binaries/sidecar/ExileNah.Sidecar.exe 5`. Add `nocache` after the run count for a comparison. The benchmark creates a disposable synthetic installation containing 24,000 small files, runs each operation repeatedly, and checks every restored file. It reports process wall time and does not represent the size, disk layout, or compression of a real game.

The mixed-patch planner builds a tree containing only file extensions required by known patch implementations; unfamiliar patch types fall back to the complete LibBundle3 tree. When adding or changing a patch, update its declared requirements and compare the original and filtered patch plans. `dotnet run -c Release --project benchmarks/Benchmarks.csproj -- --compare-plan "<Content.ggpk>"` compares both planners using the representative PoE 2 selection and opens game data read-only; it does not perform Apply or Restore.

PoeRedux is MIT-licensed; see `PoeRedux/LICENSE`. Its dependencies, including LibGGPK3 and the bundled Oodle DLL, have their own terms which need review before distribution.
