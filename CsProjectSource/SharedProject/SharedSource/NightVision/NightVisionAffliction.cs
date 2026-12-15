using System.Xml.Linq;

namespace VCE_NightVision;

// Vanilla warns about unknown direct children. Hide only our node while vanilla
// constructs the prefab, then put it back in the original XML for content reloads.
[HarmonyPatch(typeof(AfflictionsFile), nameof(AfflictionsFile.CreatePrefab))]
internal static class NightVisionAffliction
{
    private static void Prefix(ContentXElement element, out (XElement? Node, XNode? Next) __state)
    {
        var node = element.GetChildElement("nightvision")?.Element;
        __state = (node, node?.NextNode);
        node?.Remove();
    }

    private static void Finalizer(ContentXElement element, (XElement? Node, XNode? Next) __state)
    {
        if (__state.Node == null) return;
        if (__state.Next?.Parent == element.Element) __state.Next.AddBeforeSelf(__state.Node);
        else element.Element.Add(__state.Node);
    }
}
