# Publishing VanillaComponentsExpanded.ReferenceAssemblies

## Build and verify locally

From the repository root, use PowerShell 7 and the .NET 10 SDK. The package targets .NET 8.

```powershell
./NuGet/Pack.ps1 -ExpectedVersion 2.1.5
```

The script writes `bin/Packages/VanillaComponentsExpanded.ReferenceAssemblies.2.1.5.nupkg` and prints its SHA-256. It checks the manifest, MIT license, package metadata and six compiler references. A [consumer project](SmokeTest/Consumer.csproj) restores the package from local sources and builds each platform and side. It checks the resolved path and rejects any VCE DLL copied to its output. The build redirects mod deployment to `NuGet/obj`. The script never uploads the package.

For each release, match [PackageVersion](VanillaComponentsExpanded.ReferenceAssemblies.csproj) to `modversion` in [filelist.xml](../filelist.xml) and update the [consumer README](README.md). Prerelease suffixes belong only in the NuGet version. When updating Barotrauma, update the package pins in [SharedItems.props](../CsProjectSource/SharedProject/SharedItems.props) and [Consumer.csproj](SmokeTest/Consumer.csproj) together. Check that the runtime mod is available to consumers.

## Configure GitHub and NuGet once

1. Merge [nuget.yml](../.github/workflows/nuget.yml) and the package files into the default branch.
2. In [GitHub Environments](https://github.com/NotAlwaysTrue/Vanilla-Components-Expanded/settings/environments), create `nuget`, restrict deployments to `main` and add the environment secret `NUGET_USER` with the personal nuget.org profile name of the publisher.
3. In [NuGet Trusted Publishing](https://www.nuget.org/account/trustedpublishing), choose the package owner and configure the following policy. See [Microsoft's setup guide](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) for the short-lived credential exchange.

| Field | Value |
| --- | --- |
| Repository owner | `NotAlwaysTrue` |
| Repository | `Vanilla-Components-Expanded` |
| Workflow file | `nuget.yml` |
| Environment | `nuget` |
| Package ID / glob | `VanillaComponentsExpanded.ReferenceAssemblies` |
| Scope | Allow new packages and versions for the first upload. Restrict to new versions afterward. |

## Release from GitHub Actions

1. Open [NuGet reference assemblies](https://github.com/NotAlwaysTrue/Vanilla-Components-Expanded/actions/workflows/nuget.yml) and run the workflow on `main` with `publish_version` blank. Inspect the `reference-package` artifact and compare its SHA-256 to the run summary.
2. To publish, run on the same revision with the exact package version, such as `2.1.5`. The workflow rebuilds the package, checks its repository commit and verifies the artifact checksum before requesting a temporary key. A version mismatch or duplicate upload fails the run. Pushes and tags do not trigger publishing.
3. After indexing, restore from nuget.org in a plugin using the [consumer instructions](README.md). Build both Client and Server and check the dependency on the separately installed VCE mod.
