# Exercise just the installer decisions with synthetic Windows paths, on any PowerShell host.
# Do not invoke the installer entry point or open the registry.
$ErrorActionPreference = 'Stop'
$repo = (Get-Item -LiteralPath $PSScriptRoot).Parent.Parent.FullName
foreach ($path in @('packaging/windows/install.ps1', 'packaging/windows/uninstall.ps1',
        'packaging/windows/installer/stop-vpnrouter.ps1', 'packaging/windows/installer/publish-windows-update.ps1',
        'packaging/windows/installer/zapret-maintenance.ps1')) {
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile([IO.Path]::Combine($repo, $path), [ref]$null, [ref]$errors)
    if ($errors.Count) { throw ($errors.Message -join [Environment]::NewLine) }
}
$known = @('zapret', 'WinDivert', 'WinDivert14', 'WinDivert15')
foreach ($name in @('Test-LegacyImage','Test-ReferencesRoot','Assert-PrepareOwnership','Invoke-Prepare')) {
    $fn = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (!$fn) { throw "Missing installer decision $name" }
    . ([scriptblock]::Create($fn.Extent.Text))
}

$stopScript = [IO.Path]::Combine($repo, 'packaging/windows/installer/stop-vpnrouter.ps1')
$stopAst = [Management.Automation.Language.Parser]::ParseFile($stopScript, [ref]$null, [ref]$null)
foreach ($name in @('Get-InstallProcessImages','Test-ProcessImage','Test-ServiceImage','Test-DesktopZapretHelper','Stop-InstallProcess','Start-OwnMainService')) {
    $fn = $stopAst.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (!$fn) { throw "Missing installer decision $name" }
    . ([scriptblock]::Create($fn.Extent.Text))
}

$mainServiceStop = $stopAst.Find({
    param($node)
    $node -is [Management.Automation.Language.IfStatementAst] -and
        $node.Clauses[0].Item1.Extent.Text -ceq '$DataDir' -and
        $node.Clauses[0].Item2.Extent.Text.Contains('$owned = Get-OwnMainService')
}, $false)
if (!$mainServiceStop) { throw 'Missing main service stop decision.' }
$mainServiceDecision = [scriptblock]::Create($mainServiceStop.Extent.Text)

