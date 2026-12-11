# Builds GlueCli and the editor's plugins into their own folder, so it can be rebuilt while the FlatRedBall Editor
# runs from FRBDK\Glue\Glue\bin\Debug (the editor locks the files there, and the normal builds write there).
#
# Each plugin's post-build step copies it to $(SolutionDir)Glue\bin\Debug\Plugins. Pointing SolutionDir at a
# staging folder sends those copies there instead, and they are then copied next to the new GlueCli.exe.
#
#   pwsh FRBDK\Glue\GlueCli\Build-GlueCli.ps1
#   FRBDK\Glue\GlueCli\bin\Standalone\GlueCli.exe --help
param(
    [string]$Output = (Join-Path $PSScriptRoot "bin\Standalone")
)
$ErrorActionPreference = "Stop"

$glueFolder = Resolve-Path (Join-Path $PSScriptRoot "..")
$staging = Join-Path $PSScriptRoot "obj\StandalonePlugins"

$outputPlugins = Join-Path $Output "Plugins"
if (Test-Path $outputPlugins) { Remove-Item $outputPlugins -Recurse -Force }

dotnet build (Join-Path $PSScriptRoot "GlueCli.csproj") -c Debug -o $Output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$plugins = Get-ChildItem $glueFolder -Recurse -Filter *.csproj |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and (Get-Content $_.FullName -Raw) -match 'Glue\\bin\\Debug\\Plugins' }
foreach ($plugin in $plugins) {
    dotnet build $plugin.FullName -c Debug -o (Join-Path $staging "bin") "-p:SolutionDir=$staging\"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

New-Item -ItemType Directory -Force $outputPlugins | Out-Null
Copy-Item (Join-Path $staging "Glue\bin\Debug\Plugins\*") $outputPlugins -Recurse -Force
Write-Host "GlueCli: $(Join-Path $Output 'GlueCli.exe')"
