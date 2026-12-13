# Disposable Windows runner only. Never run against an existing installation.
$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'rstrlnkv/DIIISPL' -or $env:GITHUB_REF -ne 'refs/heads/ai/diiispl-power-recovery' -or
    (Test-Path HKLM:\Software\DIIISPL) -or (Get-Process DIIISPL -ErrorAction SilentlyContinue)) { throw 'Wrong environment' }
$root = (New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString()))).FullName
$install = Join-Path $root 'custom'
$exe = Join-Path $install 'DIIISPL.exe'
function Package($version,$hash) {
    $file = Join-Path $root "$version.msi"
    curl.exe --retry 3 -fsSL "https://github.com/rstrlnkv/DIIISPL/releases/download/v$version-dev.1/DIIISPL-$version-dev-x64.msi" -o $file
    if ($LASTEXITCODE -or (Get-FileHash $file).Hash -ne $hash) { throw 'Bad input' }
    return $file
}
$old = Package '0.4.0' '24c979718c457d7414e071ccab4548657f7e78301eff15e8d87724dde401372a'
$new = Package '0.4.1' '4ff62f6412bfe7bd95e2510ce15e3d8623a643ff0199915e8d128eb7a953f45a'
$candidate = [Reflection.Assembly]::LoadFile((Resolve-Path .\DIIISPL.exe).Path)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$type = $candidate.GetType('DIIISPL.UpdateRecovery',$true)
$release = [Activator]::CreateInstance($candidate.GetType('DIIISPL.Updater+Release',$true),$true)
$release.Tag = 'v0.4.1-dev.1'
$release.Early = $true
function Stage {
    $dir = $type.GetMethod('Arm',$flags).Invoke($null,@([string]$new,$release))
    if (!$dir -or !(Test-Path "$dir\pending")) { throw 'Missing cache' }
    return $dir
}
function Resume-Test($dir,$expected) {
    Write-Host "Checking $dir"
    $task = Start-Process "$dir\Restore.exe" '/resume-update' -PassThru
    if (!$task.WaitForExit(45000)) {
        Get-Process Restore,msiexec -ErrorAction SilentlyContinue | Select-Object Name,MainWindowTitle,Responding | Format-Table | Out-Host
        Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='MsiInstaller'} -MaxEvents 8 | ForEach-Object { Write-Host $_.Id $_.Message.Substring(0,[Math]::Min(165,$_.Message.Length)) }
        throw 'Timed out awaiting recovery'
    }
    $result = $task.ExitCode
    Write-Host "Resume returned $result expected $expected"
    if ($result -ne $expected) { throw 'Wrong recovery decision' }
    if (!$expected -and (Test-Path "$dir\pending")) { throw 'Stale intent' }
    $type.GetMethod('Clear',$flags).Invoke($null,@($dir))
}
if ($type.GetMethod('Registered',$flags).Invoke($null,@())) { throw 'Existing product' }
$opts = '/i "{0}" /qn /norestart INSTALLFOLDER="{1}" INSTALLSHORTCUT=0 SHORTCUTCHOSEN=1' -f $old,$install
if ((Start-Process msiexec.exe $opts -Wait -PassThru).ExitCode) { throw 'Fixture install failed' }
$before = (Get-FileHash $exe).Hash
Resume-Test (Stage) 0
if ((Get-FileHash $exe).Hash -ne $before) { throw 'Replaced intact version' }
Write-Host 'PASS canceled update'
$orphan = Stage
$removed = Stage
$zero = Stage
$retry = Stage
$other = Stage
$repair = Stage
$dir = Stage
[IO.File]::WriteAllBytes("$dir\Update.msi",[byte[]]@(1,2,3))
[IO.File]::WriteAllBytes($exe,[byte[]]::new((Get-Item $exe).Length))
Resume-Test $dir 2
if ($type.GetMethod('Registered',$flags).Invoke($null,@()).ToString() -ne '0.4.0') { throw 'Unexpected installation' }
Write-Host 'PASS rejected tampered cache'
Resume-Test $retry 0
Resume-Test $other 0
if ($type.GetMethod('Registered',$flags).Invoke($null,@()).ToString() -ne '0.4.1') { throw 'Upgrade failed' }
[IO.File]::WriteAllBytes((Join-Path $install 'DIIISPL.ExplorerTAP.dll'),[byte[]]@(1,2,3))
Write-Host 'Checking registered product repair'
Resume-Test $repair 0
$expected = (Select-String -Path .\tests\power-cut\lab.ps1 -SimpleMatch 'DIIISPL.exe=73152').Line.Split("'")[1]
if (($expected -split '\|').Count -ne 5) { throw 'Invalid inventory' }
foreach ($pair in ($expected -split '\|')) {
    $name,$digest = $pair.Split('=')
    if ((Get-FileHash (Join-Path $install $name)).Hash -ne $digest) { throw "Bad file $name" }
}
Write-Host 'PASS restored signed product and all five files, repeated invocation harmless'

$copy = Join-Path $root 'target.bin'
Copy-Item $exe $copy
function Remove-Fixture {
    $id = '{64EF6E66-DED9-4030-A644-ED376C289FFB}'
    if ((Start-Process msiexec.exe "/x $id /qn /norestart" -Wait -PassThru).ExitCode) { throw 'Fixture uninstall failed' }
    if ((Test-Path $exe) -or $type.GetMethod('Registered',$flags).Invoke($null,@())) { throw 'Fixture still installed' }
}
Remove-Fixture
Resume-Test $removed 0
if (Test-Path $exe) { throw 'Reinstalled after uninstall' }
Write-Host 'PASS respected uninstall'
foreach ($source in @($orphan,$zero)) {
    [IO.Directory]::CreateDirectory($install) | Out-Null
    if ($source -eq $zero) {
        [IO.File]::WriteAllBytes($exe,[byte[]]::new((Get-Item $copy).Length))
    } else { Copy-Item $copy $exe }
    Resume-Test $source 0
    if (!$type.GetMethod('Registered',$flags).Invoke($null,@()) -or (Get-ItemProperty HKLM:\Software\DIIISPL).StartMenuShortcut) { throw 'Lost registration or shortcut choice' }
    foreach ($pair in ($expected -split '\|')) {
        $name,$digest = $pair.Split('=')
        if ((Get-FileHash (Join-Path $install $name)).Hash -ne $digest) { throw "Bad file $name" }
    }
    Write-Host 'PASS restored missing registration, shortcut choice and all five files'
    Remove-Fixture
}
