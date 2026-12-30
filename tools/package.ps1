#requires -Version 7.4
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^(win|linux|osx)-(x64|arm64)$')][string]$Rid
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location (Split-Path $PSScriptRoot)
try {
    if ($Rid -ne [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier) {
        throw "Run on a native $Rid host"
    }
    $folder = "bin/publish/$Rid/$Version"
    $packages = "bin/velopack/$Rid/$Version"
    $output = "bin/release/$Rid/$Version"
    $exe = if ($IsWindows) { 'Tessera.exe' } else { 'Tessera' }
    $icon = if ($IsWindows) { 'src/Tessera.App/Assets/Tessera.ico' }
            elseif ($IsMacOS) { 'packaging/Tessera.icns' }
            else { 'src/Tessera.App/Assets/graph-dark.png' }
    dotnet tool restore
    dotnet publish src/Tessera.App -c Release -r $Rid --self-contained true "-p:Version=$Version" -p:DebugType=None -o $folder
    dotnet vpk pack --skip-updates --packId Tessera --packTitle Tessera --packAuthors nicocossiom --packVersion $Version --runtime $Rid --channel $Rid --packDir $folder --mainExe $exe --icon $icon --outputDir $packages
    $manifest = "$packages/releases.$Rid.json"
    $full = @((Get-Content $manifest -Raw | ConvertFrom-Json).Assets | Where-Object Type -eq Full)
    if ($full.Count -ne 1 -or $full[0].Version -ne $Version) { throw "Invalid $Rid feed" }
    New-Item -ItemType Directory -Force $output | Out-Null
    Copy-Item $manifest $output
    Copy-Item (Join-Path $packages $full[0].FileName) $output
    $formats = if ($IsWindows) { 'exe','zip' } elseif ($IsMacOS) { 'pkg' } else { 'AppImage' }
    foreach ($format in $formats) {
        $asset = @(Get-ChildItem $packages -Filter "*.$format")
        if ($asset.Count -ne 1) { throw "Expected one $format installer or archive" }
        $suffix = if ($format -eq 'zip') { '-Portable' } elseif ($format -eq 'exe') { '-Setup' } else { '' }
        Copy-Item $asset[0].FullName "$output/Tessera-$Version-$Rid$suffix.$format"
    }
} finally { Pop-Location }
