# Run only in a fresh GitHub-hosted Windows VM. Never install on a developer machine.
param(
    [Parameter(Mandatory)][ValidateSet('stable','dev','legacy')][string]$From,
    [switch]$Upgrade,
    [switch]$ReadBack,
    [switch]$Retry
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
    if ($proc.ExitCode -ne 0) {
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
if ($Upgrade -or $ReadBack -or $Retry) {
    $app = [Reflection.Assembly]::LoadFrom($exe)
    $updater = $app.GetType('DIIISPL.Updater', $true)
    $prefs = $app.GetType('DIIISPL.Settings', $true)
    $channel = $prefs.GetProperty('Channel', $flags)
    Assert-Profile $app
    if ($Retry) {
        $path = [IO.File]::ReadAllText((Join-Path $root 'download.txt'))
        Assert-Payload $path $targetHash
        $installArgs = [object[]]@([string]$path,$null)
        if (!$updater.GetMethod('Install',$flags).Invoke($null,$installArgs)) {
            throw "Could not retry via the restored app $($installArgs[1])"
        }
        Write-Host "Restored updater launched the original MSI via Install"
        exit 0
    }
    if ($ReadBack) {
        $other = $app.GetType('DIIISPL.Store', $true).GetMethod('LoadByName',$flags).Invoke($null,@('Second'))
        if ($other.Order -ne 12 -or $other.Displays.Count -ne 1 -or $other.Displays[0].Width -ne 2560 -or
            $other.Displays[0].Identity -cne 'SYNTHETIC_2' -or $channel.GetValue($null) -cne 'dev') {
            throw 'Profiles or saved channel mismatch'
        }
        Write-Host "Reader OK $((Get-Item $exe).VersionInfo.ProductVersion) profiles=2 channel=dev language=en autoswitch=off"
        exit 0
    }
    if ($channel.GetValue($null) -cne $feed) { throw 'Incorrect initial subscription' }
    $channel.SetValue($null, 'stable')
    $check = $updater.GetMethod('Check',$flags)
    $arguments = [object[]]@('stable',$null)
    $stable = $check.Invoke($null, $arguments)
    if ($null -ne $stable -or $arguments[1]) { throw "Stable check failed or offered DEV $($arguments[1])" }
    $channel.SetValue($null, 'dev')
    $arguments = [object[]]@('dev',$null)
    $offer = $check.Invoke($null, $arguments)
    if ($null -eq $offer -or !$offer.Early -or $offer.Tag -cne "v$target" -or
        $offer.FileName -cne $targetName -or $arguments[1]) {
        throw "Unexpected DEV offer $($offer.Tag) $($arguments[1])"
    }
    Write-Host "Installed updater found $($offer.Tag) only after DEV opt-in"
    $downloadArgs = [object[]]@($offer,$null)
    $path = $updater.GetMethod('Download',$flags).Invoke($null,$downloadArgs)
    if (!$path -or $downloadArgs[1]) { throw "Download failed $($downloadArgs[1])" }
    Assert-Payload $path $targetHash
    if ($updater.GetMethod('SignatureProblem',$flags).Invoke($null,@([string]$path))) { throw 'Signature check failed' }
    [IO.File]::WriteAllText((Join-Path $root 'download.txt'), $path)
    Write-Host "Verified signed public MSI $targetHash"
    exit 0
}


function Invoke-DbMethod($object, [string]$name, [object[]]$arguments) {
    try { $object.GetType().InvokeMember($name,[Reflection.BindingFlags]::InvokeMethod,$null,$object,$arguments) }
    catch { throw "Database operation $name failed. $($_.Exception.Message)" }
}

function Read-Table($db, [string]$sql) {
    $view = Invoke-DbMethod $db OpenView @($sql)
    Invoke-DbMethod $view Execute @() | Out-Null
    $rows = [ordered]@{}
    while ($row = Invoke-DbMethod $view Fetch @()) {
        $key = Read-InstallerProperty $row StringData @([int]1)
        $rows[$key] = [int](Read-InstallerProperty $row StringData @([int]2))
    }
    Invoke-DbMethod $view Close @() | Out-Null
    return $rows
}

function Get-Snapshot([string]$folder) {
    if (!(Test-Path -LiteralPath $folder -PathType Container)) { return '<missing>' }
    $list = @(Get-ChildItem -LiteralPath $folder -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        $_.FullName.Substring($folder.Length) + '=' + (Get-FileHash -LiteralPath $_.FullName).Hash
    })
    return ($list -join '|')
}

function Get-Product {
    $items = @(Read-InstallerProperty $wi RelatedProducts @($family) | ForEach-Object {
        "$_/" + (Read-InstallerProperty $wi ProductInfo @([string]$_,'VersionString'))
    })
    if ($items.Count -eq 0) { return '<none>' }
    return ($items -join '|')
}

function Get-LocationMarker {
    $k = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\DIIISPL' -ErrorAction SilentlyContinue
    return "$($k.InstallFolder)|$($k.StartMenuShortcut)"
}

function Read-Profiles {
    & "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -From $From -ReadBack
    if ($LASTEXITCODE) { throw 'Installed reader could not load both profiles and preferences' }
}

function Set-Baseline([string]$label) {
    Invoke-Package $baseMsi ('INSTALLFOLDER="{0}" INSTALLSHORTCUT=0 SHORTCUTCHOSEN=1' -f $install) $label
    if ((@(Get-InstalledVersions) -join ',') -ne $firstMsi -or (Get-Item $exe).VersionInfo.ProductVersion -ne $first) {
        throw 'Baseline installation mismatch.'
    }
}

function Get-FileDigest([string]$name) {
    if (Test-Path -LiteralPath $name -PathType Leaf) { return (Get-FileHash -LiteralPath $name).Hash }
    return '<missing>'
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
Set-Baseline 'baseline'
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

$second = Join-Path $data 'profiles\Second.layout'
[IO.File]::WriteAllText($second, [IO.File]::ReadAllText($fixtureFile).Replace('Fixture','Second').Replace('order = 7','order = 12').Replace('SYNTHETIC','SYNTHETIC_2').Replace('1920','2560'),[Text.Encoding]::UTF8)
& "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -From $From -Upgrade
if ($LASTEXITCODE) { throw 'Installed updater did not supply the signed package' }
$candidate = [IO.File]::ReadAllText((Join-Path $root 'download.txt'))
Assert-Payload $candidate $targetHash
$db = Invoke-DbMethod $wi OpenDatabase @($candidate,0)
$schedule = Read-Table $db 'SELECT `Action`,`Sequence` FROM `InstallExecuteSequence`'
$order = Read-Table $db 'SELECT `File`,`Sequence` FROM `File` ORDER BY `Sequence`'
Write-Host ("Schedule Validate={0} RemoveExistingProducts={1} Initialize={2} Files={3} Finalize={4}" -f
    $schedule.InstallValidate,$schedule.RemoveExistingProducts,$schedule.InstallInitialize,$schedule.InstallFiles,$schedule.InstallFinalize)
$last = @($order.Keys)[-1]
if ($last -notin 'README.md','MANUAL.md','LICENSE.txt','DIIISPL.ExplorerTAP.dll' -or
    $order[$last] -le $order['DIIISPL.exe'] -or !$schedule.RemoveExistingProducts) {
    throw "Unexpected File order $($order.Keys -join ',')"
}
$obstacle = Join-Path $install $last
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
$products = Get-Product
$location = Get-LocationMarker
$files = Get-Snapshot $install
$profiles = Get-Snapshot (Split-Path $fixtureFile)
$preferences = Get-FileDigest $settings
$original = Get-FileDigest $exe
if ($products -eq '<none>' -or $profiles -notmatch 'Second.layout' -or
    $profiles -notmatch 'Fixture.layout' -or $preferences -eq '<missing>') { throw 'Empty baseline' }
Read-Profiles
Write-Host "Before $products program=$original settings=$preferences"
Write-Host "Before profiles=$profiles"

# Let Windows Installer report the action boundary. Introduce a directory
# conflict only in our disposable install folder, only after the old files
# are gone. Never write to the package or change installer policies.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
public static class RollbackProbe {
    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
    private delegate int Handler(IntPtr context, uint type, [MarshalAs(UnmanagedType.LPWStr)] string message);
    [DllImport("msi.dll")] static extern int MsiSetInternalUI(int level, IntPtr window);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern IntPtr MsiSetExternalUIW(Handler handler, uint filter, IntPtr context);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiEnableLogW(uint flags, string path, uint attributes);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiInstallProductW(string path, string options);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiOpenDatabaseW(string file, IntPtr mode, out uint db);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiDatabaseOpenViewW(uint db, string sql, out uint view);
    [DllImport("msi.dll")] static extern uint MsiViewExecute(uint view, uint record);
    [DllImport("msi.dll")] static extern uint MsiViewClose(uint view);
    [DllImport("msi.dll")] static extern uint MsiCloseHandle(uint handle);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiDatabaseGenerateTransformW(uint db, uint reference, string file, int r1, int r2);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiCreateTransformSummaryInfoW(uint db, uint reference, string file, int errorConditions, int validation);
    static void Check(uint code, string step) {
        if (code != 0) throw new Exception(step + ": " + code);
    }
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiDatabaseApplyTransformW(uint db, string path, int flags);
    [DllImport("msi.dll")] static extern uint MsiViewFetch(uint view, out uint record);
    [DllImport("msi.dll")] static extern int MsiRecordGetInteger(uint record, uint field);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiRecordGetStringW(uint record, uint field, System.Text.StringBuilder value, ref uint length);
    static System.Collections.Generic.Dictionary<string,int> Schedule(uint db) {
        var rows = new System.Collections.Generic.Dictionary<string,int>();
        uint view = 0, record = 0;
        try {
            Check(MsiDatabaseOpenViewW(db,"SELECT `Action`,`Sequence` FROM `InstallExecuteSequence`",out view),"Read view");
            Check(MsiViewExecute(view,0), "Read schedule");
            while (true) {
                uint status = MsiViewFetch(view,out record);
                if (status == 259) break;
                Check(status,"Read action");
                try {
                    var action = new System.Text.StringBuilder(256);
                    uint size = 256;
                    Check(MsiRecordGetStringW(record,1,action,ref size),"Read key");
                    rows.Add(action.ToString(),MsiRecordGetInteger(record,2));
                } finally { MsiCloseHandle(record); }
            }
            Check(MsiViewClose(view),"Close verification");
        } finally { if (view != 0) MsiCloseHandle(view); }
        return rows;
    }
    public static void CheckControl(string scratch, string transform) {
        uint db = 0;
        try {
            Check(MsiOpenDatabaseW(scratch,new IntPtr(1),out db),"Open verification copy");
            var expected = Schedule(db);
            if (expected["RemoveExistingProducts"] != 1401 || expected["InstallInitialize"] != 1500)
                throw new Exception("Unexpected action order");
            expected["RemoveExistingProducts"] = 1501;
            Check(MsiDatabaseApplyTransformW(db,transform,0),"Apply transform to test copy");
            var actual = Schedule(db);
            if (actual.Count != expected.Count) throw new Exception("Action count changed");
            foreach (var row in expected)
                if (row.Value != actual[row.Key]) throw new Exception("Unexpected action " + row.Key);
        } finally { if (db != 0) MsiCloseHandle(db); }
    }
    public static void BuildControl(string published, string scratch, string transform) {
        uint reference = 0, experiment = 0, view = 0;
        try {
            Check(MsiOpenDatabaseW(published, IntPtr.Zero, out reference), "Open original read-only");
            Check(MsiOpenDatabaseW(scratch, new IntPtr(1), out experiment), "Open scratch");
            const string sql = "UPDATE `InstallExecuteSequence` SET `Sequence` = 1501 WHERE `Action` = 'RemoveExistingProducts'";
            Check(MsiDatabaseOpenViewW(experiment, sql, out view), "Open sequence view");
            Check(MsiViewExecute(view, 0), "Change sequence");
            Check(MsiViewClose(view), "Close sequence");
            Check(MsiDatabaseGenerateTransformW(experiment, reference, transform, 0, 0), "Generate control");
            Check(MsiCreateTransformSummaryInfoW(experiment, reference, transform, 0, 2), "Describe control");
        } finally {
            if (view != 0) MsiCloseHandle(view);
            if (experiment != 0) MsiCloseHandle(experiment);
            if (reference != 0) MsiCloseHandle(reference);
        }
    }
    private static string block, exe;
    public static bool fault, cleared, sawRemoval, sawNewExe;
    public static string error, exception;
    private static void ClearFixture() {
        if (fault && !cleared) {
            if (Directory.Exists(block)) Directory.Delete(block, false);
            cleared = true;
        }
    }
    private static int OnMessage(IntPtr unused, uint type, string text) {
        try {
            uint kind = type >> 24;
            if ((kind == 8 || kind == 9 || kind == 10) && !File.Exists(exe)) sawRemoval = true;
            if (!fault && kind == 8 && text != null &&
                (text.Contains("InstallFiles") || text.Contains("InstallFinalize")) &&
                !File.Exists(exe) && !File.Exists(block) && !Directory.Exists(block)) {
                Directory.CreateDirectory(block);
                fault = true;
            }
            if (fault && !sawNewExe && File.Exists(exe)) {
                try { sawNewExe = FileVersionInfo.GetVersionInfo(exe).ProductVersion == "0.4.0-dev.1"; }
                catch (IOException) { }
            }
            // Let the engine fail normally. Release the path before rollback.
            if (kind == 1 && fault && !cleared) {
                error = text;
                ClearFixture();
            }
        } catch (Exception e) { exception = e.GetType().Name + " " + e.Message; }
        return 0;
    }
    public static uint Install(string msi, string program, string obstacle, string log, string options) {
        exe = program; block = obstacle;
        fault = false; cleared = false; sawRemoval = false; sawNewExe = false;
        error = null; exception = null;
        Handler callback = OnMessage;
        int previous = MsiSetInternalUI(2, IntPtr.Zero);
        if (MsiEnableLogW(0x1fff, log, 2) != 0) throw new Exception("Cannot log installer");
        MsiSetExternalUIW(callback, 0x7ff, IntPtr.Zero);
        try { return MsiInstallProductW(msi, options); }
        finally {
            MsiSetExternalUIW(null, 0, IntPtr.Zero);
            MsiEnableLogW(0, null, 0);
            MsiSetInternalUI(previous, IntPtr.Zero);
            GC.KeepAlive(callback);
            ClearFixture();
        }
    }
}
'@
function Test-Failure([string]$name, [string]$extra) {
    $log = Join-Path $root "$name.log"
    $result = [RollbackProbe]::Install($candidate,$exe,$obstacle,$log,("REBOOT=ReallySuppress DIIISPLRELAUNCH=1 " + $extra))
    $afterProduct = Get-Product
    $afterFiles = Get-Snapshot $install
    $afterLocation = Get-LocationMarker
    $afterExe = Get-FileDigest $exe
    $afterProfiles = Get-Snapshot (Split-Path $fixtureFile)
    $afterSettings = Get-FileDigest $settings
    $version = if (Test-Path -LiteralPath $exe -PathType Leaf) { (Get-Item $exe).VersionInfo.ProductVersion } else { '<missing>' }
    $programOk = $products -ceq $afterProduct -and $afterExe -ceq $original -and $version -ceq $first -and
        $afterFiles -ceq $files -and $location -ceq $afterLocation
    $profileOk = $afterProfiles -ceq $profiles
    $settingsOk = $afterSettings -ceq $preferences
    $err = [RollbackProbe]::error
    Write-Host "Fault $name path=$last armed=$([RollbackProbe]::fault) removed=$([RollbackProbe]::sawRemoval) newExe=$([RollbackProbe]::sawNewExe) cleared=$([RollbackProbe]::cleared) exit=$result"
    if ($err) { Write-Host "MSI error $($err.Replace($install,'<test>'))" }
    Write-Host "After $name product=$afterProduct version=$version program=$afterExe settings=$afterSettings"
    Write-Host "After profiles=$afterProfiles"
    Write-Host "RESULT $name $first restored=$programOk product=$($afterProduct -ceq $products) files=$($afterFiles -ceq $files) folder=$($location -ceq $afterLocation) profiles=$profileOk settings=$settingsOk"
    $lines = Get-Content -LiteralPath $log
    $evidence = @($lines | Where-Object { $_ -match 'Action (start|ended).*: (RemoveExistingProducts|InstallInitialize|InstallFiles|InstallFinalize)\.|Executing op: (FileCopy|FileRemove|RollbackInfo)|^Rollback:|Error (13\d\d|29\d\d)|Rolling back action' })
    $evidence | Select-Object -Last 24 | ForEach-Object { Write-Host ("TRACE " + $_.Replace($install,'<test>').Substring(0,[Math]::Min(180,$_.Replace($install,'<test>').Length))) }
    if ([RollbackProbe]::exception) { throw [RollbackProbe]::exception }
    if (![RollbackProbe]::fault -or ![RollbackProbe]::sawRemoval -or ![RollbackProbe]::cleared -or
        ![RollbackProbe]::sawNewExe -or $result -ne 1603 -or !($lines -match 'Error 1301\.') -or !($lines -match 'Action ended .*RemoveExistingProducts\. Return value 1') -or
        !($lines -match 'Rollback:|RollbackInfo|Rolling back action|Rollback of action') -or
        !($lines -match 'Executing op: FileCopy\(.*DIIISPL.exe')) {
        throw 'No proof of a mid-install fault and rollback'
    }
    Assert-Payload $candidate $targetHash
    if (!$profileOk -or !$settingsOk) { throw 'User data changed during rollback' }
    if ($programOk) { Read-Profiles }
    return $programOk
}

# Compare one schedule change in a throwaway transform. No package is
# saved, re-signed or distributed. Only the test VM sees the transform.
function New-ScheduleControl {
    $change = Join-Path $root 'timing.mst'
    $source = Join-Path $root 'scratch.msi'
    Copy-Item -LiteralPath $candidate -Destination $source -ErrorAction Stop
    $seq = 1501
    if ($schedule.InstallInitialize -ne 1500 -or $schedule.Values -contains $seq -or $seq -ge $schedule.ProcessComponents) {
        throw 'No space after InstallInitialize'
    }
    [RollbackProbe]::BuildControl($candidate,$source,$change)
    Write-Host 'Generated one-action schedule control'
    $checkPath = Join-Path $root 'check.msi'
    Copy-Item -LiteralPath $candidate -Destination $checkPath -ErrorAction Stop
    [RollbackProbe]::CheckControl($checkPath,$change)
    Write-Host "CONTROL RemoveExistingProducts=$seq after InstallInitialize=$($schedule.InstallInitialize). Other actions unchanged."
    Assert-Payload $candidate $targetHash
    return $change
}

$change = New-ScheduleControl
if (!(Test-Failure 'control' ('TRANSFORMS="{0}"' -f $change))) {
    throw 'Control failed to restore the previous installation'
}
Write-Host 'PASS control rollback restored original product, files, two profiles and settings with no reinstall'

# Retry via the restored updater with its original arguments, without a transform.
& "$PSHOME\powershell.exe" -NoProfile -File $PSCommandPath -From $From -Retry
if ($LASTEXITCODE) { throw 'Restored updater failed' }
$limit = [datetime]::UtcNow.AddSeconds(90)
do {
    Start-Sleep -Seconds 2
    $versions = @(Get-InstalledVersions)
    $tray = Get-Process -Name DIIISPL -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
    if ($versions.Count -eq 1 -and $versions[0] -eq $targetMsi -and $tray) { break }
} while ([datetime]::UtcNow -lt $limit)
if ($versions.Count -ne 1 -or $versions[0] -ne $targetMsi -or !$tray -or
    (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -cne $target -or
    (Get-Snapshot (Split-Path $fixtureFile)) -cne $profiles) {
    throw 'Normal retry did not retain the profiles or relaunch the new version'
}
Read-Profiles
Write-Host "PASS normal retry $first -> $target through restored updater"
