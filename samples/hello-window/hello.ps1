# A small window app for Deck. Deck starts it with everything it needs in DECK_... variables.
Add-Type -AssemblyName PresentationFramework

$waveFile = Join-Path $env:DECK_DATA_FOLDER 'wave.txt'
$onlyOne = New-Object Threading.Mutex($false, "Local\$env:DECK_APP_ID")
if (-not $onlyOne.WaitOne(0)) {
    # Another copy is open, so pass the chosen action to it.
    if ($args[0] -eq '--deck-action') { Set-Content $waveFile $args[1] }
    exit
}

$dark = $env:DECK_THEME -eq 'dark'
$ink = if ($dark) { '#F2F2F2' } else { '#1A1A1A' }
$back = if ($dark) { '#202020' } else { '#FAFAFA' }
[xml]$layout = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Hello window" Width="360" Height="220" Background="$back" Foreground="$ink" WindowStartupLocation="CenterScreen">
  <StackPanel Margin="24">
    <TextBlock Name="Greeting" FontSize="24" FontWeight="SemiBold" Foreground="$env:DECK_ACCENT" TextWrapping="Wrap" />
    <TextBlock Name="Secret" Margin="0,12,0,0" TextWrapping="Wrap" />
  </StackPanel>
</Window>
"@
$window = [Windows.Markup.XamlReader]::Load((New-Object Xml.XmlNodeReader $layout))
$greeting = $window.FindName('Greeting')

function Show-Greeting {
    $settings = Get-Content $env:DECK_SETTINGS_FILE -Raw -Encoding UTF8 | ConvertFrom-Json
    $greeting.Text = "Hello, $($settings.who)!"
}

# Ask Deck for a secret, and never show or store it.
$secret = & $env:DECK_EXE --get-secret password | Out-String
$window.FindName('Secret').Text = if ($secret.Trim()) { 'Deck passed on the secret.' } else { 'No secret is set.' }

$lastChange = [DateTime]::MinValue
$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(500)
$timer.Add_Tick({
    $changed = (Get-Item $env:DECK_SETTINGS_FILE).LastWriteTimeUtc
    if ($changed -ne $script:lastChange) { $script:lastChange = $changed; Show-Greeting }
    if (Test-Path $waveFile) { Remove-Item $waveFile; $greeting.Text += ' *waves*' }
})
$timer.Start()
Show-Greeting
if ($args[0] -eq '--deck-action') { Set-Content $waveFile $args[1] }
[void]$window.ShowDialog()
