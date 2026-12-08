<#
.SYNOPSIS
Installs claude-sessions for the current Windows user.

.DESCRIPTION
Copies the published apps, ClaudeSessions, Consignes and Conversations (the Avalonia app, in its own Conversations
subfolder), to %LOCALAPPDATA%\Programs\ClaudeSessions, checks that Windows lets every assembly of the new version
load (Smart App Control blocks some unsigned builds), then creates Start menu shortcuts and, unless
-NoStartup is given, shortcuts in shell:startup for ClaudeSessions and Consignes so the windows come
back at every logon. Run it from Windows PowerShell after ./publish.sh has run in WSL. A running
Consignes or Conversations is closed first and started again with -Restart.

The previous version is kept in ClaudeSessions.previous and put back if the copy fails or Windows
refuses an assembly of the new version. When the
script runs from a WSL repository, it records the repository in install-source.json so that the
app can update itself from its menu (Mettre a jour).

The former WPF Conversations is taken out of the installation folder: the folder as it was is first copied, once,
to Conversations-wpf-archive next to it, where its Conversations.exe still runs until the archive is deleted.

.PARAMETER Source
Folder of the published app. Defaults to the publish folder next to this script.

.PARAMETER NoStartup
Do not start the app at logon.

.PARAMETER WaitForProcess
Id of the running app to wait for, at most 60 seconds, before copying. Used by the app when it
updates itself; existing shortcuts are then left as they are, a missing one is added only next to a
Claude Sessions shortcut, and failures are shown in a message box.

.PARAMETER Unattended
Started hidden by ClaudeSessions without waiting for it, to replace Conversations alone: failures are shown in a
message box, as with -WaitForProcess.

.PARAMETER Restart
Start the app at the end, the new version or, after a failure, the previous one.

.PARAMETER App
ClaudeSessions (the default) installs everything, ClaudeSessions not running. Conversations installs only
Conversations, ClaudeSessions and its sessions left running. Consignes and Conversations are also started again
when they were running.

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
    [string]$App = 'ClaudeSessions'
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\ClaudeSessions'
$backup = "$target.previous"
$archive = Join-Path $env:LOCALAPPDATA 'Programs\Conversations-wpf-archive'
$exe = Join-Path $target 'ClaudeSessions.exe'
$consignesExe = Join-Path $target 'Consignes.exe'
$conversationsFolder = Join-Path $target 'Conversations'
$conversationsExe = Join-Path $conversationsFolder 'ConversationsAvalonia.exe'
# The files of the former WPF Conversations, at the root of the installation folder.
$wpfConversations = @('Conversations.exe', 'Conversations.dll', 'Conversations.pdb', 'Conversations.xml', 'Conversations.deps.json', 'Conversations.runtimeconfig.json')
$updating = $WaitForProcess -gt 0
$onlyConversations = $App -eq 'Conversations'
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

function Remove-WpfConversations {
    # Archived once, the whole folder so that its Conversations.exe still finds what it loads, then taken out.
    if (-not (Test-Path (Join-Path $target 'Conversations.exe'))) {
        return
    }
    if (-not (Test-Path $archive)) {
        Copy-Item -Path $target -Destination $archive -Recurse -Force
    }
    foreach ($file in $wpfConversations) {
        Remove-Item -Path (Join-Path $target $file) -Force -ErrorAction SilentlyContinue
    }
}

function Copy-App {
    # The backup is a copy, not a move: a folder open elsewhere (Explorer, a shell) cannot be moved.
    $hadPrevious = Test-Path $target
    if ($hadPrevious) {
        if (Test-Path $backup) {
            Remove-Item -Path $backup -Recurse -Force
        }
        Copy-Item -Path $target -Destination $backup -Recurse -Force
    }
    try {
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        if (Test-Path $conversationsFolder) {
            # Files that a former version had and the new one no longer has must not linger.
            Remove-Item -Path $conversationsFolder -Recurse -Force
        }
        Copy-Item -Path (Join-Path $Source '*') -Destination $target -Recurse -Force
        Test-Assemblies $target
        Test-Assemblies $conversationsFolder
        Write-InstallSource
        Remove-WpfConversations
    }
    catch {
        if ($hadPrevious) {
            Remove-Item -Path (Join-Path $target '*') -Recurse -Force -ErrorAction Continue
            Copy-Item -Path (Join-Path $backup '*') -Destination $target -Recurse -Force -ErrorAction Continue
        }
        throw
    }
}

