$ErrorActionPreference = "Stop"
$sdk = $env:ANDROID_HOME
if (!$sdk) { $sdk = $env:ANDROID_SDK_ROOT }
$jar = "$sdk/platforms/android-35/android.jar"
$classes = Join-Path $PSScriptRoot 'build/checks'
New-Item -ItemType Directory -Force $classes | Out-Null
$files = (Get-ChildItem "$PSScriptRoot/src" -Recurse -Filter "*.java").FullName
$tests = (Get-ChildItem "$PSScriptRoot/tests" -Filter "*.java").FullName
& javac -encoding UTF-8 --release 8 -cp $jar -d $classes @files @tests
if ($LASTEXITCODE) { throw "Java compilation failed" }
foreach ($test in 'EditChecks','ExportChecks','DetectionChecks','UpdateChecks','SourceChecks') {
    & java -cp "$classes;$jar" "cn.yueci.editor.$test" "$PSScriptRoot/../windows/model.bin" "$PSScriptRoot/../windows/sound.bin"
    if ($LASTEXITCODE) {throw "$test failed"}
}
& java -cp "$classes;$jar" cn.yueci.editor.Checks
if ($LASTEXITCODE) { throw "Android checks failed" }
$bank = Join-Path $PSScriptRoot '../private/sounds.bin'
if (Test-Path -LiteralPath $bank) {
    & java -cp "$classes;$jar" cn.yueci.editor.Checks $bank
    if ($LASTEXITCODE) { throw "Android local sound checks failed" }
}
