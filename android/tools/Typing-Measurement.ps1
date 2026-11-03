[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Install','Collect')][string]$Action,
    [Parameter(Mandatory)][string]$Serial,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ApkPath,
    [string]$AdbPath = "$PSScriptRoot/../../../android-sdk/platform-tools/adb.exe"
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$taskPackage = 'jp.aonesenbongi.meltype'
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
function Invoke-Adb([string[]]$Arguments) {
    $result = & $AdbPath -s $Serial @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "ADB failed: $($result -join "`n")" }
    return ($result -join "`n").Trim()
}
if ((Invoke-Adb @('get-state')) -ne 'device') { throw 'The selected device is not ready.' }
if ($Action -eq 'Collect') {
    $taskRemote = "/sdcard/Android/data/$taskPackage/files/typing-pause-measurement"
    foreach ($name in @('state.json','events.jsonl')) {
        Invoke-Adb @('pull', "$taskRemote/$name", (Join-Path $taskOutput $name)) | Out-Null
    }
    & python "$PSScriptRoot/summarize_typing_timing.py" (Join-Path $taskOutput 'events.jsonl') --output (Join-Path $taskOutput 'summary.json')
    if ($LASTEXITCODE -ne 0) { throw 'Timing summary failed.' }
    exit 0
}
if (!$ApkPath -or !(Test-Path -LiteralPath $ApkPath -PathType Leaf)) { throw 'Provide the measurement APK with -ApkPath.' }
function Read-Package {
    $dump = Invoke-Adb @('shell','dumpsys','package',$taskPackage)
    $uid = [regex]::Match($dump, '(?:userId|appId)=(\d+)')
    $code = [regex]::Match($dump, 'versionCode=(\d+)')
    $version = [regex]::Match($dump, 'versionName=([^\s]+)')
    $paths = (Invoke-Adb @('shell','pm','path',$taskPackage)) -split "`r?`n"
    if (!$uid.Success -or !$code.Success -or !$version.Success -or !$paths[0].StartsWith('package:/data/app/')) {
        throw 'Cannot verify the existing standard Meltype installation.'
    }
    return @{ uid = $uid.Groups[1].Value; code = [int]$code.Groups[1].Value; version = $version.Groups[1].Value; paths = $paths }
}
$before = Read-Package
if ($before.code -gt 34) { throw "Installed code $($before.code) is newer than this code34 candidate; do not force a downgrade." }
$before.defaultIme = Invoke-Adb @('shell','settings','get','secure','default_input_method')
$before | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskOutput 'before.json') -Encoding utf8
$index = 0
foreach ($line in $before.paths) {
    $remote = $line.Substring(8)
    $backup = Join-Path $taskOutput ("previous-$index.apk")
    Invoke-Adb @('pull', $remote, $backup) | Out-Null
    $index++
}
Invoke-Adb @('install','-r',([IO.Path]::GetFullPath($ApkPath))) | Out-Null
$after = Read-Package
if ($after.uid -ne $before.uid -or $after.code -ne 34) { throw 'Post-install UID/version check failed.' }
$expected = (Get-FileHash -LiteralPath $ApkPath -Algorithm SHA256).Hash.ToLowerInvariant()
$remoteHash = (Invoke-Adb @('shell','sha256sum',$after.paths[0].Substring(8))).Split(' ')[0].ToLowerInvariant()
if ($remoteHash -ne $expected) { throw 'Installed APK hash mismatch.' }
$after.defaultIme = Invoke-Adb @('shell','settings','get','secure','default_input_method')
@{ serial = $Serial; apkSha256 = $expected; before = $before; after = $after; dataCleared = $false; previousApkCount = $index } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskOutput 'installation.json') -Encoding utf8
Write-Output "Installed measurement APK; UID $($after.uid) retained. Previous APK saved. Default IME: $($after.defaultIme)"
