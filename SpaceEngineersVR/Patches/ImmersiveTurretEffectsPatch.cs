using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game.Weapons;
using SpaceEngineersVR.Player;

namespace SpaceEngineersVR.Patches
{
    [HarmonyPatchCategory("CameraFeeds")]
    [HarmonyPatch(typeof(MyGunBase),nameof(MyGunBase.CreateEffects))]
    internal static class ImmersiveTurretEffectsPatch
    {
        private static bool Prefix(MyGunBase __instance,MyWeaponDefinition.WeaponEffectAction action) =>
            action!=MyWeaponDefinition.WeaponEffectAction.Shoot || !RemoteView.SuppressTurretShotEffects(__instance);
    }
}
