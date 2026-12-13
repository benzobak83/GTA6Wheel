param([Parameter(Mandatory=$true)][int]$GameId,
      [Parameter(Mandatory=$true)][string]$ExpectedHash)
$ErrorActionPreference = 'Stop'
$data = Join-Path $env:LOCALAPPDATA 'GTA6Wheel'
$log = Join-Path $data 'plugin-update.log'
$plugin = Join-Path $PSScriptRoot '..\plugin'
try {
    $config = Join-Path $data 'vodka-path.txt'
    $root = (Get-Content -LiteralPath $config -Raw -Encoding UTF8).Trim()
    $game = Get-Process -Id $GameId -ErrorAction SilentlyContinue
    if ($game) {
        if ($game.Path -ne (Join-Path $root 'vodka.exe')) { throw 'Unexpected game path' }
        "Waiting for Vodka PID $GameId to exit. SHA256 $ExpectedHash" | Set-Content -LiteralPath $log
        $game.WaitForExit()
    }
    if ((Get-Content -LiteralPath $config -Raw -Encoding UTF8).Trim() -ne $root) { throw 'Vodka path changed' }
    if ((Get-FileHash -LiteralPath (Join-Path $plugin 'bin\GTA6Wheel.asi')).Hash -ne $ExpectedHash) {
        throw 'Build changed while waiting'
    }
    & (Join-Path $plugin 'install.ps1') -VodkaRoot $root | Add-Content -LiteralPath $log
    $installed = Join-Path $root 'plugins\GTA6Wheel.asi'
    if ((Get-FileHash -LiteralPath $installed).Hash -ne $ExpectedHash -or
        [IO.File]::ReadAllText("$installed.sha256") -ne "GTA6Wheel S2 $ExpectedHash") {
        throw 'Installed hash mismatch'
    }
    "Verified $ExpectedHash" | Add-Content -LiteralPath $log
} catch {
    "Update failed: $_" | Add-Content -LiteralPath $log
    throw
}
