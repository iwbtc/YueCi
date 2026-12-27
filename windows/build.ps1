param(
    [string]$FFmpegFolder,
    [string]$OutputDirectory = "$PSScriptRoot/build"
)
$ErrorActionPreference = 'Stop'
$target = Join-Path $OutputDirectory 'YueCi-Windows-x64'
$publish = Join-Path $OutputDirectory 'publish'
New-Item -ItemType Directory -Force -Path $target | Out-Null
& dotnet publish "$PSScriptRoot/SpikeCut.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $publish
if ($LASTEXITCODE -ne 0) { throw "Windows publish failed" }
Copy-Item -LiteralPath "$publish/SpikeCut.exe" -Destination "$target/YueCi.exe"
$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$dotnet/LICENSE.txt" "$target/DotNet-LICENSE.txt"
Copy-Item "$dotnet/ThirdPartyNotices.txt" "$target/DotNet-ThirdPartyNotices.txt"
Copy-Item "$PSScriptRoot/../NOTICES.md" "$target/NOTICES.md"
Copy-Item "$PSScriptRoot/使用说明.txt" "$target/使用说明.txt"
Copy-Item -LiteralPath "$PSScriptRoot/../live/使用说明.txt" -Destination "$target/实时剪辑说明.txt"
if ($FFmpegFolder) {
    Copy-Item -LiteralPath "$FFmpegFolder/bin/ffmpeg.exe" -Destination "$target/ffmpeg.exe"
    Copy-Item -LiteralPath "$FFmpegFolder/LICENSE.txt" -Destination "$target/FFmpeg-LICENSE.txt"
} else {
    Write-Warning "Add ffmpeg.exe next to YueCi.exe before distribution."
}
Write-Output $target
