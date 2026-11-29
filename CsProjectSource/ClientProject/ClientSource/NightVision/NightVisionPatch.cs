using Barotrauma.Lights;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_NightVision;

[HarmonyPatch(typeof(GameScreen), nameof(GameScreen.DrawMap))]
internal static class NightVisionMapPatch
{
    private static void Prefix(GameScreen __instance, GraphicsDevice graphics, double deltaTime)
        => NightVisionRenderer.Prepare(__instance, graphics, deltaTime);

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var render = AccessTools.Method(typeof(GraphicsQuad), nameof(GraphicsQuad.Render));
        int lastQuad = code.FindLastIndex(op => op.Calls(render));
        var bind = AccessTools.Method(typeof(GraphicsDevice), nameof(GraphicsDevice.SetRenderTarget), new[] { typeof(RenderTarget2D) });
        int present = lastQuad < 0 ? -1 : code.FindLastIndex(lastQuad, op => op.Calls(bind));
        if (present < 1 || code[present - 1].opcode != OpCodes.Ldnull)
            throw new InvalidOperationException("VCE night vision could not locate the world presentation pass.");

        // Both the basic blit and the optional post-process read the same field. Only one path executes.
        var source = AccessTools.Field(typeof(GameScreen), nameof(GameScreen.renderTargetFinal));
        var composite = AccessTools.Method(typeof(NightVisionRenderer), nameof(NightVisionRenderer.Composite));
        for (int i = lastQuad - 1; i > present; --i)
        {
            if (!code[i].LoadsField(source)) continue;
            code[i].opcode = OpCodes.Ldarg_2;
            code[i].operand = null;
            code.Insert(i + 1, new CodeInstruction(OpCodes.Call, composite));
        }
        return code;
    }
}

[HarmonyPatch(typeof(LightManager), nameof(LightManager.RenderLightMap))]
internal static class NightVisionLightPatch
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        var bind = AccessTools.Method(typeof(GraphicsDevice), nameof(GraphicsDevice.SetRenderTarget), new[] { typeof(RenderTarget2D) });
        int unbind = code.FindLastIndex(op => op.Calls(bind));
        var end = AccessTools.Method(typeof(SpriteBatch), nameof(SpriteBatch.End));
        if (unbind < 3 || !code[unbind - 3].Calls(end) || code[unbind - 1].opcode != OpCodes.Ldnull)
            throw new InvalidOperationException("VCE night vision could not locate the end of the light map pass.");

        // Draw while the completed light map is still bound. Rebinding it can discard its contents.
        code.InsertRange(unbind - 2, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_2), // spriteBatch
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(NightVisionRenderer), nameof(NightVisionRenderer.ApplyLightFloor)))
        });
        GuardCharacterHaloCalls(code, generator);
        return code;
    }

    private static void GuardCharacterHaloCalls(List<CodeInstruction> code, ILGenerator generator)
    {
        var suppress = AccessTools.PropertyGetter(typeof(NightVisionRenderer), nameof(NightVisionRenderer.SuppressCharacterHalo));
        for (int i = code.Count - 2; i >= 0; i--)
        {
            var call = code[i];
            if (call.opcode != OpCodes.Call || call.operand is not MethodInfo method ||
                method.DeclaringType != typeof(LightManager) || method.ReturnType != typeof(void) ||
                !method.Name.StartsWith("<RenderLightMap>g__DrawHalo|", StringComparison.Ordinal)) continue;

            var parameters = method.GetParameters();
            if (parameters.Length != 2 || parameters[0].ParameterType != typeof(Character) ||
                !parameters[1].ParameterType.IsByRef) continue;

            var draw = generator.DefineLabel();
            var skip = generator.DefineLabel();
            var guard = new CodeInstruction(OpCodes.Call, suppress);
            guard.MoveLabelsFrom(call);
            guard.MoveBlocksFrom(call);
            call.labels.Add(draw);
            code[i + 1].labels.Add(skip);
            // Discard the arguments (and the receiver for an instance call) when skipping the halo.
            var checks = new List<CodeInstruction>
            {
                guard,
                new CodeInstruction(OpCodes.Brfalse, draw),
                new CodeInstruction(OpCodes.Pop),
                new CodeInstruction(OpCodes.Pop)
            };
            if (!method.IsStatic) checks.Add(new CodeInstruction(OpCodes.Pop));
            checks.Add(new CodeInstruction(OpCodes.Br, skip));
            code.InsertRange(i, checks);
        }
    }
}
