# Run only in a fresh GitHub-hosted Windows VM. Never install on a developer machine.
param(
    [Parameter(Mandatory)][ValidateSet('stable','dev','legacy')][string]$From,
    [switch]$Upgrade,
    [switch]$Inspect
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:DIIISPL_TEST_HOST -cne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -cne 'rstrlnkv/DIIISPL' -or
    $env:GITHUB_REF -cne 'refs/heads/ai/diiispl-msi-verification' -or
    $env:RUNNER_OS -cne 'Windows' -or !$env:RUNNER_TEMP) {
    throw 'Only run this test in the dedicated disposable Windows job.'
}

$root = Join-Path $env:RUNNER_TEMP 'DIIISPL-test'
$install = Join-Path $root 'custom folder'
$exe = Join-Path $install 'DIIISPL.exe'
$data = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'DIIISPL'
$fixtureFile = Join-Path $data 'profiles\Fixture.layout'
$settings = Join-Path $data 'settings.ini'
$family = '{0E2BE8B0-FF5F-4590-9D0A-F7D9E6C6BDC1}'
$pin = '103850469089DEECC19D0DD6CE1D4DD3307601FA'
$devSource = $From -ne 'stable'
$feed = if ($devSource) { 'dev' } else { 'stable' }
$first = @{dev='0.3.1-dev.1'; legacy='0.3.0-dev.1'; stable='0.3.0'}[$From]
$firstHash = @{
    dev='6e8e35d5273995773e9ae7e3d0557d340ebd8cd2e5e541c8c11acc4b3bcf20b8'
    legacy='3f147def6cf34b9bcb88ecbb7caa5dc5d426b18daf062f3cf1f4a9376ca76bc2'
    stable='7ea28ece9af8131e3daa4d3a8e45a679459d509ac5380910b448c420ac90778e'
}[$From]
$firstMsi = $first.Split('-')[0]
$baseMsi = Join-Path $root "DIIISPL-$firstMsi-$feed-x64.msi"
$target = '0.4.0-dev.1'
$targetMsi = '0.4.0'
$targetName = "DIIISPL-$targetMsi-dev-x64.msi"
$targetHash = '24c979718c457d7414e071ccab4548657f7e78301eff15e8d87724dde401372a'
$build = '110'
$id = '004A110b'
$path = Join-Path $env:RUNNER_TEMP $targetName
$wi = New-Object -ComObject WindowsInstaller.Installer
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'

function Read-InstallerProperty($object, $name, [object[]]$values) {
    $object.GetType().InvokeMember($name, [Reflection.BindingFlags]::GetProperty, $null, $object, $values)
}

function Get-InstalledVersions {
    $items = Read-InstallerProperty $wi RelatedProducts @($family)
    foreach ($code in $items) {
        Read-InstallerProperty $wi ProductInfo @([string]$code,'VersionString')
    }
}

function Assert-Payload([string]$path, [string]$hash) {
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash -or
        (Get-AuthenticodeSignature -LiteralPath $path).SignerCertificate.Thumbprint -ne $pin) {
        throw 'Unexpected package hash or signer.'
    }
}

function Invoke-Package([string]$file, [string]$extra, [string]$operation) {
    $log = Join-Path $root "$operation.log"
    $options = '/i "{0}" /qn /norestart /l*v "{1}" {2}' -f $file,$log,$extra
    $proc = Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($operation -eq 'downgrade') {
        if ($proc.ExitCode -notin 1603,1638 -or
            !(Select-String -LiteralPath $log -Pattern 'WIX_DOWNGRADE_DETECTED|newer version' -Quiet)) {
            throw "Unexpected downgrade result $($proc.ExitCode)"
        }
    } elseif ($proc.ExitCode -ne 0) {
        throw "Initial install failed with $($proc.ExitCode)"
    }
}

