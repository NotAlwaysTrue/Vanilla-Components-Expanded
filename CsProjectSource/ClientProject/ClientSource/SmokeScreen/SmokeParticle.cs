using Barotrauma.Lights;
using Barotrauma.Particles;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace VCE_Smoke;

public sealed partial class SmokeScreen
{
    private readonly List<ParticleEmitter> emitters = [];
    private readonly List<LinkedListNode<Particle>> particles = [];
    private readonly List<Face> particleFaces = [];
    private float VisualScale => float.IsFinite(ParticleScale) ? Math.Clamp(ParticleScale, 0, 8) : 1;
    private float particleReach;
    private Vector2 particleMin, particleMax;

    partial void LoadParticles(ContentXElement element)
    {
        foreach (var child in element.Elements())
        {
            if (child.NameAsIdentifier() != "particleemitter") continue;
            var emitter = new ParticleEmitter(child);
            emitters.Add(emitter);
            TryAddParticleEmitterByID(emitter);
        }

        // Keep an unconfigured SmokeScreen visible using a vanilla emitter too.
        if (emitters.Count == 0)
        {
            emitters.Add(new ParticleEmitter(new ContentXElement(element.ContentPackage,
                XElement.Parse("""<ParticleEmitter particle="smoke" particlespersecond="12" scalemin="4" scalemax="6" />"""))));
        }
        source = new WeakReference<SmokeScreen>(this);
        foreach (var emitter in emitters) sources.Add(emitter, source);
    }

    partial void EmitParticles(float deltaTime)
    {
        if (GameMain.ParticleManager == null || VisualScale <= 0 || CurrentRadius < 6) return;
        foreach (var emitter in emitters)
            emitter.Emit(deltaTime, item.WorldPosition, item.CurrentHull, sizeMultiplier: VisualScale);
    }

    // Native particles may have their own sub-emitters. Associate those with
    // the same wall clip without keeping their pooled particles or cloud alive.
    private static readonly ConditionalWeakTable<ParticleEmitter, WeakReference<SmokeScreen>> sources = new();
    private WeakReference<SmokeScreen>? source;

    [HarmonyPatch(typeof(ParticleEmitter), nameof(ParticleEmitter.Emit),
        [typeof(float), typeof(Vector2), typeof(Hull), typeof(float), typeof(float), typeof(float),
         typeof(float), typeof(float), typeof(Color?), typeof(ParticlePrefab), typeof(bool),
         typeof(Tuple<Vector2, Vector2>), typeof(Vector2)])]
    private static class EmissionScope
    {
        private static void Prefix(ParticleEmitter __instance, out SmokeScreen? __state)
        {
            __state = emitting;
            emitting = sources.TryGetValue(__instance, out var reference) && reference.TryGetTarget(out var cloud)
                && cloud.registered ? cloud : null;
        }

        private static void Finalizer(SmokeScreen? __state) => emitting = __state;
    }

    // The engine pools particles. Forget a recycled instance before assigning it
    // to a new emitter, including when the new owner is an unrelated game effect.
    [ThreadStatic] private static SmokeScreen? emitting;
    private static readonly Dictionary<Particle, LinkedListNode<Particle>> owned = [];

    [HarmonyPatch]
    private static class ParticleHooks
    {
        [HarmonyPostfix, HarmonyPatch(typeof(ParticleManager), nameof(ParticleManager.CreateParticle),
            [typeof(ParticlePrefab), typeof(Vector2), typeof(Vector2), typeof(float), typeof(Hull),
             typeof(ParticleDrawOrder), typeof(float), typeof(float), typeof(Tuple<Vector2, Vector2>)])]
        private static void Created(ParticleManager __instance, Particle? __result)
        {
            if (__result == null) return;
            owned.Remove(__result);
            if (emitting == null) return;
            var list = __instance.particlesInCreationOrder;
            var node = list.First?.Value == __result ? list.First : list.Last;
            if (node?.Value != __result) return;
            owned.Add(__result, node);
            emitting.particles.Add(node);
            foreach (var child in __result.subEmitters)
                sources.AddOrUpdate(child, emitting.source!);
        }

        // The normal map pass is before LOS and would hide smoke behind its
        // own shadow. Only defer particles emitted by this component.
        [HarmonyPrefix, HarmonyPatch(typeof(Particle), nameof(Particle.Draw))]
        private static bool Draw(Particle __instance) =>
            ParticleSurface.Drawing || owned.Count == 0 || !owned.ContainsKey(__instance);
    }

    partial void StopParticles()
    {
        foreach (var node in particles)
        {
            if (owned.GetValueOrDefault(node.Value) != node) continue;
            owned.Remove(node.Value);
            if (node.List != null) GameMain.ParticleManager?.RemoveParticle(node.Value);
        }
        particles.Clear();
    }

    private void UpdateParticleBounds()
    {
        particleFaces.Clear();
        particleReach = 0;
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            var node = particles[i];
            var particle = node.Value;
            if (node.List == null || owned.GetValueOrDefault(particle) != node)
            {
                if (owned.GetValueOrDefault(particle) == node) owned.Remove(particle);
                particles.RemoveAt(i);
                continue;
            }
            if (particle.CurrentHull?.Submarine != item.Submarine || VisualScale <= 0) continue;
            var sprite = particle.Prefab.Sprites[particle.spriteIndex];
            Vector2 frame = (sprite as SpriteSheet)?.FrameSize.ToVector2() ?? sprite.SourceRect.Size.ToVector2();
            Vector2 far = Vector2.Max(sprite.Origin, frame - sprite.Origin) * particle.Size;
            float distance = Math.Max(Vector2.Distance(particle.position, item.Position),
                Vector2.Distance(particle.prevPosition, item.Position));
            particleReach = Math.Max(particleReach, distance + far.Length() + sprite.offset.Length());
        }

        particleMin = new Vector2(-particleReach);
        particleMax = new Vector2(particleReach);
        if (particleReach <= 0 || item.CurrentHull is not { } hull) return;

        // Keep oversized sprites out of unrelated decks. Across an opening,
        // include the space between both rooms and let solid faces cut it down.
        var room = hull.Rect;
        var other = LightManager.ViewTarget is Character { CurrentHull: { } target } &&
            target.Submarine == item.Submarine ? target.Rect : room;
        Vector2 lower = new(Math.Min(room.Left, other.Left), Math.Min(room.Y - room.Height, other.Y - other.Height));
        Vector2 upper = new(Math.Max(room.Right, other.Right), Math.Max(room.Y, other.Y));
        particleMin = Vector2.Max(particleMin, lower - item.Position);
        particleMax = Vector2.Min(particleMax, upper - item.Position);
        if (particleMin.X > 0 || particleMin.Y > 0 || particleMax.X < 0 || particleMax.Y < 0)
            particleReach = 0;
        else
            particleReach = Math.Min(particleReach, Vector2.Max(-particleMin, particleMax).Length());
    }
}
