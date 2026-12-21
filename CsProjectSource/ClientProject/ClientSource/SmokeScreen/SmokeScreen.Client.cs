using Microsoft.Xna.Framework.Graphics;
using Barotrauma.Lights;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    private readonly List<ConvexHull> edges = [];
    private static readonly HashSet<ConvexHull> noLight = [], noSight = [];
    private Vector2 center;
    private readonly List<float> angles = [];
    private readonly List<Vector2> outline = [];
    private float lastRadius, refresh;

    // Split at the ends of every wall. Between two consecutive directions,
    // all radial rays encounter the same set of faces. Capping both ends by
    // each face keeps the whole chord on the near side, including at corners.
    private void BuildOutline()
    {
        angles.Clear();
        outline.Clear();
        int count = Math.Clamp(SegmentCount, 4, 24);
        for (int i = 0; i < count; i++) angles.Add(MathHelper.TwoPi * i / count);
        foreach (var f in faces)
        {
            AddAngle(f.A);
            AddAngle(f.B);
        }
        angles.Sort();
        angles.Add(MathHelper.TwoPi);
        for (int i = 1; i < angles.Count; i++)
        {
            float start = angles[i - 1], end = angles[i];
            if (end <= start) continue;
            Vector2 a = DirectionAt(start), b = DirectionAt(end);
            Vector2 middle = a + b;
            float ra = CurrentRadius, rb = CurrentRadius;
            foreach (var face in faces)
            {
                if (!face.Covers(middle)) continue;
                // Leave clearance for the one-unit thickness of light edges.
                float limit = Math.Max(0, face.Distance - 1.5f);
                ra = Math.Min(ra, limit / Math.Max(Vector2.Dot(face.Normal, a), 0.000001f));
                rb = Math.Min(rb, limit / Math.Max(Vector2.Dot(face.Normal, b), 0.000001f));
            }
            AddPoint(a * ra);
            AddPoint(b * rb);
        }
        if (outline.Count > 1 && Vector2.DistanceSquared(outline[0], outline[^1]) < 0.0001f)
            outline.RemoveAt(outline.Count - 1);

        static Vector2 DirectionAt(float angle) => angle == MathHelper.TwoPi
            ? Vector2.UnitX : new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        void AddAngle(Vector2 p)
        {
            float angle = MathF.Atan2(p.Y, p.X);
            angles.Add(angle < 0 ? angle + MathHelper.TwoPi : angle);
        }
        void AddPoint(Vector2 p)
        {
            Vector2 local = item.Position + p;
            if (outline.Count == 0 || Vector2.DistanceSquared(outline[^1], local) >= 0.0001f) outline.Add(local);
        }
    }

    partial void UpdateVisuals(float dt, bool barriersChanged)
    {
        if (GameMain.LightManager == null || Screen.Selected != GameMain.GameScreen) return;
        refresh -= dt;
        if (buried || CurrentRadius < 6 || (!BlockLight && (!BlockVision || VisionPass.Installed)))
        {
            RemoveVisuals();
            return;
        }
        if (!barriersChanged && center == item.Position && (refresh > 0 || lastRadius == CurrentRadius)) return;
        refresh = 0.1f;
        BuildOutline();
        int count = outline.Count >= 3 ? outline.Count : 0;
        lock (LightSource.mutex)
        {
            TrimEdges(count);
            for (int i = 0; i < count; i++)
            {
                if (i == edges.Count)
                {
                    // Avoid merging temporary endpoints into nearby permanent walls.
                    var edge = new ConvexHull(new Rectangle(-2000000, -2000000, 8, 2), true, item);
                    edges.Add(edge);
                    if (!BlockVision || VisionPass.Installed) noSight.Add(edge);
                    if (!BlockLight) noLight.Add(edge);
                }
                Vector2 a = outline[i], b = outline[(i + 1) % count];
                Vector2 along = Vector2.Normalize(b - a);
                Vector2 normal = new(-along.Y, along.X);
                edges[i].SetVertices([a + normal, b + normal, b - normal, a - normal], [a, b], false);
            }
        }
        if (BlockLight) RefreshLights(item.Position, CurrentRadius);
        lastRadius = CurrentRadius;
        center = item.Position;
    }

    private void TrimEdges(int count)
    {
        while (edges.Count > count)
        {
            var edge = edges[^1];
            edge.Enabled = false;
            edge.Remove();
            noLight.Remove(edge);
            noSight.Remove(edge);
            edges.RemoveAt(edges.Count - 1);
        }
    }

    private void RefreshLights(Vector2 next, float radius)
    {
        if (GameMain.LightManager == null) return;
        Vector2 sub = item.Submarine?.Position ?? Vector2.Zero;
        foreach (var light in GameMain.LightManager.Lights)
        {
            if (!light.CastShadows ||
                (Vector2.DistanceSquared(light.WorldPosition, next + sub) > MathUtils.Pow2(light.TextureRange + radius + 4) &&
                 Vector2.DistanceSquared(light.WorldPosition, center + sub) > MathUtils.Pow2(light.TextureRange + lastRadius + 4))) continue;
            light.HullsUpToDate.Remove(item.Submarine);
            light.NeedsRecalculation = true;
        }
    }

    partial void RemoveVisuals()
    {
        if (edges.Count == 0) return;
        lock (LightSource.mutex) TrimEdges(0);
        if (BlockLight) RefreshLights(center, lastRadius);
        lastRadius = refresh = 0;
    }

    // DrawMap runs after vanilla LOS. A wall can split a single Hull, even
    // outside the smoke radius, so a matching room alone cannot authorize it.
    private bool CanDrawSurface(Character viewer)
    {
        if (viewer.CurrentHull != item.CurrentHull || viewer.Submarine != item.Submarine) return false;
        Vector2 eye = viewer.GetSeeingLimb()?.WorldPosition ?? viewer.WorldPosition;
        Vector2 local = eye - (item.Submarine?.Position ?? Vector2.Zero);
        if (Vector2.DistanceSquared(local, item.Position) < 0.01f) return true;
        bool clear = true;
        GameMain.World.RayCast((fixture, _, _, _) =>
        {
            if (!IsBarrier(fixture, item.Submarine)) return -1;
            clear = false;
            return 0;
        }, FarseerPhysics.ConvertUnits.ToSimUnits(local), item.SimPosition);
        return clear;
    }

    [HarmonyPatch]
    private static class VisualFilters
    {
        [HarmonyPrefix, HarmonyPatch(typeof(GameScreen), nameof(GameScreen.DrawMap))]
        private static void PrepareSmoke(GameScreen __instance, SpriteBatch spriteBatch)
            => ParticleSurface.Prepare(__instance.Cam, spriteBatch);

        [HarmonyPostfix, HarmonyPatch(typeof(GameScreen), nameof(GameScreen.DrawMap))]
        private static void DrawSmoke(GameScreen __instance, SpriteBatch spriteBatch)
            => ParticleSurface.Composite(__instance.Cam, spriteBatch);
        [HarmonyPrefix, HarmonyPatch(typeof(ConvexHull), nameof(ConvexHull.GetVisibleSegments))]
        private static bool Light(ConvexHull __instance) => noLight.Count == 0 || !noLight.Contains(__instance);

        [HarmonyPostfix, HarmonyPatch(typeof(ConvexHull), nameof(ConvexHull.GetHullsInRange))]
        private static void Sight(List<ConvexHull> __result)
        {
            if (noSight.Count > 0) __result.RemoveAll(noSight.Contains);
        }
    }
}
