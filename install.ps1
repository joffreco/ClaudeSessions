<#
.SYNOPSIS
Installs claude-sessions for the current Windows user.

.DESCRIPTION
Copies the published apps, ClaudeSessions, Consignes and Conversations, to
%LOCALAPPDATA%\Programs\ClaudeSessions, Conversations (the Avalonia app, ConversationsAvalonia.exe) in its own
Conversations subfolder, checks that Windows lets every executable of the new version start and every assembly
load (Smart App Control blocks some unsigned builds), then creates Start menu shortcuts and, unless -NoStartup is
given, shortcuts in shell:startup for ClaudeSessions and Consignes so the windows come back at every logon.
Shortcuts that still open the former WPF Conversations are pointed at the Avalonia one. Run it from Windows
PowerShell after ./publish.sh has run in WSL. A running Consignes or Conversations is closed first and started
again with -Restart.

The former WPF Conversations, at the root of the installation folder, is archived once with the whole folder to
Conversations-wpf-archive next to it, where its Conversations.exe still runs until the archive is deleted, then
taken out.

With -ConversationsOnly, only the Conversations subfolder is replaced, while ClaudeSessions and
Consignes keep running: Conversations updates itself this way.

The previous version is kept in ClaudeSessions.previous and put back if the copy fails or Windows
refuses an executable or an assembly of the new version. When the
script runs from a WSL repository, it records the repository in install-source.json so that the
app can update itself from its menu (Mettre a jour).

.PARAMETER Source
Folder of the published app. Defaults to the publish folder next to this script.

.PARAMETER NoStartup
Do not start the app at logon.

.PARAMETER WaitForProcess
Id of the running app to wait for, at most 60 seconds, before copying. Used by the app when it
updates itself; existing shortcuts are then left as they are, a missing one is added only next to a
Claude Sessions shortcut, and failures are shown in a message box.

.PARAMETER Unattended
Started hidden by ClaudeSessions, without waiting for it, to replace Conversations alone from another device:
a running Conversations is closed, and failures are shown in a message box, as with -WaitForProcess.

.PARAMETER Restart
Start the app at the end, the new version or, after a failure, the previous one.

.PARAMETER App
The app that asked for the update and is started again with -Restart: ClaudeSessions (the default) or
Conversations. Consignes and Conversations are also started again when they were running.

