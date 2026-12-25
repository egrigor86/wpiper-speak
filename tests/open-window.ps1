# Uses the real window on Windows: speaks, goes to the tray, comes back and closes.
param([string]$Program, [string]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Win -Name Api -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr w, int how);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr w);
'@
New-Item -ItemType Directory -Force $Pictures | Out-Null
$exe = (Resolve-Path "$Program/wpiper-speak-gui.exe").Path
$settings = "$env:LOCALAPPDATA\wpiper-speak\settings.json"
if (Test-Path $settings) { throw "$settings exists; this test would replace it" }
New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
@{ voiceFolder = $PSScriptRoot; api = @{ port = 8036; route = "my-home/say"; mode = "Stream"; key = "test-key-123"; needsKey = $true; autoStart = $true } } | ConvertTo-Json | Set-Content $settings

function Wait-For([string]$What, [scriptblock]$Test) {
  foreach ($i in 1..60) { $found = & $Test; if ($found) { return $found }; Start-Sleep -Milliseconds 500 }
  throw "Gave up waiting: $What"
}
function Save-Picture([string]$Name) {
  $size = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $picture = New-Object Drawing.Bitmap $size.Width, $size.Height
  [Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
  $picture.Save((Join-Path (Resolve-Path $Pictures) "$Name.png"))
}
function Find([string]$Id) {
  $by = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $Id
  $script:window.FindFirst('Descendants', $by)
}

$process = Start-Process $exe -PassThru
try {
  $handle = Wait-For 'the window' { $process.Refresh(); if ($process.HasExited) { throw "Exited with $($process.ExitCode)" }; if ($process.MainWindowHandle -ne 0) { $process.MainWindowHandle } }
  $window = [Windows.Automation.AutomationElement]::FromHandle($handle)
  $box = Wait-For 'the text box' { Find 'Input' }
  $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('The washing is done.')
  (Find 'SpeakButton').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
  # Build machines may have no speakers. Then making the speech worked, and playing it says so.
  $status = Wait-For 'the speech' { $now = (Find 'Status').Current.Name; if ($now -match '^Done|no speakers') { $now } else { Write-Host "Status: $now" } }
  Write-Host "Status: $status"
  Save-Picture 'window'

  [Win.Api]::ShowWindow($handle, 6) | Out-Null
  Wait-For 'the window to go to the tray' { -not [Win.Api]::IsWindowVisible($handle) } | Out-Null
  if ($process.HasExited) { throw 'Minimizing ended the program' }
  Save-Picture 'tray'

  $reply = Invoke-WebRequest 'http://localhost:8036/my-home/say' -Method Post -Body 'Hello there. Done.' -ContentType 'text/plain' -Headers @{ Authorization = 'Bearer test-key-123' } -UseBasicParsing
  $voices = Invoke-RestMethod 'http://localhost:8036/voices' -Headers @{ Authorization = 'Bearer test-key-123' }
  Write-Host "The API lists: $($voices.voices -join ', ')"
  if ($voices.voices -notcontains 'test_voice') { throw 'The API did not list the voice' }
  $audio = $reply.RawContentStream.ToArray()
  Write-Host "The API streamed $($audio.Length) bytes from the tray"
  if ($audio.Length -lt 1000 -or [Text.Encoding]::ASCII.GetString($audio, 0, 4) -ne 'RIFF') { throw 'The API did not send audio' }

  $second = Start-Process $exe -PassThru
  if (-not $second.WaitForExit(15000)) { throw 'A second copy stayed open' }
  Wait-For 'the window to come back' { [Win.Api]::IsWindowVisible($handle) -and -not [Win.Api]::IsIconic($handle) } | Out-Null
  Save-Picture 'back'
  $modes = (Find 'Modes').FindAll('Children', [Windows.Automation.Condition]::TrueCondition)
  $modes[2].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
  Start-Sleep 1
  Save-Picture 'api'

  $process.CloseMainWindow() | Out-Null
  if (-not $process.WaitForExit(15000)) { throw 'Closing the window did not end the program' }
  if ($process.ExitCode -ne 0) { throw "Exited with $($process.ExitCode)" }
  if ((Get-Content $settings -Raw) -notmatch 'minimizeToTray') { throw 'The settings were not saved' }
  Write-Host 'The window works.'
}
catch { Save-Picture 'failed'; throw }
finally { if (-not $process.HasExited) { $process.Kill() } }
