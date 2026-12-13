# Compile the real window with isolated settings, no displays and no tray startup.
param([switch]$ShowDialog)

$ErrorActionPreference = 'Stop'
$src = Join-Path (Split-Path $PSScriptRoot) 'src'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$temp = Join-Path ([IO.Path]::GetTempPath()) ("DIIISPL-about-" + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($temp)
try {
    $files = (Get-ChildItem -LiteralPath $src -Filter *.cs | Where-Object {
        $_.Name -notin 'Store.cs','MainWindow.cs','AssemblyInfo.cs','BuildInfo.g.cs'
    }).FullName
    foreach ($pair in @(
        @('Store.cs', 'Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)', 'AppDomain.CurrentDomain.BaseDirectory'),
        @('MainWindow.cs', 'Monitors.Enumerate()', 'new List<MonitorInfo>()')
    )) {
        $code = [IO.File]::ReadAllText((Join-Path $src $pair[0]))
        if (!$code.Contains($pair[1])) { throw "Cannot isolate $($pair[0])" }
        $file = Join-Path $temp $pair[0]
        [IO.File]::WriteAllText($file, $code.Replace($pair[1], $pair[2]))
        $files += $file
    }
    foreach ($case in 'stable','dev','beta','local') {
        $channel = if ($case -eq 'local') { 'stable' } else { $case }
        $sources = $files | Where-Object { $channel -eq 'dev' -or $_ -notmatch '\\(Taskbar.*|ExplorerTap|LicensesWindow)\.cs$' }
        $suffix = @{ stable=''; dev='-dev.1'; beta='-beta.2' }[$channel]
        $id = @{ stable='003B2457'; dev='003B2457c'; beta='003B2457aa'; local='' }[$case]
        $expected = if ($id) { $id } else { '2457' }
        $define = if ($channel -eq 'dev') { '/define:DEV' } else { '/define:TEST' }
        $fixture = @"
[assembly: System.Reflection.AssemblyFileVersion("0.3.1.9")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.3.1$suffix")]
namespace DIIISPL { internal static class BuildInfo {
    public const string Channel = "$channel", Number = "2457", Identifier = "$id";
} }
"@
        [IO.File]::WriteAllText("$temp\Fixture.cs", $fixture)
        & "$net\csc.exe" /nologo /target:exe /main:DIIISPL.AboutCheck /codepage:65001 $define `
            "/out:$temp\check.exe" "/win32icon:$src\DIIISPL.ico" /r:System.Drawing.dll /r:System.Windows.Forms.dll `
            /r:System.Web.Extensions.dll "/r:$net\System.Xaml.dll" "/r:$net\WPF\WindowsBase.dll" `
            "/r:$net\WPF\PresentationCore.dll" "/r:$net\WPF\PresentationFramework.dll" `
            @sources "$temp\Fixture.cs" "$PSScriptRoot\AboutCheck.cs"
        if ($LASTEXITCODE) { throw 'About check compilation failed' }
        foreach ($language in 'en','ru') {
            & "$temp\check.exe" $language "0.3.1$suffix" $expected $ShowDialog.IsPresent
            if ($LASTEXITCODE) { throw "About check failed for $channel / $language" }
        }
    }
} finally {
    if ((Resolve-Path -LiteralPath $temp).Path -ne $temp) { throw 'Unexpected test directory' }
    Remove-Item -Recurse -LiteralPath $temp -Force
}
