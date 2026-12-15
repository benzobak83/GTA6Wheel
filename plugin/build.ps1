param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$revision = 'a34372794d21f3e139d93ed9d341376dbcc5f2fe'
$hash = '8669890F759DC2559B02CBB01E8A62228D955C7C85AB8D541126AF6F586E1F20'
$bin = Join-Path $PSScriptRoot 'bin'
$null = New-Item -ItemType Directory -Force -Path $bin
$sdk = Join-Path $bin 'vise.h'
if (!(Test-Path -LiteralPath $sdk)) {
    Invoke-WebRequest "https://raw.githubusercontent.com/letilav0/VISE/$revision/sdk/include/vise.h" -OutFile $sdk -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $sdk).Hash -ne $hash) { throw 'Unexpected VISE SDK hash' }
$zig = $env:ZIG_EXE
if (!$zig) {
    $zig = (Get-Command zig.exe -ErrorAction SilentlyContinue).Source
    if (!$zig) { $zig = Join-Path $env:TEMP 'GTA6Wheel-toolchain\ziglang\zig.exe' }
}
if (!(Test-Path -LiteralPath $zig)) { throw 'Set ZIG_EXE to the path of zig.exe (tested 0.15.2)' }
Push-Location -LiteralPath $bin
try {
    $cc = @('cc','-target','x86_64-windows-gnu','-std=c11','-Wall','-Wextra','-Werror','-I.','-luser32','-lbcrypt')
    & $zig @cc -O2 -shared ../wheel.c ../drive.c -o GTA6Wheel.dll
    if ($LASTEXITCODE) { throw 'ASI build failed' }
    Copy-Item -LiteralPath GTA6Wheel.dll -Destination GTA6Wheel.asi -Force
    if ($Tests) {
        # Neither the mock host nor its plugin may use the live game's IPC objects.
        & $zig @cc -DGTA6WHEEL_MOCK -O2 -shared ../wheel.c ../drive.c -o GTA6Wheel.Test.dll
        if ($LASTEXITCODE) { throw 'Mock plugin build failed' }
        & $zig @cc -DGTA6WHEEL_MOCK -O0 ../test.c ../drive.c -o test.exe
        if ($LASTEXITCODE) { throw 'Test build failed' }
    }
} finally { Pop-Location }
