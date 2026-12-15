$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.ps1" -Tests
$bin = Join-Path $PSScriptRoot 'bin'
& "$PSScriptRoot\test-install.ps1"
$reader = Join-Path $bin 'test.exe'
$log = Join-Path $bin ([Guid]::NewGuid().ToString())
$null = New-Item -ItemType Directory -Path $log
$oldLog = $env:GTA6WHEEL_TEST_LOG
try {
    $env:GTA6WHEEL_TEST_LOG = $log
    & $reader (Join-Path $bin 'GTA6Wheel.Test.dll')
    if ($LASTEXITCODE) { throw 'Mock VISE tests failed' }
} finally {
    $env:GTA6WHEEL_TEST_LOG = $oldLog
    [IO.Directory]::Delete($log)
}
$old = $env:GTA6WHEEL_TEST_READER
try {
    $env:GTA6WHEEL_TEST_READER = $reader
    Write-Output 'Testing S2 and S3 interop with a simulated actuator. No DirectInput hardware commands.'
    dotnet test "$PSScriptRoot\..\tests" -c Release --artifacts-path "$bin\dotnet" --blame-hang-timeout 60s
    if ($LASTEXITCODE) { throw '.NET, simulated FFB or native bridge tests failed' }
} finally { $env:GTA6WHEEL_TEST_READER = $old }
