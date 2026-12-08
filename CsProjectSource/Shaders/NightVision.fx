// SpriteBatch supplies the vertex shader and projection for the current viewport.
#if OPENGL
#define PIXEL_PROFILE ps_3_0
#define COLOR_TARGET COLOR0
#else
#define PIXEL_PROFILE ps_4_0
#define COLOR_TARGET SV_Target
#endif

#if OPENGL
sampler Scene : register(s0);
texture ThermalMask;
texture ExposureTexture;
#define SAMPLE_SCENE(uv) tex2D(Scene, uv)
#define SAMPLE_MASK(uv) tex2D(Mask, uv)
#define SAMPLE_EXPOSURE(uv) tex2D(Exposure, uv)
#else
Texture2D SceneTexture : register(t0);
Texture2D ThermalMask : register(t1);
Texture2D ExposureTexture : register(t2);
sampler Scene : register(s0) = sampler_state
{
    Texture = <SceneTexture>;
};
#define SAMPLE_SCENE(uv) SceneTexture.Sample(Scene, uv)
#define SAMPLE_MASK(uv) ThermalMask.Sample(Mask, uv)
#define SAMPLE_EXPOSURE(uv) ExposureTexture.Sample(Exposure, uv)
#endif
sampler Mask : register(s1) = sampler_state
{
    Texture = <ThermalMask>;
    MinFilter = Linear;
    MagFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};
sampler Exposure : register(s2) = sampler_state
{
    Texture = <ExposureTexture>;
    MinFilter = Point;
    MagFilter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};
float2 Pixel, MeterUv, MeterRadiusUv, ExposureRange;
float Noise, GrainSize, Scanline, ScanlineWidth, Vignette, Lens, Thermal;
float ExposureDeltaTime, MeterTargetLuminance, UsePhosphorColor, ThermalLineThickness, ThermalFill;
float ColorFilterRatio;
float3 ThermalUvX, ThermalUvY;
float3 PhosphorColor, LineColor, GrainSeed;
static const float LowLightStart = 2.584962501; // log2(6)
static const float LowLightEnd = 4;            // log2(16)
static const float InnerHaloSpread = 6;
static const float OuterHaloSpread = 12;
static const float InnerHaloStrength = 0.38;
static const float OuterHaloStrength = 0.13;

float luminance(float3 color)
{
    return dot(color, float3(0.299, 0.587, 0.114));
}
float2 lensUv(float2 center, float radiusSquared)
{
    return saturate(0.5 + center * (0.5 + 0.04 * Lens * radiusSquared));
}

// Store a 16-bit exposure value on ordinary RGBA8 targets on both graphics backends.
float4 encodeExposure(float ev)
{
    float span = max(ExposureRange.y - ExposureRange.x, 1e-6);
    float packed = floor(saturate((ev - ExposureRange.x) / span) * 65535 + 0.5);
    float high = floor(packed / 256);
    return float4(high / 255, (packed - high * 256) / 255, 0, 1);
}

float readExposure()
{
    float2 encoded = SAMPLE_EXPOSURE(float2(0.5, 0.5)).rg;
    return lerp(ExposureRange.x, ExposureRange.y, dot(encoded, float2(65280.0 / 65535.0, 255.0 / 65535.0)));
}

