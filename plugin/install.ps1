param(
    [Parameter(Mandatory=$true)][string]$VodkaRoot,
    [switch]$Remove
)
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $VodkaRoot).FullName
$pluginsPath = Join-Path $root 'plugins'
if (!$Remove) {
    if (!(Test-Path -LiteralPath (Join-Path $root 'vodka.exe') -PathType Leaf)) {
        throw 'Missing vodka.exe'
    }
    if (!(Test-Path -LiteralPath (Join-Path $root 'vise_core.dll') -PathType Leaf)) {
        throw 'Missing vise_core.dll'
    }
    if (!(Test-Path -LiteralPath $pluginsPath)) {
        if (Get-Process -Name vodka -ErrorAction SilentlyContinue) { throw 'Close the game first' }
        $null = [IO.Directory]::CreateDirectory($pluginsPath)
    }
}
$plugins = Get-Item -LiteralPath $pluginsPath
if (!$plugins.PSIsContainer -or ($plugins.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Expected a local plugins directory'
}
$path = Join-Path $plugins.FullName 'GTA6Wheel.asi'
$receipt = "$path.sha256"
$parked = Join-Path $plugins.FullName '.disabled'
if ((Test-Path -LiteralPath $parked) -and
    ((Get-Item -Force -LiteralPath $parked).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Unexpected disabled folder link'
}
$paths = @($path, "$path.disabled", "$path.off", (Join-Path $parked 'GTA6Wheel.asi'))
$matchesOnDisk = @($paths | Where-Object { Test-Path -LiteralPath $_ })
if ($Remove -or $matchesOnDisk.Count -or (Test-Path -LiteralPath $receipt)) {
    if (!(Test-Path -LiteralPath $receipt -PathType Leaf) -or
        ((Get-Item -LiteralPath $receipt -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Invalid GTA6Wheel receipt'
    }
    $expected = [IO.File]::ReadAllText($receipt)
    if ($expected -notmatch '^GTA6Wheel S2 [0-9A-F]{64}$') { throw 'Invalid GTA6Wheel receipt' }
    if ($matchesOnDisk.Count -ne 1) { throw 'Missing or ambiguous plugin' }
    $file = Get-Item -LiteralPath $matchesOnDisk[0]
    if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $expected -cne "GTA6Wheel S2 $((Get-FileHash -LiteralPath $file.FullName).Hash)") {
        throw 'Plugin changed, refusing removal'
    }
}
if ($Remove) {
    if (Get-Process -Name vodka -ErrorAction SilentlyContinue) { throw 'Close the game first' }
    Remove-Item -LiteralPath $file.FullName
    Remove-Item -LiteralPath $receipt
    Write-Output 'Removed GTA6Wheel'
    return
}
$source = Join-Path $PSScriptRoot 'bin\GTA6Wheel.asi'
$hash = (Get-FileHash -LiteralPath $source).Hash
if ($matchesOnDisk.Count) {
    if ($file.FullName -ne $path) { throw 'Plugin disabled' }
    if ($expected -ceq "GTA6Wheel S2 $hash") {
        Write-Output 'Already installed'
        return
    }
}
if (Get-Process -Name vodka -ErrorAction SilentlyContinue) { throw 'Close the game first' }
$bytes = [Text.Encoding]::ASCII.GetBytes("GTA6Wheel S2 $hash")
if ($matchesOnDisk.Count) {
    $stage = "$path.$([Guid]::NewGuid()).tmp"
    $backup = "$stage.bak"
    try {
        [IO.File]::Copy($source, $stage)
        [IO.File]::WriteAllBytes("$stage.sha256", $bytes)
        [IO.File]::Replace($stage, $path, $backup)
        try {
            [IO.File]::Replace("$stage.sha256", $receipt, "$backup.sha256")
        } catch {
            [IO.File]::Replace($backup, $path, $stage)
            throw
        }
        [IO.File]::Delete($backup)
        [IO.File]::Delete("$backup.sha256")
    } finally {
        [IO.File]::Delete($stage)
        [IO.File]::Delete("$stage.sha256")
    }
    Write-Output "Updated GTA6Wheel S2 ($hash)"
    return
}
$stream = [IO.File]::Open($receipt, [IO.FileMode]::CreateNew)
try {
    try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    [IO.File]::Copy($source, $path, $false)
} catch {
    Remove-Item -LiteralPath $receipt
    throw
}
Write-Output "Installed GTA6Wheel S2 ($hash)"
