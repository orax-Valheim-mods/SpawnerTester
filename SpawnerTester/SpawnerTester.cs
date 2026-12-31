namespace SpawnerTester;

[BepInPlugin(PluginGUID, PluginName, PluginVersion)]
internal class SpawnerTester : BaseUnityPlugin
{
    public const string PluginGUID = "orax.SpawnerTester";
    public const string PluginName = "SpawnerTester";
    public const string PluginVersion = "0.1.0";

    private Harmony _harmony;

    private void Awake()
    {
        Mod.Log = Logger;

        Mod.Enabled = Config.Bind(
            "General",
            "Enable",
            true,
            "Turn the mod on or off. Off removes the panel key, the nest spawn block, infinite fuel, the visual changes and the test. A change applies at once. Default on."
        );
        Mod.PanelKey = Config.Bind(
            "Interface",
            "Panel key",
            KeyCode.F8,
            "Key that opens and closes the panel."
        );
        Mod.PanelX = Config.Bind(
            "Interface",
            "Panel X",
            30f,
            "Panel left position in pixels. Saved when you move the panel."
        );
        Mod.PanelY = Config.Bind(
            "Interface",
            "Panel Y",
            40f,
            "Panel top position in pixels. Saved when you move the panel."
        );
        Mod.FontSize = Config.Bind(
            "Interface",
            "Font size",
            14,
            new ConfigDescription(
                "Panel font size in pixels. The title uses one pixel more and the small text one pixel less, with a minimum of 8. Range 8 to 24.",
                new AcceptableValueRange<int>(Mod.FontMin, Mod.FontMax)
            )
        );
        Mod.NoBackgroundFpsLimit = Config.Bind(
            "Interface",
            "No background FPS limit",
            false,
            "Remove the game's frame rate limit of 30 FPS while its window is not focused. The normal frame limit, V-Sync and the 60 FPS cap of a paused game stay. Default off."
        );
        Mod.SpawnPointsColor = Config.Bind(
            "Interface",
            "Spawn points color",
            Mod.SpawnPointsColorDefault,
            "Color of the Spawn points lines in the panel. Default #8CD9FF with alpha 0.2."
        );
        Mod.TestEstimateColor = Config.Bind(
            "Interface",
            "Test estimate color",
            Mod.TestEstimateColorDefault,
            "Color of the Test estimate at step and Contour test at step lines in the panel. Default #FFD173."
        );
        Mod.ProbeCount = Config.Bind(
            "Test",
            "Witness count",
            100,
            new ConfigDescription(
                "Number of witness Greydwarfs with very high health. Each witness tests one point, so the test checks this many points at the same time. Ignored when Witnesses from the nest spawner is on: that mode uses one real nest spawn at a time.",
                new AcceptableValueRange<int>(1, 1000)
            )
        );
        Mod.NestSpawnWitnesses = Config.Bind(
            "Test",
            "Witnesses from the nest spawner",
            false,
            "Create every test witness with the nest's own spawner instead of an Instantiate clone. The test then runs one point at a time and waits for each real nest spawn, so it is much slower and uses more CPU and network than clones. AI is off, the body is not saved, and it is removed after its point. Needs the host and Block nest spawns off. Default off."
        );
        Mod.StopAtFirstSafe = Config.Bind(
            "Test",
            "Stop at first safe spot",
            true,
            "Stop the test as soon as a Greydwarf stays out of the fire."
        );
        Mod.RealAiCheck = Config.Bind(
            "Test",
            "Real AI check",
            true,
            "After the test stops with a safe spot, spawn one real normal level 1 Greydwarf (not a Brute or a Shaman) from the nest on that point and watch it for 10 s. This Greydwarf has its AI on. The panel reports whether it stays alive with no fire damage, takes fire, or dies. The Greydwarf is removed after the check. Needs the host and Block nest spawns off."
        );
        Mod.SafeContourOnly = Config.Bind(
            "Test",
            "No-damage contour only",
            false,
            "Test only the points on the edge of a no-damage area. Green no-damage cells and yellow burning-marker cells both count as no damage. An edge point is next to fire damage, a blocked point or the nest edge. Needs Scan area at the current step."
        );
        Mod.ShowTestPoints = Config.Bind(
            "Test",
            "Show test points",
            false,
            "Draw every point the test will check as a small colored mark. The marks show through terrain, structures and other objects. The preview follows the distance, angle, step and contour options. It checks the same spawn rule as the test. The contour option needs Scan area at the current step."
        );
        Mod.TestPointColor = Config.Bind(
            "Test",
            "Test point color",
            Mod.TestPointColorDefault,
            "Color of the test point marks. Default #59E3FF (cyan). Set it in the config file or the BepInEx configuration manager."
        );
        Mod.StepFrames = Config.Bind(
            "Test",
            "Delay between points (fixed frames)",
            Mod.StepFrameDefault,
            new ConfigDescription(
                "Fixed frames a batch waits on its points before the verdict. One fixed frame is one FixedUpdate physics step, 50 per second by default. A point is safe only if no fire damage arrives during this wait. The test also waits enough fixed frames to cover one full fire period. Default 150 fixed frames (about 3 s). Range 1 to 500 fixed frames. At the default rate, 1 s = 50 fixed frames.",
                new AcceptableValueRange<int>(Mod.StepFrameMin, Mod.StepFrameMax)
            )
        );
        Mod.DuplicateDistance = Config.Bind(
            "Test",
            "Duplicate distance (m)",
            0.01f,
            new ConfigDescription(
                "Step of the scan and test grids: the test spawns one witness every this many metres, and Scan area uses the same step. Default 0.01 = 1 cm. Range 0.01 to 0.5 m.",
                new AcceptableValueRange<float>(Mod.StepMin, Mod.StepMax)
            )
        );
        Mod.MinSpawnDistance = Config.Bind(
            "Test",
            "Minimum distance (m)",
            0f,
            new ConfigDescription(
                "Only test points at least this far from the nest centre (horizontal). 0 = no minimum, 4 m = the nest radius.",
                new AcceptableValueRange<float>(0f, 4f)
            )
        );
        Mod.MaxSpawnDistance = Config.Bind(
            "Test",
            "Maximum distance (m)",
            4f,
            new ConfigDescription(
                "Only test points at most this far from the nest centre (horizontal). Default 4 m = the nest radius. 0 = no maximum.",
                new AcceptableValueRange<float>(0f, 4f)
            )
        );
        Mod.MinAngle = Config.Bind(
            "Test",
            "Minimum angle (deg)",
            0f,
            new ConfigDescription(
                "Only test points at or after this angle around the nest centre. 0 = north (+Z), 90 = east (+X). Default 0.",
                new AcceptableValueRange<float>(0f, 360f)
            )
        );
        Mod.MaxAngle = Config.Bind(
            "Test",
            "Maximum angle (deg)",
            360f,
            new ConfigDescription(
                "Only test points at or before this angle around the nest centre. The range wraps through 0 when the minimum is above the maximum. Default 360 = all angles.",
                new AcceptableValueRange<float>(0f, 360f)
            )
        );
        Mod.BlockNestSpawns = Config.Bind(
            "Block",
            "Block nest spawns",
            false,
            "Prevent Spawner_GreydwarfNest from creating creatures."
        );
        Mod.InfiniteFuel = Config.Bind(
            "Fire",
            "Infinite fuel",
            false,
            "Remove the fuel use of fireplaces, torches, braziers, candles and hearths. A lit fire stays lit at zero fuel. Refuelling is blocked. Smelters, kilns and other production stations still use fuel."
        );
        Mod.RemoveBrazierEffects = Config.Bind(
            "Visuals",
            "Remove brazier visual effects",
            false,
            "Hide the flames, smoke, light and sound of braziers, and the burning effect on creatures. Fire damage, the scan and the test do not change."
        );
        Mod.BlockRadius = Config.Bind(
            "Block",
            "Radius (0 means all nests)",
            0f,
            new ConfigDescription(
                "Block only the nests within this radius around the player. 0 = all nests in the world.",
                new AcceptableValueRange<float>(0f, 200f)
            )
        );
        Mod.LogRealSpawns = Config.Bind(
            "Log",
            "Log real spawns",
            false,
            "Write every real nest spawn point to the console, with the fire test result."
        );
        Mod.SpawnMethod = Config.Bind(
            "Spawn",
            "Method",
            GreydwarfSpawnMethod.Instantiate,
            "How the panel's Spawn Greydwarf button creates a Greydwarf. Instantiate: a clone at the exact point. Nest spawner: the nearest nest's own SpawnOne, with the point forced and a normal level 1 Greydwarf. The test witnesses are Instantiate clones unless Test > Witnesses from the nest spawner is on. The test uses the nest spawner for those witnesses and for the Real AI check. The nest spawner method needs the host, a nest within 100 m, and Block nest spawns off."
        );
        Mod.NestSpawnInterval = Config.Bind(
            "Spawn",
            "Nest interval (s)",
            0.5f,
            new ConfigDescription(
                "Nest spawn interval used for one nest spawner request. The nest's update tick is moved to this interval for that request, so values below the game's 2 s tick take effect. The old interval, update tick and creature limits come back after the spawn, or after a timeout. The timer stays at 0, as after a normal nest spawn. Range 0.1 to 30 s.",
                new AcceptableValueRange<float>(0.1f, 30f)
            )
        );
        Mod.NoGreydwarfPush = Config.Bind(
            "Spawn",
            "No push from other Greydwarfs",
            true,
            "The Greydwarfs that the mod spawns, and the test witnesses, ignore the colliders of the other Greydwarfs. They cannot be pushed off their point. The ground, the pieces and the player still collide."
        );

        _harmony = new Harmony(PluginGUID);

        Mod.Enabled.SettingChanged += OnEnabledChanged;
        Mod.InfiniteFuel.SettingChanged += OnInfiniteFuelChanged;
        Mod.NoGreydwarfPush.SettingChanged += OnNoPushChanged;

        gameObject.AddComponent<VanillaCheck>();

        ApplyEnabled(Mod.Enabled.Value);
    }

