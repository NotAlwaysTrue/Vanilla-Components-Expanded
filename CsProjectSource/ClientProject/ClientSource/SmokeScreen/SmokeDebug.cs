using Microsoft.Xna.Framework.Graphics;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    private static void DrawDiagnostics(Camera cam, SpriteBatch batch, int visible, int particles)
    {
        var viewport = batch.GraphicsDevice.Viewport;
        SmokeScreen? selected = null;
        float closest = float.MaxValue;
        batch.Begin();
        foreach (var cloud in clouds)
        {
            Vector2 origin = cam.WorldToScreen(cloud.item.DrawPosition);
            float radius = cloud.CurrentRadius * cam.Zoom;
            if (origin.X + radius < 0 || origin.Y + radius < 0 || origin.X - radius >= viewport.Width ||
                origin.Y - radius >= viewport.Height) continue;
            float distance = Vector2.DistanceSquared(PlayerInput.MousePosition, origin);
            if (distance < closest) { closest = distance; selected = cloud; }
            GUI.DrawRectangle(batch, origin - new Vector2(2), new Vector2(4), Color.Cyan, true);
            for (int i = 0; i < 48; i++)
            {
                float a = MathHelper.TwoPi * i / 48, b = MathHelper.TwoPi * (i + 1) / 48;
                Vector2 ray = new(MathF.Cos((a + b) * 0.5f), MathF.Sin((a + b) * 0.5f));
                bool blocked = cloud.buried;
                foreach (var face in cloud.faces)
                {
                    if (face.Covers(ray) && Vector2.Dot(ray, face.Normal) * cloud.CurrentRadius >= face.Distance)
                    {
                        blocked = true;
                        break;
                    }
                }
                Vector2 p = new(MathF.Cos(a), MathF.Sin(a)), q = new(MathF.Cos(b), MathF.Sin(b));
                GUI.DrawLine(batch, cam.WorldToScreen(cloud.item.DrawPosition + p * cloud.CurrentRadius),
                    cam.WorldToScreen(cloud.item.DrawPosition + q * cloud.CurrentRadius),
                    blocked ? Color.OrangeRed : Color.Cyan, width: 1.5f);
            }
            if (cloud.BlockLight && cloud.edges.Count > 0)
            {
                Vector2 shift = cloud.item.DrawPosition - cloud.item.Position;
                for (int i = 0; i < cloud.outline.Count; i++)
                    GUI.DrawLine(batch, cam.WorldToScreen(cloud.outline[i] + shift),
                        cam.WorldToScreen(cloud.outline[(i + 1) % cloud.outline.Count] + shift), Color.Gold, width: 1);
            }
        }
        if (selected is { } focus)
        {
            var label = new Vector2(84, viewport.Height - 144);
            GUI.DrawString(batch, label, $"Smoke  {visible}/{clouds.Count} visible    {particles} sprites    #{focus.item.ID}  R {focus.CurrentRadius:F0}  {focus.Duration - focus.elapsed:F1}s  x{focus.VisualScale:F2}",
                Color.White, Color.Black * 0.85f, 4, GUIStyle.SmallFont);
            GUI.DrawString(batch, label + new Vector2(0, 24), $"AI {focus.BlockAIVisibility}    LOS {focus.BlockVision}    Light {focus.BlockLight}    {focus.faces.Count} wall faces    {focus.edges.Count} edges",
                Color.White, Color.Black * 0.85f, 4, GUIStyle.SmallFont);
            GUI.DrawString(batch, label + new Vector2(0, 48), "Radius", Color.Cyan, Color.Black * 0.85f, 4, GUIStyle.SmallFont);
            GUI.DrawString(batch, label + new Vector2(82, 48), "Wall cut", Color.OrangeRed, Color.Black * 0.85f, 4, GUIStyle.SmallFont);
            GUI.DrawString(batch, label + new Vector2(178, 48), "Light boundary", Color.Gold, Color.Black * 0.85f, 4, GUIStyle.SmallFont);
        }
        batch.End();
    }
}
