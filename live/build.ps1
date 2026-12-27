param(
 [Parameter(Mandatory)] [string]$FFmpegFolder,
 [string]$OutputDirectory=(Join-Path $PSScriptRoot 'build')
)
$ErrorActionPreference='Stop'
$publish=Join-Path $OutputDirectory 'publish'
$target=Join-Path $OutputDirectory 'YueCi-Live'
New-Item -ItemType Directory -Force -Path $target | Out-Null
dotnet publish "$PSScriptRoot/Live.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $publish
if($LASTEXITCODE){throw "Build failed."}
Copy-Item -LiteralPath "$publish/YueCiLive.exe" -Destination $target
Copy-Item -LiteralPath "$PSScriptRoot/../NOTICES.md","$PSScriptRoot/使用说明.txt" -Destination $target
$dotnet=Split-Path (Get-Command dotnet).Source
Copy-Item "$dotnet/LICENSE.txt" "$target/DotNet-LICENSE.txt"
Copy-Item "$dotnet/ThirdPartyNotices.txt" "$target/DotNet-ThirdPartyNotices.txt"
Copy-Item -LiteralPath "$FFmpegFolder/bin/ffmpeg.exe" -Destination $target
Copy-Item -LiteralPath "$FFmpegFolder/LICENSE.txt" -Destination "$target/FFmpeg-LICENSE.txt"
Write-Output $target