function Copy-Conversations {
    # Only the Conversations folder is replaced, ClaudeSessions running from the other files.
    $previous = "$conversationsFolder.previous"
    $hadPrevious = Test-Path $conversationsFolder
    if (Test-Path $previous) {
        Remove-Item -Path $previous -Recurse -Force
    }
    if ($hadPrevious) {
        Rename-Item -Path $conversationsFolder -NewName (Split-Path $previous -Leaf)
    }
    try {
        Copy-Item -Path (Join-Path $Source 'Conversations') -Destination $conversationsFolder -Recurse -Force
        Test-Assemblies $conversationsFolder
        Remove-WpfConversations
    }
    catch {
        if ($hadPrevious) {
            Remove-Item -Path $conversationsFolder -Recurse -Force -ErrorAction Continue
            Rename-Item -Path $previous -NewName (Split-Path $conversationsFolder -Leaf) -ErrorAction Continue
        }
        throw
    }
}

function Test-Assemblies([string]$Folder) {
    # A blocked assembly only fails when loaded; Consignes loads those of a folder and exits non-zero on the first refusal.
    $check = Start-Process -FilePath $consignesExe -ArgumentList '--check-install', "`"$Folder`"" -Wait -PassThru -WindowStyle Hidden
    if ($check.ExitCode -ne 0) {
        throw "Windows refused to load an assembly of the new version in $Folder (exit code $($check.ExitCode)); publish again to get new file hashes."
    }
}

function Write-Shortcuts {
    # An update only adds a missing shortcut, and only where the Claude Sessions one is: it respects a shortcut removed by hand.
    # A Conversations shortcut that still opens the former WPF app is pointed at the new one.
    $shell = New-Object -ComObject WScript.Shell
    $shortcuts = @([Environment]::GetFolderPath('Programs'))
    if (-not $NoStartup) {
        $shortcuts += [Environment]::GetFolderPath('Startup')
    }
    foreach ($folder in $shortcuts) {
        $apps = @(@{ Name = 'Claude Sessions.lnk'; Exe = $exe; Folder = $target }, @{ Name = 'Consignes.lnk'; Exe = $consignesExe; Folder = $target })
        if ($folder -eq [Environment]::GetFolderPath('Programs')) {
            # Conversations is opened on demand, never at logon.
            $apps += @{ Name = 'Conversations.lnk'; Exe = $conversationsExe; Folder = $conversationsFolder }
        }
        foreach ($app in $apps) {
            $path = Join-Path $folder $app.Name
            $stale = (Test-Path $path) -and ($shell.CreateShortcut($path).TargetPath -ne $app.Exe) -and $app.Name -eq 'Conversations.lnk'
            if ($onlyConversations -and $app.Name -ne 'Conversations.lnk') {
                continue
            }
            if (-not $stale -and ($updating -or $onlyConversations) -and ((Test-Path $path) -or -not (Test-Path (Join-Path $folder 'Claude Sessions.lnk')))) {
                continue
            }
            $link = $shell.CreateShortcut($path)
            $link.TargetPath = $app.Exe
            $link.WorkingDirectory = $app.Folder
            $link.Save()
        }
    }
}

function Install-App {
    foreach ($file in @('ClaudeSessions.exe', 'Consignes.exe', 'Conversations\ConversationsAvalonia.exe')) {
        if (-not (Test-Path (Join-Path $Source $file))) {
            throw "$file not found in $Source. Run ./publish.sh in WSL first."
        }
    }
    if ($onlyConversations) {
        if (-not (Test-Path $consignesExe)) {
            throw "Consignes.exe not found in $target. Install everything first, without -App Conversations."
        }
        Stop-Conversations
        Copy-Conversations
        Write-Shortcuts
        return
    }
    $runtimes = & dotnet --list-runtimes 2>$null
    if (-not ($runtimes -match '^Microsoft\.WindowsDesktop\.App 10\.')) {
        Write-Warning 'Windows Desktop Runtime 10 is missing: winget install Microsoft.DotNet.DesktopRuntime.10'
    }
    Wait-App
    Copy-App
    Write-Shortcuts
}

$failure = $null
# Never stand in the folder being replaced, whoever started the script; a relative -Source still works.
$Source = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Source)
Set-Location -LiteralPath ([System.IO.Path]::GetTempPath())
try {
    Install-App
}
catch {
    $failure = $_
}

if ($Restart -and -not $onlyConversations -and (Test-Path $exe)) {
    Start-Process -FilePath $exe -WorkingDirectory $target
}
if ($Restart -and $consignesWasRunning -and (Test-Path $consignesExe)) {
    Start-Process -FilePath $consignesExe -WorkingDirectory $target
}
if ($Restart -and ($conversationsWasRunning -or $onlyConversations) -and (Test-Path $conversationsExe)) {
    Start-Process -FilePath $conversationsExe -WorkingDirectory $conversationsFolder
}

if ($failure) {
    if ($updating -or $Unattended) {
        Add-Type -AssemblyName System.Windows.Forms
        $text = "The update failed; the previous version was kept.`n`n$failure"
        [System.Windows.Forms.MessageBox]::Show($text, 'Claude Sessions', 'OK', 'Error') | Out-Null
        exit 1
    }
    throw $failure
}

Write-Output "Installed to $target"
