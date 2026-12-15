$ErrorActionPreference = 'Stop'
$installer = Join-Path $PSScriptRoot 'install.ps1'
$bin = (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'bin')).FullName
$sandbox = Join-Path $bin ("test install " + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $sandbox
$runner = Join-Path $sandbox 'vodka.exe'
$vise = Join-Path $sandbox 'vise_core.dll'
$target = Join-Path $sandbox 'plugins\GTA6Wheel.asi'

function Assert-InstallRejected([string]$reason) {
    try { & $installer -VodkaRoot $sandbox }
    catch {
        if ($_.Exception.Message -eq $reason) { return }
        throw
    }
    throw "Expected installer error: $reason"
}

try {
    Assert-InstallRejected 'Missing vodka.exe'
    [IO.File]::WriteAllText($runner, 'arbitrary runner version')
    Assert-InstallRejected 'Missing vise_core.dll'
    if (Test-Path -LiteralPath "$sandbox\plugins") { throw 'Unexpected write without VISE' }
    [IO.File]::WriteAllText($vise, 'test')
    & $installer -VodkaRoot $sandbox
    [IO.File]::WriteAllText($runner, 'new runner version')
    [IO.File]::WriteAllText($target, 'modified plugin')
    Assert-InstallRejected 'Plugin changed, refusing removal'
    [IO.File]::WriteAllText("$target.sha256", "GTA6Wheel S2 $((Get-FileHash -LiteralPath $target).Hash)")
    & $installer -VodkaRoot $sandbox
    if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath "$bin\GTA6Wheel.asi").Hash) {
        throw 'Plugin update failed'
    }
    & $installer -VodkaRoot $sandbox -Remove
    if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath "$target.sha256")) {
        throw 'Plugin removal failed'
    }
} finally {
    $resolved = (Resolve-Path -LiteralPath $sandbox).Path
    if ((Split-Path -Parent $resolved) -eq $bin -and (Split-Path -Leaf $resolved) -match '^test install [0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
