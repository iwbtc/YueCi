param([string]$KeyStore,[string]$Alias='yueci',[string]$Output='YueCi.apk')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$sdk=$env:ANDROID_HOME
if(!$sdk){$sdk=$env:ANDROID_SDK_ROOT}
if(!$sdk){throw 'Set ANDROID_HOME first'}
$tools=Get-ChildItem "$sdk/build-tools" -Directory | Where-Object Name -match '^\d+\.\d+\.\d+$' | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
$tools=$tools.FullName
$jar="$sdk/platforms/android-35/android.jar"
if(!(Test-Path $jar)){throw 'Install SDK platform 35'}
function Invoke-BuildStep($FileName,[string[]]$Parameters) {
 & $FileName @Parameters
 if($LASTEXITCODE -ne 0){throw "$FileName failed with exit code $LASTEXITCODE"}
}
# Keep paths passed to aapt2 relative, including on non-ASCII workspaces.
$build='build/'+[guid]::NewGuid().ToString('N')
New-Item -ItemType Directory -Path "$build/classes","$build/assets","$build/dex" -Force |Out-Null
Copy-Item ../windows/model.bin,../windows/sound.bin,../windows/features.bin "$build/assets"
Copy-Item ../windows/Valley.png,../windows/Sakura.png "$build/assets"
Copy-Item -LiteralPath ../updates/public-key.der -Destination "$build/assets/update-key.der"
if(Test-Path -LiteralPath ../private/sounds.bin){Copy-Item -LiteralPath ../private/sounds.bin -Destination "$build/assets/sounds.bin"}
Invoke-BuildStep "$tools/aapt2.exe" @('compile','--dir','res','-o',"$build/res.zip")
Invoke-BuildStep "$tools/aapt2.exe" @('link','-I',$jar,'--manifest','AndroidManifest.xml','-A',"$build/assets",'-o',"$build/app.apk","$build/res.zip")
$files=(Get-ChildItem -Recurse src -Filter '*.java').FullName
Invoke-BuildStep javac (@('-encoding','UTF-8','--release','8','-cp',$jar,'-d',"$build/classes")+$files)
Invoke-BuildStep jar @('cf',"$build/input.jar",'-C',"$build/classes",'.')
Invoke-BuildStep "$tools/d8.bat" @('--release','--min-api','29','--lib',$jar,'--output',"$build/dex","$build/input.jar")
Invoke-BuildStep jar @('uf',"$build/app.apk",'-C',"$build/dex",'classes.dex')
Invoke-BuildStep "$tools/zipalign.exe" @('-f','4',"$build/app.apk","$build/aligned.apk")
if(!$KeyStore){
 $KeyStore=Join-Path $PSScriptRoot 'build/debug.p12'
 $env:YUECI_PASS='android'
 if(!(Test-Path -LiteralPath $KeyStore)){
 Invoke-BuildStep keytool @('-genkeypair','-keystore',$KeyStore,'-alias',$Alias,'-keyalg','RSA','-keysize','2048','-validity','10000','-dname','CN=Local Android Build','-storepass:env','YUECI_PASS')
 }
}
if(!$env:YUECI_PASS){throw 'Set YUECI_PASS before signing'}
Invoke-BuildStep "$tools/apksigner.bat" @('sign','--ks',$KeyStore,'--ks-key-alias',$Alias,'--ks-pass','env:YUECI_PASS','--out',$Output,"$build/aligned.apk")
Invoke-BuildStep "$tools/apksigner.bat" @('verify','--verbose',$Output)
