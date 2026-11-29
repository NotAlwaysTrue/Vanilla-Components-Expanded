using System.Diagnostics;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_NightVision;

internal sealed class NightVisionThermal : IDisposable
{
    private const int MaxMaskDimension = 1920;
    private readonly List<(Character Target, float Distance)> candidates = new();
    private double nextRefresh;
    private int currentRefreshRate;
    private Character? observer;
    private ThermalSettings? source;
    private Point sceneSize;
    private Matrix maskCameraTransform;
    private RenderTarget2D? mask;
    private bool hasCoverage;
    internal RenderTarget2D? Mask => hasCoverage ? mask : null;

    internal void Prepare(GraphicsDevice graphics, SpriteBatch batch, Camera cam, ThermalSettings settings, int sceneWidth, int sceneHeight)
    {
        var user = Character.Controlled;
        if (user == null) { Dispose(); return; }
        var size = new Point(sceneWidth, sceneHeight);
        bool sceneChanged = observer != user || source != settings || sceneSize != size;
        double renderTime = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (!ShouldRefresh(renderTime, settings.RefreshRate, sceneChanged || (Mask is { IsDisposed: true }))) return;

        observer = user;
        source = settings;
        sceneSize = size;
        RefreshTargets(user, cam, settings, sceneWidth, sceneHeight);
        hasCoverage = false;
        if (candidates.Count == 0) return;

        var view = graphics.Viewport;
        float scale = Math.Min(0.5f, (float)MaxMaskDimension / Math.Max(sceneWidth, sceneHeight));
        int width = Math.Max(1, (int)MathF.Ceiling(sceneWidth * scale));
        int height = Math.Max(1, (int)MathF.Ceiling(sceneHeight * scale));
        if (mask == null || mask.IsDisposed || mask.Width != width || mask.Height != height)
        {
            mask?.Dispose();
            mask = new RenderTarget2D(graphics, width, height);
        }
        maskCameraTransform = cam.Transform;
        var transform = maskCameraTransform * Matrix.CreateScale((float)width / sceneWidth, (float)height / sceneHeight, 1);
        var previous = graphics.GetRenderTargets();
        var scissor = graphics.ScissorRectangle;
        var blend = graphics.BlendState;
        var depth = graphics.DepthStencilState;
        var rasterizer = graphics.RasterizerState;
        // Native tint and wearable clipping effects can bind up to three textures.
        var samplers = (graphics.SamplerStates[0], graphics.SamplerStates[1], graphics.SamplerStates[2]);
        var textures = (graphics.Textures[0], graphics.Textures[1], graphics.Textures[2]);
        try
        {
            graphics.SetRenderTarget(mask);
            graphics.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Texture, samplerState: SamplerState.LinearClamp, transformMatrix: transform);
            try { DrawMask(batch, cam, settings); }
            finally { batch.End(); }
        }
        finally
        {
            graphics.SetRenderTargets(previous);
            graphics.Viewport = view;
            graphics.BlendState = blend;
            graphics.DepthStencilState = depth;
            graphics.RasterizerState = rasterizer;
            (graphics.SamplerStates[0], graphics.SamplerStates[1], graphics.SamplerStates[2]) = samplers;
            (graphics.Textures[0], graphics.Textures[1], graphics.Textures[2]) = textures;
            graphics.ScissorRectangle = scissor;
        }
    }

    private bool ShouldRefresh(double renderTime, int refreshRate, bool force)
    {
        if (force || currentRefreshRate != refreshRate)
        {
            currentRefreshRate = refreshRate;
            nextRefresh = renderTime;
        }
        if (renderTime < nextRefresh) return false;

        // Advance on the original cadence and drop intervals missed between render frames.
        double intervals = Math.Floor((renderTime - nextRefresh) * refreshRate) + 1;
        nextRefresh += intervals / refreshRate;
        return true;
    }

    internal Matrix GetMaskUvTransform(Matrix cameraTransform)
    {
        if (cameraTransform == maskCameraTransform) return Matrix.Identity;

        // Convert current scene UVs to the camera projection used when the cached mask was drawn.
        return Matrix.CreateScale(sceneSize.X, sceneSize.Y, 1) * Matrix.Invert(cameraTransform) * maskCameraTransform *
            Matrix.CreateScale(1f / sceneSize.X, 1f / sceneSize.Y, 1);
    }

    private void RefreshTargets(Character user, Camera cam, ThermalSettings settings, int sceneWidth, int sceneHeight)
    {
        candidates.Clear();
        if (settings.ForceDraw)
        {
            foreach (var target in Character.CharacterList)
            {
                if (IsEligible(target, settings)) candidates.Add((target, 0f));
            }
            return;
        }

        int limit = settings.MaxTargets;
        if (limit == 0) return;

        var userPosition = user.WorldPosition;
        float rangeSquared = settings.Range * settings.Range;
        const int margin = 200;
        foreach (var target in Character.CharacterList)
        {
            if (target == user || !IsEligible(target, settings)) continue;
            float distance = Vector2.DistanceSquared(userPosition, target.WorldPosition);
            if (distance > rangeSquared) continue;
            Vector2 screen = cam.WorldToScreen(target.WorldPosition);
            if (screen.X < -margin || screen.Y < -margin || screen.X > sceneWidth + margin || screen.Y > sceneHeight + margin) continue;
            candidates.Add((target, distance));
        }
        candidates.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        if (candidates.Count > limit) candidates.RemoveRange(limit, candidates.Count - limit);
    }

    private static bool IsEligible(Character target, ThermalSettings settings)
    {
        if (target.Removed) return false;
        if (settings.ForceDraw) return !target.IsDead;
        return target.Enabled && !target.Params.HideInThermalGoggles &&
               !target.InDetectable && (!target.IsDead || settings.ShowDead);
    }

    private void DrawMask(SpriteBatch batch, Camera cam, ThermalSettings settings)
    {
        foreach (var (target, _) in candidates)
        {
            if (!IsEligible(target, settings) || target.AnimController is not { } animation) continue;
            bool drawDisabledBody = settings.ForceDraw && !target.Enabled;
            foreach (var limb in animation.Limbs)
            {
                if (limb.IsSevered || limb.body is not { } body ||
                    (!body.Enabled && !drawDisabledBody) || limb.ActiveSprite is not { } sprite) continue;
                var inheritHiding = limb.Params.InheritHiding;
                if (!body.Enabled || (settings.ForceDraw && limb.Alpha <= 0f))
                {
                    // PhysicsBody.Draw skips disabled bodies. Draw their sprite without enabling physics.
                    DrawForcedBody(batch, limb, sprite);
                }
                else if (HidesBodySprite(limb) ||
                    (inheritHiding != LimbType.None && animation.GetLimb(inheritHiding) is { } parent && HidesBodySprite(parent)))
                {
                    // Preserve body coverage where the native wearable pass hides a limb.
                    limb.body.Draw(batch, sprite, Color.White, scale: limb.Scale * limb.TextureScale,
                        mirrorX: limb.Params.MirrorHorizontally, mirrorY: limb.Params.MirrorVertically);
                }
                limb.Draw(batch, cam, Color.White, disableDeformations: true);
                hasCoverage = true;
            }
        }
    }

    private static void DrawForcedBody(SpriteBatch batch, Limb limb, Sprite sprite)
    {
        var body = limb.body;
        body.UpdateDrawPosition();
        var position = body.DrawPosition;
        var effects = body.Dir == 1f ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
        if (limb.Params.MirrorHorizontally) effects ^= SpriteEffects.FlipHorizontally;
        if (limb.Params.MirrorVertically) effects |= SpriteEffects.FlipVertically;
        sprite.Draw(batch, new Vector2(position.X, -position.Y), Color.White, sprite.Origin,
            -body.DrawRotation, limb.Scale * limb.TextureScale, effects);
    }

    private static bool HidesBodySprite(Limb limb)
    {
        if (limb.Hidden) return true;
        foreach (var wearable in limb.OtherWearables)
        {
            if (wearable.HideLimb) return true;
        }
        foreach (var wearable in limb.WearingItems)
        {
            if (wearable.IsActive && wearable.HideLimb) return true;
        }
        return false;
    }

    public void Dispose()
    {
        mask?.Dispose();
        mask = null;
        hasCoverage = false;
        candidates.Clear();
        observer = null;
        source = null;
        sceneSize = default;
        nextRefresh = 0;
        currentRefreshRate = 0;
    }
}
