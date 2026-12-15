# PowerShell 7. Compile only managed logic against synthetic display and shell data.
param([switch]$Dev)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
function Read-Source([string]$name) { Get-Content "$root/src/$name.cs" -Raw }
function Get-Fragment([string]$name, [string]$start, [string]$end) {
    $s = Read-Source $name
    $i = $s.IndexOf($start)
    $s.Substring($i, $s.IndexOf($end, $i) - $i)
}
$store = (Read-Source Store).Replace('Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)', 'OfflineFlows.Root')
if ($store.Contains('GetFolderPath') -or !$store.Contains('OfflineFlows.Root')) { throw 'Unisolated store' }
$parts = @(
    $store
    'using System.Threading;'
    (Get-Fragment ApplyGate 'namespace DIIISPL' 'internal sealed class ApplyGate') + '}'
    'namespace DIIISPL { internal partial class CanvasProbe {'
    (Read-Source MonitorCanvas).Substring((Read-Source MonitorCanvas).IndexOf('private static void TrySnap('))
    'namespace DIIISPL { internal partial class EditorProbe {'
    (Get-Fragment MainWindow 'private void NewFromCurrent()' 'private void DeleteCurrent()')
    (Get-Fragment MainWindow 'private void ToggleAutoPick(' 'private MenuItem MenuAction(')
    (Get-Fragment MainWindow 'private bool AskToSave()' 'System.Threading.ThreadPool.QueueUserWorkItem')
    'throw new Exception("Unexpected dispatch"); }}}'
    (Read-Source Cli).Replace('Native.AttachConsole(-1);','')
    (Read-Source Native)
    (Read-Source AutoSwitch)
    (Read-Source TaskbarSettings)
    (Read-Source Layout).Replace('File.Replace(', 'Faults.Replace(').Replace('File.WriteAllText(', 'Faults.WriteAllText(').Replace('new FileStream(temp,', 'Faults.OpenStage(temp,')
    (Read-Source Settings)
    (Read-Source Lang)
    (Read-Source LangFile)
    (Read-Source Text)
    (Read-Source VersionText)
    (Get-Fragment Monitors 'namespace DIIISPL' 'internal static class Monitors') + '}'
    'namespace DIIISPL { internal static class Logic {'
    (Get-Fragment MigrationStartup 'internal static int Claim(' 'private static string Digest')
    (Get-Fragment UpdateRecovery 'internal static bool NeedsRetry(' 'private static bool Intact')
    (Get-Fragment UpdateSession 'internal static bool Source(' 'internal void Fetch(')
    '}}'
    (Get-Fragment Edid 'namespace DIIISPL' 'public static EdidInfo FromDevicePath')
    (Get-Fragment Edid 'public static EdidInfo Parse(' 'private static string ReadText')
    (Read-Source Edid).Substring((Read-Source Edid).IndexOf('private static string ReadText'))
    'namespace DIIISPL { internal static partial class FakeWatcher {'
    (Get-Fragment TaskbarWatcher 'private static void TickCore()' 'public static string Report(')
    (Get-Fragment TaskbarWatcher 'private static TaskbarState Evaluate(' '// ---------------------------------------------------------------- windows')
    '}}'
    'namespace DIIISPL { internal static partial class ExplorerTap {'
    (Get-Fragment ExplorerTap 'public static bool TryParseColor(' 'public static bool ApplyTo(')
    (Get-Fragment ExplorerTap 'public static readonly string[] Names' 'public static string Describe(')
    '}}'
    '#if DEV'
    'namespace DIIISPL { internal partial class TransferProbe {'
    (Get-Fragment TaskbarWindow 'private void CopyToAllProfiles()' '// ---------------------------------------------------------------- misc')
    '}}'
    '#endif'
    (Get-Content "$PSScriptRoot/OfflineFlows.cs" -Raw)
)
$imports = [regex]::Matches(($parts -join "`n"), '(?m)^using [\w.]+;').Value | Sort-Object -Unique
$body = ($parts -join "`n") -replace '(?m)^using [\w.]+;', ''
$options = @('/nowarn:0649,SYSLIB0054')
if ($Dev) { $options += '/define:DEV' }
Add-Type -TypeDefinition (($imports + $body) -join "`n") -CompilerOptions $options
$temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    if ([DIIISPL.OfflineFlows]::Run($temp.FullName)) { throw 'Offline flow failures' }
} finally {
    Remove-Item -LiteralPath $temp.FullName -Recurse -Force
}
