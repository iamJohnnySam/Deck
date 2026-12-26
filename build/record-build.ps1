<#
.SYNOPSIS
Writes builds into modules/builds.json, the list Deck reads to find app updates. Nobody edits the list by hand.

.EXAMPLE
./build/record-build.ps1
Records the modules that come with Deck, at their deck.json version and the Deck version in Directory.Build.props.

.EXAMPLE
./build/record-build.ps1 -Zip modules/viewer/out/Viewer.zip -Url https://github.com/iamJohnnySam/Deck/releases/download/viewer-1.0.1/Viewer.zip
Records an app's zip and the address it is served from. Put the zip there before people's Decks look.

.EXAMPLE
./build/record-build.ps1 -Zip Tracker.zip -Url Tracker.zip -List D:\OneDrive\Deck\builds.json
Records a private app in a list of its own. A relative -Url is read from the list's folder.
#>
param([string]$Zip, [string]$Url, [string]$List = (Join-Path $PSScriptRoot '../modules/builds.json'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Resolve-Path (Join-Path $PSScriptRoot '..')

$builds = @()
if (Test-Path $List) { $builds = @((Get-Content $List -Raw | ConvertFrom-Json).builds) }

function Put($entry) {
    $script:builds = @($script:builds | Where-Object { $_.id -ne $entry.id }) + [pscustomobject]$entry
    "recorded $($entry.id) $($entry.version)"
}

if ($Zip) {
    if (-not $Url) { throw 'Give -Url, the address the zip is served from.' }
    $archive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $Zip))
    try {
        $entry = $archive.Entries | Where-Object FullName -eq 'deck.json' | Select-Object -First 1
        if (-not $entry) { throw "$Zip has no deck.json at its top." }
        $reader = New-Object System.IO.StreamReader($entry.Open())
        try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    } finally { $archive.Dispose() }
    $record = [ordered]@{ id = $manifest.id; name = $manifest.name; type = $manifest.type; version = $manifest.version; file = $Url; sha256 = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLowerInvariant() }
    if ($manifest.type -eq 'module') { $record.deck = ([xml](Get-Content "$root/Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
    Put $record
} else {
    $deck = ([xml](Get-Content "$root/Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    foreach ($folder in Get-ChildItem "$root/modules" -Directory) {
        $file = Join-Path $folder.FullName 'deck.json'
        if (-not (Test-Path $file) -or -not (Get-ChildItem $folder.FullName -Filter *.csproj)) { continue }
        $manifest = Get-Content $file -Raw | ConvertFrom-Json
        if ($manifest.type -ne 'module') { continue }
        Put ([ordered]@{ id = $manifest.id; name = $manifest.name; type = 'module'; version = $manifest.version; deck = $deck })
    }
}

$json = [pscustomobject]@{ builds = @($builds | Sort-Object id) } | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText([System.IO.Path]::GetFullPath($List), $json + "`n", (New-Object System.Text.UTF8Encoding($false)))
