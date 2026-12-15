<#
.SYNOPSIS
  Runs the Android link client (JVM unit test LinkInteropTest) against the REAL desktop link server.
  Starts tools/interop-harness (C#), passes its pairing URI to Gradle, and reports both sides.
.PARAMETER Dotnet   Path to dotnet.exe (.NET 10 SDK). Default: %USERPROFILE%\.dotnet10\dotnet.exe
.PARAMETER JavaHome JDK 17. Default: %USERPROFILE%\.jdk17
.PARAMETER Gradle   Gradle launcher. Default: the project's gradlew.bat
#>
param([string]$Dotnet = "$env:USERPROFILE\.dotnet10\dotnet.exe", [string]$JavaHome = "$env:USERPROFILE\.jdk17", [string]$Gradle = "")
$ErrorActionPreference = "Stop"
$android = Split-Path -Parent $PSScriptRoot
$invite = Join-Path ([IO.Path]::GetTempPath()) ("smartbeam-invite-" + [guid]::NewGuid().ToString("N") + ".txt")
$log = "$invite.harness.log"

$harness = Start-Process $Dotnet -ArgumentList @("run", "--project", (Join-Path $android "tools\interop-harness"), "--", $invite) `
    -RedirectStandardOutput $log -NoNewWindow -PassThru
$null = $harness.Handle # cache the handle, otherwise Windows PowerShell cannot read ExitCode later
try {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path $invite) -and $sw.Elapsed.TotalSeconds -lt 180 -and -not $harness.HasExited) { Start-Sleep -Milliseconds 300 }
    if (-not (Test-Path $invite)) { throw "Harness did not start (see $log)." }
    $env:SMARTBEAM_INVITE = Get-Content $invite -Raw
    $env:JAVA_HOME = $JavaHome
    Push-Location $android
    if (-not $Gradle) { $Gradle = Join-Path $android "gradlew.bat" }
    try { & $Gradle --no-daemon --console=plain :app:testDebugUnitTest --tests "com.autodcl.smartbeam.link.LinkInteropTest" --rerun-tasks -i | Select-String -Pattern "link:|command:|LinkInteropTest|BUILD|FAILED|PASSED" }
    finally { Pop-Location }
    $gradleOk = $LASTEXITCODE -eq 0
    $harness.WaitForExit(30000) | Out-Null
    Get-Content $log | Where-Object { $_ -match 'PASS|FAIL|INTEROP' }
    if (-not $gradleOk -or $harness.ExitCode -ne 0) { throw "Interop test failed (gradle ok: $gradleOk, harness exit: $($harness.ExitCode))." }
    "Android <-> desktop interop: OK"
}
finally {
    if (-not $harness.HasExited) { $harness.Kill() }
    Remove-Item $invite -ErrorAction SilentlyContinue
    Remove-Item Env:SMARTBEAM_INVITE -ErrorAction SilentlyContinue
}
