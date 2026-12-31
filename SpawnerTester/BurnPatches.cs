namespace SpawnerTester;

// Every new fireplace follows the Infinite fuel option. The game field stops
// fuel use and keeps the fire lit at zero fuel.
[HarmonyPatch(typeof(Fireplace), nameof(Fireplace.Awake))]
internal static class PatchInfiniteFuel
{
    private static void Postfix(Fireplace __instance)
    {
        InfiniteFuel.Apply(__instance);
    }
}

// Stops the nest before it creates a creature.
[HarmonyPatch(typeof(SpawnArea), "SpawnOne")]
internal static class PatchBlockNestSpawns
{
    private static bool Prefix(SpawnArea __instance)
    {
        if (!Mod.BlockNestSpawns.Value || !NestUtil.IsGreydwarfNest(__instance))
        {
            return true;
        }

        float radius = Mod.BlockRadius.Value;
        if (radius > 0f)
        {
            Player player = Player.m_localPlayer;
            if (
                player
                && Vector3.Distance(player.transform.position, __instance.transform.position)
                    > radius
            )
            {
                return true;
            }
        }

        return false;
    }
}

// Writes why a nest attempt did not create a creature. The block option has
// its own patch, so this log stays silent while that block is on.
[HarmonyPatch(typeof(SpawnArea), "SpawnOne")]
internal static class PatchLogSpawnFailure
{
    private static void Postfix(SpawnArea __instance, bool __result)
    {
        if (Mod.BlockNestSpawns.Value || NestSpawn.Quiet || !NestUtil.IsGreydwarfNest(__instance))
        {
            return;
        }

        if (__result)
        {
            Mod.Log.LogInfo(
                "[nest spawn] "
                    + NestUtil.DisplayName(__instance)
                    + " spawned a creature at "
                    + NestUtil.LastSpawnPoint.ToString("F1")
                    + (NestUtil.LastSpawnBurning ? " IN FIRE" : " outside fire")
            );
            return;
        }

        Mod.Log.LogWarning(
            "[nest spawn] "
                + NestUtil.DisplayName(__instance)
                + " could not spawn: "
                + NestUtil.DescribeSpawnFailure(__instance)
        );
    }
}

// Reports the spawn points the nest really uses, with the fire result.
[HarmonyPatch(typeof(SpawnArea), "FindSpawnPoint")]
internal static class PatchLogSpawnPoint
{
    private static void Postfix(
        SpawnArea __instance,
        bool __result,
        GameObject __0,
        ref Vector3 __1
    )
    {
        // The scan calls FindSpawnPoint itself. These are not real nest
        // spawns and must not change the counters.
        if (NestUtil.SuppressSpawnLog)
        {
            return;
        }

        if (!__result || !NestUtil.IsGreydwarfNest(__instance))
        {
            return;
        }

        Vector3 point = __1;
        bool burning = BurnTest.IsInFireDamage(point);
        NestUtil.LastSpawnPoint = point;
        NestUtil.LastSpawnBurning = burning;
        Mod.ObservedSpawns++;

        if (burning)
        {
            Mod.ObservedSpawnsInFire++;
        }

        if (!Mod.LogRealSpawns.Value)
        {
            return;
        }

        Mod.Log.LogInfo(
            "[spawn] "
                + NestUtil.DisplayName(__instance)
                + " -> "
                + point.x.ToString("0.0")
                + " / "
                + point.z.ToString("0.0")
                + (burning ? " IN FIRE" : " outside fire")
        );
    }
}

// The panel's nest spawner gives one spawn point: the next FindSpawnPoint
// call of the pending nest returns it instead of a random point. The point is
// given only while SpawnOne runs, so a scan or a test call is not changed.
[HarmonyPatch(typeof(SpawnArea), "FindSpawnPoint")]
internal static class PatchForcedNestSpawnPoint
{
    private static bool Prefix(SpawnArea __instance, ref Vector3 __1, ref bool __result)
    {
        if (!NestSpawn.TryForcePoint(__instance, out Vector3 point))
        {
            return true;
        }

        __1 = point;
        __result = true;
        return false;
    }
}

// The nest spawner method needs the creature SpawnOne creates. A snapshot
// before the call shows which character is new.
[HarmonyPatch(typeof(SpawnArea), "SpawnOne")]
internal static class PatchCaptureNestSpawn
{
    private static void Prefix(SpawnArea __instance, out List<Character> __state)
    {
        NestSpawn.BeginSpawnOne(__instance, out __state);
    }