# Use a literal Windows path join independently of the host operating system.
function Join-Path([string]$Path, [string]$ChildPath) { $Path.TrimEnd('\') + '\' + $ChildPath }
function Check([bool]$value, [string]$label) { if (!$value) { throw $label } }

function Test-DesktopStop {
    $started = [datetime]::new(2026, 12, 6, 12, 0, 0)
    $state = @{ Kills = 0; LockHeld = $false; Disposals = 0 }
    $live = [pscustomobject]@{ Id = 1201; Handle = 1; MainModule = @{ FileName = $desktopExe }; StartTime = $started; State = $state }
    $live | Add-Member ScriptMethod Kill {
        if (!$this.State.LockHeld) { throw 'Desktop was stopped without pinning helper launch' }
        $this.State.Kills++
    }
    $live | Add-Member ScriptMethod WaitForExit { if (!$this.State.LockHeld) { throw 'Launch lock released before exit' }; return $true }
    $live | Add-Member ScriptMethod Dispose { $this.State.Disposals++ }
    $lock = [pscustomobject]@{ State = $state }
    $lock | Add-Member ScriptMethod Dispose { $this.State.LockHeld = $false }
    $busy = $false
    function Open-ZapretLaunchLock {
        if ($busy) { return }
        $state.LockHeld = $true
        return $lock
    }
    function Get-Process {
        param($Id, $ErrorAction)
        if ($Id -ne $live.Id) { throw 'Unexpected process ID' }
        return $live
    }
    function Get-CimInstance {
        param($ClassName, $Filter)
        if ($ClassName -ne 'Win32_Process' -or $Filter -ne "Name='winws.exe' OR Name='winws2.exe'") { throw 'Unexpected process query' }
        return $processes
    }
    $target = [pscustomobject]@{ ProcessId = $live.Id; Name = 'VPNRouter.App.exe'; ExecutablePath = $desktopExe }
    $helper = [pscustomobject]@{ ParentProcessId = $live.Id; CreationDate = $started.AddSeconds(1); ExecutablePath = $protectedWinws }
    $processes = @($helper)
    foreach ($image in @($protectedWinws, $protectedWinws2, $legacyWinws, $null)) {
        $helper.ExecutablePath = $image
        Check (!(Stop-InstallProcess $target)) 'a live owned or unverifiable child prevents a forced Desktop stop'
        Check (!$state.LockHeld -and $state.Kills -eq 0) 'declining releases the lock and leaves Desktop running'
    }
    $processes = @()
    $busy = $true
    Check (!(Stop-InstallProcess $target)) 'a concurrent protected launch prevents a forced Desktop stop'
    $busy = $false
    $live.MainModule.FileName = "E:\Program Files\$other\app\VPNRouter.App.exe"
    Check (Stop-InstallProcess $target) 'a foreign process at the snapshot PID is skipped'
    Check ($state.Kills -eq 0) 'the foreign process was left running'
    $live.MainModule.FileName = $desktopExe
    $processes = @(
        [pscustomobject]@{ ParentProcessId = $live.Id; CreationDate = $started.AddSeconds(1); ExecutablePath = "$protectedWinws.old" }
        [pscustomobject]@{ ParentProcessId = $live.Id + 1; CreationDate = $started.AddSeconds(1); ExecutablePath = $protectedWinws }
        [pscustomobject]@{ ParentProcessId = $live.Id; CreationDate = $started.AddSeconds(-1); ExecutablePath = $protectedWinws }
    )
    Check (Stop-InstallProcess $target) 'an unrelated image, owner or earlier parent cannot block the Desktop stop'
    $processes = @()
    Check (Stop-InstallProcess $target) 'Desktop can be stopped when no helper is active'
    Check ($state.Kills -eq 2 -and !$state.LockHeld -and $state.Disposals -eq 8) 'stop and handle disposal are scoped to verified Desktop'
}

function Test-MainServiceStart {
    function Get-OwnMainService { return $controller }
    function Start-Service {
        param($InputObject)
        if ($InputObject.Status -ne 'Stopped') { throw 'Unexpected start request.' }
        $InputObject.Starts++
    }
    $controller = $null
    $failed = $false
    try { Start-OwnMainService } catch { $failed = $true }
    Check $failed 'A missing or foreign service must not be started.'
    foreach ($state in @('StopPending', 'Stopped', 'Running', 'StartPending', 'Timeout')) {
        $controller = [pscustomobject]@{
            Status = $state; Starts = 0; Waited = @(); Disposed = $false; SimulateTimeout = ($state -eq 'Timeout')
        }
        if ($state -eq 'Timeout') { $controller.Status = 'Stopped' }
        $controller | Add-Member ScriptMethod WaitForStatus {
            param($status, $timeout)
            if ($timeout -ne [TimeSpan]::FromSeconds(10)) { throw 'Unexpected service timeout.' }
            $this.Waited += $status
            if ($this.SimulateTimeout) { throw 'Simulated timeout.' }
            $this.Status = $status
        }
        $controller | Add-Member ScriptMethod Dispose { $this.Disposed = $true }
        $failed = $false
        try { Start-OwnMainService } catch { $failed = $true }
        Check ($failed -eq ($state -eq 'Timeout')) "Service start failure propagation for $state"
        Check ($controller.Starts -eq [int]($state -notin @('Running', 'StartPending'))) "Start count for $state"
        $expected = if ($state -eq 'StopPending') { 'Stopped,Running' } else { 'Running' }
        Check (($controller.Waited -join ',') -eq $expected) "Service wait order for $state"
        Check $controller.Disposed "Service handle leaked for $state"
    }
}

Test-MainServiceStart

function Test-MainServiceStop {
    $DataDir = 'D:\Program Data\VPNRouter'
    $RemoveService = $false
    function Get-OwnMainService { return $controller }
    function Stop-Service {
        param($InputObject)
        $InputObject.StopCalls++
    }
    foreach ($state in @('Running', 'StopPending', 'Stopped')) {
        $controller = [pscustomobject]@{ Status = $state; StopCalls = 0; WaitCalls = 0; Disposed = $false }
        $controller | Add-Member ScriptMethod WaitForStatus {
            param($status, $timeout)
            if ($status -ne 'Stopped' -or $timeout -le [TimeSpan]::Zero) { throw 'Unexpected service wait.' }
            $this.WaitCalls++
        }
        $controller | Add-Member ScriptMethod Dispose { $this.Disposed = $true }
        $restartAfterInstall = $false
        . $mainServiceDecision
        Check ($controller.StopCalls -eq [int]($state -eq 'Running')) "stop request for $state"
        Check ($controller.WaitCalls -eq [int]($state -ne 'Stopped')) "wait for $state"
        Check ($restartAfterInstall -eq ($state -eq 'Running')) "restart decision for $state"
        Check $controller.Disposed "controller disposal for $state"
    }
}

Test-MainServiceStop

# Exercise the same orchestration used by a silent upgrade with in-memory registry and SCM objects.
function Test-PrepareSequence {
    $services = [pscustomobject]@{ Keys = @{}; WriteOpens = 0; ConfigCalls = 0 }
    $services | Add-Member ScriptMethod OpenSubKey {
        param($name, [bool]$writable = $false)
        if ($writable) { $this.WriteOpens++ }
        return $this.Keys[$name]
    }
    function Add-Registration($name, $image, $type, $start) {
        $key = [pscustomobject]@{ Data = @{ ImagePath=$image; Type=$type; Start=$start } }
        $key | Add-Member ScriptMethod GetValue { param($name, $fallback, $options) return $this.Data[$name] }
        $key | Add-Member ScriptMethod SetValue { param($name, $value, $kind) $this.Data[$name] = $value }
        $key | Add-Member ScriptMethod Flush {}
        $key | Add-Member ScriptMethod Dispose {}
        $services.Keys[$name] = $key
    }
    function Get-CimInstance { param($ClassName, $Filter, $ErrorAction) return $fakeProcesses }
    function Add-Type { param($AssemblyName) }
    function New-Object {
        param($TypeName, $ArgumentList)
        if ($TypeName -ne 'System.ServiceProcess.ServiceController') { throw "Unexpected controller $TypeName" }
        $controller = [pscustomobject]@{ ServiceHandle = 1; Status = 'Running' }
        $controller | Add-Member ScriptMethod Dispose {}
        return $controller
    }
    $sc = {
        param($command, $name, $option, $value)
        if ($command -ne 'config' -or $option -ne 'start=' -or $value -ne 'disabled') { throw 'Unexpected SCM request' }
        $services.ConfigCalls++
        $services.Keys[$name].Data.Start = 4
        $global:LASTEXITCODE = 0
    }
    Add-Registration 'zapret' ('"' + $legacyBin + '\winws.exe" --old-choice') 16 2
    Add-Registration 'WinDivert' ('\??\' + $legacyBin + '\WinDivert64.sys') 1 2
    Add-Registration 'WinDivert15' 'C:\Other\WinDivert64.sys' 1 3
    $fakeProcesses = @([pscustomobject]@{ExecutablePath=($legacyBin + '\winws.exe')})
    $services.Keys['zapret'].Data['zapret-discord-youtube'] = 'general (ALT3)'
    $blocked = $false
    try { Invoke-Prepare } catch { $blocked = $_.Exception.Message -match 'blocked by service WinDivert15' }
    Check $blocked 'silent Prepare rejects conflict in the last driver'
    Check ($services.WriteOpens -eq 0 -and $services.ConfigCalls -eq 0) 'silent conflict keeps service and every driver untouched'
    Check ($services.Keys['zapret'].Data['zapret-discord-youtube'] -eq 'general (ALT3)') 'preserve old selection on conflict'
    Check (!$services.Keys['zapret'].Data.ContainsKey('VPNRouterPreUpgradeState')) 'no snapshot writes while blocked'
    $services.Keys.Remove('WinDivert15')
    $fakeProcesses = @([pscustomobject]@{ExecutablePath='C:\Other\bin\winws.exe'})
    $blocked = $false
    try { Invoke-Prepare } catch { $blocked = $_.Exception.Message -match 'winws process' }
    Check ($blocked -and $services.WriteOpens -eq 0 -and $services.ConfigCalls -eq 0) 'silent foreign process conflict prevents every write'
    $fakeProcesses = @()
    Invoke-Prepare
    Check ($services.ConfigCalls -eq 2 -and $services.WriteOpens -eq 2) 'silent Prepare disables two verified autostart registrations'
    foreach ($name in @('zapret','WinDivert')) {
        Check ($services.Keys[$name].Data.Start -eq 4 -and $services.Keys[$name].Data.VPNRouterPreUpgradeState -eq 18) 'recoverable active, automatic selection'
    }
    Invoke-Prepare
    Check ($services.ConfigCalls -eq 2 -and $services.WriteOpens -eq 2) 'repeat Prepare preserves the original snapshot'
}

foreach ($edition in @('VPNRouter','VPNRouterBusiness')) {
    $legacyBin = "D:\Program Data\$edition\zapret\bin"
    $package = "E:\Program Files\$edition Zapret Runtime"
    $other = if ($edition -eq 'VPNRouter') { 'VPNRouterBusiness' } else { 'VPNRouter' }
    $app = "E:\Program Files\$edition\app"
    $desktopExe = "$app\VPNRouter.App.exe"
    $legacyWinws = "$legacyBin\winws.exe"
    $protectedWinws = "$package\zapret\bin\winws.exe"
    $protectedWinws2 = "$package\zapret2\bin\winws2.exe"
    $main = "$app\VPNRouter.Service.exe"
    $data = "D:\Program Data\$edition"
    $images = Get-InstallProcessImages $app $data
    Check (Test-ProcessImage "$app\VPNRouter.App.exe") 'this installation app'
    Check (Test-ProcessImage "$app\slipstream-client.exe") 'owned legacy helper in application directory'
    Check (Test-ProcessImage "$data\slipstream\bin\slipstream-client.exe") 'owned legacy helper in data directory'
    Check (!(Test-ProcessImage "E:\Program Files\$other\app\slipstream-client.exe")) 'other edition legacy helper in application directory'
    Check (!(Test-ProcessImage "D:\Program Data\$other\slipstream\bin\slipstream-client.exe")) 'other edition legacy helper in data directory'
    Check (!(Test-ProcessImage "$data\slipstream\bin\slipstream-client.exe.old")) 'similar legacy helper path'
    $images = Get-InstallProcessImages $app ''
    Check (Test-ProcessImage "$app\slipstream-client.exe") 'app-only scope retains its owned legacy helper'
    Check (!(Test-ProcessImage "$data\slipstream\bin\slipstream-client.exe")) 'app-only scope excludes data directory helper'
    $images = Get-InstallProcessImages $app $data
    Check (!(Test-ProcessImage "$legacyBin\winws.exe")) 'legacy winws is managed by the migration'
    Check (!(Test-ProcessImage "$package\zapret\bin\winws.exe")) 'protected winws is managed by its owner'
    Check (!(Test-ProcessImage "$package\zapret2\bin\winws2.exe")) 'protected winws2 is managed by its owner'
    Check (!(Test-ProcessImage "D:\Program Data\$other\zapret\bin\winws.exe")) 'other edition process'
    Check (!(Test-ProcessImage "$app\unknown.exe")) 'unknown process beside installed app'
    Check (!(Test-ProcessImage '')) 'unreadable process'
    Check (Test-ServiceImage ('"' + $main + '" --service') $main) 'installed main service'
    Check (!(Test-ServiceImage ('"' + $main + '.old" --service') $main)) 'similar service executable'
    Check (!(Test-ServiceImage ('"E:\Program Files\' + $other + '\app\VPNRouter.Service.exe" --service') $main)) 'other edition main service'
    $runtime = $package
    Test-DesktopStop
    Test-PrepareSequence
    $verified = [pscustomobject]@{ Name='zapret'; Type=16; Image=('"' + $legacyBin + '\winws.exe" --wf-tcp=443') }
    $ownDriver = [pscustomobject]@{ Name='WinDivert14'; Type=1; Image=('\??\' + $legacyBin + '\WinDivert64.sys') }
    $v2Driver = [pscustomobject]@{ Name='WinDivert'; Type=1; Image=('\??\' + $package + '\zapret2\bin\WinDivert64.sys') }
    Assert-PrepareOwnership @($verified, $ownDriver, $v2Driver) @(
        [pscustomobject]@{ ExecutablePath=($legacyBin + '\winws.exe') },
        [pscustomobject]@{ ExecutablePath=($package + '\zapret2\bin\winws2.exe') }
    )
    $foreign = [pscustomobject]@{ Name='WinDivert15'; Type=1; Image='C:\Other\WinDivert64.sys' }
    $blocked = $false
    try { Assert-PrepareOwnership @($verified, $ownDriver, $foreign) @() } catch { $blocked = $true }
    Check $blocked 'inspect every driver before any write'
    $blocked = $false
    try { Assert-PrepareOwnership @($verified) @([pscustomobject]@{ ExecutablePath=$null }) } catch { $blocked = $true }
    Check $blocked 'unverifiable process blocks prepare'
    Check (Test-LegacyImage 'zapret' ('"' + $legacyBin + '\winws.exe" --wf-tcp=443') 16) 'verified legacy service'
    Check (!(Test-LegacyImage 'zapret' ($legacyBin + '\winws.exe --wf-tcp=443') 16)) 'unquoted space in executable'
    Check (!(Test-LegacyImage 'zapret' ('"D:\Program Data\' + $other + '\zapret\bin\winws.exe"') 16)) 'other edition'
    Check (!(Test-LegacyImage 'zapret' ('"' + $legacyBin + '\winws.exe"') 1)) 'wrong service type'
    Check (Test-LegacyImage 'WinDivert' ('\??\' + $legacyBin + '\WinDivert64.sys') 1) 'verified driver image'
    Check (Test-LegacyImage 'WinDivert' ($legacyBin + '\WinDivert64.sys') 1) 'native absolute driver path with spaces'
    Check (Test-LegacyImage 'WinDivert14' ('"\??\' + $legacyBin + '\WinDivert32.sys"') 1) 'quoted NT driver path'
    Check (Test-LegacyImage 'WinDivert15' ('"\\?\' + $legacyBin + '\WinDivert64.sys"') 1) 'quoted extended driver path'
    Check (!(Test-LegacyImage 'WinDivert' ('"\??\' + $legacyBin + '\WinDivert64.sys') 1)) 'unbalanced driver path'
    Check (!(Test-LegacyImage 'WinDivert' ('\??\D:\Program Data\' + $other + '\zapret\bin\WinDivert64.sys') 1)) 'foreign native driver'
    Check (!(Test-LegacyImage 'unrelated' ($legacyBin + '\WinDivert64.sys') 1)) 'unknown driver name'
    Check (!(Test-LegacyImage 'unrelated' ('"' + $legacyBin + '\winws.exe"') 16)) 'other service'
    Check (Test-ReferencesRoot 'WinDivert15' ('\??\' + $package + '\zapret\bin\WinDivert64.sys') $package) 'retain registered driver'
    Check (Test-ReferencesRoot 'WinDivert' ('\??\' + $package + '\zapret2\bin\WinDivert64.sys') $package) 'retain registered v2 driver'
    Check (Test-ReferencesRoot 'zapret' ('"' + $package + '\zapret2\bin\winws2.exe" --chdir') $package) 'retain registered v2 service'
    Check (Test-ReferencesRoot 'unrelated' ('"' + $package + '\zapret\bin\winws.exe"') $package) 'retain other registered consumer'
    Check (Test-ReferencesRoot 'WinDivert' $null $package) 'retain unverifiable WinDivert'
    Check (Test-ReferencesRoot 'zapret' 'D:\PROGRA~1\VPNROU~1\zapret\bin\winws.exe' $package) 'retain ambiguous alias'
    Check (!(Test-ReferencesRoot 'other' 'D:\Tools\other.exe' $package)) 'independent registration'
}
Write-Output 'Installer scripts parsed. Both edition ownership and purge decision suites passed.'
