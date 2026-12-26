# Builds the installer and the update files.
# Files of earlier releases that are already in the output folder are used to make a small update from the last one.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Output,
    [string]$Notes
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$publish = "$root/artifacts/publish"
if (-not $Output) { $Output = "$root/artifacts/release" }
function Invoke-Checked { & $args[0] $args[1..($args.Count - 1)]; if ($LASTEXITCODE) { throw "$($args[0..1]) failed ($LASTEXITCODE)" } }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Push-Location $root
try {
    Invoke-Checked dotnet tool restore
    Invoke-Checked dotnet publish src/Deck.App -c Release -r win-x64 --self-contained -o $publish "-p:Version=$Version" -p:DebugType=none -p:SatelliteResourceLanguages=en

    # The modules that run inside Deck come with it. Deck adds them for the user at start.
    foreach ($module in Get-ChildItem "$root/modules" -Directory | Where-Object { (Test-Path "$($_.FullName)/deck.json") -and (Get-ChildItem $_.FullName -Filter *.csproj) }) {
        Invoke-Checked dotnet publish $module.FullName -c Release -o "$publish/modules/$($module.Name)" "-p:Version=$Version" -p:DebugType=none -p:SatelliteResourceLanguages=en
    }

    # .NET travels with Deck, so its licences do too.
    New-Item -ItemType Directory "$publish/licences" | Out-Null
    $dotnet = Split-Path (Get-Command dotnet).Source
    Copy-Item "$dotnet/LICENSE.txt" "$publish/licences/dotnet-license.txt"
    Copy-Item "$dotnet/ThirdPartyNotices.txt" "$publish/licences/dotnet-third-party-notices.txt"

    # Not "Deck": removing the program deletes its folder in %LOCALAPPDATA%, and "Deck" there holds the user's data.
    $pack = 'vpk', 'pack', '--packId', 'DeckToolbar', '--packVersion', $Version, '--packDir', $publish, '--mainExe', 'Deck.exe',
        '--packTitle', 'Deck', '--packAuthors', 'iamJohnnySam', '--icon', "$root/src/Deck.App/Assets/deck.ico",
        '--shortcuts', 'StartMenuRoot', '--outputDir', $Output
    if ($Notes) { $pack += '--releaseNotes', $Notes }
    Invoke-Checked dotnet @pack
}
finally { Pop-Location }
