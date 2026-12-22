using System.Reflection;
using System.Reflection.Emit;
using Barotrauma.Lights;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    // The vanilla LOS target uses discard semantics. Draw while it is still bound.
    // Reuse the actual eye picked by the game after head/wall and turret corrections.
    [HarmonyPatch(typeof(LightManager), nameof(LightManager.UpdateObstructVision))]
    private static class VisionPass
    {
        internal static bool Installed;
        private static readonly ShadowRows rows = new();

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int unbind = code.FindLastIndex(i => i.operand is MethodInfo m &&
                m.DeclaringType == typeof(GraphicsDevice) && m.Name == nameof(GraphicsDevice.SetRenderTarget));
            int source = -1;
            for (int i = 2; i < unbind; i++)
            {
                if (code[i - 2].operand is MethodInfo { Name: "get_ViewTarget" } &&
                    code[i - 1].operand is MethodInfo { Name: "get_DrawPosition" } && code[i].IsStloc())
                {
                    source = i;
                    break;
                }
            }
            Installed = false;
            if (source < 0 || code[unbind - 1].opcode != OpCodes.Ldnull || code[unbind - 2].opcode != OpCodes.Ldarg_1)
            {
                DebugConsole.NewMessage("SmokeScreen: unsupported LOS layout, using native shadow edges.", Color.Orange);
                return code;
            }
            var first = new CodeInstruction(OpCodes.Ldarg_0);
            first.labels.AddRange(code[unbind - 2].labels);
            code[unbind - 2].labels.Clear();
            code.InsertRange(unbind - 2, [
                first, new CodeInstruction(OpCodes.Ldarg_2), new CodeInstruction(OpCodes.Ldarg_3),
                code[source].operand is LocalBuilder eye ? new CodeInstruction(OpCodes.Ldloc, eye)
                    : CodeInstruction.LoadLocal(code[source].LocalIndex()),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(VisionPass), nameof(Draw)))
            ]);
            Installed = true;
            return code;
        }

        private static void Draw(LightManager lm, SpriteBatch batch, Camera cam, Vector2 eye)
        {
            if (!Any || !lm.LosEnabled || lm.LosMode == LosMode.None || LightManager.ViewTarget == null) return;
            rows.Begin(lm.LosTexture, cam, eye);
            foreach (var cloud in clouds)
            {
                if (!cloud.BlockVision || cloud.buried || cloud.CurrentRadius <= 0 || cloud.item.Removed) continue;
                Vector2 localEye = eye - cloud.item.DrawPosition;
                if (cloud.IntersectsSmoke(localEye, Vector2.Zero, 0))
                {
                    rows.Fill(batch);
                    return;
                }
                cloud.ProjectBoundary(rows, localEye);
            }
            rows.Flush(batch);
        }
    }

    private readonly List<float> cuts = [];

    // A radial sweep splits the true boundary only where its defining equation changes.
    // Between cuts it is either a circular arc or part of a wall, never a chord
    // approximation of an arc. Join discontinuities along their common radial ray.
    private void ProjectBoundary(ShadowRows rows, Vector2 eye)
    {
        float radius = CurrentRadius;
        float distance = eye.Length();
        cuts.Clear();
        cuts.Add(0);
        cuts.Add(MathHelper.Pi);
        cuts.Add(MathHelper.TwoPi);
        if (distance > radius)
        {
            float mid = MathF.Atan2(eye.Y, eye.X);
            float delta = MathF.Acos(radius / distance);
            AddAngle(mid - delta);
            AddAngle(mid + delta);
        }
        for (int i = 0; i < faces.Count; i++)
        {
            Face f = faces[i];
            if (f.Distance >= radius) continue;
            AddAngle(MathF.Atan2(f.A.Y, f.A.X));
            AddAngle(MathF.Atan2(f.B.Y, f.B.X));
            float mid = MathF.Atan2(f.Normal.Y, f.Normal.X);
            float delta = MathF.Acos(f.Distance / radius);
            AddAngle(mid - delta);
            AddAngle(mid + delta);
            for (int j = 0; j < i; j++)
            {
                Face g = faces[j];
                float det = Cross(f.Normal, g.Normal);
                if (Math.Abs(det) < 1e-7f) continue;
                Vector2 p = new((f.Distance * g.Normal.Y - f.Normal.Y * g.Distance) / det,
                                (f.Normal.X * g.Distance - f.Distance * g.Normal.X) / det);
                if (p.LengthSquared() < radius * radius && f.Covers(p) && g.Covers(p))
                    AddAngle(MathF.Atan2(p.Y, p.X));
            }
        }
        cuts.Sort();
        Vector2 first = default, previous = default;
        float start = 0;
        for (int i = 1; i < cuts.Count; i++)
        {
            float end = cuts[i];
            if (end <= start) continue;
            Vector2 middle = Direction((start + end) / 2);
            float nearest = radius;
            Face? limit = null;
            foreach (Face face in faces)
            {
                if (!face.Covers(middle)) continue;
                float depth = face.Distance / Vector2.Dot(middle, face.Normal);
                if (depth > 0 && depth < nearest) { nearest = depth; limit = face; }
            }
            Vector2 a = Point(Direction(start), limit), b = Point(Direction(end), limit);
            if (start == 0) first = a;
            else rows.Project(previous - eye, a - eye, default, 0);
            if (limit != null || Vector2.Dot(eye, middle) > radius)
                rows.Project(a - eye, b - eye, -eye, limit == null ? radius : 0);
            previous = b;
            start = end;
        }
        rows.Project(previous - eye, first - eye, default, 0);

        void AddAngle(float angle) => cuts.Add(angle < 0 ? angle + MathHelper.TwoPi : angle);
        static Vector2 Direction(float a) => a == MathHelper.TwoPi ? Vector2.UnitX : new(MathF.Cos(a), MathF.Sin(a));
        Vector2 Point(Vector2 d, Face? limit) => d * (limit is Face f
            ? Math.Clamp(f.Distance / Vector2.Dot(f.Normal, d), 0, radius) : radius);
    }

    // Rasterize the projected boundary in texture pixel centers. Merge spans from
    // overlapping clouds before submitting them in a single batch. No GPU readback.
    private sealed class ShadowRows
    {
        private List<(int Left, int Right)>[] lines = [];
        private int width, height;
        private Vector2 origin, pixelScale;
        private Matrix transform;
        private float zoom;

        public void Begin(RenderTarget2D target, Camera cam, Vector2 eye)
        {
            width = target.Width;
            height = target.Height;
            origin = cam.WorldToScreen(eye);
            pixelScale = new Vector2((float)width / GameMain.GraphicsWidth, (float)height / GameMain.GraphicsHeight);
            transform = cam.Transform;
            zoom = MathF.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12);
            if (lines.Length < height) Array.Resize(ref lines, height);
            for (int i = 0; i < height; i++) (lines[i] ??= new(2)).Clear();
        }

        private Vector2 Rotate(Vector2 p) => new(transform.M11 * p.X - transform.M21 * p.Y,
                                                transform.M22 * p.Y - transform.M12 * p.X);

        public void Project(Vector2 start, Vector2 end, Vector2 center, float radius)
        {
            // CCW boundary. Only entry faces can cast a shadow.
            if (Cross(start, end) >= 0) return;
            Vector2 a = Rotate(start), b = Rotate(end), d = b - a, c = Rotate(center);
            double r2 = (double)radius * radius * zoom * zoom;
            double determinant = (double)a.X * b.Y - (double)b.X * a.Y;
            if (determinant >= 0) return;
            int top = Math.Max(0, a.Y < 0 && b.Y < 0 ? (int)((origin.Y - Math.Max(a.Y, b.Y) - radius * zoom) * pixelScale.Y) : 0);
            int bottom = Math.Min(height, a.Y > 0 && b.Y > 0 ? (int)((origin.Y - Math.Min(a.Y, b.Y) + radius * zoom) * pixelScale.Y) + 1 : height);
            for (int y = top; y < bottom; y++)
            {
                double dy = (origin.Y - (y + 0.5) / pixelScale.Y);
                double left = -origin.X, right = GameMain.GraphicsWidth - origin.X;
                // The projected chord lies between the two rays and beyond its line.
                if (!ClipX(a.Y, a.X * dy, ref left, ref right) || !ClipX(-b.Y, -b.X * dy, ref left, ref right)) continue;
                double lo = left, hi = right;
                bool chord = ClipX(-d.Y, -determinant - d.X * dy, ref lo, ref hi);
                if (radius > 0)
                {
                    // Add the curved cap up to the exact circle within this angular interval.
                    double q = r2 - (dy - c.Y) * (dy - c.Y);
                    if (q >= 0)
                    {
                        double dx = Math.Sqrt(q);
                        double l = Math.Max(left, c.X - dx), h = Math.Min(right, c.X + dx);
                        if (l <= h)
                        {
                            lo = chord ? Math.Min(lo, l) : l;
                            hi = chord ? Math.Max(hi, h) : h;
                            chord = true;
                        }
                    }
                }
                if (!chord) continue;
                int x0 = (int)Math.Ceiling((lo + origin.X) * pixelScale.X - 0.5);
                int x1 = (int)Math.Floor((hi + origin.X) * pixelScale.X - 0.5);
                if (x0 <= x1) Merge(lines[y], x0, x1);
            }
        }

        private static bool ClipX(double normal, double distance, ref double left, ref double right)
        {
            if (normal > 0) left = Math.Max(left, distance / normal);
            else if (normal < 0) right = Math.Min(right, distance / normal);
            else if (distance > 0) return false;
            return left <= right;
        }

        private static void Merge(List<(int Left, int Right)> row, int lo, int hi)
        {
            for (int i = row.Count - 1; i >= 0; i--)
            {
                var span = row[i];
                if (span.Right < lo - 1 || span.Left > hi + 1) continue;
                if (span.Left <= lo && span.Right >= hi) return;
                lo = Math.Min(lo, span.Left);
                hi = Math.Max(hi, span.Right);
                row.RemoveAt(i);
            }
            row.Add((lo, hi));
        }

        private static void Start(SpriteBatch batch) => batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque,
            SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);

        public void Fill(SpriteBatch batch)
        {
            Start(batch);
            batch.Draw(GUI.WhiteTexture, new Rectangle(0, 0, width, height), Color.Black);
            batch.End();
        }

        public void Flush(SpriteBatch batch)
        {
            Start(batch);
            for (int y = 0; y < height; y++)
            {
                foreach (var span in lines[y])
                    batch.Draw(GUI.WhiteTexture, new Rectangle(span.Left, y, span.Right - span.Left + 1, 1), Color.Black);
            }
            batch.End();
        }
    }
}
