#requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$InstallDir,
    [Parameter(Mandatory)][string]$ApplicationDir,
    [Parameter(Mandatory)][string]$DataDir,
    [Parameter(Mandatory)][int]$ParentId,
    [Parameter(Mandatory)][long]$ParentStarted,
    [switch]$RequireHandoff,
    [switch]$Fixture,
    [switch]$SkipRelaunch
)

$ErrorActionPreference = 'Stop'
$env:PSModulePath = [IO.Path]::Combine($PSHOME, 'Modules')
. (Join-Path $PSScriptRoot 'repair-environment.ps1')
$destination = $ApplicationDir
$log = Join-Path $InstallDir 'update.log'
$systemShell = [IO.Path]::Combine([Environment]::SystemDirectory, 'WindowsPowerShell\v1.0\powershell.exe')
$stop = Join-Path $PSScriptRoot 'stop-vpnrouter.ps1'
$maintenance = Join-Path $PSScriptRoot 'zapret-maintenance.ps1'
$copy = [IO.Path]::Combine([Environment]::SystemDirectory, 'xcopy.exe')
$state = @{ LiveChanges = $false }

function Write-UpdateLog([string]$Message) {
    if ([string]::IsNullOrWhiteSpace($Message)) { return }
    $stamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    # Once mutation starts, a full disk or a busy log must never interrupt recovery.
    try { [IO.File]::AppendAllText($log, "[$stamp] $Message" + [Environment]::NewLine) }
    catch { [Console]::Error.WriteLine("Updater log append failed: " + $_.Exception.GetType().Name) }
}

function Invoke-LoggedShell([string[]]$Arguments) {
    $prevPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $systemShell @Arguments 2>&1
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPreference
    }
    if ($output) {
        $text = (($output | ForEach-Object { $_.ToString() }) -join [Environment]::NewLine).Trim()
        if ($text) { Write-UpdateLog $text }
    }
    $global:LASTEXITCODE = $exitCode
    return $exitCode
}

# Only the private publisher's own release tree is disposable. Never delete
# a caller-provided source, installation, backup or another update attempt.
function Remove-PublishedRelease([string]$StagingRoot, [string]$Work, [string]$Payload) {
    $attempt = [IO.DirectoryInfo]::new($Work)
    if ($attempt.Name -cnotmatch '^[0-9a-f]{32}$' -or $attempt.Parent.FullName -ine $StagingRoot) { return }
    $release = Join-Path $attempt.FullName 'release'
    if ($Payload -notin @($release, (Join-Path $release 'app'), (Join-Path $release '_bootstrap'), (Join-Path $release 'app\_bootstrap'))) { return }
    foreach ($path in $StagingRoot, $attempt.FullName, $release) {
        if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) { return }
    }
    [IO.Directory]::Delete($release, $true)
}

function Invoke-WindowsPublication {
    $restart = $false
    if (!$Fixture) {
        $desktopExit = Invoke-LoggedShell @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $stop, '-InstallDir', $InstallDir, '-ApplicationDir', $destination, '-DataDir', $DataDir, '-DesktopOnly')
        Write-UpdateLog "stop-vpnrouter -DesktopOnly exit=$desktopExit"
        if ($desktopExit -eq 11) { throw 'Quit VPNRouter Desktop from the tray to stop its Zapret helper, then retry.' }
        if ($desktopExit -ne 0) { throw "Could not stop VPNRouter Desktop safely (exit $desktopExit)." }
        $prepareExit = Invoke-LoggedShell @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $maintenance, '-Edition', 'VPNRouter', '-Operation', 'Prepare')
        Write-UpdateLog "zapret-maintenance Prepare exit=$prepareExit"
        if ($prepareExit -ne 0) { throw "Could not prepare legacy Zapret for upgrade (exit $prepareExit)." }
        $stopExit = Invoke-LoggedShell @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $stop, '-InstallDir', $InstallDir, '-ApplicationDir', $destination, '-DataDir', $DataDir)
        Write-UpdateLog "stop-vpnrouter exit=$stopExit"
        if ($stopExit -eq 11) { throw 'Quit VPNRouter Desktop from the tray to stop its Zapret helper, then retry.' }
        if ($stopExit -notin @(0, 10)) { throw "Could not stop the installed VPNRouter (exit $stopExit)." }
        $restart = $stopExit -eq 10
    }
    $publication = $null
    try {
        $sourceTree = [IO.DirectoryInfo]::new($Source)
        foreach ($name in '.update-failed','.update-backup.lock','.repair-temp','update.log') {
            if ([int][IO.FileInfo]::new((Join-Path $Source $name)).Attributes -ne -1) {
                throw 'Release payload contains reserved installation state.'
            }
        }
        $publication = New-PayloadPublication $InstallDir
        $state.LiveChanges = $true
        Save-OverwrittenPayload $publication $sourceTree $destination
        $prevPreference = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $lines = & $copy (Join-Path $Source '*') $destination /E /H /Y /Q /R /I 2>&1
            $result = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $prevPreference
        }
        $copyText = (($lines | ForEach-Object { $_.ToString() }) -join [Environment]::NewLine).Trim()
        if ($copyText) { Write-UpdateLog $copyText }
        Write-UpdateLog "xcopy exit=$result"
        if ($result -ne 0) { throw "Unable to publish the release (xcopy exit $result)." }
        Assert-PayloadCopy $sourceTree $destination
        if (!$Fixture) { Set-RepairEnvironment $destination }
        if (!$Fixture -and [IO.File]::Exists((Join-Path $Source 'zapret-maintenance.ps1'))) {
            $migrateErrPath = Join-Path $publication.Backup 'migrate-zapret.stderr.txt'
            $process = Start-Process -FilePath (Join-Path $destination 'VPNRouter.App.exe') -ArgumentList '--migrate-zapret' -WorkingDirectory $destination -RedirectStandardError $migrateErrPath -Wait -PassThru
            try {
                $migrateDetail = ''
                if ([IO.File]::Exists($migrateErrPath)) {
                    $migrateDetail = ([IO.File]::ReadAllText($migrateErrPath) -replace '[\r\n]+', ' ').Trim()
                    if ($migrateDetail) { Write-UpdateLog "migrate-zapret stderr: $migrateDetail" }
                }
                Write-UpdateLog "migrate-zapret exit=$($process.ExitCode)"
                if ($process.ExitCode -notin @(0, 2)) {
                    if ($migrateDetail) { throw "Could not restore Zapret configuration (exit $($process.ExitCode)): $migrateDetail" }
                    throw "Could not restore Zapret configuration (exit $($process.ExitCode))."
                }
                if ($process.ExitCode -eq 2) {
                    Write-UpdateLog 'Zapret migration remains pending. Run VPNRouter.App.exe --migrate-zapret as administrator for details.'
                }
            } finally { $process.Dispose() }
        }
        if ($restart) { Restart-PublishedService }
        $state.LiveChanges = $false
    } catch {
        $failure = $_
        try {
            if ($publication) {
                Write-UpdateLog "Publication failed ($($failure.Exception.Message)); restoring previous payload."
                Restore-PayloadPublication $publication
            }
            if ($restart) { Restart-PublishedService }
            $state.LiveChanges = $false
        } catch {
            throw "Update failed: $($failure.Exception.Message) Recovery failed: $($_.Exception.Message)"
        }
        throw
    } finally {
        Close-PayloadPublication $publication
    }
    if (!$SkipRelaunch) {
        Start-Process -FilePath (Join-Path $destination 'VPNRouter.GUI.exe') -WorkingDirectory $destination
        Write-UpdateLog 'Relaunched VPNRouter.GUI.exe after update.'
    }
}

