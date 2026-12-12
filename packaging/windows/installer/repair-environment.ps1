# Call only after verifying the installation directory and its contents.
function Get-RepairScratch([string]$applicationDir) {
    $scratch = [IO.DirectoryInfo]::new([IO.Path]::Combine($applicationDir, '.repair-temp'))
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetSecurityDescriptorSddlForm('O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;RC;;;OW)')
    if (!$scratch.Exists) {
        if ($PSVersionTable.PSEdition -eq 'Core') { [IO.FileSystemAclExtensions]::Create($scratch, $acl) }
        else { $scratch.Create($acl) }
    }
    $scratch.Refresh()
    $sections = [Security.AccessControl.AccessControlSections]'Owner, Access'
    if ($scratch.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'The repair scratch directory is a reparse point.'
    }
    $actual = if ($PSVersionTable.PSEdition -eq 'Core') {
        [IO.FileSystemAclExtensions]::GetAccessControl($scratch, $sections)
    } else {
        $scratch.GetAccessControl($sections)
    }
    if ($actual.GetSecurityDescriptorSddlForm($sections) -cne $acl.GetSecurityDescriptorSddlForm($sections)) {
        throw 'Could not verify the administrator-protected repair directory.'
    }
    return $scratch.FullName
}

function Set-RepairEnvironment([string]$applicationDir, [string]$system = [Environment]::SystemDirectory) {
    $scratch = Get-RepairScratch $applicationDir
    $windows = [IO.Directory]::GetParent($system).FullName
    $shell = [IO.Path]::Combine($system, 'WindowsPowerShell\v1.0')
    $environment = @{
        SystemRoot = $windows; WINDIR = $windows; OS = 'Windows_NT'
        SystemDrive = [IO.Path]::GetPathRoot($system).TrimEnd('\')
        ComSpec = [IO.Path]::Combine($system, 'cmd.exe'); PATHEXT = '.COM;.EXE;.BAT;.CMD'
        PATH = "$system;$windows;$system\Wbem;$shell"; PSModulePath = [IO.Path]::Combine($shell, 'Modules')
        TEMP = $scratch; TMP = $scratch
        USERPROFILE = [Environment]::GetFolderPath('UserProfile')
        APPDATA = [Environment]::GetFolderPath('ApplicationData')
        LOCALAPPDATA = [Environment]::GetFolderPath('LocalApplicationData')
        ProgramData = [Environment]::GetFolderPath('CommonApplicationData')
        ProgramFiles = [Environment]::GetFolderPath('ProgramFiles')
        'ProgramFiles(x86)' = [Environment]::GetFolderPath('ProgramFilesX86')
    }
    foreach ($key in [Environment]::GetEnvironmentVariables().Keys) {
        [Environment]::SetEnvironmentVariable($key, [NullString]::Value, 'Process')
    }
    foreach ($key in $environment.Keys) {
        [Environment]::SetEnvironmentVariable($key, $environment[$key], 'Process')
    }
}

function New-PayloadPublication([string]$installRoot) {
    $scratch = Get-RepairScratch $installRoot
    $backup = Join-Path $scratch ([Guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($backup) | Out-Null
    return @{
        Root = $installRoot; Scratch = $scratch; Backup = $backup; KeepBackup = $false
        Changes = [Collections.Generic.List[hashtable]]::new()
    }
}

function Save-PayloadPath($publication, [string]$path) {
    $saved = $null
    $attributes = $null
    try { $attributes = [IO.File]::GetAttributes($path) }
    catch [IO.FileNotFoundException] {}
    catch [IO.DirectoryNotFoundException] {}
    $directory = $attributes -and ($attributes -band [IO.FileAttributes]::Directory)
    if ($null -ne $attributes) {
        $relative = $path.Substring($publication.Root.Length).TrimStart([IO.Path]::DirectorySeparatorChar)
        $saved = Join-Path $publication.Backup $relative
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved)) | Out-Null
        # Rename on the installation volume, preserving the old bytes and ACLs.
        if ($directory) { [IO.Directory]::Move($path, $saved) }
        else { [IO.File]::Move($path, $saved) }
    }
    $publication.Changes.Add(@{ Path = $path; Saved = $saved; Directory = $directory })
}

function Save-OverwrittenPayload($publication, [IO.DirectoryInfo]$source, [string]$destination) {
    foreach ($entry in $source.EnumerateFileSystemInfos()) {
        $path = Join-Path $destination $entry.Name
        if ($entry -is [IO.DirectoryInfo] -and [IO.Directory]::Exists($path)) {
            Save-OverwrittenPayload $publication $entry $path
        } else {
            Save-PayloadPath $publication $path
        }
    }
}

function Get-PayloadFileSha256([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    try {
        $sha256 = [Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha256.ComputeHash($stream)) }
        finally { $sha256.Dispose() }
    } finally { $stream.Dispose() }
}

function Assert-PayloadCopy([IO.DirectoryInfo]$source, [string]$destination) {
    foreach ($dir in $source.EnumerateDirectories('*', [IO.SearchOption]::AllDirectories)) {
        $relative = $dir.FullName.Substring($source.FullName.Length + 1)
        if (![IO.Directory]::Exists([IO.Path]::Combine($destination, $relative))) {
            throw 'Installed payload is missing a release directory.'
        }
    }
    foreach ($file in $source.EnumerateFiles('*', [IO.SearchOption]::AllDirectories)) {
        $relative = $file.FullName.Substring($source.FullName.Length + 1)
        $installed = [IO.Path]::Combine($destination, $relative)
        if ((Get-PayloadFileSha256 $file.FullName) -ne (Get-PayloadFileSha256 $installed)) {
            throw 'Installed payload does not match the verified release.'
        }
    }
}

function Restore-PayloadPublication($publication) {
    $publication.KeepBackup = $true
    $errors = @()
    for ($i = $publication.Changes.Count - 1; $i -ge 0; $i--) {
        $change = $publication.Changes[$i]
        try {
            if (Test-Path -LiteralPath $change.Path -ErrorAction Stop) {
                Remove-Item -LiteralPath $change.Path -Recurse -Force -ErrorAction Stop
            }
            if ($change.Saved) {
                if ($change.Directory) { [IO.Directory]::Move($change.Saved, $change.Path) }
                else { [IO.File]::Move($change.Saved, $change.Path) }
            }
        } catch { $errors += $_.Exception.Message }
    }
    if ($errors) { throw "Payload rollback incomplete. Backup retained at $($publication.Backup). $($errors -join ' ')" }
    $publication.KeepBackup = $false
}

function Close-PayloadPublication($publication) {
    if ($publication -and !$publication.KeepBackup) {
        Remove-Item -LiteralPath $publication.Backup -Recurse -Force -ErrorAction SilentlyContinue
    }
}
