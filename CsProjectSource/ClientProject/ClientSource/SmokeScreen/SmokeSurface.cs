using Barotrauma.Lights;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    static partial void ReleaseParticles() => ParticleSurface.Release();

    // Compose the animated layers once per cloud, then project each tile
    // through its wall-clipped footprint. Enlarged puffs cannot grow past a wall.
    private static class ParticleSurface
    {
        private const int AtlasSize = 1024;
        private static readonly List<SmokeScreen> visible = [];
        private static readonly List<float> bearings = [];
        private static RenderTarget2D? atlas;
        private static BasicEffect? effect;
        private static BlendState? compositeBlend;
        private static VertexPositionColorTexture[] vertices = new VertexPositionColorTexture[2048];
        private static int used;
        private static int particleCount;

        internal static void Release()
        {
            effect?.Dispose();
            effect = null;
            compositeBlend?.Dispose();
            compositeBlend = null;
            atlas?.Dispose();
            atlas = null;
            visible.Clear();
            used = 0;
        }

        internal static void Prepare(Camera cam, SpriteBatch batch)
        {
            visible.Clear();
            used = particleCount = 0;
            if (!Any || LightManager.ViewTarget is not Character viewer) return;
            var gd = batch.GraphicsDevice;
            foreach (var cloud in clouds)
            {
                if (cloud.buried || cloud.item.Removed || cloud.CurrentRadius < 6 || cloud.VisualScale <= 0) continue;
                Vector2 pos = cam.WorldToScreen(cloud.item.DrawPosition);
                float size = cloud.SurfaceRadius * cam.Zoom;
                if (pos.X < -size || pos.Y < -size || pos.X > gd.Viewport.Width + size ||
                    pos.Y > gd.Viewport.Height + size || !cloud.CanDrawSurface(viewer)) continue;
                visible.Add(cloud);
            }
            if (visible.Count == 0) return;
            if (atlas == null || atlas.IsDisposed || atlas.GraphicsDevice != gd)
            {
                effect?.Dispose();
                atlas?.Dispose();
                compositeBlend?.Dispose();
                // NonPremultiplied writes premultiplied RGB into a transparent target.
                compositeBlend = new BlendState { ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceAlpha,
                    AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha };
                atlas = new RenderTarget2D(gd, AtlasSize, AtlasSize);
                effect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true, Texture = atlas };
            }
            int columns = Math.Max(3, (int)Math.Ceiling(Math.Sqrt(visible.Count)));
            int cell = AtlasSize / columns;
            var targets = gd.GetRenderTargets();
            var viewport = gd.Viewport;
            var scissor = gd.ScissorRectangle;
            try
            {
                gd.SetRenderTarget(atlas);
                gd.Clear(Color.Transparent);
                for (int i = 0; i < visible.Count; i++)
                {
                    var cloud = visible[i];
                    var tile = new Rectangle(i % columns * cell + 1, i / columns * cell + 1, cell - 2, cell - 2);
                    float radius = tile.Width * 0.5f * cloud.CurrentRadius / cloud.SurfaceRadius;
                    Vector2 middle = tile.Location.ToVector2() + tile.Size.ToVector2() * 0.5f;
                    gd.ScissorRectangle = tile;
                    batch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.LinearClamp,
                        DepthStencilState.None, GameMain.ScissorTestEnable);
                    int drawn = 0;
                    for (int j = 0; j < cloud.layers.Count; j++)
                        drawn += cloud.layers[j].Draw(batch, middle, radius, cloud.elapsed, cloud.VisualScale, j);
                    batch.End();
                    particleCount += drawn;
                    if (drawn > 0) BuildMesh(cloud, cam, middle, radius);
                }
            }
            finally
            {
                gd.SetRenderTargets(targets);
                gd.Viewport = viewport;
                gd.ScissorRectangle = scissor;
            }
        }

        private static void BuildMesh(SmokeScreen cloud, Camera cam, Vector2 middle, float radius)
        {
            const int segments = 48;
            bearings.Clear();
            for (int i = 0; i <= segments; i++) bearings.Add(MathHelper.TwoPi * i / segments);
            foreach (var face in cloud.particleFaces)
            {
                AddBearing(face.A);
                AddBearing(face.B);
            }
            bearings.Sort();
            int required = used + bearings.Count * 9;
            if (vertices.Length < required) Array.Resize(ref vertices, Math.Max(required, vertices.Length * 2));
            float reach = cloud.SurfaceRadius;
            float solid = cloud.CurrentRadius * (reach > cloud.CurrentRadius ? 1.02f : 0.80f);
            solid = Math.Min(solid, reach * 0.98f);
            float opacity = Math.Min(1, cloud.CurrentRadius * cam.Zoom / 45);
            Vector2 source = cloud.item.DrawPosition;
            Vector2 local = cloud.item.Position;
            Rectangle? room = cloud.item.CurrentHull?.Rect;
            var centerVertex = Vertex(Vector2.Zero, 0);
            for (int j = 1; j < bearings.Count; j++)
            {
                if (bearings[j] <= bearings[j - 1]) continue;
                Vector2 a = DirectionAt(bearings[j - 1]), b = DirectionAt(bearings[j]);
                float ra = RoomLimit(a), rb = RoomLimit(b);
                foreach (var f in cloud.particleFaces)
                {
                    if (!f.Covers(a + b)) continue;
                    float limit = Math.Max(0, f.Distance - 1);
                    ra = Math.Min(ra, limit / Math.Max(0.000001f, Vector2.Dot(f.Normal, a)));
                    rb = Math.Min(rb, limit / Math.Max(0.000001f, Vector2.Dot(f.Normal, b)));
                }
                var innerA = Vertex(a, Math.Min(ra, solid));
                var innerB = Vertex(b, Math.Min(rb, solid));
                Triangle(centerVertex, innerA, innerB);
                if (ra > solid || rb > solid)
                {
                    var outerA = Vertex(a, ra);
                    var outerB = Vertex(b, rb);
                    Triangle(innerA, outerA, outerB);
                    Triangle(innerA, outerB, innerB);
                }
            }

            float RoomLimit(Vector2 dir)
            {
                if (room is not Rectangle r) return reach;
                float x = dir.X > 0 ? r.Right - local.X : local.X - r.Left;
                float y = dir.Y > 0 ? r.Y - local.Y : local.Y - (r.Y - r.Height);
                return Math.Clamp(Math.Min(x / Math.Max(1e-6f, Math.Abs(dir.X)),
                    y / Math.Max(1e-6f, Math.Abs(dir.Y))), 0, reach);
            }
            VertexPositionColorTexture Vertex(Vector2 dir, float distance)
            {
                Vector2 delta = dir * distance;
                Vector2 screen = cam.WorldToScreen(source + delta);
                Vector2 uv = (middle + new Vector2(delta.X, -delta.Y) * (radius / cloud.CurrentRadius)) / AtlasSize;
                float fade = Math.Clamp((reach - distance) / Math.Max(0.001f, reach - solid), 0, 1);
                // Barotrauma Color multiplication changes alpha only. The atlas uses premultiplied color.
                byte weight = (byte)(255 * opacity * fade);
                return new VertexPositionColorTexture(new Vector3(screen, 0), new Color(weight, weight, weight, weight), uv);
            }
            static void AddBearing(Vector2 d)
            {
                float angle = MathF.Atan2(d.Y, d.X);
                bearings.Add(angle < 0 ? angle + MathHelper.TwoPi : angle);
            }
            static Vector2 DirectionAt(float angle) => angle >= MathHelper.TwoPi ? Vector2.UnitX :
                new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        }

        private static void Triangle(VertexPositionColorTexture a, VertexPositionColorTexture b, VertexPositionColorTexture c)
        {
            vertices[used++] = a;
            vertices[used++] = b;
            vertices[used++] = c;
        }

        internal static void Composite(Camera cam, SpriteBatch batch)
        {
            if (!Any) return;
            if (used > 0 && effect != null)
            {
                var gd = batch.GraphicsDevice;
                gd.BlendState = compositeBlend;
                gd.DepthStencilState = DepthStencilState.None;
                gd.RasterizerState = RasterizerState.CullNone;
                gd.SamplerStates[0] = SamplerState.LinearClamp;
                effect.Projection = Matrix.CreateOrthographicOffCenter(0, gd.Viewport.Width, gd.Viewport.Height, 0, 0, 1);
                effect.CurrentTechnique.Passes[0].Apply();
                gd.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, used / 3);
            }
            if (HumanAIController.DebugAI) DrawDiagnostics(cam, batch, visible.Count, particleCount);
        }
    }
}
