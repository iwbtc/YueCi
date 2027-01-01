#requires -Version 7.4
param([string]$Packages = (Join-Path $PSScriptRoot '../../../outputs'))
$ErrorActionPreference = 'Stop'
$packages = (Resolve-Path -LiteralPath $Packages).Path
$dir = Join-Path $packages 'YueCi-2.4.17-Update'
$out = Join-Path $packages 'YueCi-2.4.17-FirstUpgrade.exe'
$icon = (Resolve-Path -LiteralPath "$PSScriptRoot/../../windows/app.ico").Path
$source = Join-Path $PSScriptRoot 'FirstUpgrade.cs'
if (Test-Path -LiteralPath $out) { throw 'Destination exists' }
$envelope = Get-Content -LiteralPath "$dir/YueCi-Update-v1.json" -Raw | ConvertFrom-Json
$payload = [Convert]::FromBase64String($envelope.data)
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $key.ImportSubjectPublicKeyInfo([IO.File]::ReadAllBytes("$PSScriptRoot/../public-key.der"),[ref]$null)
    if (!$key.VerifyData($payload,[Convert]::FromBase64String($envelope.signature),
            [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)) { throw 'Untrusted release' }
} finally { $key.Dispose() }
$release = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
if ($release.version -ne '2.4.17' -or $release.format -ne 1) { throw 'Unexpected release' }
$compiler = "$env:windir/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$resources = @{}
$index = @()
function Register-YueCiAsset($Asset) {
    if ($Asset.asset -notmatch '^[a-zA-Z0-9_-][a-zA-Z0-9_.-]+$') { throw 'Invalid asset' }
    $path = Join-Path $dir $Asset.asset
    if ((Get-FileHash -LiteralPath $path).Hash -ne $Asset.sha256) { throw "Asset mismatch $path" }
    $resources[$Asset.asset] = "/resource:$path,$($Asset.asset)"
}
foreach ($platform in 'windows','live') {
    foreach ($file in $release.targets.$platform) {
        if ($file.name -match '[|/\\:\r\n]' -or $file.name.StartsWith('.')) { throw 'Unexpected file name' }
        $line = "$platform|$($file.name)|$($file.size)|$($file.sha256)"
        if ($file.name -eq 'ffmpeg.exe') { $index += "$line|copy|-"; continue }
        if ($file.name -like '*.exe') {
            if (!$file.patches.Count) { throw 'No migration path' }
            foreach ($patch in $file.patches) {
                Register-YueCiAsset $patch
                $index += "$line|$($patch.from)|$($patch.asset)"
            }
        } else {
            Register-YueCiAsset $file.full
            $index += "$line|full|$($file.full.asset)"
        }
    }
}
$tmp = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllLines($tmp,[string[]]$index,[Text.Encoding]::UTF8)
    $opts = @('/nologo','/codepage:65001','/optimize+','/target:winexe','/platform:x64',
        '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
        "/out:$out","/win32icon:$icon","/resource:$tmp,catalog")
    $opts += @($resources.Values)
    & $compiler @opts $source
    if ($LASTEXITCODE) { throw 'Cannot build upgrade helper' }
    Get-Item -LiteralPath $out | Select-Object Name,Length
} finally { Remove-Item -LiteralPath $tmp }
