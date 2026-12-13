# Disposable guest only. Validate runs a normal update on a fresh hosted CI Windows machine.
param(
    [Parameter(Mandatory)][ValidateSet('Validate','First','After')][string]$Phase,
    [switch]$Reader
)
$ErrorActionPreference = 'Stop'
$dry = $Phase -eq 'Validate'
if ($dry) {
    if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
        $env:GITHUB_REPOSITORY -cne 'rstrlnkv/DIIISPL' -or $env:GITHUB_REF -cne 'refs/heads/ai/diiispl-power-recovery' -or
        $env:RUNNER_OS -cne 'Windows' -or !$env:RUNNER_TEMP) { throw 'Expected a hosted CI VM' }
} elseif ($env:COMPUTERNAME -ne 'DIIISPL-LAB' -or $PSScriptRoot -ine 'C:\PowerLab' -or
    ((Get-CimInstance Win32_ComputerSystemProduct).UUID -notin @('e341a228-e716-49cc-a9a1-2824b2961d16','28a241e3-16e7-cc49-a9a1-2824b2961d16') -and
     !(Get-CimInstance Win32_DiskDrive | Where-Object { $_.SerialNumber.Trim() -eq 'PowerLab01' }))) {
    throw 'Expected the disposable offline test VM'
}
$root = $PSScriptRoot
$install = Join-Path $root 'custom folder'
$exe = Join-Path $install 'DIIISPL.exe'
$data = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'DIIISPL'
$profiles = Join-Path $data 'profiles'
$settings = Join-Path $data 'settings.ini'
$old = Join-Path $root 'old.msi'
$new = Join-Path $root 'new.msi'
$base = Join-Path $root 'before.json'
$oldId = '{0A5CC8C1-90AB-42BE-BF4F-989B2D094ABD}'
$newId = '{64EF6E66-DED9-4030-A644-ED376C289FFB}'
$oldDigest = '1f2030bdba267d82a6049173afecb80d98631f29c43ad47636f63c90c405d691'
$newDigest = '73152b0c47ff8651a9d56067d3c3911a02559e7bb6de6113b2e1c8aefbd1feb7'
$pin = '103850469089DEECC19D0DD6CE1D4DD3307601FA'
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$port = $null
function Report([string]$message) {
    Write-Host "LAB $message"
    if ($port) { $port.WriteLine("LAB $message") }
}
function Digest([string]$path) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { return 'missing' }
    try { return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
    catch { return 'unreadable' }
}
function Check-Msi([string]$path, [string]$sha) {
    $sign = Get-AuthenticodeSignature -LiteralPath $path
    if ((Digest $path) -ne $sha -or $sign.SignerCertificate.Thumbprint -ne $pin -or
        $sign.Status -eq 'HashMismatch') { throw 'Unexpected MSI bytes or signer' }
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

if ($Reader) {
    if ((Digest $exe) -notin @($oldDigest,$newDigest)) { throw 'Unexpected program' }
    $app = [Reflection.Assembly]::LoadFrom($exe)
    Assert-Profile $app
    $other = $app.GetType('DIIISPL.Store', $true).GetMethod('LoadByName',$flags).Invoke($null,@('Second'))
    $channel = $app.GetType('DIIISPL.Settings', $true).GetProperty('Channel',$flags).GetValue($null)
    if ($other.Order -ne 12 -or $other.Displays.Count -ne 1 -or $other.Displays[0].Width -ne 2560 -or
        $other.Displays[0].Identity -cne 'SYNTHETIC_2' -or $channel -cne 'dev') { throw 'Reader mismatch' }
    if ($Phase -ne 'After' -and (Digest $exe) -eq $oldDigest) {
        $u = $app.GetType('DIIISPL.Updater',$true)
        $v = $u.GetMethod('InstalledMsi',$flags).Invoke($null,$null)
        $fetch = [Func[int,string]]{ param($page) [IO.File]::ReadAllText((Join-Path $root 'feed.json')) }
        $arguments = [object[]]@('dev','0.4.0-dev.1',$v,$fetch,$null)
        $release = $u.GetMethod('SelectRelease',$flags).Invoke($null,$arguments)
        if ($v.ToString() -ne '0.4.0' -or $release.Tag -cne 'v0.4.1-dev.1' -or $arguments[4] -or
            $u.GetMethod('SignatureProblem',$flags).Invoke($null,@([string]$new)) -or
            !$u.GetMethod('MatchesPackage',$flags).Invoke($null,@([string]$new,$release))) { throw 'Updater rejected MSI' }
    }
    exit 0
}

function Test-Readback {
    $p = Start-Process -FilePath $exe -ArgumentList '/list' -RedirectStandardOutput (Join-Path $root 'list.txt') -PassThru -WindowStyle Hidden -Wait
    $listing = [IO.File]::ReadAllText((Join-Path $root 'list.txt'))
    Report "CLI exit=$($p.ExitCode) Fixture=$($listing.Contains('Fixture')) Second=$($listing.Contains('Second'))"
    & "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -Phase $Phase -Reader
    if ($LASTEXITCODE) { throw 'DIIISPL reader rejected fixtures or package' }
    Report 'READER profiles=2 dev en autoswitch=off'
    return ($p.ExitCode -eq 0 -and $listing.Contains('Fixture') -and $listing.Contains('Second'))
}
function Files([string]$dir) {
    if (!(Test-Path -LiteralPath $dir -PathType Container)) { return 'missing' }
    $items = @(Get-ChildItem -LiteralPath $dir -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        $_.FullName.Substring($dir.Length+1) + '=' + (Digest $_.FullName)
    })
    return ($items -join '|')
}
function Get-State([string]$stage) {
    # Query the files and uninstall registry directly. Never trigger MSI repair while observing.
    $files = Files $install
    $prof = Files $profiles
    $ini = Digest $settings
    $appHash = Digest $exe
    $version = if ($appHash -in @($oldDigest,$newDigest)) { (Get-Item $exe).VersionInfo.ProductVersion } else { 'unknown' }
    $uninstall = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
    $registrations = @(foreach ($id in @($oldId,$newId)) {
        $item = Get-ItemProperty -LiteralPath "$uninstall\$id" -ErrorAction SilentlyContinue
        if ($item) { "$id/$($item.DisplayVersion)" }
    })
    $products = $registrations -join '|'
    $folder = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\DIIISPL' -ErrorAction SilentlyContinue).InstallFolder
    $inProgress = Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\InProgress'
    Report "$stage EXE=$version product=[$products] folder=$($folder -and $folder.TrimEnd('\') -ieq $install) MSIInProgress=$inProgress"
    Report "$stage files=$files"
    Report "$stage profiles=$prof settings=$ini"
    return [PSCustomObject]@{ files=$files; profiles=$prof; settings=$ini; product=$products; folder=$folder; program=$appHash; version=$version; pending=$inProgress }
}
function Watch-Update {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
public static class PowerProbe {
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate int Handler(IntPtr context, uint type, [MarshalAs(UnmanagedType.LPWStr)] string message);
    [DllImport("msi.dll")] static extern int MsiSetInternalUI(int level, IntPtr window);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern IntPtr MsiSetExternalUIW(Handler handler, uint filter, IntPtr context);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiEnableLogW(uint flags, string path, uint attributes);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiInstallProductW(string path, string options);
    static string exe, last, expected;
    static System.IO.Ports.SerialPort port;
    public static bool removed, replaced, signalled;
    public static string problem;
    private static int OnMessage(IntPtr unused, uint type, string text) {
        try {
            uint kind = type >> 24;
            if ((kind == 8 || kind == 9 || kind == 10) && !File.Exists(exe)) removed = true;
            if (!removed || signalled || !File.Exists(exe)) return 0;
            if (FileVersionInfo.GetVersionInfo(exe).ProductVersion != "0.4.1-dev.1") return 0;
            replaced = true;
            if (File.Exists(last)) return 0;
            using (var stream = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var hash = System.Security.Cryptography.SHA256.Create()) {
                string sha = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (sha != expected || File.Exists(last)) return 0;
                signalled = true;
                string msg = "LAB CUT removed=1 new=0.4.1-dev.1 lastAbsent=1 sha=" + sha;
                if (port == null) {
                    Console.WriteLine(msg.Replace("CUT", "OBSERVED"));
                } else {
                    // Hold this synchronous MSI callback until the host removes power.
                    // Do not change files, cancel the install or request rollback.
                    port.WriteLine(msg);
                    System.Threading.Thread.Sleep(90000);
                }
            }
        } catch (IOException) {
            // Installer may still have the file open. Check the next progress notification.
        } catch (Exception ex) { problem = ex.GetType().Name; }
        return 0;
    }
    public static uint Install(string msi, string program, string final, string log, string digest, System.IO.Ports.SerialPort serial) {
        exe = program; last = final; expected = digest; port = serial;
        Handler callback = OnMessage;
        int previous = MsiSetInternalUI(2, IntPtr.Zero);
        if (MsiEnableLogW(0x1fff, log, 2) != 0) throw new Exception("Cannot log installer");
        MsiSetExternalUIW(callback, 0x7ff, IntPtr.Zero);
        try { return MsiInstallProductW(msi, "REBOOT=ReallySuppress DIIISPLRELAUNCH=1"); }
        finally {
            MsiSetExternalUIW(null, 0, IntPtr.Zero);
            MsiEnableLogW(0, null, 0);
            MsiSetInternalUI(previous, IntPtr.Zero);
            GC.KeepAlive(callback);
        }
    }
}
'@
    $result = [PowerProbe]::Install($new,$exe,(Join-Path $install 'README.md'),(Join-Path $root 'upgrade.log'),$newDigest,$port)
    Report "EXIT rc=$result removed=$([PowerProbe]::removed) copied=$([PowerProbe]::replaced) signal=$([PowerProbe]::signalled) issue=$([PowerProbe]::problem)"
    if (!$dry -or $result -ne 0 -or ![PowerProbe]::signalled) { throw 'No valid interruption point' }
}

