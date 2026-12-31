using System.Globalization;

namespace SpawnerTester;

internal sealed class BurnGuardUI : MonoBehaviour
{
    internal static bool IsOpen;

    private const int WindowId = 0x7E57A;
    private const float WindowWidth = 470f;
    private const float WindowHeight = 640f;
    private Rect _window = new Rect(30f, 40f, WindowWidth, WindowHeight);
    private bool _windowMoved;
    private readonly List<string> _log = new();

    private GUIStyle _windowStyle;
    private GUIStyle _title;
    private GUIStyle _result;
    private GUIStyle _label;
    private GUIStyle _small;
    private GUIStyle _spawnPointsLine;
    private GUIStyle _estimateLine;
    private GUIStyle _wrap;
    private GUIStyle _good;
    private GUIStyle _bad;
    private GUIStyle _button;
    private GUIStyle _field;
    private int _fontSize;
    private Texture2D _panelTexture;
    private Texture2D _radar;
    private bool _radarAngleActive;
    private float _radarAngleMin;
    private float _radarAngleMax;
    private bool _radarAngleWrap;

    private SpawnArea _nest;
    private string _nestPrefabsText = "";
    private ScanResult _scan;
    private ProbeSession _session;
    private float _nextNestRefresh;
    private float _nextBrazierCheck;
    private int _activeFires;
    private string _fireRadii = "";
    private Vector2 _logScroll;
    private Vector2 _bodyScroll;
    private CursorLockMode _oldLockMode;
    private bool _oldCursorVisible;
    private bool _wasInWorld;
    private ScanResult _shareScan;
    private float _shareMin;
    private float _shareMax;
    private float _shareAngleMin;
    private float _shareAngleMax;
    private bool _shareAngleActive;
    private bool _shareAngleWrap;
    private float _shareValue = -1f;
    private ScanResult _statsScan;
    private float _statsMinAngle;
    private float _statsMaxAngle;
    private bool _statsAngleActive;
    private bool _statsAngleWrap;
    private float _statsMinDistance;
    private float _statsMaxDistance;
    private ScanStats _stats;
    private bool _statsCached;
    private ScanResult _contourScan;
    private float _contourMinDistance;
    private float _contourMaxDistance;
    private bool _contourAngleActive;
    private bool _contourAngleWrap;
    private float _contourMinAngle;
    private float _contourMaxAngle;
    private int _contourCount;
    private bool _contourCached;
    private string _spawnX = "";
    private string _spawnY = "";
    private string _spawnZ = "";
    private Vector3? _filledSafe;

    private void Awake()
    {
        _panelTexture = SolidTexture(new Color(0.07f, 0.08f, 0.10f, 0.97f));
        _session = gameObject.AddComponent<ProbeSession>();

        // Keep the title bar reachable after a resolution change.
        _window = new Rect(
            Mathf.Clamp(Mod.PanelX.Value, 0f, Mathf.Max(0f, Screen.width - 200f)),
            Mathf.Clamp(Mod.PanelY.Value, 0f, Mathf.Max(0f, Screen.height - 100f)),
            WindowWidth,
            WindowHeight
        );
    }

    private void Update()
    {
        bool typing = Console.IsVisible() || (Chat.instance && Chat.instance.HasFocus());
        if (!typing && Input.GetKeyDown(Mod.PanelKey.Value))
        {
            SetOpen(!IsOpen);
        }

        if (IsOpen && Input.GetKeyDown(KeyCode.Escape) && !Menu.IsVisible() && !Minimap.IsOpen())
        {
            SetOpen(false);
        }

        bool inWorld = Player.m_localPlayer != null && ZNetScene.instance != null;
        if (inWorld && Time.time >= _nextBrazierCheck)
        {
            _nextBrazierCheck = Time.time + 1f;
            BrazierVisuals.Sync();
            BrazierVisuals.HideLoaded();
        }

        if (inWorld && (IsOpen || Mod.ShowTestPoints.Value) && Time.time >= _nextNestRefresh)
        {
            _nextNestRefresh = Time.time + 2f;
            _nest = NestUtil.FindNearest(Player.m_localPlayer.transform.position);
            _nestPrefabsText = _nest ? NestUtil.DescribePrefabs(_nest) : "";
            float minFire;
            float maxFire;
            _activeFires = BurnTest.ActiveFires(out minFire, out maxFire);
            _fireRadii =
                _activeFires > 0
                    ? " (" + minFire.ToString("0.0") + " - " + maxFire.ToString("0.0") + " m)"
                    : "";

            if (_scan != null && (!_scan.Nest || _scan.Nest != _nest))
            {
                if (_session.Running)
                {
                    _session.StopAndClean();
                }

                _scan = null;
                SceneMarkers.Clear();
                if (_radar)
                {
                    UnityEngine.Object.Destroy(_radar);
                    _radar = null;
                }

                AddLog("Nest changed: scan cleared.");
            }
        }

        if (!inWorld)
        {
            if (_session.Running)
            {
                _session.StopAndClean();
            }

            if (_wasInWorld)
            {
                _scan = null;
                _nest = null;
                SceneMarkers.Clear();
            }
        }

        _wasInWorld = inWorld;

        TestPointVisuals.ApplyColor(Mod.TestPointColor.Value);

        if (inWorld && Mod.ShowTestPoints.Value && _nest)
        {
            TestPlan pointPlan =
                _session.Running && _session.ActivePlan != null
                    ? _session.ActivePlan
                    : TestPlan.Create(_nest);
            TestPointVisuals.Sync(_nest, _scan, pointPlan);
            TestPointVisuals.Tick();
        }
        else
        {
            TestPointVisuals.Clear();
        }

        TestPointVisuals.Draw();

        // The panel spawner waits for the nest, and a spawned Greydwarf keeps
        // its point when other Greydwarfs walk into it.
        NestSpawn.Tick();
        GreydwarfPushGuard.Tick();

        // Fill the spawn fields when a new safe spot is found. Manual edits
        // stay until the next safe spot replaces them.
        if (inWorld && IsOpen && _session.SafePoint.HasValue)
        {
            Vector3 safe = _session.SafePoint.Value;
            if (!_filledSafe.HasValue || (safe - _filledSafe.Value).sqrMagnitude > 0.0001f)
            {
                _spawnX = safe.x.ToString("0.##");
                _spawnY = safe.y.ToString("0.##");
                _spawnZ = safe.z.ToString("0.##");
                _filledSafe = safe;
            }
        }
        else if (inWorld && IsOpen)
        {
            // A cleared safe must fill again if the same point is found later.
            _filledSafe = null;
        }
    }

    private void SetOpen(bool open)
    {
        if (open == IsOpen)
        {
            return;
        }

        IsOpen = open;

        if (open)
        {
            _oldLockMode = Cursor.lockState;
            _oldCursorVisible = Cursor.visible;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            _nextNestRefresh = 0f;
        }
        else
        {
            Cursor.visible = _oldCursorVisible;
            Cursor.lockState = _oldLockMode;
        }
    }

