# Builds the Deck app: out\Viewer is the folder to add in Deck, out\Viewer.zip the file to share.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Checked { & $args[0] $args[1..($args.Count - 1)]; if ($LASTEXITCODE) { throw "$($args -join ' ') failed" } }

Push-Location web
try {
    Invoke-Checked npm.cmd ci --no-fund --no-audit
    Invoke-Checked npm.cmd test
    Invoke-Checked npm.cmd run build
}
finally { Pop-Location }

$out = 'out\Viewer'
if (Test-Path out) { Remove-Item out -Recurse -Force }

# One self-contained program, so the PCs it goes to need nothing installed but WebView2, which Deck needs anyway.
Invoke-Checked dotnet publish host -c Release -r win-x64 --self-contained -o $out `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:SatelliteResourceLanguages=en

Remove-Item "$out\*.xml"  # API docs of the WebView2 package, not needed to run
Copy-Item web\dist "$out\web" -Recurse
Copy-Item app\deck.json, app\icon.png, ..\..\LICENSE, THIRD-PARTY-NOTICES.md $out
Compress-Archive "$out\*" out\Viewer.zip -Force
"Built $out ($([math]::Round((Get-ChildItem $out -Recurse | Measure-Object Length -Sum).Sum / 1MB)) MB) and out\Viewer.zip ($([math]::Round((Get-Item out\Viewer.zip).Length / 1MB)) MB)"