function BootInfo {
    $os = Get-CimInstance Win32_OperatingSystem
    $vol = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='C:'"
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $boot = $os.LastBootUpTime
    Report "BOOT $($os.Caption) $($os.BuildNumber) boot=$($boot.Ticks) volume=$($vol.VolumeSerialNumber)"
    return [PSCustomObject]@{ boot=$boot.Ticks; volume=$vol.VolumeSerialNumber; user=$sid }
}

function Data-Match($state, $reference) {
    return ($state.profiles -ceq $reference.profiles -and $state.settings -ceq $reference.settings)
}

function Check-Result($reference,$state) {
    $oldOk = $state.files -ceq $reference.files -and $state.product -ieq "$oldId/0.4.0" -and $state.version -ceq '0.4.0-dev.1'
    $expected = 'DIIISPL.exe=73152b0c47ff8651a9d56067d3c3911a02559e7bb6de6113b2e1c8aefbd1feb7|DIIISPL.ExplorerTAP.dll=bbd41b8d3b7bf499228fd2deeba517e1fefac16ea678768169a52f0ded3fc590|LICENSE.txt=230184f60bae2feaf244f10a8bac053c8ff33a183bcc365b4d8b876d2b7f4809|MANUAL.md=fc108d8a2ff9d6e172304e2b3c553e6c68377394fb73d8613fddedf47de0f205|README.md=83a75c5008ef2bde4a73ff853a5750169a417ef5d39e8abe540832f6a49e4dfb'
    $newOk = $state.files -ceq $expected -and $state.product -ieq "$newId/0.4.1" -and $state.version -ceq '0.4.1-dev.1'
    $folderOk = $state.folder -ieq $reference.folder
    $cli = $false
    $tray = $false
    if ($state.program -in @($oldDigest,$newDigest)) {
        try {
            $cli = Test-Readback
            $live = @(Get-Process DIIISPL -ErrorAction SilentlyContinue | Where-Object Path -eq $exe)
            if (!$live.Count) { Start-Process -FilePath $exe -ArgumentList '/tray' -WindowStyle Hidden }
            Start-Sleep -Seconds 10
            $live = @(Get-Process DIIISPL -ErrorAction SilentlyContinue | Where-Object Path -eq $exe)
            $tray = $live.Count -eq 1 -and $live[0].Responding -and !(Test-Path -LiteralPath (Join-Path $data 'error.log'))
        } catch { Report "READER_ERROR $($_.Exception.Message)" }
    }
    $again = Get-State 'AFTER_LAUNCH'
    $same = $again.files -ceq $state.files -and $again.product -ceq $state.product
    $userData = (Data-Match $state $reference) -and (Data-Match $again $reference)
    Report "RESULT old=$oldOk new=$newOk folder=$folderOk pending=$($state.pending) same=$same profiles=$($state.profiles -ceq $reference.profiles) settings=$($state.settings -ceq $reference.settings) dataAfterLaunch=$userData cli=$cli tray=$tray"
    return (($newOk -or ($oldOk -and !$dry)) -and !$state.pending -and $folderOk -and $userData -and $same -and $cli -and $tray)
}