function Assert-Profile($assembly) {
    $store = $assembly.GetType('DIIISPL.Store', $true)
    $saved = $store.GetMethod('LoadByName', $flags).Invoke($null, @('Fixture'))
    if ($null -eq $saved -or $saved.Order -ne 7 -or $saved.Auto -or
        $saved.Displays.Count -ne 1 -or $saved.Displays[0].Identity -cne 'SYNTHETIC' -or
        $saved.Displays[0].Width -ne 1920 -or $saved.Displays[0].Hdr -ne 1) {
        throw 'Could not load the synthetic profile.'
    }
    $prefs = $assembly.GetType('DIIISPL.Settings', $true)
    if ($prefs.GetProperty('Language', $flags).GetValue($null) -ne 'en' -or
        $prefs.GetProperty('AutoSwitch', $flags).GetValue($null)) {
        throw 'Preferences changed.'
    }
}

# Use a separate process for each installed binary so the installer can replace it.
if ($Upgrade -or $Inspect) {
    $app = [Reflection.Assembly]::LoadFrom($exe)
    $updater = $app.GetType('DIIISPL.Updater', $true)
    $prefs = $app.GetType('DIIISPL.Settings', $true)
    $channel = $prefs.GetProperty('Channel', $flags)
    Assert-Profile $app
    if ($Inspect) {
        $info = $app.GetType('DIIISPL.BuildInfo', $true)
        if ($info.GetField('Number',$flags).GetRawConstantValue() -cne $build -or
            $updater.GetProperty('DisplayText',$flags).GetValue($null) -cne $target -or
            $channel.GetValue($null) -cne 'dev') {
            throw 'Unexpected installed build, version or subscription.'
        }
        if ($info.GetField('Channel',$flags).GetRawConstantValue() -cne 'dev' -or
            $info.GetField('Identifier',$flags).GetRawConstantValue() -cne $id -or
            $updater.GetMethod('InstalledMsi',$flags).Invoke($null,$null).ToString() -cne $targetMsi) {
            throw 'The installed MSI and the application metadata disagree.'
        }
        foreach ($choice in 'stable','dev') {
            $channel.SetValue($null, $choice)
            $checkArgs = [object[]]@([string]$choice,$null)
            $reply = $updater.GetMethod('Check',$flags).Invoke($null,$checkArgs)
            if ($reply -or $checkArgs[1]) { throw "Unexpected offer or check failure on $choice" }
        }
        Write-Host "Verified installed $target build $build ($id), both feeds and retained profile"
        exit 0
    }
    if ($channel.GetValue($null) -cne $feed) { throw 'Incorrect initial subscription' }
    $channel.SetValue($null, 'stable')
    $check = $updater.GetMethod('Check',$flags)
    $arguments = [object[]]@('stable',$null)
    $stable = $check.Invoke($null, $arguments)
    if ($null -ne $stable -or $arguments[1]) { throw "Stable check failed or offered DEV $($arguments[1])" }
    $channel.SetValue($null, 'dev')
    # The unsigned release record is a fixture. The installed client receives the exact signed MSI.
    $arguments = [object[]]@('dev',$null)
    $known = $check.Invoke($null, $arguments)
    if ($arguments[1] -or ($From -eq 'dev' -and $known) -or
        ($From -ne 'dev' -and $known.Tag -cne 'v0.3.1-dev.1')) {
        throw 'Public DEV baseline changed.'
    }
    Add-Type -AssemblyName System.Web.Extensions
    $parser = New-Object System.Web.Script.Serialization.JavaScriptSerializer
    $record = $parser.Serialize(@{
        tag_name="v$target"; draft=$false; prerelease=$true
        assets=@(@{name=$targetName; browser_download_url="https://github.com/rstrlnkv/DIIISPL/releases/download/v$target/$targetName"})
    })
    $item = $parser.Deserialize($record, [System.Collections.Generic.Dictionary[string,object]])
    $read = $updater.GetMethod('Read',$flags)
    $versioning = $app.GetType('DIIISPL.VersionText', $true)
    if ($read.GetParameters().Length -eq 1) {
        $offer = $read.Invoke($null,@($item))
        $newer = $versioning.GetMethod('IsNewer',$flags).Invoke($null,@([string]$offer.Tag,[string]$first))
    } else {
        $offer = $read.Invoke($null,@($item,'dev'))
        $current = $updater.GetProperty('Current',$flags).GetValue($null)
        $newer = $versioning.GetMethod('IsNewer',$flags).Invoke($null,@($offer.Version,$current))
    }
    if (!$newer -or !$offer.Early -or $offer.Tag -cne "v$target" -or $offer.FileName -cne $targetName) {
        throw 'The installed reader rejected the proposed release metadata.'
    }
    Write-Host "Installed updater selected $($offer.Tag) from test metadata on DEV"
    Assert-Payload $path $targetHash
    $invalid = Join-Path $root 'invalid.msi'
    [IO.File]::WriteAllText($invalid,'Invalid installer fixture')
    if (!$updater.GetMethod('SignatureProblem',$flags).Invoke($null,@([string]$invalid))) {
        throw 'The installed client accepted an unsigned file.'
    }
    $installArgs = [object[]]@([string]$path,$null)
    if (!$updater.GetMethod('Install',$flags).Invoke($null,$installArgs)) {
        throw "Installer launch failed $($installArgs[1])"
    }
    Write-Host "Installed updater accepted signed MSI $targetHash"
    exit 0
}

