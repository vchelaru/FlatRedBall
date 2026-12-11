# Builds GlueCli into its own folder, so it can be rebuilt while the FlatRedBall Editor runs from
# FRBDK\Glue\Glue\bin\Debug (the editor locks the files there, and GlueCli's normal build writes there).
#
# The editor's plugins are built by "Glue with All.sln" into Glue\bin\Debug\Plugins. This copies them next to
# the new GlueCli.exe, since GlueCli loads plugins from its own folder. Rebuild the solution first when a
# plugin changed.
#
#   pwsh FRBDK\Glue\GlueCli\Build-GlueCli.ps1
#   FRBDK\Glue\GlueCli\bin\Standalone\GlueCli.exe --help
param(
    [string]$Output = (Join-Path $PSScriptRoot "bin\Standalone")
)
$ErrorActionPreference = "Stop"

$plugins = Join-Path $PSScriptRoot "..\Glue\bin\Debug\Plugins"
if (-not (Test-Path $plugins)) {
    throw "No plugins at $plugins. Build 'FRBDK\Glue\Glue with All.sln' once first."
}

dotnet build (Join-Path $PSScriptRoot "GlueCli.csproj") -c Debug -o $Output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$destination = Join-Path $Output "Plugins"
if (Test-Path $destination) { Remove-Item $destination -Recurse -Force }
Copy-Item $plugins $destination -Recurse
Write-Host "GlueCli: $(Join-Path $Output 'GlueCli.exe')"
