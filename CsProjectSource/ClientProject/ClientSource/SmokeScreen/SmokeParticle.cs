using Barotrauma.Particles;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    private readonly List<SmokeParticle> layers = [];
    private readonly List<Face> particleFaces = [];
    private float VisualScale => float.IsFinite(ParticleScale) ? Math.Clamp(ParticleScale, 0, 8) : 1;
    // A feather outside the light silhouette is cosmetic only. Query walls
    // through the entire feather without enlarging the light, LOS or AI disk.
    private float SurfaceRadius => CurrentRadius * (1 + Math.Clamp((VisualScale - 1) * 0.25f, 0, 0.3f));

    partial void LoadParticles(ContentXElement element)
    {
        foreach (var child in element.Elements())
        {
            if (child.NameAsIdentifier() != "smokeparticle") continue;
            layers.Add(new SmokeParticle(child));
            if (layers.Count == 8) break;
        }
        if (layers.Count == 0) layers.Add(new SmokeParticle(null));
    }

    private sealed class SmokeParticle
    {
        private readonly Identifier identifier;
        private readonly Color tint;
        private readonly int count;
        private readonly float animation, rotation, distribution, start, end, rise, alpha, scale;

        internal SmokeParticle(ContentXElement? element)
        {
            float Read(string name, float fallback, float min, float max)
            {
                float value = element?.GetAttributeFloat(name, fallback) ?? fallback;
                return float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
            }
            identifier = element?.GetAttributeIdentifier("identifier", "smoke") ?? "smoke".ToIdentifier();
            Color color = element?.GetAttributeColor("color", new Color(122, 136, 144)) ?? new Color(122, 136, 144);
            tint = new Color(color.R, color.G, color.B);
            count = Math.Clamp(element?.GetAttributeInt("count", 40) ?? 40, 0, 256);
            animation = Read("animationspeed", 0.42f, 0, 20);
            rotation = Read("rotationspeed", 0.06f, -20, 20);
            distribution = Read("distributionradius", 0.74f, 0, 2);
            start = Read("startscale", 1.1f, 0, 8);
            end = Read("endscale", 1.5f, 0, 8);
            rise = Read("risespeed", 0.2f, -4, 4);
            alpha = Read("alpha", 1, 0, 1) * (color.A / 255f);
            scale = Read("scale", 1, 0, 8);
        }

        internal int Draw(SpriteBatch batch, Vector2 center, float radius, float elapsed, float multiplier, int layer)
        {
            if (count == 0 || alpha <= 0 || scale <= 0) return 0;
            var sprite = ParticleManager.FindPrefab(identifier)?.Sprites.FirstOrDefault()
                ?? ParticleManager.FindPrefab("smoke")?.Sprites.FirstOrDefault();
            if (sprite == null) return 0;
            var sheet = sprite as SpriteSheet;
            int width = sheet?.FrameSize.X ?? sprite.SourceRect.Width;
            if (width <= 0) return 0;
            int drawn = 0;
            for (int i = 0; i < count; i++)
            {
                float phase = (elapsed * animation + (i + 0.5f) * 0.618034f + layer * 0.37f) % 1;
                float angle = i * 2.4f + elapsed * rotation + layer * 1.7f;
                float distance = MathF.Sqrt((i + 0.5f) / count) * distribution;
                Vector2 offset = new(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance + (0.5f - phase) * rise);
                float size = MathHelper.Lerp(start, end, phase) * scale * multiplier * radius / width;
                if (size <= 0) continue;
                var pos = center + offset * radius;
                var color = tint;
                color.A = (byte)(255 * MathF.Sin(phase * MathHelper.Pi) * alpha);
                if (sheet != null)
                    sheet.Draw(batch, (int)(phase * sheet.FrameCount), pos, color, sprite.Origin, angle, new Vector2(size));
                else
                    sprite.Draw(batch, pos, color, sprite.Origin, angle, new Vector2(size));
                drawn++;
            }
            return drawn;
        }
    }
}