    private static void Postfix(SpawnArea __instance, bool __result, List<Character> __state)
    {
        NestSpawn.EndSpawnOne(__instance, __result, __state);
    }
}

// Character.RPC_Damage moves the fire amount into SE_Burning and zeros
// hit.m_damage.m_fire before it calls ApplyDamage. This prefix runs before the
// method body, so the probe sees the real fire amount of the initial hit
// (Aoe.OnHit -> Character.Damage -> RPC_Damage).
[HarmonyPatch(typeof(Character), "RPC_Damage")]
internal static class PatchProbeDamageRpc
{
    private static void Prefix(Character __instance, HitData hit)
    {
        if (hit == null)
        {
            return;
        }

        BurnProbe probe = __instance.GetComponent<BurnProbe>();
        if (probe)
        {
            probe.NotifyHit(hit);
        }
    }
}

// The probe dwarfs must survive the fire that they test. This prefix also
// records the fire damage that the game tries to apply (SE_Burning ticks).
[HarmonyPatch(typeof(Character), nameof(Character.ApplyDamage))]
internal static class PatchProbeInvincible
{
    private static bool Prefix(Character __instance, HitData hit)
    {
        BurnProbe probe = __instance.GetComponent<BurnProbe>();
        if (!probe)
        {
            return true;
        }

        probe.NotifyHit(hit);
        return false;
    }
}

// GameCamera locks and hides the cursor every frame while the player controls
// are active. Skip that while the panel is open, so the cursor stays free.
[HarmonyPatch(typeof(GameCamera), nameof(GameCamera.UpdateMouseCapture))]
internal static class PatchCameraCursor
{
    private static bool Prefix()
    {
        if (!BurnGuardUI.IsOpen)
        {
            return true;
        }

        ZCursor.LockState = CursorLockMode.None;
        ZCursor.Show();
        Cursor.visible = true;
        return false;
    }
}

// The camera has its own input check. Block it too, or the view turns while
// the cursor moves over the panel.
[HarmonyPatch(typeof(PlayerController), "TakeInput")]
internal static class PatchCameraInput
{
    private static bool Prefix(ref bool __result)
    {
        if (!BurnGuardUI.IsOpen)
        {
            return true;
        }

        __result = false;
        return false;
    }
}

// While the panel is open, the player must not move, attack or turn the camera.
[HarmonyPatch(typeof(Player), "TakeInput")]
internal static class PatchPlayerInput
{
    private static bool Prefix(ref bool __result)
    {
        if (!BurnGuardUI.IsOpen)
        {
            return true;
        }

        __result = false;
        return false;
    }
}

// The burning status spawns a fire effect on the creature. The status and its
// damage stay; only the visual effect is skipped while the option is on.
[HarmonyPatch(typeof(StatusEffect), nameof(StatusEffect.TriggerStartEffects))]
internal static class PatchBurningVisual
{
    private static bool Prefix(StatusEffect __instance)
    {
        return !BrazierVisuals.HideBurningEffect(__instance);
    }
}

// SE_Burning also creates a fire effect on every damage tick. Empty the list
// for that call only: the damage still applies.
[HarmonyPatch(typeof(SE_Burning), nameof(SE_Burning.UpdateStatusEffect))]
internal static class PatchBurningTickVisual
{
    private static void Prefix(SE_Burning __instance, out EffectList __state)
    {
        __state = null;
        if (!BrazierVisuals.HideBurningEffect(__instance))
        {
            return;
        }

        __state = __instance.m_tickEffect;
        __instance.m_tickEffect = BrazierVisuals.EmptyEffects;
    }

    private static void Postfix(SE_Burning __instance, EffectList __state)
    {
        if (__state != null)
        {
            __instance.m_tickEffect = __state;
        }
    }
}

// The end of the burning status creates a last effect. Empty the stop list for
// that call, so the fire goes out without a visual or sound.
[HarmonyPatch(typeof(StatusEffect), nameof(StatusEffect.Stop))]
internal static class PatchBurningStopVisual
{
    private static void Prefix(StatusEffect __instance, out EffectList __state)
    {
        __state = null;
        if (!(__instance is SE_Burning) || !BrazierVisuals.HideBurningEffect(__instance))
        {
            return;
        }

        __state = __instance.m_stopEffects;
        __instance.m_stopEffects = BrazierVisuals.EmptyEffects;
    }

    private static void Postfix(StatusEffect __instance, EffectList __state)
    {
        if (__state != null)
        {
            __instance.m_stopEffects = __state;
        }
    }
}
