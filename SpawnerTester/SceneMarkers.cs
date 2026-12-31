namespace SpawnerTester;

// Small world rings and map pins for the scan results. If the game build does
// not ship a usable line shader, only the pins are used.
internal static class SceneMarkers
{
    private static readonly List<GameObject> s_rings = new();
    private static readonly List<Minimap.PinData> s_pins = new();
    private static readonly List<GameObject> s_sector = new();
    private static Material s_material;
    private static GameObject s_foundMarker;
    private static SpawnArea s_sectorNest;
    private static float s_sectorMin;
    private static float s_sectorMax;
    private static bool s_sectorWrap;
    private static bool s_sectorShown;
    private static Minimap.PinData s_sectorPin;

    private static readonly Color RingColor = new(1f, 0.82f, 0.25f, 0.55f);
    private static readonly Color SafeColor = new(0.36f, 0.89f, 0.49f, 0.85f);
    private static readonly Color SectorColor = new(0.45f, 0.8f, 1f, 0.95f);

    internal static void Clear()
    {
        ClearSector();
        foreach (GameObject ring in s_rings)
        {
            if (ring)
            {
                UnityEngine.Object.Destroy(ring);
            }
        }

        s_rings.Clear();

        if (Minimap.instance)
        {
            foreach (Minimap.PinData pin in s_pins)
            {
                Minimap.instance.RemovePin(pin);
            }
        }

        s_pins.Clear();

        if (s_foundMarker)
        {
            UnityEngine.Object.Destroy(s_foundMarker);
            s_foundMarker = null;
        }
    }

    internal static void DrawScan(ScanResult scan)
    {
        Clear();
        if (scan == null)
        {
            return;
        }

        AddRing(scan.Origin, scan.Radius, RingColor);

        if (scan.Clusters.Count > 0)
        {
            foreach (SafeCluster cluster in scan.Clusters)
            {
                float radius = Mathf.Clamp(Mathf.Sqrt(cluster.Area / Mathf.PI), 0.25f, scan.Radius);
                AddRing(cluster.Center, radius, SafeColor);
                AddPin(cluster.Center, "SAFE SPOT " + cluster.Area.ToString("0.0") + " m2");
            }

            return;
        }

        // Narrow gap that the grid missed: show the safe random points.
        for (int i = 0; i < scan.SafeSamples.Count && i < 8; i++)
        {
            AddRing(scan.SafeSamples[i], 0.35f, SafeColor);
            AddPin(scan.SafeSamples[i], "SAFE SPOT (sample)");
        }
    }

    // Shows the test angle sector as a blue arc and two rays from the nest
    // centre. It is separate from the scan markers, so a config change updates
    // only the sector. No scan is needed.
    internal static void ShowSector(SpawnArea nest, TestPlan plan)
    {
        if (!nest || plan == null || !plan.AngleActive)
        {
            if (s_sectorShown)
            {
                ClearSector();
            }

            return;
        }

        if (
            s_sectorNest == nest
            && s_sectorShown
            && Mathf.Approximately(s_sectorMin, plan.MinAngle)
            && Mathf.Approximately(s_sectorMax, plan.MaxAngle)
            && s_sectorWrap == plan.AngleWrap
        )
        {
            return;
        }

        ClearSector();
        s_sectorNest = nest;
        s_sectorMin = plan.MinAngle;
        s_sectorMax = plan.MaxAngle;
        s_sectorWrap = plan.AngleWrap;
        s_sectorShown = true;

        Vector3 origin = nest.transform.position;
        AddSectorPin(origin, "TEST SECTOR " + plan.AngleText);

        float radius = Mathf.Max(0.5f, nest.m_spawnRadius);
        float span = plan.AngleWrap
            ? 360f - plan.MinAngle + plan.MaxAngle
            : plan.MaxAngle - plan.MinAngle;
        if (span <= 0.05f)
        {
            return;
        }
        int count = Mathf.Clamp(Mathf.CeilToInt(span / 5f) + 1, 2, 73);
        var arc = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            float angle = plan.MinAngle + span * i / (count - 1f);
            arc[i] = Direction(angle) * radius + new Vector3(0f, 0.08f, 0f);
        }

