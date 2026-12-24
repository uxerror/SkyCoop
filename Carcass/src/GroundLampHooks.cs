using HarmonyLib;
using System;
using Il2Cpp;
using Il2CppTLD.Gear;
using SkyCoop;
using UnityEngine;
using System.Collections.Generic;
using System.Reflection;

namespace Carcass.ClientSide
{
    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.UnequipItemInHandsForPlacement))]
    static class LampPlacementUnequip
    {
        static void Prefix(PlayerManager __instance) {
            if (ModMain.IsMultiplayer()) Harvest.BeginLampStow(__instance.m_ItemInHands);
        }
        static void Finalizer(Exception __exception) {
            if (ModMain.IsMultiplayer()) Harvest.EndLampStow();
            if (__exception!=null) Harvest.EndLampPreview();
        }
    }

    [HarmonyPatch]
    static class LampStartPlacement
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach(var m in typeof(PlayerManager).GetMethods())
                if (m.Name==nameof(PlayerManager.StartPlaceMesh)) yield return m;
        }
        static void Prefix(GameObject __0)
        {
            if (ModMain.IsMultiplayer() && __0) Harvest.BeginLampPreview(__0.GetComponent<GearItem>());
        }
        static void Postfix(bool __result) { if (!__result) Harvest.EndLampPreview(); }
        static void Finalizer(Exception __exception) { if (__exception!=null) Harvest.EndLampPreview(); }
    }

    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.DropLitItemInHand))]
    static class LampDropFromHands
    {
        static void Prefix(PlayerManager __instance) {
            if (ModMain.IsMultiplayer()) Harvest.BeginLampStow(__instance.m_ItemInHands);
        }
        static void Finalizer() { if (ModMain.IsMultiplayer()) Harvest.EndLampStow(); Harvest.EndLampPreview(); }
    }

    [HarmonyPatch]
    static class LampSwitchOff
    {
        static IEnumerable<MethodBase> TargetMethods() {
            foreach(var name in new[]{nameof(KeroseneLampItem.TurnOff),nameof(KeroseneLampItem.TurnOffDelayed)})
                yield return AccessTools.Method(typeof(KeroseneLampItem),name);
        }
        static void Prefix(KeroseneLampItem __instance) => Harvest.LampSwitchedOff(__instance);
    }

    [HarmonyPatch(typeof(KeroseneLampItem), nameof(KeroseneLampItem.PauseLight))]
    static class LampPause
    {
        static void Prefix(KeroseneLampItem __instance) => Harvest.LampPaused(__instance);
    }

    [HarmonyPatch]
    static class LampFailedDrop
    {
        static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(PlayerManager),nameof(PlayerManager.PlaceMeshInWorld));
            yield return AccessTools.Method(typeof(GearItem),nameof(GearItem.Drop),new[]{typeof(int),typeof(bool),typeof(bool),typeof(bool)});
        }
        static void Finalizer(Exception __exception) {
            if (__exception!=null) { Harvest.EndGroundDrop(); Harvest.EndLampPreview(); }
        }
    }

    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.CancelPlaceMesh))]
    static class LampPlacementCancel
    {
        static void Prefix() { Harvest.EndLampPreview(); Harvest.EndGroundDrop(); }
    }

    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.ExitMeshPlacement))]
    static class LampPlacementExit
    {
        static void Postfix() => Harvest.EndLampPreview();
    }
}
