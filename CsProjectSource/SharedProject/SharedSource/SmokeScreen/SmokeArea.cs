using Barotrauma.Items.Components;
using FarseerPhysics;
using FarseerPhysics.Collision;
using FarseerPhysics.Collision.Shapes;
using FarseerPhysics.Dynamics;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    // Face coordinates are relative to the smoke source or the viewer. A solid face hides
    // the region beyond it, between the two rays through its endpoints.
    private readonly record struct Face(Vector2 A, Vector2 B, Vector2 Normal, float Distance)
    {
#if CLIENT
        public bool Overlaps(Vector2 min, Vector2 max) =>
            Math.Max(A.X, B.X) >= min.X - 1 && Math.Min(A.X, B.X) <= max.X + 1 &&
            Math.Max(A.Y, B.Y) >= min.Y - 1 && Math.Min(A.Y, B.Y) <= max.Y + 1;
#endif
        public bool Covers(Vector2 direction) => Cross(A, direction) >= 0 && Cross(direction, B) >= 0;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    private List<Face> faces = [], pending = [];
    private bool buried;
    private float queryRadius;
    private Vector2 queryCenter;
    private Submarine? querySub;

    // Query the real intact wall fixtures. The broad-phase query does not modify
    // Submarine.LastPicked* and handles repairs, breaches and rotated sections.
    private bool UpdateBarriers()
    {
        bool wasBuried = buried;
        buried = false;
        pending.Clear();
        queryRadius = CurrentRadius + 2;
#if CLIENT
        UpdateParticleBounds();
        queryRadius = Math.Max(queryRadius, particleReach + 2);
#endif
        Query(null);
        foreach (var sub in Submarine.Loaded)
        {
            if (sub.Removed) continue;
            var bounds = sub.Borders;
            var offset = item.WorldPosition - sub.WorldPosition;
            if (sub != item.Submarine &&
                (offset.X < bounds.X - queryRadius || offset.X > bounds.Right + queryRadius ||
                 offset.Y < bounds.Y - bounds.Height - queryRadius || offset.Y > bounds.Y + queryRadius)) continue;
            Query(sub);
        }
        // The visual sprites and the gameplay disk can have different extents.
        int count = 0;
        for (int i = 0; i < pending.Count; i++)
        {
            var face = pending[i];
            Vector2 side = face.B - face.A;
            Vector2 near = face.A + side * Math.Clamp(-Vector2.Dot(face.A, side) / side.LengthSquared(), 0, 1);
            float distance2 = near.LengthSquared();
#if CLIENT
            if (distance2 <= MathUtils.Pow2(particleReach + 1) && face.Overlaps(particleMin, particleMax))
                particleFaces.Add(face);
#endif
            if (distance2 <= MathUtils.Pow2(CurrentRadius + 2)) pending[count++] = face;
        }
        pending.RemoveRange(count, pending.Count - count);
        bool changed = wasBuried != buried || !faces.SequenceEqual(pending);
        (faces, pending) = (pending, faces);
        return changed;
    }

    private void Query(Submarine? sub)
    {
        querySub = sub;
        queryCenter = sub == item.Submarine ? item.Position : item.WorldPosition - (sub?.Position ?? Vector2.Zero);
        var extent = new Vector2(queryRadius);
        var box = new AABB(ConvertUnits.ToSimUnits(queryCenter - extent), ConvertUnits.ToSimUnits(queryCenter + extent));
        GameMain.World.QueryAABB(CollectWall, ref box);
    }

    internal static bool IsBarrier(Fixture fixture, Submarine? sub)
    {
        if (fixture.IsSensor || (fixture.CollisionCategories & Physics.CollisionWall) == 0 ||
            fixture.Body.UserData is not MapEntity entity || entity.Submarine != sub || entity.Removed) return false;
        if (entity is Structure wall)
            return wall.HasBody && !wall.IsPlatform && wall.StairDirection == Direction.None;
        return entity is Item doorItem && doorItem.GetComponent<Door>() is { IsBroken: false } door &&
            (!door.IsFullyOpen || door.Impassable);
    }

    private bool CollectWall(Fixture fixture)
    {
        buried |= !CollectFaces(fixture, querySub, queryCenter, pending);
        return !buried;
    }

    // Return false if the origin lies inside a barrier.
    private static bool CollectFaces(Fixture fixture, Submarine? sub, Vector2 origin, List<Face> result)
    {
        if (!IsBarrier(fixture, sub) || fixture.Shape is not PolygonShape shape) return true;
        var body = fixture.Body;
        var point = ConvertUnits.ToSimUnits(origin);
        if (fixture.TestPoint(ref point)) return false;
        var vertices = shape.Vertices;
        Vector2 Local(int i) => ConvertUnits.ToDisplayUnits(body.GetWorldPoint(vertices[i])) - origin;
        Vector2 a = Local(vertices.Count - 1);
        // Farseer polygon vertices are counterclockwise. Only the near faces
        // (clockwise as seen from the source) can stop a radial smoke ray.
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector2 b = Local(i);
            if (Cross(a, b) < 0)
            {
                Vector2 side = b - a;
                var normal = Vector2.Normalize(new Vector2(-side.Y, side.X));
                result.Add(new Face(b, a, normal, Vector2.Dot(normal, a)));
            }
            a = b;
        }
        return true;
    }

    // Clip a segment against a half plane with signed distances at its ends.
    private static bool Clip(float a, float b, ref float start, ref float end)
    {
        if (a < 0 && b < 0) return false;
        if (a < 0) start = Math.Max(start, a / (a - b));
        if (b < 0) end = Math.Min(end, a / (a - b));
        return start <= end;
    }

    // The smoke intersects a sight line iff some part of its disk interval
    // survives the union of the shadows of all the solid faces.
    private bool IntersectsSmoke(Vector2 from, Vector2 ray, float length2)
    {
        if (buried) return false;
        float t = length2 > 0 ? -Vector2.Dot(from, ray) / length2 : 0;
        float r2 = CurrentRadius * CurrentRadius;
        if ((from + ray * Math.Clamp(t, 0, 1)).LengthSquared() > r2) return false;
        if (faces.Count == 0) return true;
        float span = length2 > 0 ? MathF.Sqrt(Math.Max(0, r2 - (from + ray * t).LengthSquared()) / length2) : 0;
        float start = Math.Max(0, t - span), end = Math.Min(1, t + span);
        Vector2 to = from + ray;
        // Walk over shadow intervals that contain the first remaining point.
        // Each pass advances past at least one face, regardless of fixture order.
        for (int i = 0; i < faces.Count; i++)
        {
            float lo = 0, hi = 1;
            var f = faces[i];
            if (!Clip(Cross(f.A, from), Cross(f.A, to), ref lo, ref hi) ||
                !Clip(Cross(from, f.B), Cross(to, f.B), ref lo, ref hi) ||
                !Clip(Vector2.Dot(from, f.Normal) - f.Distance, Vector2.Dot(to, f.Normal) - f.Distance, ref lo, ref hi) ||
                lo > start || hi < start) continue;
            if (hi >= end) return false;
            start = MathF.BitIncrement(hi);
            i = -1;
        }
        return true;
    }
}