    private void OnGUI()
    {
        if (!IsOpen)
        {
            return;
        }

        // Valheim locks the cursor again during its update. Force a free cursor
        // here, after Update and before the GUI events.
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        int wantedFontSize = Mathf.Clamp(Mod.FontSize.Value, Mod.FontMin, Mod.FontMax);
        if (_windowStyle == null)
        {
            InitStyles();
        }
        else if (_fontSize != wantedFontSize && Event.current.type == EventType.Layout)
        {
            // Rebuild at the start of a layout pass, not in the middle of one.
            InitStyles();
        }

        SyncLineColors();

        Vector2 previous = new Vector2(_window.x, _window.y);
        _window = GUI.Window(
            WindowId,
            _window,
            DrawWindow,
            "Fire & spawns — Greydwarf nest",
            _windowStyle
        );

        if (Mathf.Abs(_window.x - previous.x) > 0.01f || Mathf.Abs(_window.y - previous.y) > 0.01f)
        {
            _windowMoved = true;
        }
        else if (_windowMoved && !Input.GetMouseButton(0))
        {
            SaveWindowPosition();
        }
    }

    private void SaveWindowPosition()
    {
        _windowMoved = false;

        float x = Mathf.Round(_window.x);
        float y = Mathf.Round(_window.y);
        if (Mathf.Approximately(Mod.PanelX.Value, x) && Mathf.Approximately(Mod.PanelY.Value, y))
        {
            return;
        }

        Mod.PanelX.Value = x;
        Mod.PanelY.Value = y;
    }

