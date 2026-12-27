param(
    [Parameter(Mandatory)][string]$WavFolder,
    [string]$FFmpeg = 'ffmpeg.exe'
)
# Only the local builds read private/sounds.bin. The recognition features are unchanged.
$ErrorActionPreference='Stop'
$folder=Join-Path $PSScriptRoot 'private'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$files='Jump','IW_Jump','IW_Jump2','IW_WallJump','Save'
$tmp=Join-Path $folder ([guid]::NewGuid().ToString('N')+'.pcm')
$bank=[IO.MemoryStream]::new()
$writer=[IO.BinaryWriter]::new($bank)
try {
    $writer.Write([Text.Encoding]::ASCII.GetBytes('YCS1'))
    foreach($name in $files){
        $source=Join-Path $WavFolder "$name.wav"
        if(!(Test-Path -LiteralPath $source -PathType Leaf)){throw "Missing $name.wav"}
        # The four jumps are mono. Both Save channels are almost identical.
        $filter=if($name -eq 'Save'){'pan=mono|c0=0.5*c0+0.5*c1'}else{'pan=mono|c0=c0'}
        & $FFmpeg -v error -nostdin -y -i $source -vn -af $filter -ar 48000 -f f32le $tmp
        if ($LASTEXITCODE) {throw "Unable to decode $name"}
        $data=[IO.File]::ReadAllBytes($tmp)
        if($data.Length -lt 4 -or $data.Length -gt 1920000 -or $data.Length%4){throw "Invalid $name"}
        $writer.Write([int]($data.Length/4))
        $writer.Write($data)
        Write-Output "$name  $($data.Length / 4) samples"
    }
    $writer.Flush()
    [IO.File]::WriteAllBytes((Join-Path $folder 'sounds.bin'),$bank.ToArray())
}finally{
    $writer.Dispose()
    $bank.Dispose()
    if(Test-Path -LiteralPath $tmp){Remove-Item -LiteralPath $tmp}
}
