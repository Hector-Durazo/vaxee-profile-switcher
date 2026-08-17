$ErrorActionPreference = 'Stop'

$taskName = 'VAXEE Profile Switcher'
$sourceStarterPath = Join-Path $PSScriptRoot 'Start-Watcher.ps1'
$sourceExecutablePath = Join-Path $PSScriptRoot 'bin\Release\net7.0-windows\win-x64\publish\VaxeeProfileSwitcher.exe'
$installDirectory = Join-Path $env:LOCALAPPDATA 'Programs\VaxeeProfileSwitcher'
$installedStarterPath = Join-Path $installDirectory 'Start-Watcher.ps1'
$installedExecutablePath = Join-Path $installDirectory 'VaxeeProfileSwitcher.exe'

if (-not (Test-Path -LiteralPath $sourceStarterPath -PathType Leaf)) {
    throw "Watcher startup script not found: $sourceStarterPath"
}

if (-not (Test-Path -LiteralPath $sourceExecutablePath -PathType Leaf)) {
    throw "Published executable not found: $sourceExecutablePath"
}

$existingTask = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if ($null -ne $existingTask) {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
}

Get-Process -Name 'VaxeeProfileSwitcher' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $installedExecutablePath } |
    ForEach-Object { $_.Kill() }

New-Item -ItemType Directory -Path $installDirectory -Force | Out-Null
Copy-Item -LiteralPath $sourceExecutablePath -Destination $installedExecutablePath -Force
Copy-Item -LiteralPath $sourceStarterPath -Destination $installedStarterPath -Force

$windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$actionArguments = "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$installedStarterPath`""
$identityName = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name

$action = New-ScheduledTaskAction -Execute $windowsPowerShell -Argument $actionArguments
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $identityName
$principal = New-ScheduledTaskPrincipal -UserId $identityName -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -RestartCount 3 `
    -RestartInterval (New-TimeSpan -Minutes 1) `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName $taskName `
    -Action $action `
    -Trigger $trigger `
    -Principal $principal `
    -Settings $settings `
    -Description 'Automatically switches the VAXEE mouse between Standard and Competitive modes.' `
    -Force | Out-Null

Start-ScheduledTask -TaskName $taskName
Write-Output "Installed and started scheduled task: $taskName"
Write-Output "Application directory: $installDirectory"