float4 MeterPixel(float4 position : SV_Position, float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR_TARGET
{
    float sum = 0;
    float count = 0;
    // Sample a disk and omit taps outside the viewport rather than weighing its edge multiple times.
    [unroll] for (int y = -2; y <= 2; y++)
    {
        [unroll] for (int x = -2; x <= 2; x++)
        {
            if (x * x + y * y > 6)
                continue;
            float2 tap = MeterUv + 0.4 * float2(x, y) * MeterRadiusUv;
            float visible = all(abs(tap - 0.5) <= 0.5) ? 1.0 : 0.0;
            float2 center = tap * 2 - 1;
            sum += visible * luminance(SAMPLE_SCENE(lensUv(center, dot(center, center))).rgb);
            count += visible;
        }
    }
    float measured = sum / max(1, count);
    float targetLuminance = MeterTargetLuminance < 0
        ? lerp(0.14, 0.24, smoothstep(0.08, 0.55, measured))
        : MeterTargetLuminance;
    float desired = targetLuminance > 0
        ? clamp(log2(targetLuminance / max(measured, 1.0 / 1024)), ExposureRange.x, ExposureRange.y)
        : ExposureRange.x;
    if (ExposureDeltaTime < 0)
        return encodeExposure(desired);

    float previous = readExposure();
    float speed = desired < previous ? 8.0 : 2.4;
    return encodeExposure(lerp(previous, desired, 1 - exp(-speed * ExposureDeltaTime)));
}

float maskEdge(float2 uv, float2 dx, float2 dy)
{
    float a = SAMPLE_MASK(uv - dx).a;
    float b = SAMPLE_MASK(uv + dx).a;
    float c = SAMPLE_MASK(uv - dy).a;
    float d = SAMPLE_MASK(uv + dy).a;
    return max(max(a, b), max(c, d)) - min(min(a, b), min(c, d));
}

float grainHash(float2 cell, float3 phase)
{
    float3 seed = frac(float3(cell.xyx) * float3(0.1019, 0.1137, 0.0973) + phase);
    seed += dot(seed, seed.yzx + 31.32);
    return frac((seed.x + seed.y) * seed.z);
}

float phosphorIntensity(float sceneLuminance, float gain, float lowLight, float radiusSquared, float2 uv)
{
    float signal = sceneLuminance * gain + 0.01 * lowLight;
    float value = pow(saturate(signal / (1 + signal)), lerp(1, 0.9, lowLight));
    float2 pixelCenter = uv / Pixel;
    if (Noise > 0)
    {
        float2 grainGrid = pixelCenter / GrainSize;
        float2 rotatedGrid = float2(dot(grainGrid, float2(0.8, 0.6)), dot(grainGrid, float2(-0.6, 0.8)));
        // Two rotated, independently seeded grids give a zero-centered signal with fewer visible blocks.
        float grain = grainHash(floor(grainGrid), GrainSeed) -
                      grainHash(floor(rotatedGrid + 0.5), frac(GrainSeed.yzx + float3(0.31, 0.57, 0.73)));
        value += grain * Noise;
    }
    if (Scanline > 0)
    {
        // Integrate the dark stripe over one output pixel so fractional widths do not alias.
        float2 pixelEdges = pixelCenter.y + float2(-0.5, 0.5);
        float2 periods = floor(pixelEdges / (2 * ScanlineWidth));
        float2 darkCoverage =
            periods * ScanlineWidth + clamp(pixelEdges - (2 * periods + 1) * ScanlineWidth, 0, ScanlineWidth);
        value *= 1 - saturate(Scanline) * saturate(darkCoverage.y - darkCoverage.x);
    }
    return saturate(value * saturate(1 - Vignette * radiusSquared));
}

// Keep SpriteBatch's full output signature so DirectX reads UVs from register 2.
float4 NightPixel(float4 position : SV_Position, float4 color : COLOR0, float2 uv : TEXCOORD0) : COLOR_TARGET
{
    float2 center = uv * 2 - 1;
    float r2 = dot(center, center);
    float2 sampleUV = lensUv(center, r2);
    float3 sceneColor = SAMPLE_SCENE(sampleUV).rgb;
    float peak = max(max(sceneColor.r, sceneColor.g), sceneColor.b);
    float ev = readExposure();
    float gain = min(exp2(ev), 3.402823466e38);
    float lowLight = smoothstep(LowLightStart, LowLightEnd, ev);

    float3 result;
    [branch] if (UsePhosphorColor > 0)
    {
        float3 filterColor = PhosphorColor;
        [branch] if (ColorFilterRatio < 1)
        {
            // Normalize scene RGB so both colors use the same amplified intensity and grain.
            float3 sceneHue = peak > 0 ? sceneColor / peak : float3(1, 1, 1);
            filterColor = lerp(sceneHue, PhosphorColor, ColorFilterRatio);
        }
        result = phosphorIntensity(luminance(sceneColor), gain, lowLight, r2, uv) * filterColor;
    }
    else
    {
        // Limit the common multiplier before clipping any channel, preserving the scene hue.
        result = sceneColor * min(gain, rcp(max(peak, 1e-6)));
    }
    if (Thermal > 0)
    {
        float3 sceneUv = float3(sampleUV, 1);
        float2 maskUV = float2(dot(sceneUv, ThermalUvX), dot(sceneUv, ThermalUvY));
        if (all(abs(maskUV - 0.5) <= 0.5))
        {
            if (ThermalFill > 0.5)
            {
                result = lerp(result, LineColor, SAMPLE_MASK(maskUV).a * saturate(Thermal));
            }
            else
            {
                float radius = 0.5 * ThermalLineThickness;
                float2 dx = Pixel.x * float2(ThermalUvX.x, ThermalUvY.x);
                float2 dy = Pixel.y * float2(ThermalUvX.y, ThermalUvY.y);
                float edge = maskEdge(maskUV, radius * dx, radius * dy);
                float core = smoothstep(0.03, 0.55, edge);
                float innerRadius = radius + InnerHaloSpread;
                float outerRadius = radius + OuterHaloSpread;
                float inner = smoothstep(0.02, 1.0, maskEdge(maskUV, innerRadius * dx, innerRadius * dy));
                float outer = smoothstep(0.02, 1.0, maskEdge(maskUV, outerRadius * dx, outerRadius * dy));
                float halo = (InnerHaloStrength * inner + OuterHaloStrength * outer) * (1 - core);
                result += LineColor * (core * Thermal + saturate(Thermal) * halo);
            }
        }
    }
    return float4(saturate(result), 1);
}

technique NightVision
{
    pass P0
    {
        PixelShader = compile PIXEL_PROFILE NightPixel();
    }
}
technique MeasureExposure
{
    pass P0
    {
        PixelShader = compile PIXEL_PROFILE MeterPixel();
    }
}