function Restart-PublishedService {
    $restartExit = Invoke-LoggedShell @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $stop, '-InstallDir', $InstallDir, '-ApplicationDir', $destination, '-DataDir', $DataDir, '-RestartService')
    Write-UpdateLog "stop-vpnrouter -RestartService exit=$restartExit"
    if ($restartExit -ne 0) { throw "Could not restart the installed VPNRouter service (exit $restartExit)." }
}

try {
    $published = $false
    $lock = $null
    $parentStillRunning = [bool]$RequireHandoff
    $lockPath = Join-Path $InstallDir '.update-backup.lock'
    if ([IO.File]::Exists($lockPath) -and ([IO.File]::GetAttributes($lockPath) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Update lock is redirected.'
    }
    try { $lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None') }
    catch { if ($RequireHandoff) { exit 12 }; throw }
    [IO.File]::WriteAllText($log, ("[{0}] Windows update publisher started (parent={1})" -f [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'), $ParentId) + [Environment]::NewLine)
    $parent = Get-Process -Id $ParentId -ErrorAction SilentlyContinue
    if ($parent) {
        try {
            try { $waitForParent = $parent.StartTime.ToUniversalTime().Ticks -eq $ParentStarted }
            catch [InvalidOperationException] { $waitForParent = $false }
            if ($RequireHandoff -and $waitForParent) {
                [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'publisher.ready'), '')
            }
            if ($waitForParent -and !$parent.WaitForExit(45000)) {
                $parentStillRunning = $true
                throw 'Timed out waiting for the updating process to exit.'
            }
            if ($waitForParent) {
                if ($RequireHandoff -and ![IO.File]::Exists((Join-Path $PSScriptRoot 'publisher.accepted'))) {
                    throw 'The parent did not accept the update handoff.'
                }
                $parentStillRunning = $false
                Write-UpdateLog "Parent process $ParentId exited."
            }
        } finally { $parent.Dispose() }
    }
    if ($parentStillRunning) { throw 'Could not confirm the updating parent process.' }
    Invoke-WindowsPublication
    $published = $true
    Write-UpdateLog 'helper done'
} catch {
    if ($lock) {
        try { Write-UpdateLog ("ERROR: " + $_.Exception.Message) } catch {}
        if ($state.LiveChanges) {
            try { [IO.File]::WriteAllText((Join-Path $destination '.update-failed'), 'Windows update publication failed.') } catch {}
        }
        $guiPath = Join-Path $destination 'VPNRouter.GUI.exe'
        $shouldRelaunch = !$SkipRelaunch -and !$parentStillRunning -and !$state.LiveChanges -and [IO.File]::Exists($guiPath)
        if ($shouldRelaunch) {
            try { Write-UpdateLog 'Relaunching VPNRouter.GUI.exe after update failure.' } catch {}
        }
        $lock.Dispose()
        $lock = $null
        if ($shouldRelaunch) {
            try { Start-Process -FilePath $guiPath -WorkingDirectory $destination }
            catch { [Console]::Error.WriteLine('Could not relaunch VPNRouter after recovery.') }
        }
    }
    exit 1
} finally {
    if ($lock) { $lock.Dispose() }
    if ($published -and $RequireHandoff) {
        try {
            $staging = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'VPNRouter Update Staging'
            Remove-PublishedRelease $staging $PSScriptRoot $Source
        } catch {
            # The desktop's stale sweep can retry. Publication has already succeeded.
            [Console]::Error.WriteLine('Update staging cleanup deferred.')
        }
    }
}
