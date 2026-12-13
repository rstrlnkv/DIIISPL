# Check fresh downloads and cached tools before executing any of them.
param([Parameter(Mandatory)][string]$NuGet, [string]$Wix)
$ErrorActionPreference = 'Stop'
$signature = Get-AuthenticodeSignature -LiteralPath $NuGet
if ($signature.Status -ne 'Valid' -or
    $signature.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') {
    throw 'Require nuget.exe signed by Microsoft with a valid trust chain.'
}
if (!$Wix) { return }
$package = Join-Path (Split-Path $Wix -Parent) 'wix.nupkg'
& $NuGet verify -Signatures $package
if ($LASTEXITCODE) { throw 'WiX package signature verification failed.' }
$directory = (Resolve-Path -LiteralPath $Wix).Path
$expected = @{}
foreach ($line in (Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\installer\wix.sha256'))) {
    if ($line -notmatch '^([^:]+) ([A-Fa-f0-9]{64})$') { throw 'Malformed WiX hash entry.' }
    $name = $Matches[1]
    if ($expected.ContainsKey($name)) { throw 'Duplicate WiX entry.' }
    $expected.Add($name, $Matches[2])
}
if ($expected.Count -lt 200) { throw 'Incomplete WiX inventory.' }
foreach ($file in (Get-ChildItem -LiteralPath $directory -Force -Recurse)) {
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in WiX.' }
    if ($file.PSIsContainer) { continue }
    $name = $file.FullName.Substring($directory.Length + 1)
    if (!$expected.ContainsKey($name) -or
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $expected[$name]) {
        throw "Unexpected or modified WiX tool: $name"
    }
    $expected.Remove($name)
}
if ($expected.Count) { throw 'Missing WiX files.' }
