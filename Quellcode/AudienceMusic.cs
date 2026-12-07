using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

internal sealed class AudienceMusic
{
    static bool external;
    readonly Type djType;
    readonly MethodInfo refresh;
    NetworkBehaviour area;
    NetworkBehaviour publishedArea;
    float nextLookup;

    public AudienceMusic(Harmony harmony)
    {
        djType = AccessTools.TypeByName("_Game.DJ.Runtime.DJAreaController");
        refresh = djType == null ? null : AccessTools.Method(djType, "RefreshMusicAudibility");
        if (refresh == null) throw new MissingMethodException("DJAreaController.RefreshMusicAudibility");
        harmony.Patch(refresh, transpiler: new HarmonyMethod(typeof(AudienceMusic), "CombineAudibility"));
    }

    static IEnumerable<CodeInstruction> CombineAudibility(IEnumerable<CodeInstruction> instructions)
    {
        int matches = 0;
        var combine = AccessTools.Method(typeof(AudienceMusic), "EitherSourceIsPlaying");
        var result = new List<CodeInstruction>();
        foreach (CodeInstruction instruction in instructions)
        {
            var method = instruction.operand as MethodInfo;
            bool writesAudibility = method != null && instruction.opcode == OpCodes.Callvirt &&
                method.Name == "set_Value" && method.DeclaringType == typeof(NetworkVariable<bool>);
            if (writesAudibility)
            {
                var call = new CodeInstruction(OpCodes.Call, combine);
                call.labels.AddRange(instruction.labels);
                instruction.labels.Clear();
                result.Add(call);
                matches++;
            }
            result.Add(instruction);
        }
        if (matches != 1) throw new InvalidOperationException("DJ-Musiksignal konnte nicht eindeutig zugeordnet werden.");
        return result;
    }

    static bool EitherSourceIsPlaying(bool stock) { return stock || external; }

    public void Update(bool playing)
    {
        bool changed = external != playing;
        external = playing;
        if (Time.unscaledTime >= nextLookup && (area == null || !area.IsSpawned || !area.isActiveAndEnabled))
        {
            nextLookup = Time.unscaledTime + 1;
            area = UnityEngine.Object.FindFirstObjectByType(djType) as NetworkBehaviour;
        }
        if (area == null || !area.IsSpawned || !area.IsServer)
        {
            publishedArea = null;
            return;
        }
        if (!changed && area == publishedArea) return;
        refresh.Invoke(area, null);
        publishedArea = area;
    }
}

