namespace SpawnerTester;

// Valheim caps the frame rate at 30 FPS when its window is not focused:
// PresentManager.GetLimitedFrameRate takes the limit down to 30 while
// Settings.ReduceBackgroundUsage is on and Application.isFocused is false.
// This postfix rebuilds the result without that cap and keeps the game's other
// limits: -1 stays unlimited, and a paused game stays at 60 FPS.
[HarmonyPatch(typeof(PresentManager), "GetLimitedFrameRate")]
internal static class BackgroundFpsPatch
{
    private static void Postfix(int __0, ref int __result)
    {
        if (!Mod.NoBackgroundFpsLimit.Value || Application.isFocused)
        {
            return;
        }

        int value = __0 < 0 ? int.MaxValue : __0;
        if (Game.instance != null && Game.IsPaused())
        {
            value = Mathf.Min(value, 60);
        }

        __result = value == int.MaxValue ? -1 : value;
    }
}
