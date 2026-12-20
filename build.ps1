# Requirement: PowerShell 7 and the .NET 10 SDK.
# Build examples:
#   .\build.ps1 -Version 0.2.0
#   .\build.ps1 -Version 0.2.0 -Configuration Release -Clean
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string] $Version = '0.1.0',

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $Clean
)

$ErrorActionPreference = 'Stop'

# Builds are deliberately throttled so they do not take CPU from daily work:
# below-normal priority, one MSBuild node, no shared compiler server, no reused build nodes.
try { (Get-Process -Id $PID).PriorityClass = 'BelowNormal' } catch { }
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
$env:DOTNET_PROCESSOR_COUNT = '2'
$env:MSBUILDDISABLENODEREUSE = '1'

$numericVersionPattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*))?$'
if ($Version -notmatch $numericVersionPattern) {
    Write-Host "Version must be numeric x.y.z or x.y.z.r (for example 0.1.0 or 0.1.0.1). Got: '$Version'" -ForegroundColor Red
    exit 2
}

$appxVersion = if (@($Version.Split('.')).Count -eq 3) { "$Version.0" } else { $Version }
if (@($appxVersion.Split('.') | Where-Object { [uint32]$_ -gt 65535 }).Count -gt 0) {
    Write-Host "Each component of the MSIX version must be between 0 and 65535. Got: '$appxVersion'" -ForegroundColor Red
    exit 2
}

$solution = Join-Path $PSScriptRoot 'ETool.sln'
if (-not (Test-Path -LiteralPath $solution)) {
    Write-Host "Cannot find solution: $solution" -ForegroundColor Red
    exit 2
}

$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

if ($Clean) {
    & dotnet clean $solution -c $Configuration -p:Platform=x64 -m:1 -nodeReuse:false -nologo -v:minimal
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Building ETool $Version (MSIX $appxVersion), $Configuration x64 (BelowNormal, one MSBuild node)..."
& dotnet build $solution -c $Configuration -p:Platform=x64 -p:Version=$Version -p:AppxPackageVersion=$appxVersion -m:1 -nodeReuse:false -p:BuildInParallel=false -p:UseSharedCompilation=false -nologo -v:minimal
exit $LASTEXITCODE