if ((Test-Path -LiteralPath $data) -or (Test-Path -LiteralPath $root) -or
    @(Get-InstalledVersions).Count -ne 0 -or (Get-Process DIIISPL -ErrorAction SilentlyContinue)) {
    throw 'This is not a clean VM.'
}
Write-Host "Testing $From on $((Get-CimInstance Win32_OperatingSystem).Caption) $env:RUNNER_ARCH"
[void][IO.Directory]::CreateDirectory($root)
$source = "https://github.com/rstrlnkv/DIIISPL/releases/download/v$first/" + [IO.Path]::GetFileName($baseMsi)
Invoke-WebRequest -UseBasicParsing -Uri $source -OutFile $baseMsi
Assert-Payload $baseMsi $firstHash
Invoke-Package $baseMsi ('INSTALLFOLDER="{0}" INSTALLSHORTCUT=0 SHORTCUTCHOSEN=1' -f $install) 'baseline'
if ((@(Get-InstalledVersions) -join ',') -ne $firstMsi -or (Get-Item $exe).VersionInfo.ProductVersion -ne $first) {
    throw 'Baseline installation mismatch.'
}
[void][IO.Directory]::CreateDirectory((Split-Path $fixtureFile))
@'
[profile]
name = Fixture
order = 7
auto = 0

[display]
id = SYNTHETIC
name = Test display
enabled = 1
width = 1920
height = 1080
hz = 60
primary = 1
hdr = 1
'@ | Set-Content -LiteralPath $fixtureFile -Encoding utf8
@("channel=$feed",'language=en','autoswitch=0','trayhint=1') | Set-Content -LiteralPath $settings -Encoding utf8
$before = (Get-FileHash -LiteralPath $fixtureFile).Hash
& "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -From $From -Upgrade
if ($LASTEXITCODE) { throw 'Installed updater failed' }
$limit = [datetime]::UtcNow.AddSeconds(90)
do {
    Start-Sleep -Seconds 2
    $versions = @(Get-InstalledVersions)
    $tray = Get-Process -Name DIIISPL -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
    if ($versions.Count -eq 1 -and $versions[0] -eq $targetMsi -and $tray) { break }
} while ([datetime]::UtcNow -lt $limit)
if ($versions.Count -ne 1 -or $versions[0] -ne $targetMsi -or !$tray -or
    (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -cne $target -or
    !(Test-Path -LiteralPath "$install\DIIISPL.ExplorerTAP.dll")) {
    throw "Upgrade or tray restart failed. Installed versions $versions"
}
Write-Host 'Verified single product, custom folder, DEV library and tray relaunch'
Invoke-Package $baseMsi '' 'downgrade'
if ((@(Get-InstalledVersions) -join ',') -ne $targetMsi -or
    (Get-FileHash -LiteralPath $fixtureFile).Hash -ne $before) {
    throw 'Installed version or profile was lost.'
}
& "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -From $From -Inspect
if ($LASTEXITCODE) { throw 'Post-upgrade inspection failed' }
Write-Host "PASS $first -> $target with downgrade rejected and settings preserved"