        AddSectorLine(origin, arc, "SectorArc");
        AddSectorLine(
            origin,
            new[]
            {
                new Vector3(0f, 0.08f, 0f),
                Direction(plan.MinAngle) * radius + new Vector3(0f, 0.08f, 0f),
            },
            "SectorStart"
        );
        AddSectorLine(
            origin,
            new[]
            {
                new Vector3(0f, 0.08f, 0f),
                Direction(plan.MaxAngle) * radius + new Vector3(0f, 0.08f, 0f),
            },
            "SectorEnd"
        );
    }

    private static Vector3 Direction(float angle)
    {
        float radians = angle * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
    }

    private static void AddSectorLine(Vector3 origin, Vector3[] points, string name)
    {
        Material material = GetMaterial();
        if (!material || points.Length < 2)
        {
            return;
        }

        var go = new GameObject("SpawnerTester_" + name);
        go.transform.position = origin;

        var line = go.AddComponent<LineRenderer>();
        line.material = material;
        line.useWorldSpace = false;
        line.loop = false;
        line.positionCount = points.Length;
        line.startWidth = 0.08f;
        line.endWidth = 0.08f;
        line.startColor = SectorColor;
        line.endColor = SectorColor;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;

        for (int i = 0; i < points.Length; i++)
        {
            line.SetPosition(i, points[i]);
        }

        s_sector.Add(go);
    }

    private static void ClearSector()
    {
        foreach (GameObject go in s_sector)
        {
            if (go)
            {
                UnityEngine.Object.Destroy(go);
            }
        }

        s_sector.Clear();
        s_sectorNest = null;
        s_sectorMin = 0f;
        s_sectorMax = 0f;
        s_sectorWrap = false;
        s_sectorShown = false;

        if (s_sectorPin != null && Minimap.instance)
        {
            Minimap.instance.RemovePin(s_sectorPin);
        }

        s_sectorPin = null;
    }

    private static void AddSectorPin(Vector3 position, string name)
    {
        if (!Minimap.instance)
        {
            return;
        }

        try
        {
            s_sectorPin = Minimap.instance.AddPin(
                position,
                Minimap.PinType.Icon0,
                name,
                save: false,
                isChecked: false
            );
        }
        catch (Exception ex)
        {
            Mod.Log.LogWarning("Cannot add sector pin: " + ex.Message);
            s_sectorPin = null;
        }
    }

    internal static void AddFoundSafe(Vector3 point)
    {
        if (s_foundMarker)
        {
            UnityEngine.Object.Destroy(s_foundMarker);
            s_foundMarker = null;
        }

        s_foundMarker = AddRing(point, 0.6f, SafeColor);
        AddPin(point, "SAFE SPOT CONFIRMED");
    }

    private static GameObject AddRing(Vector3 center, float radius, Color color)
    {
        Material material = GetMaterial();
        if (!material)
        {
            return null;
        }

        var go = new GameObject("SpawnerTester_Ring");
        go.transform.position = center;

        var line = go.AddComponent<LineRenderer>();
        line.material = material;
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = 40;
        line.startWidth = 0.05f;
        line.endWidth = 0.05f;
        line.startColor = color;
        line.endColor = color;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;

        for (int i = 0; i < line.positionCount; i++)
        {
            float angle = 2f * Mathf.PI * i / line.positionCount;
            line.SetPosition(
                i,
                new Vector3(Mathf.Cos(angle) * radius, 0.08f, Mathf.Sin(angle) * radius)
            );
        }

        s_rings.Add(go);
        return go;
    }

    private static Material GetMaterial()
    {
        if (s_material)
        {
            return s_material;
        }

        Shader shader = Shader.Find("Sprites/Default");
        if (!shader)
        {
            shader = Shader.Find("Unlit/Color");
        }

        if (!shader)
        {
            shader = Shader.Find("Particles/Standard Unlit");
        }

        if (!shader)
        {
            return null;
        }

        s_material = new Material(shader) { name = "SpawnerTester_Line" };
        return s_material;
    }

    private static void AddPin(Vector3 position, string name)
    {
        if (!Minimap.instance)
        {
            return;
        }

        try
        {
            Minimap.PinData pin = Minimap.instance.AddPin(
                position,
                Minimap.PinType.Icon0,
                name,
                save: false,
                isChecked: false
            );
            if (pin != null)
            {
                s_pins.Add(pin);
            }
        }
        catch (Exception ex)
        {
            Mod.Log.LogWarning("Cannot add pin: " + ex.Message);
        }
    }
}
