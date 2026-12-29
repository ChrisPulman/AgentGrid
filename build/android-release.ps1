# Run the build without credentials. Only the signing step receives the release secrets.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Build','Sign')][string]$Stage,
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Version -cnotmatch '^(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,2})$') {
    throw 'Expected a three-part release version with minor and patch below 1000.'
}
$code = [long]$Matches[1] * 1000000 + [int]$Matches[2] * 1000 + [int]$Matches[3]
if ($code -lt 1 -or $code -gt 2100000000) { throw 'Version exceeds the Android versionCode range.' }

$project = 'mobile/AgentGrid.Android'
$package = 'com.chrispulman.agentgrid'
$inputApk = "$project/bin/Release/net11.0-android37.0/$package.apk"
if ($Stage -eq 'Build') {
    $env:MinVerVersionOverride = $Version
    dotnet publish $project -c Release -p:AndroidPackageFormats=apk "-p:ApplicationDisplayVersion=$Version" "-p:ApplicationVersion=$code" "-p:AndroidSdkDirectory=$env:ANDROID_HOME" "-p:JavaSdkDirectory=$env:JAVA_HOME"
    if (!(Test-Path -LiteralPath $inputApk)) { throw 'Missing unsigned APK.' }
    return
}

$expected = 'D7DAEF69EA3081E1E8CB7262DA121601DE3EE1EE4179471682A7B4DE75EDD0DB'
$tools = Join-Path $env:ANDROID_HOME 'build-tools/37.0.0'
if (!$env:ANDROID_KEYSTORE_BASE64 -or !$env:ANDROID_KEYSTORE_PASSWORD) {
    throw 'Configure both Android signing secrets in the release environment.'
}
$stageDir = [IO.Directory]::CreateTempSubdirectory('agentgrid-apk-').FullName
$key = Join-Path $stageDir 'key.p12'
$aligned = Join-Path $stageDir 'aligned.apk'
$signed = Join-Path $stageDir 'signed.apk'
try {
    [IO.File]::WriteAllBytes($key, [Convert]::FromBase64String($env:ANDROID_KEYSTORE_BASE64))
    $env:ANDROID_KEYSTORE_BASE64 = $null
    & "$tools/zipalign" -P 16 -f 4 $inputApk $aligned
    & "$env:JAVA_HOME/bin/java" -jar "$tools/lib/apksigner.jar" sign --ks $key --ks-type PKCS12 --ks-key-alias agentgrid --ks-pass env:ANDROID_KEYSTORE_PASSWORD --v4-signing-enabled false --out $signed $aligned
    $env:ANDROID_KEYSTORE_PASSWORD = $null
    $cert = & "$env:JAVA_HOME/bin/java" -jar "$tools/lib/apksigner.jar" verify --verbose --print-certs $signed
    $digests = $cert -match 'certificate SHA-256 digest: '
    if (!$digests -or ($digests -notmatch "certificate SHA-256 digest: $expected$") -or !($cert -match '^Number of signers: 1$')) {
        throw 'The APK signer does not match the AgentGrid Android release certificate.'
    }
    & "$tools/zipalign" -c -P 16 4 $signed
    $info = & "$tools/aapt2" dump badging $signed
    $identity = "package: name='$package' versionCode='$code' versionName='$Version'"
    if (!$info[0].StartsWith($identity) -or ($info -match '^application-debuggable') -or !($info -match "^native-code: .*'arm64-v8a'")) {
        throw 'Invalid APK identity, build mode or architecture.'
    }
    $null = New-Item -ItemType Directory -Force -Path artifacts/android
    $target = "artifacts/android/AgentGrid-$Version-android.apk"
    Copy-Item -LiteralPath $signed -Destination $target
    Get-FileHash -LiteralPath $target
}
finally {
    $env:ANDROID_KEYSTORE_BASE64 = $null
    $env:ANDROID_KEYSTORE_PASSWORD = $null
    foreach ($file in @($key,$aligned,$signed)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    [IO.Directory]::Delete($stageDir)
}
