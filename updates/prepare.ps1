param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$Notes,
    [string[]]$Previous = @(),
    [string]$Packages = (Join-Path $PSScriptRoot '../../outputs'),
    [string]$Key = (Join-Path $env:LOCALAPPDATA 'YueCi-Release/update-v1.pk8')
)
$ErrorActionPreference = 'Stop'
$Packages = (Resolve-Path -LiteralPath $Packages).Path
$dest = Join-Path $Packages "YueCi-$Version-Update"
if (!(Test-Path -LiteralPath $Key -PathType Leaf)) { throw "Release signing key not found. Specify -Key." }
if (!$Previous.Count) {
    # Use the last five available releases. A manual list can include older releases.
    $Previous = @(Get-ChildItem -LiteralPath $Packages -Filter 'YueCi-*-Windows-x64.zip' -File |
        ForEach-Object {
            if ($_.Name -match '^YueCi-(\d+\.\d+\.\d+)-Windows-x64\.zip$' -and [version]$Matches[1] -lt [version]$Version) {
                $Matches[1]
            }
        } | Sort-Object { [version]$_ } -Descending | Select-Object -First 5)
}
$params = @('--version',$Version,'--input',$Packages,'--output',$dest,'--key',$Key,'--notes',$Notes)
if ($Previous.Count) { $params += @('--from',($Previous -join ',')) }
dotnet run --project "$PSScriptRoot/publisher/publisher.csproj" -c Release -- @params
if ($LASTEXITCODE) { throw 'Failed to produce signed update assets. Do not publish this folder.' }
Write-Output "Local assets ready for v$Version. No files uploaded."
