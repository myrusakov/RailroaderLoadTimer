using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Model;
using Model.Ops;
using UI;
using UI.Tags;

namespace RailroaderLoadTimer
{
    internal static class TagCalloutPatch
    {
        internal static void Install()
        {
            var target = AccessTools.DeclaredMethod(typeof(TagController), "UpdateTag",
                new[] { typeof(Car), typeof(TagCallout), typeof(OpsController) })
                ?? throw new MissingMethodException(typeof(TagController).FullName, "UpdateTag");
            new Harmony("RailroaderLoadTimer.TagCallout").Patch(target,
                transpiler: new HarmonyMethod(typeof(TagCalloutPatch), nameof(TranspileUpdateTag)));
        }

        private static IEnumerable<CodeInstruction> TranspileUpdateTag(IEnumerable<CodeInstruction> instructions)
        {
            var nativeTextSetter = AccessTools.PropertySetter(typeof(Callout), nameof(Callout.Text));
            var nativeLayout = AccessTools.DeclaredMethod(typeof(Callout), nameof(Callout.Layout),
                new[] { typeof(float) });
            var writeText = AccessTools.DeclaredMethod(typeof(TagCalloutPatch), nameof(WriteText));
            var layout = AccessTools.DeclaredMethod(typeof(TagCalloutPatch), nameof(Layout));
            var result = new List<CodeInstruction>();
            var textCalls = 0;
            var layoutCalls = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(nativeTextSetter))
                {
                    // Pass the car to the setter without moving the native layout or color updates.
                    var loadCar = new CodeInstruction(OpCodes.Ldarg_1);
                    loadCar.labels.AddRange(instruction.labels);
                    loadCar.blocks.AddRange(instruction.blocks);
                    result.Add(loadCar);
                    result.Add(new CodeInstruction(OpCodes.Call, writeText));
                    textCalls++;
                }
                else if (instruction.Calls(nativeLayout))
                {
                    result.Add(new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = layout });
                    layoutCalls++;
                }
                else
                {
                    result.Add(instruction);
                }
            }

            if (textCalls != 3 || layoutCalls != 2)
                throw new InvalidOperationException("Unsupported Railroader vehicle-tag update method.");

            return result;
        }

        private static void WriteText(Callout callout, string? nativeText, Car car)
        {
            var overlay = Main.ActiveOverlay;
            if (overlay != null && overlay.TryWriteTagText(callout, nativeText, car))
                return;

            callout.Text = nativeText;
        }

        private static void Layout(Callout callout, float maxWidth)
        {
            var overlay = Main.ActiveOverlay;
            if (overlay != null && overlay.TryLayoutTag(callout, maxWidth))
                return;

            callout.Layout(maxWidth);
        }
    }
}
