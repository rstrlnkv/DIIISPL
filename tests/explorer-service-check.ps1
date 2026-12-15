# Exercise the managed acquisition path with a fake pointer and no native methods.
$ErrorActionPreference = 'Stop'
$source = Get-Content "$PSScriptRoot/../src/ExplorerTap.cs" -Raw
$start = $source.IndexOf('private static ITaskbarAppearanceService Service()')
$end = $source.IndexOf('public static void Forget()', $start)
$method = $source.Substring($start, $end - $start)
Add-Type -TypeDefinition @"
using System;
public static class ServiceCheck
{
    static Guid IID_TaskbarAppearanceService = Guid.Empty;
    static bool RestoreWhenProcessExits = false;
    static ITaskbarAppearanceService _service;
    static string _lastError;
    static int releases;
    static IntPtr PrimaryTaskbar() { return new IntPtr(1); }
    static int InjectExplorerTAP(IntPtr bar, ref Guid iid, out IntPtr raw)
    {
        raw = new IntPtr(2);
        return 0;
    }
    class ITaskbarAppearanceService
    {
        public void RestoreAllTaskbarsToDefaultWhenProcessDies(uint pid) {}
    }
    static class Text
    {
        public const string TbNoTaskbar = "missing", TbNoExplorer = "offline", TbLostExplorer = "lost";
    }
    static class Marshal
    {
        public static object GetObjectForIUnknown(IntPtr raw)
        {
            if (fail) throw new InvalidCastException();
            return new ITaskbarAppearanceService();
        }
        public static void Release(IntPtr raw) { releases++; }
    }
    static bool fail = true;
    $method
    public static void Run()
    {
        if (Service() != null || _lastError != "lost" || releases != 1)
            throw new Exception("Acquisition failure must release the pointer once");
        fail = false;
        var service = Service();
        if (service == null || _lastError != null || releases != 2)
            throw new Exception("Reconnect must release the pointer once");
        if (Service() != service || releases != 2)
            throw new Exception("Cache hit must not acquire another pointer");
    }
}
"@
[ServiceCheck]::Run()
'PASS 3 service checks'