    // Applies the Enable option at load and at each change. Off removes every
    // Harmony patch and the panel, and puts the world back: no nest spawn
    // block, no infinite fuel and no hidden fire effect.
    private void ApplyEnabled(bool enabled)
    {
        VanillaCheck check = GetComponent<VanillaCheck>();
        if (check)
        {
            check.enabled = enabled;
        }

        if (enabled)
        {
            _harmony.PatchAll();

            BurnGuardUI panel = GetComponent<BurnGuardUI>();
            if (!panel)
            {
                panel = gameObject.AddComponent<BurnGuardUI>();
            }

            panel.enabled = true;
            BrazierVisuals.Sync();
            if (Mod.InfiniteFuel.Value)
            {
                InfiniteFuel.Sync();
            }

            Mod.Log.LogInfo(
                PluginName
                    + " "
                    + PluginVersion
                    + " enabled. Press "
                    + Mod.PanelKey.Value
                    + " to open the panel."
            );
            return;
        }

        _harmony.UnpatchSelf();

        BurnGuardUI ui = GetComponent<BurnGuardUI>();
        if (ui)
        {
            ui.Shutdown();
        }

        GreydwarfPushGuard.Clear();
        TestPointVisuals.Clear();
        SceneMarkers.Clear();
        InfiniteFuel.ClearLoaded();
        BrazierVisuals.Restore();

        Mod.Log.LogInfo(
            PluginName
                + " "
                + PluginVersion
                + " disabled. No panel, nest spawn block, fire or visual change."
        );
    }

    private void OnEnabledChanged(object sender, EventArgs e)
    {
        ApplyEnabled(Mod.Enabled.Value);
    }

    private void OnInfiniteFuelChanged(object sender, EventArgs e)
    {
        InfiniteFuel.Sync();
    }

    private void OnNoPushChanged(object sender, EventArgs e)
    {
        if (!Mod.NoGreydwarfPush.Value)
        {
            GreydwarfPushGuard.Clear();
        }
    }

    private void OnDestroy()
    {
        if (Mod.Enabled != null)
        {
            Mod.Enabled.SettingChanged -= OnEnabledChanged;
        }

        if (Mod.InfiniteFuel != null)
        {
            Mod.InfiniteFuel.SettingChanged -= OnInfiniteFuelChanged;
            if (Mod.InfiniteFuel.Value)
            {
                InfiniteFuel.ClearLoaded();
            }
        }

        if (Mod.NoGreydwarfPush != null)
        {
            Mod.NoGreydwarfPush.SettingChanged -= OnNoPushChanged;
        }

        _harmony?.UnpatchSelf();
    }
}
