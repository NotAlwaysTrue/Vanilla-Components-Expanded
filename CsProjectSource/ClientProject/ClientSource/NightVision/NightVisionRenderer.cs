using Microsoft.Xna.Framework.Graphics;
using VanillaComponentsExpanded;

namespace VCE_NightVision;

internal static class NightVisionRenderer
{
    private const float MeterRadius = 50f;

    private readonly record struct Settings(Color? PhosphorColor, float? FixedGain, float Noise, float GrainSize,
        float Scanline, float ScanlineWidth, float Vignette, float Lens, float FadeTime, float Ambient,
        ThermalDisplay Mode, Color LineColor, float ThermalStrength, float LineThickness)
    {
        internal Settings(NightVision nv) : this(nv.Color, nv.Gain,
            nv.Noise, ClampWidth(nv.GrainSize, 1f, 16f, 1f), nv.Scanline, ClampWidth(nv.ScanlineWidth, 0.5f, 12f, 1f),
            nv.Vignette, nv.Lens, nv.FadeTime, nv.AmbientBoost, nv.ThermalMode,
            nv.ThermalLineColor, nv.ThermalStrength * nv.ThermalBlend * nv.ThermalLineColor.A / 255f,
            ClampWidth(nv.ThermalLineThickness, 1f, 12f, 2f))
        { }

        internal bool DrawThermal => ThermalStrength > 0 && Mode is ThermalDisplay.Edge or ThermalDisplay.Full;

        private static float ClampWidth(float value, float min, float max, float defaultValue) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : defaultValue;
    }

    private static readonly NightVisionThermal thermal = new();
    private static GraphicsDevice? device;
    private static Effect? effect;
    private static BlendState? lightFloorBlend;
    private static RenderTarget2D? exposure;
    private static RenderTarget2D? exposureBuffer;
    private static bool hasExposure;
    private static float frameTime;
    private static bool fallback;
    private static NightVision? activeDevice;
    private static Settings settings;
    private static float blend;

    internal static void Prepare(GameScreen screen, GraphicsDevice graphics, double dt)
    {
        var nv = activeDevice = NightVision.ForControlledCharacter();
        if (nv == null && blend == 0) return;
        frameTime = Math.Clamp((float)dt, 0f, 0.25f);
        if (nv != null) settings = new(nv);
        float step = settings.FadeTime > 0 ? (float)dt / settings.FadeTime : 1;
        blend = Math.Clamp(blend + (nv == null ? -step : step), 0, 1);
        if (blend == 0)
        {
            thermal.Dispose();
            hasExposure = false;
            return;
        }
        if (graphics != device || effect == null || effect.IsDisposed)
        {
            thermal.Dispose();
            ReleaseExposure();
            effect?.Dispose();
            lightFloorBlend?.Dispose();
            lightFloorBlend = new BlendState
            {
                ColorSourceBlend = Blend.One,
                ColorDestinationBlend = Blend.One,
                ColorBlendFunction = BlendFunction.Max,
                ColorWriteChannels = ColorWriteChannels.Red | ColorWriteChannels.Green | ColorWriteChannels.Blue
            };
            device = graphics;
            try
            {
                using var stream = typeof(NightVisionRenderer).Assembly.GetManifestResourceStream("VCE.NightVision.mgfx")
                    ?? throw new InvalidDataException("Missing embedded night vision shader.");
                using var bytes = new BinaryReader(stream);
                effect = new Effect(graphics, bytes.ReadBytes((int)stream.Length));
                fallback = false;
            }
            catch (Exception ex)
            {
                Barotrauma.DebugConsole.ThrowError("VCE night vision shader could not load. Using fallback rendering.", ex);
                effect = screen.MonochromeEffect.Clone();
                fallback = true;
            }
        }
        if (fallback || !settings.DrawThermal) thermal.Dispose();
    }

    internal static void ApplyLightFloor(SpriteBatch batch)
    {
        if (blend <= 0 || settings.Ambient <= 0 || !VCEPlugin.NightVisionAmbient.Value) return;

        float floor = Math.Clamp(settings.Ambient * blend, 0, 1);
        var area = batch.GraphicsDevice.Viewport.Bounds;
        batch.Begin(blendState: lightFloorBlend);
        try { batch.Draw(GUI.WhiteTexture, area, new Color(floor, floor, floor)); }
        finally { batch.End(); }
    }

