[CmdletBinding()]
param(
    [string] $Packages = (Join-Path $PSScriptRoot '../artifacts/packages'),
    [string] $Commit = (git -C $PSScriptRoot rev-parse HEAD),
    [string] $RestoredPackages
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content -Raw -LiteralPath "$root/Directory.Build.props")).Project.PropertyGroup.Version
$ids = 'ZenMapper.Abstractions', 'ZenMapper', 'ZenMapper.ZenValidation', 'ZenMapper.Zendiator'
$frameworks = 'net10.0', 'net11.0'
$files = foreach ($id in $ids) { "$id.$version.nupkg"; "$id.$version.snupkg" }
$found = @(Get-ChildItem -LiteralPath $Packages -File | Where-Object { $_.Extension -in '.nupkg', '.snupkg' })
if (!$Commit -or $found.Count -ne $files.Count -or (Compare-Object $files $found.Name -CaseSensitive)) {
    throw 'Expected exactly the four release packages and their symbol packages.'
}

function Read-ZenMapperEntry([IO.Compression.ZipArchive] $archive, [string] $name) {
    $entry = $archive.GetEntry($name)
    if (!$entry -or !$entry.Length) { throw "Missing or empty entry $name" }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}

foreach ($id in $ids) {
    $archive = [IO.Compression.ZipFile]::OpenRead("$Packages/$id.$version.nupkg")
    $symbols = [IO.Compression.ZipFile]::OpenRead("$Packages/$id.$version.snupkg")
    try {
        $metadata = ([xml](Read-ZenMapperEntry $archive "$id.nuspec")).package.metadata
        if ($metadata.id -cne $id -or $metadata.version -cne $version -or $metadata.repository.commit -ne $Commit) {
            throw "Unexpected id, version or source commit in $id"
        }
        $readme = Read-ZenMapperEntry $archive $metadata.readme
        if ($readme -cne (Get-Content -LiteralPath "$root/src/$id/README.md" -Raw)) { throw "Incorrect README in $id" }
        $payload = @(foreach ($tfm in $frameworks) { "lib/$tfm/$id.dll"; "lib/$tfm/$id.xml" })
        if ($id -eq 'ZenMapper') {
            $payload += 'analyzers/dotnet/cs/ZenMapper.SourceGenerator.dll', 'analyzers/dotnet/cs/ZenMapper.CodeFixes.dll',
                'buildTransitive/ZenMapper.props', 'buildTransitive/ZenMapper.targets'
        }
        if ($id -eq 'ZenMapper.Zendiator') {
            $payload += 'buildTransitive/ZenMapperModule.cs', 'buildTransitive/ZenMapper.Zendiator.props'
        }
        $packed = @($archive.Entries | Where-Object { $_.FullName -match '^(lib|analyzers|build[^/]*|runtimes|tools)/' })
        if (Compare-Object $payload $packed.FullName -CaseSensitive) { throw "Unexpected assets in $id" }
        $groups = @($metadata.dependencies.group)
        if ($groups.Count -ne $frameworks.Count -or (Compare-Object $frameworks $groups.targetFramework -CaseSensitive)) {
            throw "Unexpected target frameworks in $id"
        }
        if ($RestoredPackages) {
            $folder = Join-Path $RestoredPackages "$id/$version".ToLowerInvariant()
            $installed = Join-Path $folder "$id.$version.nupkg".ToLowerInvariant()
            if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath "$Packages/$id.$version.nupkg").Hash) {
                throw "Consumer restored a different $id package"
            }
        }
        foreach ($group in $groups) {
            $tfm = $group.targetFramework
            if (!$symbols.GetEntry("lib/$tfm/$id.pdb").Length) { throw "Missing portable PDB for $id on $tfm" }
            $expected = @(switch ($id) {
                'ZenMapper' {
                    "ZenMapper.Abstractions/$version"
                    if ($tfm -eq 'net10.0') { 'Microsoft.Extensions.DependencyInjection.Abstractions/10.0.0' }
                }
                'ZenMapper.ZenValidation' { "ZenMapper/$version"; 'ZenValidation.Abstractions/0.2.0' }
                'ZenMapper.Zendiator' { "ZenMapper/$version"; 'Zendiator/2.1.0' }
            })
            $actual = @(foreach ($dep in $group.dependency) { "$($dep.id)/$($dep.version)" })
            if ($actual.Count -ne $expected.Count -or ($actual.Count -and (Compare-Object $expected $actual -CaseSensitive))) {
                throw "Unexpected dependencies in $id on $tfm"
            }
            if ($RestoredPackages) {
                $asset = Join-Path $folder "lib/$tfm/$id.dll"
                $consumer = "$root/tests/ZenMapper.Integration.Tests/bin/Release/$tfm/$id.dll"
                if ((Get-FileHash -LiteralPath $asset).Hash -ne (Get-FileHash -LiteralPath $consumer).Hash) {
                    throw "Consumer did not select the $tfm asset from $id"
                }
            }
        }
    } finally {
        $symbols.Dispose()
        $archive.Dispose()
    }
}
$hashes = foreach ($file in $files) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $Packages $file) -Algorithm SHA256).Hash
    "$($hash.ToLowerInvariant())  $file"
}
$hashes | Set-Content -LiteralPath (Join-Path $Packages 'SHA256SUMS') -Encoding utf8NoBOM
if ($env:GITHUB_OUTPUT) { "version=$version" >> $env:GITHUB_OUTPUT }
Write-Output "Verified $($files.Count) release files for $version at $Commit"