.PARAMETER ConversationsOnly
Replace only the Conversations subfolder from the Conversations subfolder of -Source, leaving
ClaudeSessions and Consignes running; implies -App Conversations. Waits for -WaitForProcess, keeps
the previous version in ClaudeSessions.conversations-previous and puts it back if the copy fails or
Windows refuses the new one. Refused before a full install has created the subfolder, and after an
interrupted run, which a full install repairs.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File \\wsl.localhost\Debian\home\joff\Sources\ClaudeSessions\install.ps1
#>
param(
    [string]$Source = (Join-Path $PSScriptRoot 'publish'),
    [switch]$NoStartup,
    [int]$WaitForProcess = 0,
    [switch]$Unattended,
    [switch]$Restart,
    [ValidateSet('ClaudeSessions', 'Conversations')]
    [string]$App = 'ClaudeSessions',
    [switch]$ConversationsOnly
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\ClaudeSessions'
$backup = "$target.previous"
$exe = Join-Path $target 'ClaudeSessions.exe'
$consignesExe = Join-Path $target 'Consignes.exe'
$conversationsFolder = Join-Path $target 'Conversations'
$conversationsName = 'ConversationsAvalonia.exe'
$conversationsExe = Join-Path $conversationsFolder $conversationsName
$conversationsBackup = "$target.conversations-previous"
# Written before -ConversationsOnly empties the subfolder, removed once the new version or the previous one is in place.
$conversationsMarker = Join-Path $target 'Conversations.updating'
# Where the former WPF Conversations was installed: the installation folder itself, then its subfolder.
$wpfConversationsExes = @((Join-Path $target 'Conversations.exe'), (Join-Path $conversationsFolder 'Conversations.exe'))
$flatConversationsFiles = @('Conversations.exe', 'Conversations.dll', 'Conversations.pdb', 'Conversations.xml', 'Conversations.deps.json', 'Conversations.runtimeconfig.json')
# The former WPF Conversations, kept with the whole folder it ran from until it is cleaned up.
$archive = Join-Path $env:LOCALAPPDATA 'Programs\Conversations-wpf-archive'
$updating = $WaitForProcess -gt 0
$consignesWasRunning = $false
$conversationsWasRunning = $false

function Get-AppProcesses {
    # The app and the OpenConsole.exe of its tabs, which run from the installation folder.
    Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith("$target\", [StringComparison]::OrdinalIgnoreCase) }
}

function Stop-Companion([string]$Name) {
    # Consignes and Conversations hold no work that a close loses; they are closed so that their files can be replaced.
    # Returns whether one was running.
    $running = @(Get-Process -Name $Name -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$target\", [StringComparison]::OrdinalIgnoreCase) })
    foreach ($process in $running) {
        [void]$process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) {
            throw "$Name (process $($process.Id)) did not close within 10 seconds."
        }
    }
    return $running.Count -gt 0
}

function Stop-Conversations {
    # The Avalonia app, and the former WPF one if it still runs from the installation folder.
    $avalonia = Stop-Companion 'ConversationsAvalonia'
    $wpf = Stop-Companion 'Conversations'
    $script:conversationsWasRunning = $avalonia -or $wpf
}

function Wait-App {
    $script:consignesWasRunning = Stop-Companion 'Consignes'
    Stop-Conversations
    if ($updating) {
        $running = Get-Process -Id $WaitForProcess -ErrorAction SilentlyContinue
        if ($running -and -not $running.WaitForExit(60000)) {
            throw "$App (process $WaitForProcess) did not exit within 60 seconds."
        }
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-AppProcesses) -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 250
        }
    }
    if (Get-Process -Name 'ClaudeSessions' -ErrorAction SilentlyContinue) {
        throw 'ClaudeSessions is running. Quit it from its menu (Quitter), then run this script again.'
    }
    $holders = Get-AppProcesses
    if ($holders) {
        throw "These processes still run from ${target}: $(($holders | ForEach-Object { "$($_.ProcessName) ($($_.Id))" }) -join ', ')."
    }
}

function Write-InstallSource {
    # \\wsl.localhost\<distro>\<path> or \\wsl$\<distro>\<path>; a Windows folder records nothing.
    if ($PSScriptRoot -match '^\\\\wsl(?:\.localhost|\$)\\([^\\]+)(\\.*)$') {
        $record = @{ distro = $Matches[1]; repoPath = ($Matches[2] -replace '\\', '/') }
        $record | ConvertTo-Json | Set-Content -Path (Join-Path $target 'install-source.json') -Encoding UTF8
    }
}

function Save-WpfArchive {
    # Once, the whole folder, so that the archived Conversations.exe still finds what it loads.
    if ((Test-Path (Join-Path $target 'Conversations.exe')) -and -not (Test-Path $archive)) {
        Copy-Item -Path $target -Destination $archive -Recurse -Force
    }
}

function Copy-App {
    # The backup is a copy, not a move: a folder open elsewhere (Explorer, a shell) cannot be moved.
    $hadPrevious = Test-Path $target
    if ($hadPrevious) {
        Save-WpfArchive
        if (Test-Path $backup) {
            Remove-Item -Path $backup -Recurse -Force
        }
        Copy-Item -Path $target -Destination $backup -Recurse -Force
    }
    try {
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        # Emptied, never removed: a process or an Explorer window standing in it would block the removal.
        if (Test-Path $conversationsFolder) {
            Remove-Item -Path (Join-Path $conversationsFolder '*') -Recurse -Force
        }
        Copy-Item -Path (Join-Path $Source '*') -Destination $target -Recurse -Force
        Test-Launch @($exe, $consignesExe, $conversationsExe)
        Remove-FlatConversations
        Write-InstallSource
    }
    catch {
        if ($hadPrevious) {
            Remove-Item -Path (Join-Path $target '*') -Recurse -Force -ErrorAction Continue
            Copy-Item -Path (Join-Path $backup '*') -Destination $target -Recurse -Force -ErrorAction Continue
        }
        throw
    }
}

