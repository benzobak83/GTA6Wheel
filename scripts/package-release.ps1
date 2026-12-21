param(
    [string]$OutputDirectory,
    [string]$PublishedPlugin,
    [string]$PublishedPluginSha256
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
$artifacts = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $root 'artifacts' }
$null = New-Item -ItemType Directory -Force -Path $artifacts
$artifacts = (Get-Item -LiteralPath $artifacts).FullName
$stage = Join-Path $artifacts ("package-" + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage

try {
    & "$root\plugin\build.ps1"
    $project = Join-Path $root 'launcher\GTA6Wheel.Launcher.csproj'
    [xml]$settings = Get-Content -LiteralPath $project
    $version = $settings.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    $name = "GTA6Wheel-$version-win-x64"
    $publish = Join-Path $stage 'publish'
    dotnet publish $project -c Release -r win-x64 --self-contained true -o $publish `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
    if ($LASTEXITCODE) { throw 'Launcher publish failed' }

    $bundle = Join-Path $stage 'bundle'
    $null = New-Item -ItemType Directory -Path $bundle
    # Keep one unambiguous entry point. Use a clean staging tree so existing
    # developer outputs, console executables and backups never enter the ZIP.
    $launcher = 'GTA6Wheel Launcher.exe'
    $data = (New-Item -ItemType Directory -Path "$bundle\Data").FullName
    $docs = (New-Item -ItemType Directory -Path "$bundle\Docs").FullName
    Copy-Item -LiteralPath "$publish\GTA6Wheel.Launcher.exe" -Destination (Join-Path $bundle $launcher)
    Copy-Item -LiteralPath "$publish\plugin" -Destination $data -Recurse
    # For launcher-only releases, preserve the installed binary's exact identity.
    # Rebuilding unchanged C sources can change the PE timestamp and PDB ID.
    if ($PublishedPlugin -or $PublishedPluginSha256) {
        if (!$PublishedPlugin -or $PublishedPluginSha256 -notmatch '^[a-fA-F0-9]{64}$') {
            throw 'Supply both the published ASI and its verified SHA-256'
        }
        $bundledPlugin = Join-Path $data 'plugin\bin\GTA6Wheel.asi'
        Copy-Item -LiteralPath $PublishedPlugin -Destination $bundledPlugin -Force
        if ((Get-FileHash -LiteralPath $bundledPlugin -Algorithm SHA256).Hash -ne $PublishedPluginSha256) {
            throw 'Published plugin SHA-256 mismatch'
        }
    }
    Copy-Item -LiteralPath "$root\Start-EyeTrack.cmd" -Destination $data
    $tracking = (New-Item -ItemType Directory -Path "$data\tracking").FullName
    Copy-Item -LiteralPath "$root\tracking\tracker.py", "$root\tracking\setup_ui.py", "$root\tracking\requirements.txt", "$root\tracking\options.json", "$root\tracking\english.json" -Destination $tracking
    Copy-Item -LiteralPath "$root\LICENSE", "$root\CHANGELOG.md", "$root\CHANGELOG.ru.md" -Destination $docs
    Copy-Item -LiteralPath "$root\licenses", "$root\docs\readme" -Destination $docs -Recurse
    Copy-Item -LiteralPath "$root\docs\launcher.png" -Destination $docs
    foreach ($manual in 'manual.en.md', 'manual.ru.md') {
        $text = Get-Content -LiteralPath "$root\docs\$manual" -Raw -Encoding UTF8
        $text = $text.Replace('](../README', '](README')
        # Commands for a source checkout aren't shipped in the portable folder.
        $text = $text -replace '\[(Start-[\w-]+\.cmd)\]\(\.\./\1\)', '$1'
        Set-Content -LiteralPath (Join-Path $docs $manual) -Value $text -Encoding UTF8
    }
    foreach ($notice in 'THIRD-PARTY-NOTICES.md', 'THIRD-PARTY-NOTICES.ru.md') {
        $text = Get-Content -LiteralPath (Join-Path $root $notice) -Raw -Encoding UTF8
        Set-Content -LiteralPath (Join-Path $docs $notice) -Encoding UTF8 -Value $text.Replace('](tracking/', '](../Data/tracking/')
    }
    foreach ($readmeName in 'README.md', 'README.ru.md') {
        $readme = (Get-Content -LiteralPath (Join-Path $root $readmeName) -Raw -Encoding UTF8) -split '<!-- source-build -->', 2
        if ($readme.Count -ne 2 -or !$readme[0].Contains($launcher) -or
            ($version -notmatch '-' -and !$readme[0].Contains("$name.zip"))) {
            throw "Update the release archive name and source-build marker in $readmeName"
        }
        $text = $readme[0].TrimEnd().Replace('src="docs/', 'src="').Replace('srcset="docs/', 'srcset="').Replace('](docs/', '](')
        Set-Content -LiteralPath (Join-Path $docs $readmeName) -Value $text -Encoding UTF8
    }

    # Single-file publishing can omit the referenced console application's
    # runtimeconfig. Read the launcher's own build output before bundling.
    $runtimePath = dotnet msbuild $project -nologo -p:Configuration=Release -p:RuntimeIdentifier=win-x64 `
        -p:SelfContained=true -p:PublishSingleFile=true -getProperty:ProjectRuntimeConfigFilePath
    if ($LASTEXITCODE -or !$runtimePath) { throw 'Could not locate the launcher runtime configuration' }
    $runtimeConfig = Get-Content -LiteralPath $runtimePath -Raw | ConvertFrom-Json
    $runtimeVersion = ($runtimeConfig.runtimeOptions.includedFrameworks |
        Where-Object name -eq 'Microsoft.NETCore.App').version
    if (!$runtimeVersion) { throw 'Could not determine the bundled .NET version' }
    $assets = Get-Content -LiteralPath "$root\launcher\obj\project.assets.json" -Raw | ConvertFrom-Json
    $coreLicense = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object {
        Join-Path $_ "microsoft.netcore.app.runtime.win-x64\$runtimeVersion"
    } | Where-Object { Test-Path -LiteralPath "$_\LICENSE.TXT" } | Select-Object -First 1
    if (!$coreLicense) { throw 'Could not locate licensing files for the bundled .NET runtime' }
    Copy-Item -LiteralPath "$coreLicense\LICENSE.TXT" -Destination "$docs\licenses\dotnet-runtime-LICENSE.txt"
    Copy-Item -LiteralPath "$coreLicense\THIRD-PARTY-NOTICES.TXT" -Destination "$docs\licenses\dotnet-runtime-NOTICES.txt"
    foreach ($component in 'winforms', 'wpf') {
        $source = "https://raw.githubusercontent.com/dotnet/$component/v$runtimeVersion"
        Invoke-WebRequest "$source/LICENSE.TXT" -UseBasicParsing -OutFile "$docs\licenses\dotnet-$component-LICENSE.txt"
        Invoke-WebRequest "$source/THIRD-PARTY-NOTICES.TXT" -UseBasicParsing -OutFile "$docs\licenses\dotnet-$component-NOTICES.txt"
    }

    $archive = Join-Path $stage "$name.zip"
    Compress-Archive -Path "$bundle\*" -DestinationPath $archive
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entries = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        $files = @($entries | Where-Object { $_ -notmatch '/' })
        if ($files.Count -ne 1 -or $files[0] -ne $launcher) { throw 'Expected exactly one launcher in the ZIP root' }
        foreach ($file in 'Data/plugin/bin/GTA6Wheel.asi', 'Data/plugin/install.ps1', 'Data/Start-EyeTrack.cmd',
            'Data/tracking/tracker.py', 'Data/tracking/setup_ui.py', 'Data/tracking/requirements.txt',
            'Data/tracking/options.json', 'Data/tracking/english.json', 'Docs/README.md', 'Docs/README.ru.md', 'Docs/LICENSE') {
            if ($file -notin $entries) { throw "Missing portable file: $file" }
        }
    } finally { $zip.Dispose() }
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$stage\$name.zip.sha256" -Encoding ASCII -Value "$hash  $name.zip"
    Move-Item -LiteralPath $archive, "$stage\$name.zip.sha256" -Destination $artifacts -Force
    Write-Output (Join-Path $artifacts "$name.zip")
} finally {
    $resolved = (Get-Item -LiteralPath $stage).FullName
    if ((Split-Path -Parent $resolved) -eq $artifacts -and
        (Split-Path -Leaf $resolved) -match '^package-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
