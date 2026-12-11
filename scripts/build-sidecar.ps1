$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot/../sidecar/ExileNah.Sidecar.csproj" -c Release -r win-x64 --self-contained true -o "$PSScriptRoot/../src-tauri/binaries/sidecar"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
