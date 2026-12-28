# Exercise the installed publisher's orchestration with ordinary files and fake process boundaries.
$ErrorActionPreference = 'Stop'
$repo = (Get-Item -LiteralPath $PSScriptRoot).Parent.Parent.FullName
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $repo 'packaging/windows/installer/publish-windows-update.ps1'), [ref]$null, [ref]$errors)
if ($errors.Count) { throw ($errors.Message -join [Environment]::NewLine) }
. (Join-Path $repo 'packaging/windows/installer/repair-environment.ps1')
foreach ($name in 'Write-UpdateLog','Invoke-LoggedShell','Invoke-WindowsPublication','Restart-PublishedService','Remove-PublishedRelease') {
    $entry = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (!$entry) { throw "Cannot find $name." }
    . ([scriptblock]::Create($entry.Extent.Text))
}

$InstallDir = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
$destination = Join-Path $InstallDir 'app'
$Source = Join-Path $InstallDir 'release'
$DataDir = $InstallDir
$log = Join-Path $InstallDir 'update.log'
$systemShell = 'Invoke-FixtureShell'
$copy = 'Copy-Fixture'
$stop = 'stop-vpnrouter.ps1'
$maintenance = 'zapret-maintenance.ps1'
$Fixture = $false
$SkipRelaunch = $true
$state = @{ LiveChanges = $false }
$events = [Collections.Generic.List[string]]::new()
$restartedWith = [Collections.Generic.List[string]]::new()
$copyResult = 0
function Get-RepairScratch($path) { [IO.Directory]::CreateDirectory((Join-Path $path '.repair-temp')).FullName }
function Invoke-FixtureShell {
    if ($args -contains '-DesktopOnly') {
        $events.Add('desktop')
        if ($desktopOutput) { Write-Output $desktopOutput }
        $global:LASTEXITCODE = $desktopResult
    } elseif ($args -contains 'Prepare') {
        $events.Add('prepare')
        $global:LASTEXITCODE = $prepareResult
    } elseif ($args -contains '-RestartService') {
        $events.Add('restart')
        $restartedWith.Add([IO.File]::ReadAllText((Join-Path $destination 'payload.dll')))
        $global:LASTEXITCODE = 0
    } else {
        $events.Add('stop')
        $global:LASTEXITCODE = 10
    }
}
function Copy-Fixture {
    if ($verifyLock) {
        if (![IO.File]::Exists((Join-Path $InstallDir '.update-backup.lock'))) { throw 'No lock at the installation root.' }
        $probe = $null
        try { $probe = [IO.File]::Open((Join-Path $InstallDir '.update-backup.lock'), 'Open', 'ReadWrite', 'None') }
        catch [IO.IOException] { }
        if ($probe) { $probe.Dispose(); throw 'Live copy ran outside the snapshot lock.' }
    }
    $events.Add('copy')
    Get-ChildItem -LiteralPath $Source -Force | Copy-Item -Destination $destination -Recurse -Force
    if ($corruptCopy) { [IO.File]::WriteAllText((Join-Path $destination 'payload.dll'), 'partial') }
    $global:LASTEXITCODE = $copyResult
    '1 File(s) copied'
}
function Set-RepairEnvironment([string]$applicationDir) {
    if ($applicationDir -ne $destination) { throw 'Unexpected repair destination.' }
    $events.Add('environment')
}
$migrateExit = 2
$migrateStderr = $null
function Start-Process {
    param($FilePath, $ArgumentList, $WorkingDirectory, $RedirectStandardError, [switch]$Wait, [switch]$PassThru)
    if (!$ArgumentList -and $FilePath -eq (Join-Path $destination 'VPNRouter.GUI.exe') -and $WorkingDirectory -eq $destination) {
        $events.Add('gui')
        return
    }
    if ($ArgumentList -ne '--migrate-zapret' -or $FilePath -ne (Join-Path $destination 'VPNRouter.App.exe')) {
        throw 'Unexpected publisher child.'
    }
    $events.Add('restore')
    if ($RedirectStandardError -and $migrateStderr) {
        [IO.File]::WriteAllText($RedirectStandardError, $migrateStderr)
    }
    $process = [pscustomobject]@{ ExitCode = $migrateExit }
    $process | Add-Member ScriptMethod Dispose {}
    $process
}
try {
    $null = [IO.Directory]::CreateDirectory($Source)
    $work = Join-Path $InstallDir ([Guid]::NewGuid().ToString('N'))
    $privateRelease = Join-Path $work 'release'
    $payload = Join-Path $privateRelease '_bootstrap'
    $null = [IO.Directory]::CreateDirectory($payload)
    [IO.File]::WriteAllText((Join-Path $payload 'app.dll'), 'fixture')
    Remove-PublishedRelease $InstallDir $work $Source
    Remove-PublishedRelease $Source $work $payload
    if (![IO.Directory]::Exists($payload)) { throw 'Removed an unverified attempt.' }
    Remove-PublishedRelease $InstallDir $work $payload
    if ([IO.Directory]::Exists($privateRelease) -or ![IO.Directory]::Exists($Source) -or ![IO.Directory]::Exists($work)) {
        throw 'The publisher must remove only its private release tree.'
    }
    $null = [IO.Directory]::CreateDirectory($destination)
    [IO.File]::WriteAllText((Join-Path $Source 'payload.dll'), 'release')
    [IO.File]::WriteAllText((Join-Path $Source 'zapret-maintenance.ps1'), '')
    [IO.File]::WriteAllText((Join-Path $Source 'new.dll'), 'new')
    [IO.File]::WriteAllText((Join-Path $destination 'payload.dll'), 'previous')
    # Exercise the actual script entry in another process; contended publishers must
    # exit before the parent wait, log, service preparation, failure marker or copy.
    $file = Join-Path $repo 'packaging/windows/installer/publish-windows-update.ps1'
    $shell = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    $held = [IO.File]::Open((Join-Path $InstallDir '.update-backup.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $file -Source $Source -InstallDir $InstallDir -ApplicationDir $destination -DataDir $DataDir -ParentId 2147483647 -ParentStarted 0 -Fixture -SkipRelaunch
        if ($LASTEXITCODE -ne 1 -or [IO.File]::Exists($log) -or [IO.File]::Exists((Join-Path $destination '.update-failed')) -or
            [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'previous') { throw 'Contended publisher touched live state.' }
        & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $file -Source $Source -InstallDir $InstallDir -ApplicationDir $destination -DataDir $DataDir -ParentId 2147483647 -ParentStarted 0 -Fixture -SkipRelaunch -RequireHandoff
        if ($LASTEXITCODE -ne 12 -or [IO.File]::Exists($log)) { throw 'Contended handoff must leave the active publisher alone.' }
    } finally { $held.Dispose() }
    & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $file -Source $Source -InstallDir $InstallDir -ApplicationDir $destination -DataDir $DataDir -ParentId 2147483647 -ParentStarted 0 -Fixture -SkipRelaunch -RequireHandoff
    if ($LASTEXITCODE -ne 1 -or ![IO.File]::ReadAllText($log).Contains('Could not confirm the updating parent process.') -or
        [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'previous') { throw 'Orphan publisher changed the installation.' }
    $desktopResult = 11
    $desktopOutput = 'WARNING: Quit VPNRouter Desktop from the tray to stop its Zapret helper.'
    $blocked = $false
    try { Invoke-WindowsPublication } catch { $blocked = $_.Exception.Message -like 'Quit VPNRouter Desktop*' }
    $desktopOutput = $null
    if (!$blocked -or ($events -join ',') -ne 'desktop' -or $state.LiveChanges -or
        [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'previous' -or
        ![IO.File]::ReadAllText($log).Contains('stop-vpnrouter -DesktopOnly exit=11') -or
        ![IO.File]::ReadAllText($log).Contains('Quit VPNRouter Desktop from the tray')) { throw 'Desktop guard must precede Prepare and copy and log child output.' }
    $events.Clear()
    $desktopResult = 0
    $prepareResult = 1
    $failed = $false
    try { Invoke-WindowsPublication } catch { $failed = $true }
    if (!$failed -or ($events -join ',') -ne 'desktop,prepare' -or $state.LiveChanges -or
        [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'previous') { throw 'Prepare must precede publication.' }
    $events.Clear()
    $prepareResult = 0
    foreach ($copyResult in 4, 0) {
        $corruptCopy = $true
        $expectedError = if ($copyResult) { 'Unable to publish the release (xcopy exit 4).' }
            else { 'Installed payload does not match the verified release.' }
        $publicationError = $null
        try { Invoke-WindowsPublication } catch { $publicationError = $_.Exception.Message }
        if ($publicationError -ne $expectedError) { throw "Unexpected publication error: $publicationError" }
        if (($events -join ',') -ne 'desktop,prepare,stop,copy,restart' -or $state.LiveChanges -or
            ($restartedWith -join ',') -ne 'previous' -or
            [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'previous' -or
            [IO.File]::Exists((Join-Path $destination 'new.dll'))) { throw 'Failed copy did not restore the prior payload and service.' }
        $events.Clear()
        $restartedWith.Clear()
    }
    $corruptCopy = $false
    # Lose the log while processing an unsuccessful publication. The old
    # installation must still be restored before restarting the service.
    $originalLog = $log
    $log = $InstallDir
    $copyResult = 4
    $publicationError = $null
    try { Invoke-WindowsPublication } catch { $publicationError = $_.Exception.Message }
    finally { $log = $originalLog; $copyResult = 0 }
    if ($publicationError -ne 'Unable to publish the release (xcopy exit 4).' -or
        ($restartedWith -join ',') -ne 'previous' -or $state.LiveChanges -or
        [IO.File]::Exists((Join-Path $destination 'new.dll'))) { throw 'Logging failure prevented recovery.' }
    $events.Clear()
    $restartedWith.Clear()
    $migrateExit = 1
    $migrateStderr = 'Zapret migration is blocked by a conflicting winws process.'
    $migrateError = $null
    try { Invoke-WindowsPublication } catch { $migrateError = $_.Exception.Message }
    $migrateExit = 2
    $migrateStderr = $null
    if ($migrateError -ne 'Could not restore Zapret configuration (exit 1): Zapret migration is blocked by a conflicting winws process.' -or
        ![IO.File]::ReadAllText($log).Contains('migrate-zapret stderr: Zapret migration is blocked by a conflicting winws process.') -or
        [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'previous') {
        throw "Failed migrate-zapret did not preserve stderr and roll back: $migrateError"
    }
    $events.Clear()
    $restartedWith.Clear()
    Invoke-WindowsPublication
    if (($events -join ',') -ne 'desktop,prepare,stop,copy,environment,restore,restart' -or
        ($restartedWith -join ',') -ne 'release' -or
        [IO.File]::ReadAllText((Join-Path $destination 'payload.dll')) -ne 'release') { throw 'Upgrade order or content is incorrect.' }
    $events.Clear()
    $restartedWith.Clear()
    $SkipRelaunch = $false
    [IO.File]::Delete((Join-Path $Source 'zapret-maintenance.ps1'))
    Invoke-WindowsPublication
    if (($events -join ',') -ne 'desktop,prepare,stop,copy,environment,restart,gui' -or
        ($restartedWith -join ',') -ne 'release') { throw 'Older release did not restart with the verified payload.' }
    $events.Clear()
    $SkipRelaunch = $true
    $Fixture = $true
    Invoke-WindowsPublication
    if (($events -join ',') -ne 'copy') { throw 'CI fixture accessed a system operation.' }
    $verifyLock = $true
    $ParentId = [int]::MaxValue
    $ParentStarted = 0
    $events.Clear()
    & ([scriptblock]::Create($ast.EndBlock.Statements[-1].Extent.Text))
    if (($events -join ',') -ne 'copy') { throw 'Did not exercise publication under lock.' }
    $probe = [IO.File]::Open((Join-Path $InstallDir '.update-backup.lock'), 'Open', 'ReadWrite', 'None')
    $probe.Dispose()

    # Failure under lock must log the error, release the lock, and relaunch VPNRouter.GUI.exe when enabled.
    $failDir = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
    try {
        $failApp = Join-Path $failDir 'app'
        $failSrc = Join-Path $failDir 'release'
        $null = [IO.Directory]::CreateDirectory($failApp)
        $null = [IO.Directory]::CreateDirectory($failSrc)
        [IO.File]::WriteAllText((Join-Path $failApp 'VPNRouter.GUI.exe'), 'gui')
        $marker = Join-Path $failDir 'relaunched.txt'
        $probeScript = Join-Path $failDir 'run-failure-relaunch.ps1'
        @"
`$ErrorActionPreference = 'Stop'
`$ast = [Management.Automation.Language.Parser]::ParseFile('$($file.Replace("'", "''"))', [ref]`$null, [ref]`$null)
foreach (`$name in 'Write-UpdateLog') {
    `$entry = `$ast.Find({ param(`$node) `$node -is [Management.Automation.Language.FunctionDefinitionAst] -and `$node.Name -eq `$name }, `$true)
    . ([scriptblock]::Create(`$entry.Extent.Text))
}
`$InstallDir = '$($failDir.Replace("'", "''"))'
`$destination = '$($failApp.Replace("'", "''"))'
`$Source = '$($failSrc.Replace("'", "''"))'
`$DataDir = `$InstallDir
`$log = Join-Path `$InstallDir 'update.log'
`$ParentId = [int]::MaxValue
`$ParentStarted = 0
`$SkipRelaunch = `$false
`$state = @{ LiveChanges = `$false }
function Invoke-WindowsPublication {
    `$state.LiveChanges = [IO.File]::Exists((Join-Path `$InstallDir 'fail-recovery'))
    throw 'Simulated desktop stop failure.'
}
function Start-Process {
    param(`$FilePath, `$WorkingDirectory)
    if (`$FilePath -ne (Join-Path `$destination 'VPNRouter.GUI.exe') -or `$WorkingDirectory -ne `$destination) {
        throw "Unexpected failure relaunch target: `$FilePath"
    }
    `$lockCheck = [IO.File]::Open((Join-Path `$InstallDir '.update-backup.lock'), 'Open', 'ReadWrite', 'None')
    `$lockCheck.Dispose()
    [IO.File]::WriteAllText('$($marker.Replace("'", "''"))', 'relaunched-after-unlock')
}
& ([scriptblock]::Create(`$ast.EndBlock.Statements[-1].Extent.Text))
"@ | Set-Content -LiteralPath $probeScript -Encoding UTF8
        & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $probeScript
        $failLog = Join-Path $failDir 'update.log'
        if ($LASTEXITCODE -ne 1 -or ![IO.File]::Exists($marker) -or
            [IO.File]::ReadAllText($marker) -ne 'relaunched-after-unlock' -or
            ![IO.File]::Exists($failLog) -or
            ![IO.File]::ReadAllText($failLog).Contains('ERROR: Simulated desktop stop failure.') -or
            ![IO.File]::ReadAllText($failLog).Contains('Relaunching VPNRouter.GUI.exe after update failure.')) {
            throw 'Failure recovery did not log, unlock, and relaunch VPNRouter.GUI.exe.'
        }
        [IO.File]::Delete($marker)
        [IO.File]::WriteAllText((Join-Path $failDir 'fail-recovery'), 'true')
        & $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $probeScript
        if ($LASTEXITCODE -ne 1 -or [IO.File]::Exists($marker) -or
            ![IO.File]::Exists((Join-Path $failApp '.update-failed'))) {
            throw 'Incomplete restoration must leave a recovery marker without starting mixed files.'
        }
    } finally {
        if ([IO.Directory]::Exists($failDir)) { [IO.Directory]::Delete($failDir, $true) }
    }

    'Windows publisher: 5 publication cases, failure relaunch under unlocked state, cross-process contention, and lock held during copy then released passed.'
} finally {
    # The corrupt-copy case interrupts recursive enumeration. Windows PowerShell
    # can retain its directory handle until the enumerator is finalized.
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    [IO.Directory]::Delete($InstallDir, $true)
}
