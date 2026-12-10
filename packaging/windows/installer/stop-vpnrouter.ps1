#requires -Version 5.1
# Stop this installation's known executable images. Exit 10 records a running main service
# for the upgrade restart. Exit 11 asks the user to quit Desktop before retrying.
param(
    [Parameter(Mandatory)][string]$InstallDir,
    [string]$DataDir = '',
    [string]$ApplicationDir = '',
    [switch]$RestartService,
    [switch]$InstallService,
    [switch]$RemoveService,
    [switch]$DesktopOnly
)

$ErrorActionPreference = 'Stop'
$env:PSModulePath = [IO.Path]::Combine($PSHOME, 'Modules')
$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$app = if ($ApplicationDir) { [IO.Path]::GetFullPath($ApplicationDir) } else { Join-Path $InstallDir 'app' }
$serviceExe = Join-Path $app 'VPNRouter.Service.exe'
$desktopExe = Join-Path $app 'VPNRouter.App.exe'
$runtime = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'VPNRouter Zapret Runtime'
$editionData = if ($DataDir) { [IO.Path]::GetFullPath($DataDir) } else {
    Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'VPNRouter'
}
$legacyWinws = Join-Path $editionData 'zapret\bin\winws.exe'
$protectedWinws = Join-Path $runtime 'zapret\bin\winws.exe'
$protectedWinws2 = Join-Path $runtime 'zapret2\bin\winws2.exe'

function Get-InstallProcessImages($appDirectory, $dataDirectory) {
    $appImages = @('VPNRouter.App.exe','VPNRouter.CLI.exe','VPNRouter.GUI.exe','VPNRouter.Service.exe',
        'sing-box.exe','slipstream-client.exe') | ForEach-Object { Join-Path $appDirectory $_ }
    if ($dataDirectory) {
        $appImages += @('bin\sing-box.exe','slipstream\bin\slipstream-client.exe','tg-proxy\python\python.exe') | ForEach-Object { Join-Path $dataDirectory $_ }
    }
    return $appImages
}
$images = Get-InstallProcessImages $app $DataDir