    private void DrawWindow(int id)
    {
        if (!Player.m_localPlayer)
        {
            GUILayout.Label("No player in the world.", _label);
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
            return;
        }

        BuildTestResult(out string resultPlain, out string resultMarkup);
        float resultHeight =
            _result.CalcHeight(new GUIContent(resultPlain), WindowWidth - 24f) + 4f;
        resultHeight = Mathf.Max(resultHeight, _result.fontSize + 8f);
        GUILayout.Label(resultMarkup, _result, GUILayout.Height(resultHeight));
        GUILayout.Space(4f);

        float footerHeight = ButtonHeight(24f) + 8f;
        float bodyHeight = Mathf.Max(
            220f,
            WindowHeight
                - _windowStyle.padding.top
                - _windowStyle.padding.bottom
                - footerHeight
                - resultHeight
                - 10f
        );
        _bodyScroll = GUILayout.BeginScrollView(
            _bodyScroll,
            false,
            true,
            GUILayout.Height(bodyHeight)
        );

        if (!_nest)
        {
            GUILayout.Label("No Greydwarf nest within 100 m.", _label);
        }
        else
        {
            SceneMarkers.ShowSector(_nest, TestPlan.Create(_nest));
            float distance = Vector3.Distance(
                Player.m_localPlayer.transform.position,
                _nest.transform.position
            );
            GUILayout.Label(NestUtil.DisplayName(_nest) + "   ·   " + Mod.Meters(distance), _title);
            GUILayout.Label(
                "Radius "
                    + Mod.Meters(_nest.m_spawnRadius)
                    + "  ·  ground only: "
                    + (_nest.m_onGroundOnly ? "yes" : "no")
                    + "  ·  "
                    + _nest.m_spawnIntervalSec.ToString("0")
                    + " s"
                    + "  ·  at most "
                    + _nest.m_maxNear
                    + " creatures within "
                    + Mod.Meters(_nest.m_nearRadius),
                _small
            );
            string prefabs =
                _scan != null && _scan.Nest == _nest ? _scan.NestPrefabs : _nestPrefabsText;
            GUILayout.Label("Creatures: " + prefabs, _wrap);
        }

        GUILayout.Label(
            "Active fires: "
                + _activeFires
                + _fireRadii
                + "   ·   real spawns seen: "
                + Mod.ObservedSpawns
                + " (in fire: "
                + Mod.ObservedSpawnsInFire
                + ")",
            _small
        );

        GUILayout.Space(4f);

        if (
            GUILayout.Button(
                (Mod.BlockNestSpawns.Value ? "[X] " : "[ ] ") + "Block Greydwarf nest spawns",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.BlockNestSpawns.Value = !Mod.BlockNestSpawns.Value;
            AddLog(Mod.BlockNestSpawns.Value ? "Nest spawn block on." : "Nest spawn block off.");
        }

        GUILayout.Label(
            Mod.BlockRadius.Value <= 0f
                ? "Range: all nests (set in the config)."
                : "Range: " + Mod.Meters(Mod.BlockRadius.Value) + " around you.",
            _small
        );

        if (
            GUILayout.Button(
                (Mod.InfiniteFuel.Value ? "[X] " : "[ ] ") + "Infinite fuel (light and heat)",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.InfiniteFuel.Value = !Mod.InfiniteFuel.Value;
            AddLog(
                Mod.InfiniteFuel.Value
                    ? "Infinite fuel on for light and heat."
                    : "Infinite fuel off: light and heat use fuel again."
            );
        }

        GUILayout.Label("Light and heat only. Smelters and kilns still use fuel.", _small);

        if (
            GUILayout.Button(
                (Mod.RemoveBrazierEffects.Value ? "[X] " : "[ ] ") + "Remove fire visual effects",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.RemoveBrazierEffects.Value = !Mod.RemoveBrazierEffects.Value;
            BrazierVisuals.Sync();
            AddLog(Mod.RemoveBrazierEffects.Value ? "Brazier visuals off." : "Brazier visuals on.");
        }

        if (
            GUILayout.Button(
                (Mod.NoBackgroundFpsLimit.Value ? "[X] " : "[ ] ") + "No background FPS limit",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.NoBackgroundFpsLimit.Value = !Mod.NoBackgroundFpsLimit.Value;
            AddLog(
                Mod.NoBackgroundFpsLimit.Value
                    ? "Background FPS limit off."
                    : "Background FPS limit on (30 FPS)."
            );
        }

        GUILayout.Label(
            "The game caps the frame rate at 30 when its window is not focused. This option removes that cap only.",
            _small
        );

        string nearby = "?";
        if (NestUtil.TryGetInstances(_nest, out int near, out int total))
        {
            nearby = near + " near / " + total + " total";
        }

        GUILayout.Label(
            "Nearby: "
                + nearby
                + "  ·  limit "
                + _nest.m_maxNear
                + " within "
                + Mod.Meters(_nest.m_nearRadius)
                + "  ·  timer "
                + _nest.m_spawnTimer.ToString("0.0")
                + "/"
                + _nest.m_spawnIntervalSec.ToString("0")
                + " s",
            _small
        );

        if (
            GUILayout.Button(
                (Mod.SafeContourOnly.Value ? "[X] " : "[ ] ") + "No-damage contour only",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.SafeContourOnly.Value = !Mod.SafeContourOnly.Value;
            AddLog(Mod.SafeContourOnly.Value ? "Contour test on." : "Contour test off.");
        }

        GUI.enabled = !_session.Running;
        if (
            GUILayout.Button(
                (Mod.NestSpawnWitnesses.Value ? "[X] " : "[ ] ")
                    + "Witnesses from the nest spawner",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.NestSpawnWitnesses.Value = !Mod.NestSpawnWitnesses.Value;
            AddLog(
                Mod.NestSpawnWitnesses.Value
                    ? "Test witnesses: real nest spawns, one at a time."
                    : "Test witnesses: clones."
            );
        }

        GUI.enabled = true;

        if (Mod.NestSpawnWitnesses.Value)
        {
            GUILayout.Label(
                "One real nest spawn per point, so the test is much slower. Needs the host and Block nest spawns off.",
                _small
            );
        }

        if (
            GUILayout.Button(
                (Mod.ShowTestPoints.Value ? "[X] " : "[ ] ") + "Show all test points",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.ShowTestPoints.Value = !Mod.ShowTestPoints.Value;
            AddLog(Mod.ShowTestPoints.Value ? "Test point markers on." : "Test point markers off.");
        }

        if (Mod.ShowTestPoints.Value)
        {
            GUILayout.Label(TestPointVisuals.Status, _small);
        }

        bool contourReady = true;
        if (Mod.SafeContourOnly.Value)
        {
            TestPlan contourPlan = TestPlan.Create(_nest);
            contourReady =
                string.IsNullOrEmpty(contourPlan.Error)
                && HasContourScan(contourPlan)
                && TryContourCount(contourPlan, out int contourCount)
                && contourCount > 0;
        }

        GUILayout.Space(6f);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Scan area", _button, GUILayout.Height(ButtonHeight(28f))))
        {
            ScanNow();
        }

        if (_session.Running)
        {
            if (GUILayout.Button("Stop test", _button, GUILayout.Height(ButtonHeight(28f))))
            {
                _session.StopAndClean();
                AddLog("Test stopped, witnesses removed.");
            }
        }
        else
        {
            GUI.enabled = contourReady;
            if (GUILayout.Button("Start test", _button, GUILayout.Height(ButtonHeight(28f))))
            {
                StartTest();
            }

            GUI.enabled = true;
        }

        if (GUILayout.Button("Clean up", _button, GUILayout.Height(ButtonHeight(28f))))
        {
            _session.RemoveAll();
            SceneMarkers.Clear();
            AddLog("Markers and witnesses removed.");
        }

        GUILayout.EndHorizontal();

        GUILayout.Space(4f);

        if (!_session.Running)
        {
            DrawEstimate();
        }
        else
        {
            DrawRunProgress();
            DrawSpawnPointDistances(TestPlan.Create(_nest));
        }

        if (_scan != null)
        {
            DrawScanResult();
        }
        else
        {
            GUILayout.Label(
                "No scan yet. Scan area draws the map; Start test walks a grid of real points.",
                _small
            );
        }

        GUILayout.Space(4f);
        DrawSession();
        DrawSpawner();
        DrawLog();

        GUILayout.Label(
            "Panel open: player controls are blocked. " + Mod.PanelKey.Value + " closes the panel.",
            _small
        );

        GUILayout.EndScrollView();

        GUILayout.Space(2f);
        DrawFontFooter();

        GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
    }

    private void BuildTestResult(out string plain, out string markup)
    {
        string hex;
        if (_session == null || _session.ResultNest == null || _session.ResultNest != _nest)
        {
            plain =
                _session != null && _session.ResultNest != null
                    ? "No test result for this nest."
                    : "No test result yet.";
            hex = "#8B949E";
        }
        else if (_session.Running)
        {
            plain =
                "Test running...  " + _session.Tests + " tests  ·  " + _session.Confirmed + " safe";
            hex = "#8BD1FF";
        }
        else if (_session.SafePoint.HasValue && _session.LastLine.StartsWith("Safe spot found"))
        {
            plain = SafePointText(_session.SafePoint.Value);
            hex = "#5CE37D";
        }
        else if (!string.IsNullOrEmpty(_session.LastLine))
        {
            plain = _session.LastLine;
            hex =
                plain.StartsWith("No safe") || plain.StartsWith("Safe spot invalidated")
                    ? "#FF7A59"
                    : "#FFB86B";
        }
        else if (_session.SafePoint.HasValue)
        {
            plain = SafePointText(_session.SafePoint.Value);
            hex = "#5CE37D";
        }
        else
        {
            plain = "No test result yet.";
            hex = "#8B949E";
        }

        markup = "<color=" + hex + ">" + plain + "</color>";
    }

    private static string SafePointText(Vector3 point)
    {
        return "SAFE SPOT FOUND  "
            + point.x.ToString("0.0")
            + " / "
            + point.y.ToString("0.0")
            + " / "
            + point.z.ToString("0.0");
    }

    private void DrawFontFooter()
    {
        float buttonWidth = Mathf.Max(38f, _fontSize * 2f + 16f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Font size: " + _fontSize + " px", _small);
        if (FontButton("A-", buttonWidth))
        {
            SetFontSize(_fontSize - 1);
        }

        if (FontButton("A+", buttonWidth))
        {
            SetFontSize(_fontSize + 1);
        }

        GUILayout.EndHorizontal();
    }

    private bool FontButton(string text, float width)
    {
        return GUILayout.Button(
            text,
            _button,
            GUILayout.Width(width),
            GUILayout.Height(ButtonHeight(24f))
        );
    }

    private void DrawScanResult()
    {
        TestPlan plan = TestPlan.Create(_scan.Nest);
        RefreshRadarSector(_scan, plan);
        GUILayout.Label(
            "Grid "
                + Mod.Meters(_scan.CellSize, _scan.CellSize)
                + "  ·  "
                + _scan.Cells.Count
                + " cells  ·  spawnable points: "
                + _scan.CountSpawnable,
            _small
        );
        GUILayout.Label(
            "Fire damage: "
                + _scan.CountFire
                + "   ·   Burning marker: "
                + _scan.CountMarker
                + "   ·   blocked: "
                + _scan.CountBlocked
                + "   ·   no floor: "
                + _scan.CountNoFloor,
            _small
        );
        GUILayout.Label(
            "Safe area: "
                + (_scan.AreaSafe + _scan.AreaMarker).ToString("0.0")
                + " m2 of "
                + _scan.AreaSpawnable.ToString("0.0")
                + " m2",
            _small
        );
        GUILayout.Label(
            "Spawn limit: "
                + _scan.LimitPoints.Count
                + " points next to a structure or at the spawn edge, for the map and the safe areas.",
            _small
        );

        if (_scan.RandomValid > 0)
        {
            GUILayout.Label(
                "Nest samples: "
                    + _scan.RandomValid
                    + " valid  ·  "
                    + _scan.RandomFire
                    + " in fire  ·  "
                    + _scan.RandomSafe
                    + " safe ("
                    + _scan.RandomSafePercent.ToString("0.0")
                    + " %)  ·  of which marker: "
                    + _scan.RandomMarker
                    + "  ·  on a piece: "
                    + _scan.NestSamplesOnPiece,
                _small
            );

            if (_scan.NestSamplePieces.Count > 0)
            {
                var parts = new List<string>();
                foreach (KeyValuePair<string, int> pair in _scan.NestSamplePieces)
                {
                    parts.Add(pair.Key + ": " + pair.Value);
                }

                GUILayout.Label(
                    "Pieces under the nest samples: " + string.Join(", ", parts),
                    _small
                );
            }
        }

        if (!_scan.HasSpawnable)
        {
            GUILayout.Label("No spawn point: the nest cannot create a creature.", _label);
        }
        else if (_scan.RandomValid > 0 && _scan.RandomSafe == 0)
        {
            GUILayout.Label(
                "OK on " + _scan.RandomValid + " valid samples: no sample is outside the fire.",
                _good
            );
        }
        else if (_scan.RandomValid == 0 && _scan.HasSafe)
        {
            SafeCluster nearest = _scan.NearestCluster;
            GUILayout.Label(
                "RISK: safe spots: "
                    + _scan.Clusters.Count
                    + ". Nearest: "
                    + (nearest != null ? nearest.Area.ToString("0.0") : "0.0")
                    + " m2 at "
                    + Mod.Meters(nearest != null ? nearest.DistanceToNest : 0f)
                    + " from the nest.",
                _bad
            );
        }
        else
        {
            GUILayout.Label("No safe point in the grid (sample, not a proof).", _good);
        }

        GUILayout.BeginHorizontal();
        if (_radar)
        {
            GUILayout.Box(_radar, GUILayout.Width(176f), GUILayout.Height(176f));
        }

        GUILayout.BeginVertical(GUILayout.Width(230f));
        GUILayout.Label("<color=#FF6B4A>■</color> fire damage (Fire.Dot / Aoe)", _small);
        GUILayout.Label("<color=#E8C24A>■</color> Burning marker (no damage)", _small);
        GUILayout.Label("<color=#5CE37D>■</color> no damage", _small);
        GUILayout.Label("<color=#8B949E>■</color> blocked by a structure", _small);
        GUILayout.Label("<color=#2B3038>■</color> no floor", _small);
        if (plan.AngleActive)
        {
            GUILayout.Label(
                "<color=#73CCFF>—</color> blue rays: test angle sector. Dim: outside the sector.",
                _small
            );
        }

        GUILayout.Space(6f);
        GUILayout.Label(
            "Damage: Fire.Dot (1 s) and the brazier Aoe (hit on contact, then 1 s). The Aoe volume is its collider: 0.6 m for the hanging brazier, not m_radius (4 m).",
            _wrap
        );
        GUILayout.Label(
            "The Burning marker (EffectArea) does not hurt: SE_Burning comes from fire damage. The nest does not test fire (FindFloor + IsBlocked only).",
            _wrap
        );
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
    }

    // Shows how far the nearest and farthest spawn point are, so a distance
    // range that holds no point is easy to correct. Values use the same
    // precision as the grid step. While a test runs, the lines use the plan
    // captured at its start, so a config change cannot move the range.
    private void DrawSpawnPointDistances(TestPlan configPlan)
    {
        TestPlan plan =
            _session.Running && _session.ActivePlan != null ? _session.ActivePlan : configPlan;
        float step = plan.Step > 0f ? plan.Step : Mod.GridStep;
        ScanStats stats = default;
        bool hasStats =
            _scan != null
            && _scan.Nest == _nest
            && _scan.Cells.Count > 0
            && Mathf.Approximately(_scan.CellSize, step)
            && TryScanStats(plan, out stats);

        if (
            _session.QueueNest == _nest
            && _session.QueueNearestDistance >= 0f
            && Mathf.Approximately(_session.QueueDistanceStep, step)
            && _session.QueueAngleActive == plan.AngleActive
            && _session.QueueAngleWrap == plan.AngleWrap
            && Mathf.Approximately(_session.QueueMinAngle, plan.MinAngle)
            && Mathf.Approximately(_session.QueueMaxAngle, plan.MaxAngle)
        )
        {
            GUILayout.Label(
                "Spawn points at step "
                    + Mod.Meters(_session.QueueDistanceStep, _session.QueueDistanceStep)
                    + ": nearest "
                    + Mod.Meters(_session.QueueNearestDistance, _session.QueueDistanceStep)
                    + "  ·  farthest "
                    + Mod.Meters(_session.QueueFarthestDistance, _session.QueueDistanceStep)
                    + "  (last empty-range test"
                    + (plan.AngleActive ? ", angles " + plan.AngleText : "")
                    + ")",
                _spawnPointsLine
            );
        }
        else if (hasStats)
        {
            GUILayout.Label(
                stats.SpawnNearest >= 0f
                    ? "Spawn points: nearest "
                        + Mod.Meters(stats.SpawnNearest, _scan.CellSize)
                        + "  ·  farthest "
                        + Mod.Meters(stats.SpawnFarthest, _scan.CellSize)
                        + "  (scan grid "
                        + Mod.Meters(_scan.CellSize, _scan.CellSize)
                        + (plan.AngleActive ? ", angles " + plan.AngleText : "")
                        + ")"
                    : plan.AngleActive
                        ? "Spawn points: none in the scan grid for the angle range."
                        : "Spawn points: none in the scan grid.",
                _spawnPointsLine
            );
        }
        else
        {
            GUILayout.Label(
                "Spawn points: scan the area at the current step to measure the nearest and farthest distance.",
                _spawnPointsLine
            );
        }

        if (!hasStats)
        {
            GUILayout.Label(
                "No-damage points: scan the area at the current step to measure them.",
                _small
            );
            return;
        }

        string angleText = plan.AngleActive ? ", angles " + plan.AngleText : "";
        GUILayout.Label(
            stats.SafeCount > 0
                ? "No-damage points (whole scan): "
                    + SafeCounts(stats.SafeCount, stats.SafeNearest, stats.SafeFarthest)
                    + "  (scan grid "
                    + Mod.Meters(_scan.CellSize, _scan.CellSize)
                    + angleText
                    + ")"
                : "No-damage points (whole scan): none in the scan grid"
                    + (plan.AngleActive ? " for the angle range." : "."),
            _small
        );

        if (!string.IsNullOrEmpty(plan.Error))
        {
            return;
        }

        string rangeText =
            Mod.Meters(plan.Min, _scan.CellSize) + " - " + Mod.Meters(plan.Outer, _scan.CellSize);
        bool rangeLimited = plan.Min > 0f || plan.Outer < plan.Radius;
        if (!rangeLimited)
        {
            GUILayout.Label(
                "No-damage points in test range "
                    + rangeText
                    + ": "
                    + (
                        stats.RangeSafeCount > 0
                            ? SafeCounts(
                                stats.RangeSafeCount,
                                stats.RangeSafeNearest,
                                stats.RangeSafeFarthest
                            )
                            : "none"
                    )
                    + " (same as whole scan).",
                _small
            );
            return;
        }

        GUILayout.Label(
            stats.RangeSafeCount > 0
                ? "No-damage points in test range "
                    + rangeText
                    + ": "
                    + SafeCounts(
                        stats.RangeSafeCount,
                        stats.RangeSafeNearest,
                        stats.RangeSafeFarthest
                    )
                    + angleText
                : "No-damage points in test range "
                    + rangeText
                    + ": none"
                    + (plan.AngleActive ? " for the angle range." : "."),
            _small
        );
    }

    private string SafeCounts(int count, float nearest, float farthest)
    {
        return count
            + (count == 1 ? " cell" : " cells")
            + "  ·  nearest "
            + Mod.Meters(nearest, _scan.CellSize)
            + "  ·  farthest "
            + Mod.Meters(farthest, _scan.CellSize);
    }

    // Spawnable and no-damage counts and distances for the panel. Cached
    // because the angle filter can walk a full scan grid on each frame.
    private bool TryScanStats(TestPlan plan, out ScanStats stats)
    {
        stats = default;
        if (_scan == null || _scan.Nest != _nest || _scan.Cells.Count == 0)
        {
            return false;
        }

        if (
            _statsCached
            && _statsScan == _scan
            && _statsAngleActive == plan.AngleActive
            && _statsAngleWrap == plan.AngleWrap
            && Mathf.Approximately(_statsMinAngle, plan.MinAngle)
            && Mathf.Approximately(_statsMaxAngle, plan.MaxAngle)
            && Mathf.Approximately(_statsMinDistance, plan.Min)
            && Mathf.Approximately(_statsMaxDistance, plan.Outer)
        )
        {
            stats = _stats;
            return true;
        }

        stats = _scan.GetStats(plan);
        _statsScan = _scan;
        _statsAngleActive = plan.AngleActive;
        _statsAngleWrap = plan.AngleWrap;
        _statsMinAngle = plan.MinAngle;
        _statsMaxAngle = plan.MaxAngle;
        _statsMinDistance = plan.Min;
        _statsMaxDistance = plan.Outer;
        _stats = stats;
        _statsCached = true;
        return true;
    }

    private bool HasContourScan(TestPlan plan)
    {
        return _scan != null
            && _scan.Nest == _nest
            && _scan.Cells.Count > 0
            && plan.Step > 0f
            && Mathf.Approximately(_scan.CellSize, plan.Step);
    }

    private bool TryContourCount(TestPlan plan, out int count)
    {
        count = 0;
        if (!HasContourScan(plan))
        {
            return false;
        }

        if (
            _contourCached
            && _contourScan == _scan
            && _contourAngleActive == plan.AngleActive
            && _contourAngleWrap == plan.AngleWrap
            && Mathf.Approximately(_contourMinAngle, plan.MinAngle)
            && Mathf.Approximately(_contourMaxAngle, plan.MaxAngle)
            && Mathf.Approximately(_contourMinDistance, plan.Min)
            && Mathf.Approximately(_contourMaxDistance, plan.Outer)
        )
        {
            count = _contourCount;
            return true;
        }

        count = _scan.CountNoDamageContour(plan);
        _contourScan = _scan;
        _contourAngleActive = plan.AngleActive;
        _contourAngleWrap = plan.AngleWrap;
        _contourMinAngle = plan.MinAngle;
        _contourMaxAngle = plan.MaxAngle;
        _contourMinDistance = plan.Min;
        _contourMaxDistance = plan.Outer;
        _contourCount = count;
        _contourCached = true;
        return true;
    }

    private void DrawContourEstimate(TestPlan plan)
    {
        if (!HasContourScan(plan))
        {
            GUILayout.Label(
                "Contour test: run Scan area at the current step to get the point count.",
                _bad
            );
            return;
        }

        TryContourCount(plan, out int points);
        if (points < 1)
        {
            GUILayout.Label("Contour test: no no-damage contour point in this range.", _bad);
            return;
        }

        int witnesses = Mod.NestSpawnWitnesses.Value
            ? 1
            : Mathf.Clamp(Mod.ProbeCount.Value, 1, 1000);
        float seconds = EstimateSeconds(points, witnesses);

        GUILayout.Label(
            "Contour test at step "
                + plan.Step.ToString("0.###")
                + " m"
                + (plan.AngleActive ? "  ·  angles " + plan.AngleText : "")
                + ": "
                + points
                + (points == 1 ? " no-damage contour point" : " no-damage contour points")
                + "  ·  "
                + Duration(seconds)
                + " at "
                + Mod.FixedRate
                + " fixed steps/s with "
                + (
                    Mod.NestSpawnWitnesses.Value
                        ? "1 real nest witness at a time"
                        : witnesses + (witnesses == 1 ? " witness" : " witnesses")
                )
                + (Mod.NestSpawnWitnesses.Value ? "  ·  nest spawner" : "")
                + (
                    Mod.StopAtFirstSafe.Value
                        ? "  ·  worst case, stops at the first safe spot"
                        : "  ·  full run, at least this long"
                ),
            _estimateLine
        );
    }

    // Shows the test size and a rough run time before the test starts. The
    // plan comes from the same TestPlan as the queue, and the spawnable share
    // from the scan cells inside the selected ring. The time assumes the
    // longer of one fire period and the fixed-frame delay, at the live fixed
    // step rate. With nest-spawn witnesses it adds one nest interval per
    // point, because the spawner runs one point at a time.
    private void DrawEstimate()
    {
        if (!_nest)
        {
            return;
        }

        TestPlan plan = TestPlan.Create(_nest);
        DrawSpawnPointDistances(plan);
        if (!string.IsNullOrEmpty(plan.Error))
        {
            GUILayout.Label("Test estimate: no test. " + plan.Error, _bad);
            return;
        }

        if (plan.ContourOnly)
        {
            DrawContourEstimate(plan);
            return;
        }

        float outer = plan.Outer;
        float inner = plan.Min;
        float cells =
            Mathf.PI
            * (outer * outer - inner * inner)
            / (plan.Step * plan.Step)
            * plan.AngleFraction;
        float share = SpawnableShare(_scan, _nest, inner, outer, plan);
        bool fromScan = share >= 0f;
        if (!fromScan)
        {
            share = 1f;
        }

        float points = cells * share;
        if (points < 1f)
        {
            GUILayout.Label("Test estimate: no point in this range at this step.", _bad);
            return;
        }

        int witnesses = Mod.NestSpawnWitnesses.Value
            ? 1
            : Mathf.Clamp(Mod.ProbeCount.Value, 1, 1000);
        float seconds = EstimateSeconds(points, witnesses);

        GUILayout.Label(
            "Test estimate at step "
                + plan.Step.ToString("0.###")
                + " m"
                + (plan.AngleActive ? "  ·  angles " + plan.AngleText : "")
                + ": "
                + (fromScan ? "about " : "up to ")
                + Mathf.RoundToInt(points)
                + " points  ·  "
                + Duration(seconds)
                + " at "
                + Mod.FixedRate
                + " fixed steps/s with "
                + (
                    Mod.NestSpawnWitnesses.Value
                        ? "1 real nest witness at a time"
                        : witnesses + (witnesses == 1 ? " witness" : " witnesses")
                )
                + (Mod.NestSpawnWitnesses.Value ? "  ·  nest spawner" : "")
                + (
                    Mod.StopAtFirstSafe.Value
                        ? "  ·  worst case, stops at the first safe spot"
                        : "  ·  full run, at least this long"
                ),
            _estimateLine
        );
    }

    // Share of the scan cells in the ring that pass the nest spawn rule. -1
    // when the scan does not cover this nest. Cached for the open panel.
    private float SpawnableShare(
        ScanResult scan,
        SpawnArea nest,
        float min,
        float max,
        TestPlan plan
    )
    {
        if (scan == null || !scan.Nest || scan.Nest != nest || scan.Cells.Count == 0)
        {
            return -1f;
        }

        if (
            _shareScan == scan
            && Mathf.Approximately(_shareMin, min)
            && Mathf.Approximately(_shareMax, max)
            && _shareAngleActive == plan.AngleActive
            && _shareAngleWrap == plan.AngleWrap
            && Mathf.Approximately(_shareAngleMin, plan.MinAngle)
            && Mathf.Approximately(_shareAngleMax, plan.MaxAngle)
        )
        {
            return _shareValue;
        }

        Vector3 center = nest.transform.position;
        float minSq = min * min;
        float maxSq = max * max;
        int spawnable = 0;
        int total = 0;
        int spawnableAll = 0;
        int totalAll = 0;

        foreach (ScanCell cell in scan.Cells)
        {
            float dx = cell.Point.x - center.x;
            float dz = cell.Point.z - center.z;
            if (!plan.HasAngle(dx, dz))
            {
                continue;
            }

            totalAll++;
            bool isSpawnable =
                cell.Kind == CellKind.FireDamage
                || cell.Kind == CellKind.BurningMarker
                || cell.Kind == CellKind.Safe;
            if (isSpawnable)
            {
                spawnableAll++;
            }

            float squared = dx * dx + dz * dz;
            if (squared < minSq || squared > maxSq)
            {
                continue;
            }

            total++;
            if (isSpawnable)
            {
                spawnable++;
            }
        }

        _shareScan = scan;
        _shareMin = min;
        _shareMax = max;
        _shareAngleActive = plan.AngleActive;
        _shareAngleWrap = plan.AngleWrap;
        _shareAngleMin = plan.MinAngle;
        _shareAngleMax = plan.MaxAngle;

        // A ring thinner than the scan cell can hold no scan cell. Use the
        // share of the sector then, instead of claiming the ring is empty.
        _shareValue =
            total > 0
                ? (float)spawnable / total
                : totalAll > 0
                    ? (float)spawnableAll / totalAll
                    : 0f;
        return _shareValue;
    }

    // Elapsed time and a remaining estimate while the test runs. The share of
    // grid cells the test has taken gives the progress; the run is much longer
    // than the time spent so far, so the total scales from the same rate.
    private void DrawRunProgress()
    {
        float elapsed = _session.ElapsedSeconds;
        float progress = _session.Progress;
        string line = "Elapsed " + Clock(elapsed);

        if (progress >= 0.995f)
        {
            line += "  ·  last points";
        }
        else if (progress >= 0.005f)
        {
            float remaining = elapsed * (1f - progress) / progress;
            line +=
                "  ·  "
                + (progress * 100f).ToString(progress < 0.1f ? "0.0" : "0")
                + " % done, remaining "
                + Duration(remaining);
        }
        else
        {
            line += "  ·  remaining: measuring...";
        }

        GUILayout.Label(line, _estimateLine);
    }

    private static string Clock(float seconds)
    {
        int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
        int hours = total / 3600;
        int minutes = total % 3600 / 60;
        int rest = total % 60;
        return hours > 0
            ? hours + ":" + minutes.ToString("00") + ":" + rest.ToString("00")
            : minutes + ":" + rest.ToString("00");
    }

    private static float EstimateSeconds(float points, int witnesses)
    {
        float seconds =
            Mathf.CeilToInt(points / witnesses)
            * Mathf.Max(BurnTest.WaitEstimate, Mod.StepFramesSeconds);
        if (Mod.NestSpawnWitnesses.Value)
        {
            // One nest update per point, before the batch wait.
            seconds += Mathf.CeilToInt(points) * Mod.NestSpawnInterval.Value;
        }

        return seconds;
    }

    private static string Duration(float seconds)
    {
        if (seconds < 60f)
        {
            return "under 1 min";
        }

        if (seconds < 3600f)
        {
            return "about " + Mathf.Max(1, Mathf.RoundToInt(seconds / 60f)) + " min";
        }

        int hours = Mathf.RoundToInt(seconds / 3600f);
        if (hours < 48)
        {
            return "about " + hours + " h";
        }

        return "about " + (hours / 24f).ToString("0.#") + " days";
    }

    private void DrawSpawner()
    {
        GUILayout.Space(6f);
        float axisWidth = Mathf.Max(14f, _fontSize);
        float fieldWidth = Mathf.Clamp(78f + (_fontSize - 12) * 3.2f, 78f, 116f);
        GUILayout.Label("Spawn a Greydwarf", _label);
        GUILayout.Label(
            "The last safe spot (body position) fills X, Y and Z. You can edit the values before spawning.",
            _small
        );

        GUILayout.BeginHorizontal();
        GUILayout.Label("X", _small, GUILayout.Width(axisWidth));
        _spawnX = GUILayout.TextField(_spawnX, _field, GUILayout.Width(fieldWidth));
        GUILayout.Label("Y", _small, GUILayout.Width(axisWidth));
        _spawnY = GUILayout.TextField(_spawnY, _field, GUILayout.Width(fieldWidth));
        GUILayout.Label("Z", _small, GUILayout.Width(axisWidth));
        _spawnZ = GUILayout.TextField(_spawnZ, _field, GUILayout.Width(fieldWidth));
        GUILayout.EndHorizontal();

        bool nestMethod = Mod.SpawnMethod.Value == GreydwarfSpawnMethod.NestSpawner;
        bool pending = NestSpawn.Pending;
        bool canSpawn = !_session.Running && !pending;
        GUI.enabled = canSpawn;
        if (GUILayout.Button("Spawn Greydwarf", _button, GUILayout.Height(ButtonHeight(26f))))
        {
            SpawnGreydwarf();
        }

        GUI.enabled = !pending;
        if (
            GUILayout.Button(
                (nestMethod ? "[X] " : "[ ] ") + "Spawn with the nest spawner",
                _button,
                GUILayout.Height(ButtonHeight(24f))
            )
        )
        {
            Mod.SpawnMethod.Value = nestMethod
                ? GreydwarfSpawnMethod.Instantiate
                : GreydwarfSpawnMethod.NestSpawner;
            AddLog(
                Mod.SpawnMethod.Value == GreydwarfSpawnMethod.NestSpawner
                    ? "Spawn method: the nest spawner (manual button only)."
                    : "Spawn method: an instantiated clone (manual button only)."
            );
        }

        GUI.enabled = true;

        GUILayout.Label(
            Mod.SpawnMethod.Value == GreydwarfSpawnMethod.NestSpawner
                ? "The nearest nest runs its own spawn at the point, normal level 1. Interval "
                    + Mod.NestSpawnInterval.Value.ToString("0.##")
                    + " s (nest update tick), then the old value comes back."
                : "A clone appears at the exact point. Its body has normal physics.",
            _small
        );
        GUILayout.Label(
            "Only the Spawn Greydwarf button uses this choice. Test witnesses are clones, unless Witnesses from the nest spawner is on. The test uses the nest spawner for those witnesses and for the Real AI check.",
            _small
        );
        GUILayout.Label(NestSpawn.Status, _small);

        if (!canSpawn)
        {
            GUILayout.Label(
                pending
                    ? "Waiting for the nest to create the Greydwarf..."
                    : "Stop the test before spawning a Greydwarf.",
                _small
            );
        }
    }

    private void SpawnGreydwarf()
    {
        if (!Player.m_localPlayer || !ZNetScene.instance)
        {
            AddLog("No world loaded.");
            return;
        }

        if (!Mod.IsHost)
        {
            Mod.Message("Only the world host can spawn a Greydwarf.");
            AddLog("Spawn refused: run on the host.");
            return;
        }

        if (
            !TryFloat(_spawnX, out float x)
            || !TryFloat(_spawnY, out float y)
            || !TryFloat(_spawnZ, out float z)
        )
        {
            AddLog("Enter valid X, Y and Z numbers.");
            return;
        }

        Vector3 point = new Vector3(x, y, z);
        if (Mod.SpawnMethod.Value == GreydwarfSpawnMethod.NestSpawner)
        {
            SpawnArea nest = _nest;
            if (!nest || Vector3.Distance(nest.transform.position, point) > NestUtil.SearchRadius)
            {
                nest = NestUtil.FindNearest(point);
            }

            if (Mod.BlockNestSpawns.Value)
            {
                AddLog("Nest spawn refused: Block nest spawns is on.");
                Mod.Message("Turn off Block nest spawns first.");
                return;
            }

            if (!NestSpawn.Request(nest, point, Mod.NestSpawnInterval.Value))
            {
                AddLog(NestSpawn.Status);
                Mod.Message(NestSpawn.Status);
                return;
            }

            AddLog(NestSpawn.Status);
            return;
        }

        GameObject prefab = ZNetScene.instance.GetPrefab("Greydwarf");
        if (!prefab)
        {
            AddLog("Greydwarf prefab not found.");
            return;
        }

        GameObject go = UnityEngine.Object.Instantiate(
            prefab,
            point,
            Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f)
        );
        if (!go)
        {
            AddLog("Greydwarf spawn failed.");
            return;
        }

        Character character = go.GetComponent<Character>();
        if (character && Mod.NoGreydwarfPush.Value)
        {
            GreydwarfPushGuard.Add(character);
        }

        string where =
            point.x.ToString("0.##")
            + " / "
            + point.y.ToString("0.##")
            + " / "
            + point.z.ToString("0.##");
        AddLog("Greydwarf spawned at " + where + ".");
        Mod.Message("Greydwarf spawned.");
    }

    private static bool TryFloat(string text, out float value)
    {
        // Accept a decimal comma too: the game always uses a point.
        if (
            !float.TryParse(
                text.Replace(',', '.'),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value
            )
        )
        {
            return false;
        }

        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private void DrawSession()
    {
        string state = _session.Running ? "Test running" : "Test stopped";
        GUILayout.Label(
            state
                + "  ·  witnesses: "
                + _session.ProbeTotal
                + "  ·  tests: "
                + _session.Tests
                + "  ·  grid left: "
                + _session.GridRemaining
                + "  ·  safe spots: "
                + _session.Confirmed
                + "  ·  in fire: "
                + _session.Burned,
            _small
        );

        if (!string.IsNullOrEmpty(_session.PointSource))
        {
            GUILayout.Label("Test points: " + _session.PointSource, _small);
        }

        if (!string.IsNullOrEmpty(_session.AiCheckLine))
        {
            GUIStyle style = _session.AiCheckFailed
                ? _bad
                : _session.AiCheckPassed
                    ? _good
                    : _small;
            GUILayout.Label(_session.AiCheckLine, style);
        }

        if (
            _session.StatusOnly > 0
            || _session.Mismatches > 0
            || _session.Blocked > 0
            || _session.Outside > 0
            || _session.Moved > 0
            || _session.NotGround > 0
        )
        {
            GUILayout.Label(
                "status only: "
                    + _session.StatusOnly
                    + "  ·  mismatches: "
                    + _session.Mismatches
                    + "  ·  blocked: "
                    + _session.Blocked
                    + "  ·  outside: "
                    + _session.Outside
                    + "  ·  moved: "
                    + _session.Moved
                    + "  ·  on a piece: "
                    + _session.NotGround,
                _small
            );
        }

        if (!_session.StatusAvailable)
        {
            GUILayout.Label("The witness is not owned locally: run the test on the host.", _bad);
        }
    }

    private void DrawLog()
    {
        if (_log.Count == 0)
        {
            return;
        }

        GUILayout.Space(4f);
        _logScroll = GUILayout.BeginScrollView(_logScroll, GUILayout.Height(64f));
        for (int i = _log.Count - 1; i >= 0; i--)
        {
            GUILayout.Label(_log[i], _small);
        }

        GUILayout.EndScrollView();
    }

    private void ScanNow()
    {
        if (!Player.m_localPlayer)
        {
            return;
        }

        _nest = NestUtil.FindNearest(Player.m_localPlayer.transform.position);
        if (!_nest)
        {
            _scan = null;
            Mod.Message("No Greydwarf nest within 100 m.");
            AddLog("No nest found.");
            return;
        }

        if (_session.Running)
        {
            _session.StopAndClean();
        }

        Mod.ObservedSpawns = 0;
        Mod.ObservedSpawnsInFire = 0;

        _scan = BurnScan.Run(_nest);
        if (_scan == null)
        {
            AddLog("Scan failed.");
            return;
        }

        TestPlan plan = TestPlan.Create(_nest);
        BuildRadar(_scan, plan);
        SceneMarkers.DrawScan(_scan);
        SceneMarkers.ShowSector(_nest, plan);
        _session.ResetResults();

        AddLog(
            "Scan: "
                + _scan.CountSafe
                + " safe points out of "
                + _scan.CountSpawnable
                + " spawnable points."
        );
        Mod.Message(
            _scan.HasSafe ? "Scan: areas with no fire damage exist." : "Scan: no safe point found."
        );
    }

    private void StartTest()
    {
        if (NestSpawn.Pending)
        {
            AddLog("Wait for the nest spawn, or it appears during the test.");
            Mod.Message("Wait for the nest spawn first.");
            return;
        }

        if (Mod.NestSpawnWitnesses.Value)
        {
            if (Mod.BlockNestSpawns.Value)
            {
                AddLog("Nest-spawn witnesses need Block nest spawns off.");
                Mod.Message("Turn off Block nest spawns first.");
                return;
            }

            if (SpawnSystem.m_nospawn)
            {
                AddLog("Spawning is disabled by the nospawn command.");
                Mod.Message("Spawning is disabled by the nospawn command.");
                return;
            }
        }

        if (!_nest)
        {
            _nest = NestUtil.FindNearest(Player.m_localPlayer.transform.position);
        }

        if (!_nest)
        {
            AddLog("No nest found.");
            return;
        }

        if (Mod.SafeContourOnly.Value)
        {
            TestPlan contourPlan = TestPlan.Create(_nest);
            if (!string.IsNullOrEmpty(contourPlan.Error))
            {
                AddLog(contourPlan.Error);
                Mod.Message(contourPlan.Error);
                return;
            }

            if (!HasContourScan(contourPlan))
            {
                AddLog("Contour test needs Scan area at the current step.");
                Mod.Message("Contour test needs Scan area at the current step.");
                return;
            }
        }

        // The test walks its own grid in the distance range, so it does not
        // need the scan. A light result is enough when the panel has no scan
        // for this nest.
        if (_scan == null || !_scan.Nest || _scan.Nest != _nest)
        {
            _scan = BurnScan.Light(_nest);
            _session.ResetResults();
            SceneMarkers.Clear();
        }

        SceneMarkers.ShowSector(_nest, TestPlan.Create(_nest));

        if (_scan != null)
        {
            _session.Begin(_scan);
            if (_session.Running)
            {
                AddLog("Test started on " + _scan.NestName + " (" + _session.PointSource + ").");
            }
            else
            {
                AddLog(_session.LastLine);
            }
        }
    }

    private void AddLog(string line)
    {
        _log.Add(line);
        if (_log.Count > 30)
        {
            _log.RemoveAt(0);
        }
    }

    private void RefreshRadarSector(ScanResult scan, TestPlan plan)
    {
        if (scan == null)
        {
            return;
        }

        if (
            _radar
            && _radarAngleActive == plan.AngleActive
            && _radarAngleWrap == plan.AngleWrap
            && Mathf.Approximately(_radarAngleMin, plan.MinAngle)
            && Mathf.Approximately(_radarAngleMax, plan.MaxAngle)
        )
        {
            return;
        }

        BuildRadar(scan, plan);
    }

    private void BuildRadar(ScanResult scan, TestPlan plan)
    {
        if (_radar)
        {
            UnityEngine.Object.Destroy(_radar);
        }

        const int size = 180;
        var kinds = new Dictionary<long, CellKind>();
        foreach (ScanCell cell in scan.Cells)
        {
            kinds[BurnScan.Key(cell.Ix, cell.Iz)] = cell.Kind;
        }

        _radar = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "SpawnerTester_Radar",
        };

        var pixels = new Color[size * size];
        float radius = scan.Radius;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float wx = ((x + 0.5f) / size * 2f - 1f) * radius;
                float wz = ((y + 0.5f) / size * 2f - 1f) * radius;
                Color color = new Color(0f, 0f, 0f, 0f);

                if (wx * wx + wz * wz <= radius * radius)
                {
                    int ix = Mathf.RoundToInt(wx / scan.CellSize - 0.5f);
                    int iz = Mathf.RoundToInt(wz / scan.CellSize - 0.5f);

                    CellKind kind;
                    if (kinds.TryGetValue(BurnScan.Key(ix, iz), out kind))
                    {
                        color = ColorFor(kind);
                    }
                    else
                    {
                        color = new Color(0.12f, 0.13f, 0.15f, 0.9f);
                    }
                }

                pixels[y * size + x] = color;
            }
        }

        if (plan != null && plan.AngleActive)
        {
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float wx = ((x + 0.5f) / size * 2f - 1f) * radius;
                    float wz = ((y + 0.5f) / size * 2f - 1f) * radius;
                    if (plan.HasAngle(wx, wz))
                    {
                        continue;
                    }

                    int index = y * size + x;
                    Color color = pixels[index];
                    if (color.a > 0f)
                    {
                        pixels[index] = new Color(
                            color.r * 0.35f,
                            color.g * 0.35f,
                            color.b * 0.35f,
                            color.a
                        );
                    }
                }
            }

            Color rayColor = new Color(0.45f, 0.8f, 1f, 1f);
            DrawRadarRay(pixels, size, radius, plan.MinAngle, rayColor);
            DrawRadarRay(pixels, size, radius, plan.MaxAngle, rayColor);
        }

        _radar.SetPixels(pixels);
        _radar.Apply();
        _radarAngleActive = plan != null && plan.AngleActive;
        _radarAngleMin = plan != null ? plan.MinAngle : 0f;
        _radarAngleMax = plan != null ? plan.MaxAngle : 0f;
        _radarAngleWrap = plan != null && plan.AngleWrap;
    }

    private static void DrawRadarRay(
        Color[] pixels,
        int size,
        float radius,
        float angleDegrees,
        Color color
    )
    {
        float radians = angleDegrees * Mathf.Deg2Rad;
        float dx = Mathf.Sin(radians);
        float dz = Mathf.Cos(radians);
        int steps = Mathf.Max(2, size / 2);

        for (int i = 0; i <= steps; i++)
        {
            float distance = radius * i / steps;
            int x = Mathf.RoundToInt((dx * distance / radius * 0.5f + 0.5f) * (size - 1));
            int y = Mathf.RoundToInt((dz * distance / radius * 0.5f + 0.5f) * (size - 1));
            if (x >= 0 && x < size && y >= 0 && y < size)
            {
                pixels[y * size + x] = color;
            }
        }
    }

    private static Color ColorFor(CellKind kind)
    {
        switch (kind)
        {
            case CellKind.Safe:
                return new Color(0.36f, 0.89f, 0.49f, 1f);
            case CellKind.BurningMarker:
                return new Color(0.91f, 0.76f, 0.29f, 1f);
            case CellKind.FireDamage:
                return new Color(1f, 0.42f, 0.29f, 1f);
            case CellKind.Blocked:
                return new Color(0.55f, 0.58f, 0.62f, 1f);
            default:
                return new Color(0.17f, 0.19f, 0.22f, 1f);
        }
    }

    private void InitStyles()
    {
        int size = Mathf.Clamp(Mod.FontSize.Value, Mod.FontMin, Mod.FontMax);
        int titleSize = size + 1;
        int smallSize = Mathf.Max(Mod.FontMin, size - 1);
        int titlePadding = Mathf.Max(26, size * 2 + 2);

        _windowStyle = new GUIStyle(GUI.skin.window);
        _windowStyle.fontSize = size;
        _windowStyle.padding = new RectOffset(12, 12, titlePadding, 10);
        _windowStyle.normal = new GUIStyleState
        {
            background = _panelTexture,
            textColor = new Color(0.95f, 0.96f, 0.98f),
        };
        _windowStyle.onNormal = new GUIStyleState
        {
            background = _panelTexture,
            textColor = new Color(0.95f, 0.96f, 0.98f),
        };

        _title = MakeLabel(titleSize, new Color(1f, 0.87f, 0.55f), false, true);
        _result = MakeLabel(size + 4, Color.white, true, true);
        _result.alignment = TextAnchor.UpperLeft;
        _label = MakeLabel(size, new Color(0.90f, 0.92f, 0.95f), false, false);
        _small = MakeLabel(smallSize, new Color(0.78f, 0.81f, 0.85f), true, false);
        _spawnPointsLine = MakeLabel(smallSize, Color.white, true, false);
        _estimateLine = MakeLabel(smallSize, Color.white, true, false);
        _wrap = MakeLabel(smallSize, new Color(0.82f, 0.84f, 0.88f), true, false);
        _good = MakeLabel(smallSize, new Color(0.36f, 0.89f, 0.49f), true, true);
        _bad = MakeLabel(smallSize, new Color(1f, 0.45f, 0.33f), true, true);
        _button = new GUIStyle(GUI.skin.button)
        {
            fontSize = size,
            wordWrap = false,
            richText = true,
        };
        _field = new GUIStyle(GUI.skin.textField) { fontSize = size };
        _fontSize = size;
        SyncLineColors();
    }

    private void SyncLineColors()
    {
        _spawnPointsLine.normal.textColor = Mod.SpawnPointsColor.Value;
        _estimateLine.normal.textColor = Mod.TestEstimateColor.Value;
    }

    private float ButtonHeight(float minimum)
    {
        return Mathf.Max(minimum, _fontSize + 12f);
    }

    private void SetFontSize(int size)
    {
        Mod.FontSize.Value = Mathf.Clamp(size, Mod.FontMin, Mod.FontMax);
    }

    private static GUIStyle MakeLabel(int size, Color color, bool wrap, bool bold)
    {
        var style = new GUIStyle(GUI.skin.label);
        style.fontSize = size;
        style.wordWrap = wrap;
        style.richText = true;
        style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        style.normal = new GUIStyleState { textColor = color };
        return style;
    }

    private static Texture2D SolidTexture(Color color)
    {
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            name = "SpawnerTester_Panel"
        };
        texture.SetPixel(0, 0, color);
        texture.Apply();
        return texture;
    }

    // Turns the mod off while the game runs: close the panel, stop the test,
    // remove the witnesses and markers, and stop this component.
    internal void Shutdown()
    {
        SetOpen(false);
        if (_session)
        {
            _session.StopAndClean();
        }

        SceneMarkers.Clear();
        TestPointVisuals.Clear();
        NestSpawn.Cancel(false);
        enabled = false;
    }

    private void OnDestroy()
    {
        // A reload or a world exit must not keep the nest interval and limits
        // changed by a pending spawn request.
        NestSpawn.Cancel(false);

        if (_windowMoved)
        {
            SaveWindowPosition();
        }

        if (IsOpen)
        {
            IsOpen = false;
            Cursor.visible = _oldCursorVisible;
            Cursor.lockState = _oldLockMode;
        }

        if (_radar)
        {
            UnityEngine.Object.Destroy(_radar);
        }

        TestPointVisuals.Dispose();

        if (_panelTexture)
        {
            UnityEngine.Object.Destroy(_panelTexture);
        }
    }
}