function Remove-FlatConversations {
    # Conversations now runs from its subfolder; the WPF files in the installation folder itself are an older version.
    foreach ($name in $flatConversationsFiles) {
        $path = Join-Path $target $name
        if (Test-Path $path) {
            Remove-Item -Path $path -Force
        }
    }
    if (Test-Path $conversationsMarker) {
        Remove-Item -Path $conversationsMarker -Force
    }
}

function Test-Launch([string[]]$Files) {
    # Smart App Control refuses an executable when it starts and an assembly only when it is loaded:
    # ClaudeSessions exits at once, Consignes and Conversations load every assembly of their folder and exit
    # non-zero on the first refusal.
    $remedy = 'A rebuild of the same code gives the same file hashes; turn Smart App Control off or sign the binaries.'
    foreach ($file in $Files) {
        try {
            $check = Start-Process -FilePath $file -ArgumentList '--check-install' -Wait -PassThru -WindowStyle Hidden
        }
        catch {
            throw "Windows refused to start $(Split-Path $file -Leaf) of the new version: $($_.Exception.Message) $remedy"
        }
        if ($check.ExitCode -ne 0) {
            throw "Windows refused to load $(Split-Path $file -Leaf) or one of its assemblies (exit code $($check.ExitCode)). $remedy"
        }
    }
}

function Write-Shortcuts {
    # An update only adds a missing shortcut, and only where the Claude Sessions one is: it respects a shortcut removed by hand.
    $shell = New-Object -ComObject WScript.Shell
    $shortcuts = @([Environment]::GetFolderPath('Programs'))
    if (-not $NoStartup) {
        $shortcuts += [Environment]::GetFolderPath('Startup')
    }
    foreach ($folder in $shortcuts) {
        $apps = @(@{ Name = 'Claude Sessions.lnk'; Exe = $exe }, @{ Name = 'Consignes.lnk'; Exe = $consignesExe })
        if ($folder -eq [Environment]::GetFolderPath('Programs')) {
            # Conversations is opened on demand, never at logon.
            $apps += @{ Name = 'Conversations.lnk'; Exe = $conversationsExe }
        }
        foreach ($app in $apps) {
            $path = Join-Path $folder $app.Name
            if ($updating -and ((Test-Path $path) -or -not (Test-Path (Join-Path $folder 'Claude Sessions.lnk')))) {
                continue
            }
            $link = $shell.CreateShortcut($path)
            $link.TargetPath = $app.Exe
            $link.WorkingDirectory = $target
            $link.Save()
        }
    }
}

function Repair-ConversationsShortcuts {
    # The shortcuts of the former WPF Conversations, at the root or in the subfolder, open the Avalonia one. A pinned
    # taskbar button is repaired on a best-effort basis; if it no longer opens Conversations, pin it again.
    $shell = New-Object -ComObject WScript.Shell
    $folders = @(
        [Environment]::GetFolderPath('Programs'),
        [Environment]::GetFolderPath('Desktop'),
        (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar')
    )
    foreach ($folder in $folders) {
        if (-not (Test-Path $folder)) {
            continue
        }
        foreach ($file in Get-ChildItem -Path $folder -Filter '*.lnk' -File) {
            $link = $shell.CreateShortcut($file.FullName)
            if ($wpfConversationsExes -icontains $link.TargetPath) {
                $link.TargetPath = $conversationsExe
                $link.WorkingDirectory = $target
                $link.Save()
            }
        }
    }
}

function Wait-Conversations {
    if (Test-Path $conversationsMarker) {
        throw "An earlier update of Conversations alone did not finish. Update from the ClaudeSessions menu, which reinstalls every app."
    }
    if (-not (Test-Path $conversationsExe)) {
        throw "Conversations is not installed in its own folder yet. Update once from the ClaudeSessions menu, which installs it there."
    }
    if ($updating) {
        $running = Get-Process -Id $WaitForProcess -ErrorAction SilentlyContinue
        if ($running -and -not $running.WaitForExit(60000)) {
            throw "Conversations (process $WaitForProcess) did not exit within 60 seconds."
        }
    }
    # Asked by ClaudeSessions for another device, a Conversations may run here: it is closed, and started again.
    Stop-Conversations
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-ConversationsProcesses) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }
    $holders = Get-ConversationsProcesses
    if ($holders) {
        throw "These processes still run from ${conversationsFolder}: $(($holders | ForEach-Object { "$($_.ProcessName) ($($_.Id))" }) -join ', ')."
    }
}

