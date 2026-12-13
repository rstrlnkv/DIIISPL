param(
    [Parameter(Mandatory)]
    [string]$Tag,

    [string]$SourceRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$number = '(?:0|[1-9][0-9]*)'
# Beta ordering is understood by the updater, but no Beta package is published.
$pattern = "\Av(?<version>(?<base>$number\.$number\.$number)(?:-(?<kind>dev|alpha)\.[1-9][0-9]*)?)\z"
$match = [regex]::Match($Tag, $pattern)
if (!$match.Success) {
    throw "Unsupported release tag: $Tag"
}

$version = $match.Groups['version'].Value
$base = $match.Groups['base'].Value
$kind = $match.Groups['kind'].Value
# The deployed installer has only the Stable and Dev variants.
$channel = if ($kind) { 'dev' } else { 'stable' }
$parts = $base.Split('.')
$limits = @(255, 255, 65535)
for ($i = 0; $i -lt $limits.Count; $i++) {
    $value = 0
    if (![int]::TryParse($parts[$i], [ref]$value) -or $value -gt $limits[$i]) {
        throw "MSI version $base exceeds the 255.255.65535 component limits."
    }
}

$assembly = Get-Content -LiteralPath (Join-Path $SourceRoot 'src/AssemblyInfo.cs') -Raw
foreach ($attribute in 'AssemblyVersion', 'AssemblyFileVersion', 'AssemblyInformationalVersion') {
    $declarations = [regex]::Matches($assembly, '(?m)^[ \t]*\[assembly:[ \t]*' + $attribute + '\("([^"]*)"\)\][ \t]*\r?$')
    if ($declarations.Count -ne 1) {
        throw "AssemblyInfo.cs must declare exactly one $attribute."
    }
    $declared = $declarations[0].Groups[1].Value
    $expected = if ($attribute -ceq 'AssemblyInformationalVersion') {
        '\A' + [regex]::Escape($version) + '\z'
    } else {
        '\A' + [regex]::Escape($base) + '\.' + $number + '\z'
    }
    if ($declared -cnotmatch $expected) {
        throw "$attribute is '$declared' and disagrees with $Tag."
    }
}

foreach ($log in 'CHANGELOG.md', 'CHANGELOG.ru.md') {
    $headings = @(Get-Content -LiteralPath (Join-Path $SourceRoot $log) -Encoding utf8 |
        Where-Object { $_ -cmatch '^##[ \t]+' } | Select-Object -First 2)
    if ($headings.Count -ne 2 -or $headings[0] -cnotmatch '^## \[Unreleased\][ \t]*$') {
        throw "$log must start with the Unreleased section."
    }
    $released = '^## \[' + [regex]::Escape($version) + '\] - (?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})[ \t]*$'
    $date = [datetime]::MinValue
    if ($headings[1] -cnotmatch $released -or
        ![datetime]::TryParseExact($Matches['date'], 'yyyy-MM-dd',
            [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$date)) {
        throw "The first released section of $log must match $Tag and have a valid date."
    }
}

[pscustomobject]@{
    Tag = $Tag
    Version = $version
    MsiVersion = $base
    Channel = $channel
    PrereleaseKind = $kind
} | Format-List