function Test-ProcessImage([string]$path) {
    foreach ($image in $images) {
        if ([string]::Equals($path, $image, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Open-ZapretLaunchLock {
    # Use the same exclusive file as the protected runtime's WithPackage during winws launch.
    $path = $runtime + '.install.lock'
    $attributes = [IO.FileInfo]::new($path).Attributes
    if ([int]$attributes -ne -1 -and ($attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'The Zapret installer lock is redirected.'
    }
    try { return [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] {
        if (($_.Exception.GetBaseException().HResult -band 65535) -notin @(32, 33)) { throw }
    }
}

function Test-DesktopZapretHelper($desktop) {
    foreach ($helper in Get-CimInstance Win32_Process -Filter "Name='winws.exe' OR Name='winws2.exe'") {
        if ($helper.ParentProcessId -ne $desktop.Id) { continue }
        if ($helper.CreationDate -and $helper.CreationDate -lt $desktop.StartTime) { continue }
        $image = $helper.ExecutablePath
        if (!$image -or [string]::Equals($image, $protectedWinws, [StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($image, $protectedWinws2, [StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($image, $legacyWinws, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Stop-InstallProcess($target) {
    $live = Get-Process -Id $target.ProcessId -ErrorAction SilentlyContinue
    if (!$live) { return $true }
    $launchLock = $null
    try {
        $null = $live.Handle
        if (!(Test-ProcessImage $target.ExecutablePath) -or
            ![string]::Equals($live.MainModule.FileName, $target.ExecutablePath, [StringComparison]::OrdinalIgnoreCase)) { return $true }
        $isDesktop = [string]::Equals($target.ExecutablePath, $desktopExe, [StringComparison]::OrdinalIgnoreCase)
        if ($isDesktop) {
            $launchLock = Open-ZapretLaunchLock
            if (!$launchLock -or (Test-DesktopZapretHelper $live)) { return $false }
        }
        Write-Host ("Stopping {0} (PID {1})" -f $target.Name, $target.ProcessId)
        $live.Kill()
        if ($isDesktop -and !$live.WaitForExit(10000)) { throw 'Timed out waiting for VPNRouter Desktop to exit.' }
        return $true
    } catch [System.InvalidOperationException] { return $true }
    finally {
        if ($launchLock) { $launchLock.Dispose() }
        $live.Dispose()
    }
}

function Test-ServiceImage([string]$image, [string]$exe) {
    $quoted = '"' + $exe + '"'
    return ($image -in @($quoted, ($quoted + ' --service')) -or
        ($exe -notmatch '\s' -and $image -in @($exe, ($exe + ' --service'))))
}

function Get-OwnMainService {
    $svc = Get-CimInstance Win32_Service -Filter "Name='VPNRouter'"
    if (!$svc -or !(Test-ServiceImage $svc.PathName $serviceExe)) { return }
    $controller = Get-Service -Name VPNRouter
    try {
        $null = $controller.ServiceHandle
        $current = Get-CimInstance Win32_Service -Filter "Name='VPNRouter'"
        if ($current -and (Test-ServiceImage $current.PathName $serviceExe)) { return $controller }
    } catch { $controller.Dispose(); throw }
    $controller.Dispose()
}

$restartAfterInstall = $false
if ($InstallService -or $RestartService) {
    if ($InstallService -and !(Get-CimInstance Win32_Service -Filter "Name='VPNRouter'")) {
        & (Join-Path $app 'VPNRouter.CLI.exe') service install
        if ($LASTEXITCODE -ne 0) { throw 'Could not install the VPNRouter service.' }
    }
    $owned = Get-OwnMainService
    if ($owned) {
        try {
            if ($owned.Status -eq 'StopPending') { $owned.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(10)) }
            Start-Service -InputObject $owned
        } finally { $owned.Dispose() }
    } else {
        throw 'A different or unverifiable VPNRouter service is already registered.'
    }
    exit 0
}

$self = $PID
$targets = Get-CimInstance Win32_Process | Where-Object {
    $_.ProcessId -ne $self -and
    $_.Name -notmatch '^(unins\d*|VPNRouter-Setup.*)\.(exe|tmp)$' -and
    (Test-ProcessImage $_.ExecutablePath)
}

foreach ($p in $targets) {
    if (![string]::Equals($p.ExecutablePath, $desktopExe, [StringComparison]::OrdinalIgnoreCase)) { continue }
    if (!(Stop-InstallProcess $p)) {
        Write-Warning 'Quit VPNRouter Desktop from the tray to stop its Zapret helper, then retry.'
        exit 11
    }
}

if ($DesktopOnly) { exit 0 }

try {
    if ($DataDir) {
        $owned = Get-OwnMainService
        if ($owned) {
            try {
                $status = $owned.Status
                if ($status -ne 'Stopped') {
                    $restartAfterInstall = $status -ne 'StopPending'
                    if ($restartAfterInstall) { Stop-Service -InputObject $owned }
                    $owned.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(10))
                }
                if ($RemoveService) {
                    $current = Get-CimInstance Win32_Service -Filter "Name='VPNRouter'"
                    if ($current -and (Test-ServiceImage $current.PathName $serviceExe)) {
                        & (Join-Path ([Environment]::SystemDirectory) 'sc.exe') delete VPNRouter | Out-Null
                        if ($LASTEXITCODE -notin @(0,1072)) { throw 'Could not delete the verified VPNRouter service.' }
                    }
                }
            } finally { $owned.Dispose() }
        }
    }

    foreach ($p in $targets) {
        if ([string]::Equals($p.ExecutablePath, $desktopExe, [StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($p.ExecutablePath, $serviceExe, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $null = Stop-InstallProcess $p
    }

    if ($targets) { Start-Sleep -Milliseconds 800 }

    # The split-tunnel kernel driver that VPNRouter installs from <InstallDir>\app\driver stays loaded after the app is killed and
    # locks its .sys file, so the installer could neither delete nor replace it ("DeleteFile: code 5, access denied"). Stop it
    # (only when its file lives in the install folder: a Mullvad client or another copy keeps its own driver); it starts on demand.
    $driver = Get-CimInstance Win32_SystemDriver -Filter "Name='mullvad-split-tunnel'"
    if ($DataDir -and $driver -and $driver.State -ne 'Stopped' -and ((([string]$driver.PathName) -replace '^\\\?\?\\', '').Trim('"') -eq (Join-Path $app 'driver\mullvad-split-tunnel.sys'))) {
        Write-Output 'Stopping the split-tunnel driver'
        Stop-Service -Name 'mullvad-split-tunnel'
        $driverStopped = $false
        for ($i = 0; $i -lt 20; $i++) {
            Start-Sleep -Milliseconds 500
            if ((Get-CimInstance Win32_SystemDriver -Filter "Name='mullvad-split-tunnel'").State -eq 'Stopped') {
                $driverStopped = $true
                break
            }
        }
        if (!$driverStopped) { throw 'Timed out waiting for the split-tunnel driver to stop.' }
    }
} catch {
    if ($restartAfterInstall -and !$RemoveService) {
        try {
            $owned = Get-OwnMainService
            if (!$owned) { throw 'Could not verify the previous VPNRouter service.' }
            try {
                if ($owned.Status -eq 'StopPending') { $owned.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(10)) }
                Start-Service -InputObject $owned
            } finally { $owned.Dispose() }
        } catch {
            Write-Warning "Could not restore the previous VPNRouter service: $($_.Exception.Message)"
        }
    }
    throw
}

if ($restartAfterInstall) { exit 10 }
exit 0