function Get-ConversationsProcesses {
    Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith("$conversationsFolder\", [StringComparison]::OrdinalIgnoreCase) }
}

function Copy-Conversations {
    # Contents are replaced, never the folder: a copy into an existing folder would nest it, and a process or an
    # Explorer window standing in it would block its removal.
    if (Test-Path $conversationsBackup) {
        Remove-Item -Path $conversationsBackup -Recurse -Force
    }
    Copy-Item -Path $conversationsFolder -Destination $conversationsBackup -Recurse -Force
    New-Item -ItemType File -Force -Path $conversationsMarker | Out-Null
    try {
        Remove-Item -Path (Join-Path $conversationsFolder '*') -Recurse -Force
        Copy-Item -Path (Join-Path $Source 'Conversations\*') -Destination $conversationsFolder -Recurse -Force
        Test-Launch @($conversationsExe)
    }
    catch {
        $cause = $_
        try {
            Remove-Item -Path (Join-Path $conversationsFolder '*') -Recurse -Force
            Copy-Item -Path (Join-Path $conversationsBackup '*') -Destination $conversationsFolder -Recurse -Force
        }
        catch {
            throw "$cause`n`nThe previous version could not be put back either: $_`nUpdate from the ClaudeSessions menu, which reinstalls every app."
        }
        Remove-Item -Path $conversationsMarker -Force
        throw $cause
    }
    Remove-Item -Path $conversationsMarker -Force
}

function Install-Conversations {
    if (-not (Test-Path (Join-Path $Source "Conversations\$conversationsName"))) {
        throw "Conversations\$conversationsName not found in $Source. Run ./publish.sh --conversations in WSL first."
    }
    Wait-Conversations
    Copy-Conversations
    Repair-ConversationsShortcuts
}

function Install-App {
    foreach ($file in @('ClaudeSessions.exe', 'Consignes.exe', "Conversations\$conversationsName")) {
        if (-not (Test-Path (Join-Path $Source $file))) {
            throw "$file not found in $Source. Run ./publish.sh in WSL first."
        }
    }
    $runtimes = & dotnet --list-runtimes 2>$null
    if (-not ($runtimes -match '^Microsoft\.WindowsDesktop\.App 10\.')) {
        Write-Warning 'Windows Desktop Runtime 10 is missing: winget install Microsoft.DotNet.DesktopRuntime.10'
    }
    Wait-App
    Copy-App
    Write-Shortcuts
    Repair-ConversationsShortcuts
}

$failure = $null
# Never stand in the folder being replaced, whoever started the script; a relative -Source still works.
$Source = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Source)
Set-Location -LiteralPath ([System.IO.Path]::GetTempPath())
try {
    if ($ConversationsOnly) {
        if ($PSBoundParameters.ContainsKey('App') -and $App -ne 'Conversations') {
            throw '-ConversationsOnly updates Conversations alone; it cannot restart another app.'
        }
        $App = 'Conversations'
        Install-Conversations
    }
    else {
        Install-App
    }
}
catch {
    $failure = $_
}

if ($Restart -and $App -eq 'ClaudeSessions' -and (Test-Path $exe)) {
    Start-Process -FilePath $exe -WorkingDirectory $target
}
if ($Restart -and $consignesWasRunning -and (Test-Path $consignesExe)) {
    Start-Process -FilePath $consignesExe -WorkingDirectory $target
}
if ($Restart -and ($conversationsWasRunning -or $App -eq 'Conversations') -and (Test-Path $conversationsExe)) {
    Start-Process -FilePath $conversationsExe -WorkingDirectory $target
}

if ($failure) {
    if ($updating -or $Unattended) {
        Add-Type -AssemblyName System.Windows.Forms
        $text = "The update failed; unless said below, the previous version was kept.`n`n$failure"
        [System.Windows.Forms.MessageBox]::Show($text, 'Claude Sessions', 'OK', 'Error') | Out-Null
        exit 1
    }
    throw $failure
}

Write-Output "Installed to $target"
