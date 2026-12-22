# Run from any directory with PowerShell 7 and the .NET SDK.
param([string]$ExpectedVersion)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$mod = 'VanillaComponentsExpanded'
$id = "$mod.ReferenceAssemblies"
$project = "$PSScriptRoot/$id.csproj"
$projectXml = [xml](Get-Content -LiteralPath $project -Raw)
$version = $projectXml.Project.PropertyGroup.PackageVersion
if (!$version) { throw "Cannot read PackageVersion from $project" }
if ($ExpectedVersion -and $ExpectedVersion -cne $version) {
    throw "Requested '$ExpectedVersion' does not match $id $version."
}

$manifest = ([xml](Get-Content -LiteralPath "$root/filelist.xml" -Raw)).contentpackage
if ($manifest.modversion -cne ($version -split '-', 2)[0]) {
    throw "PackageVersion $version does not match filelist.xml modversion $($manifest.modversion)."
}

dotnet pack $project -m:1 -c Release -p:VcePack=true -p:UsePublicizedAssemblies=true -o "$root/bin/Packages" | Out-Host
if ($LASTEXITCODE) { throw "Pack failed for $project" }

$package = "$root/bin/Packages/$id.$version.nupkg"
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry("$id.nuspec").Open())
    try { $spec = [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    $metadata = $spec.package.metadata
    if ($metadata.id -cne $id -or $metadata.version -cne $version -or
        $metadata.license.InnerText -cne 'MIT' -or !$zip.GetEntry('LICENSE') -or
        $metadata.repository.url -cne 'https://github.com/NotAlwaysTrue/Vanilla-Components-Expanded' -or
        $spec.GetElementsByTagName('dependency').Count) {
        throw "Unexpected package metadata in $package"
    }
    if ($env:GITHUB_ACTIONS -eq 'true' -and $metadata.repository.commit -ne $env:GITHUB_SHA) {
        throw "Package repository commit does not match the workflow commit."
    }

    $dlls = @($zip.Entries | Where-Object FullName -like '*.dll')
    if ($dlls.Count -ne 6 -or !$zip.GetEntry("build/$id.targets") -or
        !$zip.GetEntry('lib/net8.0/_._') -or !$zip.GetEntry('README.md') -or
        ($zip.Entries.FullName -match '^(content|ref/|runtimes/|tools/)')) {
        throw "Unexpected package assets in $package"
    }

    foreach ($platform in 'Windows','Linux','Mac') {
        foreach ($side in 'Client','Server') {
            $dll = "$mod$side.dll"
            $entry = $zip.GetEntry("assemblies/$platform/$dll")
            if (!$entry) { throw "Missing $platform/$dll in $package" }
            $build = "$root/CsProjectSource/obj/$platform$side/$platform/Release/net8.0"
            $source = "$build/ref/$dll"
            $gameVersion = $manifest.gameversion
            $attribute = '"GameVersion", "{0}"' -f $gameVersion
            if (!$gameVersion -or !(Select-String -LiteralPath "$build/$platform$side.AssemblyInfo.cs" -SimpleMatch -Quiet -Pattern $attribute)) {
                throw "$platform$side was not built for Barotrauma $gameVersion."
            }
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $source).Hash) {
                    throw "Reference assembly mismatch for $platform/$dll in $package"
                }
            } finally { $stream.Dispose() }
        }
    }
} finally { $zip.Dispose() }

$result = Get-FileHash -LiteralPath $package

# Use an isolated cache so a previous build of the same version cannot mask changes.
$test = "$PSScriptRoot/SmokeTest/Consumer.csproj"
$assets = Get-Content -LiteralPath "$PSScriptRoot/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$packages = $assets.project.restore.packagesPath
$temp = Get-Item -LiteralPath "$PSScriptRoot/obj"
$cacheName = [IO.Path]::GetRandomFileName()
$cache = New-Item -ItemType Directory -Path (Join-Path $temp.FullName $cacheName)
try {
    dotnet restore $test --source "$root/bin/Packages" --source $packages --packages $cache.FullName "-p:VceVersion=$version" | Out-Host
    if ($LASTEXITCODE) { throw 'Consumer restore failed.' }
    $lowerId = $id.ToLowerInvariant()
    $restored = Join-Path $cache.FullName "$lowerId/$version/$lowerId.$version.nupkg"
    if ((Get-FileHash -LiteralPath $restored).Hash -ne $result.Hash) {
        throw 'Consumer restored a different VCE package.'
    }
    foreach ($platform in 'Windows','Linux','Mac') {
        foreach ($side in 'Client','Server') {
            dotnet build $test --no-restore -c Release "-p:VceVersion=$version" "-p:PlatformName=$platform" "-p:BuildTarget=$side" | Out-Host
            if ($LASTEXITCODE) { throw "Consumer failed for $platform$side." }
        }
    }
} finally {
    if ($cache.Parent.FullName -eq $temp.FullName -and $cache.Name -eq $cacheName) {
        Remove-Item -LiteralPath $cache.FullName -Recurse -Force
    }
}
$result
