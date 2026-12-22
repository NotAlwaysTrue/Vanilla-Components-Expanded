# VanillaComponentsExpanded.ReferenceAssemblies

Compile a .NET 8 Barotrauma plugin against Vanilla Components Expanded (VCE) 2.1.5 for Barotrauma 1.15.40.0.

Add the following entry to an `ItemGroup` in your plugin's `CsProjectSource/References.props`. Keep the Barotrauma and library references from the plugin template, including `System.Collections.Immutable` 9.0.0 for .NET 8.

```xml
<PackageReference Include="VanillaComponentsExpanded.ReferenceAssemblies" Version="[2.1.5]" PrivateAssets="all" />
```

The package selects one compiler reference using the project's `PlatformName` (Windows, Linux or Mac) and `BuildTarget` (Client or Server). It leaves the VCE DLL out of your plugin's output.

For example, a plugin can read the number of rounds in a [virtualized magazine](https://github.com/NotAlwaysTrue/Vanilla-Components-Expanded/blob/main/Docs/VirtualizedMagazine.md).

```csharp
using VCE_VirtualizedMagazine;

public static class MagazineInfo
{
    public static int RoundsRemaining(VirtualizedMagazine magazine) => magazine.LoadedCount;
}
```

## Runtime setup

Install [Vanilla Components Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=3606054332) separately and enable it above your plugin. Add this dependency inside your plugin's `contentpackage` in `filelist.xml`.

```xml
<Dependency identifier="vce" names="Vanilla_Components_Expanded" ids="3606054332" order="Above" />
```

See the [component guides](https://github.com/NotAlwaysTrue/Vanilla-Components-Expanded/tree/main/Docs) and [MIT license](https://github.com/NotAlwaysTrue/Vanilla-Components-Expanded/blob/main/LICENSE).
