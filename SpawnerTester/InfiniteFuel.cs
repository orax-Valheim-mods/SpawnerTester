namespace SpawnerTester;

// Keeps every light and heat source that uses Fireplace lit without fuel.
// Fireplace.m_infiniteFuel is the game's own switch: it stops fuel use,
// keeps the fire burning at zero fuel and blocks refuelling or item use.
internal static class InfiniteFuel
{
    // Applies a changed option to every loaded fireplace, including inactive
    // objects in zones that are still loaded.
    internal static void Sync()
    {
        bool enabled = Mod.InfiniteFuel.Value;
        int applied = 0;
        foreach (Fireplace fireplace in Loaded())
        {
            if (Set(fireplace, enabled))
            {
                applied++;
            }
        }

        if (applied > 0)
        {
            Mod.Log.LogInfo(
                "[Fuel] infinite fuel "
                    + (enabled ? "on" : "off")
                    + " for "
                    + applied
                    + " fireplace(s)."
            );
        }
    }

    // New fireplaces use the current value. A disabled option leaves the field
    // alone, so another fuel mod can keep its own setting.
    internal static void Apply(Fireplace fireplace)
    {
        if (Mod.InfiniteFuel.Value)
        {
            Set(fireplace, true);
        }
    }

    // Clears the field when the plugin unloads while the option is on. A
    // reload then starts from the normal fuel behavior.
    internal static void ClearLoaded()
    {
        foreach (Fireplace fireplace in Loaded())
        {
            Set(fireplace, false);
        }
    }

    private static Fireplace[] Loaded()
    {
        return UnityEngine.Object.FindObjectsByType<Fireplace>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
    }

    private static bool Set(Fireplace fireplace, bool enabled)
    {
        if (!fireplace)
        {
            return false;
        }

        fireplace.m_infiniteFuel = enabled;
        return true;
    }
}