    internal static RenderTarget2D Composite(GameScreen screen, SpriteBatch batch)
    {
        var scene = screen.renderTargetFinal;
        if (blend <= 0 || effect == null) return scene;
        if (fallback && !settings.PhosphorColor.HasValue) return scene;
        var graphics = batch.GraphicsDevice;
        var viewport = graphics.Viewport;
        var view = new Rectangle(0, 0, scene.Width, scene.Height);
        if (!fallback && settings.DrawThermal && activeDevice is { } nv)
        {
            thermal.Prepare(graphics, batch, screen.Cam, nv, scene.Width, scene.Height);
        }
        var parameters = effect.Parameters;
        if (fallback)
        {
            // The stock shader takes luminance weights.
            parameters["monoColor"]?.SetValue(new Vector3(0.299f, 0.587f, 0.114f) * (settings.FixedGain ?? 1.5f));
        }
        else
        {
            parameters["Pixel"].SetValue(new Vector2(1f / scene.Width, 1f / scene.Height));
            parameters["GrainSeed"].SetValue(GrainSeed(Timing.TotalTimeUnpaused));
            parameters["PhosphorColor"].SetValue(settings.PhosphorColor.GetValueOrDefault().ToVector3());
            parameters["UsePhosphorColor"].SetValue(settings.PhosphorColor.HasValue ? 1f : 0f);
            parameters["FixedGain"].SetValue(settings.FixedGain ?? -1f);
            parameters["Noise"].SetValue(settings.Noise);
            parameters["GrainSize"].SetValue(settings.GrainSize);
            parameters["Scanline"].SetValue(settings.Scanline);
            parameters["ScanlineWidth"].SetValue(settings.ScanlineWidth);
            parameters["Vignette"].SetValue(settings.Vignette);
            parameters["Lens"].SetValue(settings.PhosphorColor.HasValue ? settings.Lens : 0f);
            parameters["Blend"].SetValue(blend);
            parameters["LineColor"].SetValue(settings.LineColor.ToVector3());
            var mask = thermal.Mask;
            parameters["Thermal"].SetValue(mask != null ? settings.ThermalStrength : 0);
            parameters["ThermalMask"].SetValue(mask);
            if (mask != null)
            {
                var uv = thermal.GetMaskUvTransform(screen.Cam.Transform);
                parameters["ThermalUvX"].SetValue(new Vector3(uv.M11, uv.M21, uv.M41));
                parameters["ThermalUvY"].SetValue(new Vector3(uv.M12, uv.M22, uv.M42));
                parameters["ThermalLineThickness"].SetValue(settings.LineThickness);
                parameters["ThermalFill"].SetValue(settings.Mode == ThermalDisplay.Full ? 1f : 0f);
            }
        }

        var scissor = graphics.ScissorRectangle;
        var oldBlend = graphics.BlendState;
        var oldDepth = graphics.DepthStencilState;
        var oldRasterizer = graphics.RasterizerState;
        var sampler = graphics.SamplerStates[0];
        var maskSampler = graphics.SamplerStates[1];
        var exposureSampler = graphics.SamplerStates[2];
        var exposureTexture = graphics.Textures[2];
        try
        {
            if (!fallback)
            {
                if (settings.FixedGain.HasValue)
                {
                    hasExposure = false;
                    parameters["ExposureTexture"].SetValue(scene);
                }
                else
                {
                    MeasureExposure(graphics, batch, scene, effect, PlayerInput.LatestMousePosition, screen.Cam.Transform);
                }
            }

            // DrawMap has finished using this full-size intermediate and is about to present the world.
            graphics.SetRenderTarget(screen.renderTarget);
            batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, null, null, effect);
            try { batch.Draw(scene, view, Color.White); }
            finally { batch.End(); }
            if (fallback && blend < 1)
            {
                batch.Begin();
                try { batch.Draw(scene, view, Color.White * (1 - blend)); }
                finally { batch.End(); }
            }
        }
        finally
        {
            graphics.SetRenderTarget(null);
            graphics.Viewport = viewport;
            graphics.Textures[1] = null;
            graphics.SamplerStates[0] = sampler;
            graphics.SamplerStates[1] = maskSampler;
            graphics.SamplerStates[2] = exposureSampler;
            graphics.Textures[2] = exposureTexture;
            graphics.BlendState = oldBlend;
            graphics.DepthStencilState = oldDepth;
            graphics.RasterizerState = oldRasterizer;
            graphics.ScissorRectangle = scissor;
        }
        return screen.renderTarget;
    }

    private static void MeasureExposure(GraphicsDevice graphics, SpriteBatch batch, Texture2D scene, Effect shader,
        Vector2 mousePosition, Matrix cameraTransform)
    {
        if (exposure is { IsDisposed: true } || exposureBuffer is { IsDisposed: true }) ReleaseExposure();
        exposure ??= new RenderTarget2D(graphics, 1, 1);
        exposureBuffer ??= new RenderTarget2D(graphics, 1, 1);
        var sceneSize = new Vector2(scene.Width, scene.Height);
        var meterUv = (mousePosition + new Vector2(0.5f)) / sceneSize;
        float radiusPixels = MeterRadius * new Vector2(cameraTransform.M11, cameraTransform.M12).Length();
        shader.Parameters["MeterUv"].SetValue(Vector2.Clamp(meterUv, Vector2.Zero, Vector2.One));
        shader.Parameters["MeterRadiusUv"].SetValue(new Vector2(radiusPixels) / sceneSize);
        shader.Parameters["ExposureTexture"].SetValue(hasExposure ? exposure : scene);
        shader.Parameters["ExposureDeltaTime"].SetValue(hasExposure ? frameTime : -1f);
        shader.CurrentTechnique = shader.Techniques["MeasureExposure"];
        graphics.SetRenderTarget(exposureBuffer);
        batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, effect: shader);
        try { batch.Draw(scene, new Rectangle(0, 0, 1, 1), Color.White); }
        finally { batch.End(); }

        (exposure, exposureBuffer) = (exposureBuffer, exposure);
        hasExposure = true;
        shader.Parameters["ExposureTexture"].SetValue(exposure);
        shader.CurrentTechnique = shader.Techniques["NightVision"];
    }

    private static Vector3 GrainSeed(double time)
    {
        // Mix the whole simulation tick before converting it to normalized shader inputs.
        unchecked
        {
            uint tick = (uint)(long)Math.Round(time / Timing.Step);
            uint state = tick * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4)) ^ state) * 277803737u;
            uint hash = (word >> 22) ^ word;
            return new Vector3((hash & 1023) / 1024f, ((hash >> 10) & 2047) / 2048f, (hash >> 21) / 2048f);
        }
    }

    private static void ReleaseExposure()
    {
        exposure?.Dispose();
        exposureBuffer?.Dispose();
        exposure = exposureBuffer = null;
        hasExposure = false;
    }

    internal static void Reset()
    {
        activeDevice = null;
        effect?.Dispose();
        effect = null;
        lightFloorBlend?.Dispose();
        lightFloorBlend = null;
        device = null;
        thermal.Dispose();
        ReleaseExposure();
        blend = 0;
    }
}
