# Run in a fresh PowerShell 7 process, optionally with -Dev.
param([switch]$Dev)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$stub = @'
namespace System.Windows.Input {
    enum Key { None }
    enum ModifierKeys { Control=1, Alt=2, Shift=4, Windows=8 }
}
namespace DIIISPL {
    class EdidInfo {}
    static class Monitors {
        public static List<MonitorInfo> Enumerate() { throw new NotSupportedException(); }
    }
    static class Store { public static string DataDir; }
    static class Text {
        public const string ComboMultipleKeys="", ComboEmpty="", ComboNeedsModifier="", ErrNoRights="", ErrDriver="",
            ErrHardware="", ErrCombination="", ErrImpossible="", ErrUnexplained="";
        public static string ComboNoKey(string s) { return s; }
        public static string ComboUnknownKey(string s) { return s; }
        public static string Overlap(string a, string b) { return "overlap"; }
        public static string TbState(string s) { return s; }
    }
}
'@
$parts = foreach ($file in 'Native','Monitors','AutoSwitch','Layout','TaskbarSettings','Hotkey','ApplyGate') {
    $source = Get-Content "$root/src/$file.cs" -Raw
    if ($file -eq 'Monitors') {
        $source = $source.Substring(0, $source.IndexOf('internal static class Monitors')) + '}'
    }
    # Never join the app's real named mutex.
    if ($file -eq 'ApplyGate' -and !$source.Contains('Local\\DIIISPL.Apply')) { throw 'Check mutex isolation' }
    $source.Replace('Local\\DIIISPL.Apply', [guid]::NewGuid().ToString())
}
$parts += Get-Content "$PSScriptRoot/ProfileCheck.cs" -Raw
$imports = [regex]::Matches(($parts -join "`n"), '(?m)^using [\w.]+;').Value | Sort-Object -Unique
$body = ($parts -join "`n") -replace '(?m)^using [\w.]+;', ''
$options = @('/nowarn:0649,SYSLIB0054')
if ($Dev) { $options += '/define:DEV' }
Add-Type -TypeDefinition (($imports + $stub + $body) -join "`n") -CompilerOptions $options
$temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    if ([DIIISPL.ProfileCheck]::Run($temp.FullName)) { throw 'Profile checks failed' }
} finally {
    Remove-Item -LiteralPath $temp.FullName -Recurse -Force
}