try {
    if (!$dry) {
        $port = [IO.Ports.SerialPort]::new('COM1',115200)
        $port.WriteTimeout = 5000
        $port.Open()
    }
    Report "START $Phase"
    if ($Phase -eq 'After') {
        # Capture before initiating a read through the installed app or MSI.
        $immediate = Get-State 'INITIAL'
        $saved = Get-Content -LiteralPath $base -Raw | ConvertFrom-Json
        $now = BootInfo
        $identity = $now.volume -eq $saved.id.volume -and $now.user -eq $saved.id.user -and $now.boot -gt $saved.id.boot
        $initialData = Data-Match $immediate $saved.state
        Report "IDENTITY verified=$identity initialData=$initialData"
        Start-Sleep -Seconds 90
        $since = [datetime]::new([long]$now.boot).AddMinutes(-1)
        $events = @(Get-WinEvent -FilterHashtable @{ LogName='System'; Id=41,6008; StartTime=$since } -ErrorAction SilentlyContinue |
            Where-Object { ($_.ProviderName -eq 'Microsoft-Windows-Kernel-Power' -and $_.Id -eq 41) -or ($_.ProviderName -eq 'EventLog' -and $_.Id -eq 6008) })
        Report "SHUTDOWN events=$($events.Id -join ',')"
        $cache = Join-Path $env:LOCALAPPDATA 'DIIISPL\Recovery'
        $pending = @(Get-ChildItem "$cache\*\pending" -ErrorAction SilentlyContinue)
        $active = @(Get-Process Restore -ErrorAction SilentlyContinue)
        $codes = @(Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='MsiInstaller'; StartTime=$since } -ErrorAction SilentlyContinue)
        Report "RECOVERY pending=$($pending.Count) active=$($active.Count) installerEvents=$($codes.Id -join ',')"
        $state = Get-State 'SETTLED'
        $ok = Check-Result $saved.state $state
        if ($pending.Count -or $active.Count -or !$ok -or !$events.Count -or !$identity -or !$initialData) { throw 'Cold boot integrity criteria not met' }
        Report 'PASS cold boot'
        exit 0
    }
    if ((Test-Path -LiteralPath $data) -or (Test-Path -LiteralPath $install) -or
        (Test-Path 'HKLM:\SOFTWARE\DIIISPL') -or (Get-Process DIIISPL -ErrorAction SilentlyContinue)) {
        throw 'Not an empty test guest'
    }
    Check-Msi $old '24c979718c457d7414e071ccab4548657f7e78301eff15e8d87724dde401372a'
    Check-Msi $new '4ff62f6412bfe7bd95e2510ce15e3d8623a643ff0199915e8d128eb7a953f45a'
    Report 'INPUT MSI hashes and signer match'
    $id = BootInfo
    $argsOld = '/i "{0}" /qn /norestart INSTALLFOLDER="{1}" INSTALLSHORTCUT=0 SHORTCUTCHOSEN=1' -f $old,$install
    $proc = Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList $argsOld -WindowStyle Hidden -Wait -PassThru
    if ($proc.ExitCode -ne 0) { throw "Baseline failed $($proc.ExitCode)" }
    # Offline snapshot of the public DEV offer, without a network adapter in the guest.
    [IO.File]::WriteAllText((Join-Path $root 'feed.json'),'[{"tag_name":"v0.4.1-dev.1","draft":false,"prerelease":true,"assets":[{"name":"DIIISPL-0.4.1-dev-x64.msi","browser_download_url":"https://github.com/rstrlnkv/DIIISPL/releases/download/v0.4.1-dev.1/DIIISPL-0.4.1-dev-x64.msi"}]}]')
    $fixture = @(
        '[profile]','name = Fixture','order = 7','auto = 0','','[display]','id = SYNTHETIC',
        'name = Test display','enabled = 1','width = 1920','height = 1080','hz = 60','primary = 1','hdr = 1'
    )
    $fixture | Set-Content -LiteralPath (Join-Path $root 'Fixture.layout') -Encoding UTF8
    $fixture | ForEach-Object {
        $_.Replace('Fixture','Second').Replace('order = 7','order = 12').Replace('SYNTHETIC','SYNTHETIC_2').Replace('1920','2560')
    } | Set-Content -LiteralPath (Join-Path $root 'Second.layout') -Encoding UTF8
    # A user-initiated update has just checked the feed. Keep the next daily poll out of the byte comparison.
    $lastCheck = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ',[Globalization.CultureInfo]::InvariantCulture)
    @('channel=dev','language=en','autoswitch=0','trayhint=1',"lastcheck=$lastCheck") | Set-Content -LiteralPath (Join-Path $root 'settings.ini') -Encoding UTF8
    [void][IO.Directory]::CreateDirectory($profiles)
    foreach ($name in 'Fixture.layout','Second.layout') { Copy-Item -LiteralPath (Join-Path $root $name) -Destination $profiles }
    Copy-Item -LiteralPath (Join-Path $root 'settings.ini') -Destination $settings
    $snapshot = Get-State 'BEFORE'
    if ($snapshot.program -cne $oldDigest -or $snapshot.product -ine "$oldId/0.4.0" -or $snapshot.version -cne '0.4.0-dev.1' -or
        $snapshot.folder.TrimEnd('\') -ine $install -or $snapshot.pending -or
        $snapshot.settings -ne (Digest (Join-Path $root 'settings.ini')) -or
        (Digest (Join-Path $profiles 'Fixture.layout')) -ne (Digest (Join-Path $root 'Fixture.layout')) -or
        (Digest (Join-Path $profiles 'Second.layout')) -ne (Digest (Join-Path $root 'Second.layout'))) { throw 'Invalid source state' }
    if (!(Test-Readback)) { throw 'CLI baseline failure' }
    Report 'PRECHECK DEV updater accepted 0.4.1-dev.1'
    if (!$dry) {
        @{id=$id;state=$snapshot} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $base -Encoding UTF8
        $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\RunOnce'
        if (!(Test-Path $key)) { [void](New-Item $key) }
        $after = 'cmd.exe /d /c C:\PowerLab\observe.cmd'
        New-ItemProperty -LiteralPath $key -Name 'PowerLab' -Value $after -PropertyType String | Out-Null
        $once = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\RunOnce')
        $once.Flush()
        $once.Close()
        Write-VolumeCache -DriveLetter C
        # The signed pair is immutable. Arm the candidate exactly as Updater.Install
        # does, then allow the original MSI callback to control the fault point.
        $candidate = [Reflection.Assembly]::LoadFile((Join-Path $root 'candidate.exe'))
        $releaseType = $candidate.GetType('DIIISPL.Updater+Release',$true)
        $release = [Activator]::CreateInstance($releaseType,$true)
        $release.Tag = 'v0.4.1-dev.1'
        $release.Early = $true
        $dir = $candidate.GetType('DIIISPL.UpdateRecovery',$true).GetMethod('Arm',$flags).Invoke($null,@([string]$new,$release))
        if (!$dir -or (Digest (Join-Path $dir 'Update.msi')) -ne (Digest $new) -or
            (Digest (Join-Path $dir 'Restore.exe')) -ne (Digest (Join-Path $root 'candidate.exe'))) { throw 'Staging failed' }
        Report "RECOVERY staged helper=$(Digest (Join-Path $dir 'Restore.exe'))"
    }
    Report 'ARMED'
    Watch-Update
    if ($dry) {
        $completed = Get-State 'NORMAL'
        if (!(Check-Result $snapshot $completed)) { throw 'Normal update failed' }
        Report 'PASS calibration only'
    }
} catch {
    Report "FAIL line=$($_.InvocationInfo.ScriptLineNumber) error=$($_.Exception.Message)"
    exit 1
} finally {
    if ($port) { $port.Close() }
}
