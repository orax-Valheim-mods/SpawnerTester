namespace SpawnerTester;

// Shared settings and helpers for the spawn / fire tool.
internal static class Mod
{
    internal static ManualLogSource Log;

    // Master switch of the whole mod.
    internal static ConfigEntry<bool> Enabled;

    internal static ConfigEntry<KeyCode> PanelKey;
    internal static ConfigEntry<float> PanelX;
    internal static ConfigEntry<float> PanelY;
    internal static ConfigEntry<int> FontSize;
    internal static ConfigEntry<bool> NoBackgroundFpsLimit;
    internal static ConfigEntry<Color> SpawnPointsColor;
    internal static ConfigEntry<Color> TestEstimateColor;
    internal static readonly Color SpawnPointsColorDefault =
        new(0x8C / 255f, 0xD9 / 255f, 1f, 0.2f);
    internal static readonly Color TestEstimateColorDefault = new(1f, 0xD1 / 255f, 0x73 / 255f, 1f);

    internal const int FontMin = 8;
    internal const int FontMax = 24;
    internal static ConfigEntry<int> ProbeCount;
    internal static ConfigEntry<bool> NestSpawnWitnesses;
    internal static ConfigEntry<bool> StopAtFirstSafe;
    internal static ConfigEntry<bool> SafeContourOnly;
    internal static ConfigEntry<bool> RealAiCheck;
    internal static ConfigEntry<bool> ShowTestPoints;
    internal static ConfigEntry<Color> TestPointColor;
    internal static readonly Color TestPointColorDefault = new(0x59 / 255f, 0xE3 / 255f, 1f, 0.2f);
    internal static ConfigEntry<int> StepFrames;
    internal static ConfigEntry<float> DuplicateDistance;

    // Bounds and default of the fixed-frame delay. One fixed frame is one
    // FixedUpdate physics step. The panel estimate uses the live fixed step
    // time, so a changed physics rate stays accurate.
    internal const int StepFrameMin = 1;
    internal const int StepFrameMax = 500;
    internal const int StepFrameDefault = 150;

    internal static int StepFrameCount => Mathf.Clamp(StepFrames.Value, StepFrameMin, StepFrameMax);

    internal static float StepFramesSeconds =>
        StepFrameCount * Mathf.Max(0.001f, Time.fixedDeltaTime);

    internal static int FixedRate =>
        Mathf.Max(1, Mathf.RoundToInt(1f / Mathf.Max(0.001f, Time.fixedDeltaTime)));

    internal static string ColorHex(Color color)
    {
        return "#" + ColorUtility.ToHtmlStringRGBA(color);
    }

    // Bounds of the scan and test grid step, shared by the config and the plan.
    internal const float StepMin = 0.01f;
    internal const float StepMax = 0.5f;

    // One step for the scan and the test: both use Duplicate distance.
    internal static float GridStep => Mathf.Clamp(DuplicateDistance.Value, StepMin, StepMax);

    internal static ConfigEntry<float> MinSpawnDistance;
    internal static ConfigEntry<float> MaxSpawnDistance;
    internal static ConfigEntry<float> MinAngle;
    internal static ConfigEntry<float> MaxAngle;
    internal static ConfigEntry<bool> BlockNestSpawns;
    internal static ConfigEntry<bool> InfiniteFuel;
    internal static ConfigEntry<bool> RemoveBrazierEffects;
    internal static ConfigEntry<float> BlockRadius;
    internal static ConfigEntry<bool> LogRealSpawns;

    // How the panel creates a Greydwarf. Instantiate is the clone used by the
    // test. NestSpawner runs the nest's own SpawnOne at the chosen point.
    internal static ConfigEntry<GreydwarfSpawnMethod> SpawnMethod;
    internal static ConfigEntry<float> NestSpawnInterval;
    internal static ConfigEntry<bool> NoGreydwarfPush;

    // Counters for the nest spawns the game really did.
    internal static int ObservedSpawns;
    internal static int ObservedSpawnsInFire;

    internal static bool IsHost => ZNet.instance != null && ZNet.instance.IsServer();

    internal static void Message(string text)
    {
        if (MessageHud.instance != null)
        {
            MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft, text);
        }
    }

    internal static string Meters(float value) => value.ToString("0.0") + " m";

    // Same precision as the grid step: 0.01 m gives two decimals, 0.1 m one.
    internal static string Meters(float value, float step)
    {
        return value.ToString("F" + Decimals(step)) + " m";
    }

    private static int Decimals(float step)
    {
        int decimals = 0;
        float scaled = Mathf.Abs(step);
        while (decimals < 4 && Mathf.Abs(scaled - Mathf.Round(scaled)) > 0.0001f)
        {
            scaled *= 10f;
            decimals++;
        }

        return decimals;
    }
}
