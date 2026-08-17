$ErrorActionPreference = 'Stop'

$taskName = 'VAXEE Profile Switcher'
$installedExecutablePath = Join-Path $env:LOCALAPPDATA 'Programs\VaxeeProfileSwitcher\VaxeeProfileSwitcher.exe'
$task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if ($null -eq $task) {
    Write-Output "Scheduled task is not installed: $taskName"
    exit 0
}

Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
Get-Process -Name 'VaxeeProfileSwitcher' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $installedExecutablePath } |
    ForEach-Object { $_.Kill() }
Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
Write-Output "Removed scheduled task: $taskName"
