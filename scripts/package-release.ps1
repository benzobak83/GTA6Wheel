param([string]$OutputDirectory)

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
    Copy-Item -LiteralPath "$publish\GTA6Wheel.Launcher.exe", "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.md", "$root\THIRD-PARTY-NOTICES.ru.md" -Destination $bundle
    Copy-Item -LiteralPath "$publish\plugin", "$root\licenses" -Destination $bundle -Recurse
    Copy-Item -LiteralPath "$root\Start.cmd", "$root\Start-EyeTrack.cmd", "$root\CHANGELOG.md", "$root\CHANGELOG.ru.md" -Destination $bundle
    $docs = New-Item -ItemType Directory -Path "$bundle\docs"
    Copy-Item -LiteralPath "$root\docs\launcher.png" -Destination $docs.FullName
    Copy-Item -LiteralPath "$root\docs\readme" -Destination $docs.FullName -Recurse
    $tracking = New-Item -ItemType Directory -Path "$bundle\tracking"
    Copy-Item -LiteralPath "$root\tracking\tracker.py", "$root\tracking\setup_ui.py", "$root\tracking\requirements.txt", "$root\tracking\options.json", "$root\tracking\english.json" -Destination $tracking.FullName
    foreach ($readmeName in 'README.md', 'README.ru.md') {
        $readme = (Get-Content -LiteralPath (Join-Path $root $readmeName) -Raw -Encoding UTF8) -split '<!-- source-build -->', 2
        if ($readme.Count -ne 2 -or !$readme[0].Contains("$name.zip")) {
            throw "Update the release archive name and source-build marker in $readmeName"
        }
        Set-Content -LiteralPath (Join-Path $bundle $readmeName) -Value $readme[0].TrimEnd() -Encoding UTF8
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
    Copy-Item -LiteralPath "$coreLicense\LICENSE.TXT" -Destination "$bundle\licenses\dotnet-runtime-LICENSE.txt"
    Copy-Item -LiteralPath "$coreLicense\THIRD-PARTY-NOTICES.TXT" -Destination "$bundle\licenses\dotnet-runtime-NOTICES.txt"
    foreach ($component in 'winforms', 'wpf') {
        $source = "https://raw.githubusercontent.com/dotnet/$component/v$runtimeVersion"
        Invoke-WebRequest "$source/LICENSE.TXT" -UseBasicParsing -OutFile "$bundle\licenses\dotnet-$component-LICENSE.txt"
        Invoke-WebRequest "$source/THIRD-PARTY-NOTICES.TXT" -UseBasicParsing -OutFile "$bundle\licenses\dotnet-$component-NOTICES.txt"
    }

    $archive = Join-Path $stage "$name.zip"
    Compress-Archive -Path "$bundle\*" -DestinationPath $archive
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
