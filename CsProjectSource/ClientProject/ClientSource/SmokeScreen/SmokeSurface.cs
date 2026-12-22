using Barotrauma.Lights;
using Barotrauma.Particles;
using FarseerPhysics;
using FarseerPhysics.Collision;
using FarseerPhysics.Dynamics;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    // Particle.Draw owns the sprite, animation, size, rotation and color. Only
    // the timing of this pass and the wall scissor are specific to SmokeScreen.
    private static class ParticleSurface
    {
        internal static bool Drawing { get; private set; }
        private static readonly List<Particle> drawable = [];
        private static readonly List<Rectangle> clips = [];
        private static readonly List<(int Left, int Right)> spans = [];

        internal static void Draw(Camera cam, SpriteBatch batch)
        {
            if (!Any) return;
            int visible = 0, drawn = 0;
            var gd = batch.GraphicsDevice;
            var saved = gd.ScissorRectangle;
            try
            {
                Drawing = true;
                if (LightManager.ViewTarget is Character viewer)
                {
                    Vector2 eye = (viewer.GetSeeingLimb()?.WorldPosition ?? viewer.WorldPosition)
                        - (viewer.Submarine?.Position ?? Vector2.Zero);
                    foreach (var cloud in clouds)
                    {
                        if (cloud.buried || cloud.item.Removed || cloud.CurrentRadius < 6 ||
                            cloud.particleReach <= 0 || cloud.item.Submarine != viewer.Submarine) continue;
                        drawable.Clear();
                        foreach (var node in cloud.particles)
                        {
                            var particle = node.Value;
                            if (node.List == null || owned.GetValueOrDefault(particle) != node ||
                                particle.CurrentHull?.Submarine != cloud.item.Submarine || particle.StartDelay > 0) continue;
                            var target = particle.CurrentHull == null || particle.position.Y < particle.CurrentHull.Surface
                                ? ParticlePrefab.DrawTargetType.Water : ParticlePrefab.DrawTargetType.Air;
                            if ((particle.DrawTarget & target) != 0) drawable.Add(particle);
                        }
                        if (drawable.Count == 0) continue;
                        BuildClips(cloud, eye, cam, gd.Viewport);
                        if (clips.Count == 0) continue;
                        visible++;
                        drawn += drawable.Count;
                        foreach (var rect in clips)
                        {
                            gd.ScissorRectangle = rect;
                            BlendState? blend = null;
                            foreach (var particle in drawable)
                            {
                                var next = particle.BlendState == ParticleBlendState.Additive
                                    ? BlendState.Additive : BlendState.NonPremultiplied;
                                if (blend != next)
                                {
                                    if (blend != null) batch.End();
                                    batch.Begin(SpriteSortMode.Deferred, next, SamplerState.LinearClamp,
                                        DepthStencilState.None, GameMain.ScissorTestEnable, transformMatrix: cam.Transform);
                                    blend = next;
                                }
                                particle.Draw(batch);
                            }
                            if (blend != null) batch.End();
                        }
                    }
                }
            }
            finally
            {
                Drawing = false;
                drawable.Clear();
                gd.ScissorRectangle = saved;
            }
            if (HumanAIController.DebugAI) DrawDiagnostics(cam, batch, visible, drawn);
        }

        private static readonly List<Face> sightFaces = [];
        private static Vector2 sightOrigin;
        private static Submarine? sightSub;
        private static bool eyeBlocked;

        private static bool CollectSightWall(Fixture fixture)
        {
            eyeBlocked = !CollectFaces(fixture, sightSub, sightOrigin, sightFaces);
            return !eyeBlocked;
        }

        // This pass runs after LOS. A pixel must be reachable from both the
        // source and the eye, including when only part of a doorway is visible.
        private static void BuildClips(SmokeScreen cloud, Vector2 eye, Camera cam, Viewport viewport)
        {
            clips.Clear();
            Vector2 origin = cam.WorldToScreen(cloud.item.DrawPosition);
            float reach = cloud.particleReach * cam.Zoom;
            int x0 = Math.Max(0, (int)MathF.Floor(origin.X - reach));
            int x1 = Math.Min(viewport.Width, (int)MathF.Ceiling(origin.X + reach));
            int y0 = Math.Max(0, (int)MathF.Floor(origin.Y - reach));
            int y1 = Math.Min(viewport.Height, (int)MathF.Ceiling(origin.Y + reach));
            if (x1 <= x0 || y1 <= y0) return;
            Matrix inverse = Matrix.Invert(cam.Transform);
            Vector2 stepX = new(inverse.M11, -inverse.M12);
            Vector2 stepY = new(inverse.M21, -inverse.M22);
            Vector2 min = cloud.particleMin, max = cloud.particleMax;
            Vector2 source = cloud.item.Position;
            Vector2 offset = source - eye;
            sightFaces.Clear();
            sightOrigin = eye;
            sightSub = cloud.item.Submarine;
            eyeBlocked = false;
            Vector2 lower = Vector2.Min(Vector2.Zero, offset + min);
            Vector2 upper = Vector2.Max(Vector2.Zero, offset + max);
            var box = new AABB(ConvertUnits.ToSimUnits(eye + lower), ConvertUnits.ToSimUnits(eye + upper));
            GameMain.World.QueryAABB(CollectSightWall, ref box);
            sightSub = null;
            if (eyeBlocked) return;
            for (int i = sightFaces.Count - 1; i >= 0; i--)
            {
                if (!sightFaces[i].Overlaps(lower, upper)) sightFaces.RemoveAt(i);
            }

            int width = x1 - x0;
            for (int y = y0; y < y1; y++)
            {
                Vector2 a = stepX * (x0 - origin.X) + stepY * (y + 0.5f - origin.Y);
                Vector2 b = a + stepX * width;
                float lo = 0, hi = 1;
                if (!Clip(a.X - min.X, b.X - min.X, ref lo, ref hi) ||
                    !Clip(max.X - a.X, max.X - b.X, ref lo, ref hi) ||
                    !Clip(a.Y - min.Y, b.Y - min.Y, ref lo, ref hi) ||
                    !Clip(max.Y - a.Y, max.Y - b.Y, ref lo, ref hi)) continue;
                spans.Clear();
                spans.Add(((int)MathF.Ceiling(lo * width - 0.5f), (int)MathF.Ceiling(hi * width - 0.5f)));
                SubtractShadows(cloud.particleFaces, a, b, width);
                if (spans.Count > 0) SubtractShadows(sightFaces, a + offset, b + offset, width);
                foreach (var (l, r) in spans)
                {
                    if (r <= l) continue;
                    int i = clips.Count - 1;
                    for (; i >= 0; i--)
                    {
                        var rect = clips[i];
                        if (rect.Bottom != y || rect.X != x0 + l || rect.Width != r - l) continue;
                        rect.Height++;
                        clips[i] = rect;
                        break;
                    }
                    if (i < 0) clips.Add(new Rectangle(x0 + l, y, r - l, 1));
                }
            }
        }

        private static void SubtractShadows(List<Face> faces, Vector2 a, Vector2 b, int width)
        {
            foreach (var face in faces)
            {
                float left = 0, right = 1;
                if (!Clip(Cross(face.A, a), Cross(face.A, b), ref left, ref right) ||
                    !Clip(Cross(a, face.B), Cross(b, face.B), ref left, ref right) ||
                    !Clip(Vector2.Dot(a, face.Normal) - face.Distance + 1,
                          Vector2.Dot(b, face.Normal) - face.Distance + 1, ref left, ref right)) continue;
                int cutLeft = (int)MathF.Floor(left * width), cutRight = (int)MathF.Ceiling(right * width);
                for (int i = spans.Count - 1; i >= 0; i--)
                {
                    var (l, r) = spans[i];
                    if (l >= cutRight || r <= cutLeft) continue;
                    spans.RemoveAt(i);
                    if (l < cutLeft) spans.Add((l, cutLeft));
                    if (r > cutRight) spans.Add((cutRight, r));
                }
                if (spans.Count == 0) break;
            }
        }
    }
}
