namespace SpawnerTester;

// Draws every point the current test plan can test. The points are small
// colored marks in a single mesh, so a large grid costs one draw call. The
// material turns off the depth test: the marks stay visible through terrain,
// structures and other objects.
internal static class TestPointVisuals
{
    private const int BuildBudget = 512;
    private const float CrossSize = 0.04f;

    private static Color s_color = Mod.TestPointColorDefault;
    private static Material s_material;
    private static Mesh s_mesh;
    private static SpawnArea s_nest;
    private static ScanResult s_scan;
    private static List<Vector2> s_candidates;
    private static List<Vector3> s_points;
    private static int s_index;
    private static int s_count;
    private static bool s_building;
    private static string s_error = "";

    private static bool s_hasKey;
    private static float s_step;
    private static float s_min;
    private static float s_max;
    private static float s_minAngle;
    private static float s_maxAngle;
    private static bool s_angleActive;
    private static bool s_angleWrap;
    private static bool s_contour;

    internal static string Status
    {
        get
        {
            if (!string.IsNullOrEmpty(s_error))
            {
                return "Test points: " + s_error;
            }

            if (s_building)
            {
                int total = s_candidates != null ? s_candidates.Count : 0;
                return "Test points: building " + s_index + " / " + total + "...";
            }

            if (s_count == 0)
            {
                return "Test points: none.";
            }

            return "Test points: " + s_count + " (" + Mod.ColorHex(s_color) + ", through objects)";
        }
    }

    // The config value is a Unity Color. This path only handles a changed
    // color on the existing mesh; the panel has no color controls.
    internal static void ApplyColor(Color color)
    {
        if (color == s_color)
        {
            return;
        }

        s_color = color;
        RecolorMesh();
    }

    private static void RecolorMesh()
    {
        if (!s_mesh)
        {
            return;
        }

        var colors = new Color[s_mesh.vertexCount];
        for (int i = 0; i < colors.Length; i++)
        {
            colors[i] = s_color;
        }

        s_mesh.SetColors(colors);
    }

    // Called every frame while the option is on. The plan values are the key:
    // a nest change, a scan change or a settings change starts a new build.
    internal static void Sync(SpawnArea nest, ScanResult scan, TestPlan plan)
    {
        if (!nest || plan == null)
        {
            Clear();
            return;
        }

        if (s_hasKey && s_nest == nest && s_scan == scan && SamePlan(plan))
        {
            return;
        }

        ResetBuild();
        s_hasKey = true;
        s_nest = nest;
        s_scan = scan;
        s_step = plan.Step;
        s_min = plan.Min;
        s_max = plan.Max;
        s_minAngle = plan.MinAngle;
        s_maxAngle = plan.MaxAngle;
        s_angleActive = plan.AngleActive;
        s_angleWrap = plan.AngleWrap;
        s_contour = plan.ContourOnly;

        if (!string.IsNullOrEmpty(plan.Error))
        {
            s_error = plan.Error;
            return;
        }

        if (plan.ContourOnly && (scan == null || !scan.Nest || scan.Nest != nest))
        {
            s_error = "The contour test needs Scan area at the current step.";
            return;
        }

        if (!TestGrid.TryBuild(scan, plan, false, out List<Vector2> cells, out string gridError))
        {
            s_error = gridError;
            return;
        }

        StartGrid(cells);
    }

    // The exact test grid is checked in small batches. The panel shows
    // progress, so a fine step does not freeze the game.
    private static void StartGrid(List<Vector2> cells)
    {
        s_candidates = cells;
        s_points = new List<Vector3>();
        s_index = 0;
        s_building = cells.Count > 0;

        if (!s_building)
        {
            s_error = "No test point in this range.";
        }
    }

    internal static void Tick()
    {
        if (!s_building)
        {
            return;
        }

        if (!s_nest || s_candidates == null || s_points == null)
        {
            Clear();
            return;
        }

        Vector3 origin = s_nest.transform.position;
        int end = Mathf.Min(s_index + BuildBudget, s_candidates.Count);
        for (; s_index < end; s_index++)
        {
            Vector2 offset = s_candidates[s_index];
            Vector3 probe = origin + new Vector3(offset.x, 0f, offset.y);
            if (NestUtil.TryFindSpawnPoint(s_nest, probe, out Vector3 point))
            {
                s_points.Add(point);
            }
        }

        if (s_index >= s_candidates.Count)
        {
            s_building = false;
            s_candidates = null;
            List<Vector3> points = s_points;
            s_points = null;
            BuildMesh(points);
        }
    }

    internal static void Draw()
    {
        if (s_mesh && s_material)
        {
            Graphics.DrawMesh(s_mesh, Matrix4x4.identity, s_material, 0);
        }
    }

    internal static void Clear()
    {
        if (s_mesh)
        {
            UnityEngine.Object.Destroy(s_mesh);
            s_mesh = null;
        }

        s_candidates = null;
        s_points = null;
        s_building = false;
        s_index = 0;
        s_count = 0;
        s_error = "";
        s_nest = null;
        s_scan = null;
        s_hasKey = false;
    }

    // Releases the material too. Used when the UI owner is destroyed, not when
    // the option is toggled.
    internal static void Dispose()
    {
        Clear();

        if (s_material)
        {
            UnityEngine.Object.Destroy(s_material);
            s_material = null;
        }
    }

    private static void ResetBuild()
    {
        if (s_mesh)
        {
            UnityEngine.Object.Destroy(s_mesh);
            s_mesh = null;
        }

        s_candidates = null;
        s_points = null;
        s_building = false;
        s_index = 0;
        s_count = 0;
        s_error = "";
    }

    private static bool SamePlan(TestPlan plan)
    {
        return Mathf.Approximately(s_step, plan.Step)
            && Mathf.Approximately(s_min, plan.Min)
            && Mathf.Approximately(s_max, plan.Max)
            && Mathf.Approximately(s_minAngle, plan.MinAngle)
            && Mathf.Approximately(s_maxAngle, plan.MaxAngle)
            && s_angleActive == plan.AngleActive
            && s_angleWrap == plan.AngleWrap
            && s_contour == plan.ContourOnly;
    }

    private static void BuildMesh(List<Vector3> points)
    {
        s_count = points != null ? points.Count : 0;
        if (s_count == 0)
        {
            s_error = "No test point in this range.";
            return;
        }

        Material material = GetMaterial();
        if (!material)
        {
            s_error = "No shader for test points.";
            return;
        }

        var vertices = new List<Vector3>(s_count * 4);
        var colors = new List<Color>(s_count * 4);
        var indices = new List<int>(s_count * 4);

        foreach (Vector3 point in points)
        {
            Vector3 center = point + Vector3.up * 0.03f;
            AddLine(
                vertices,
                colors,
                indices,
                center - Vector3.right * CrossSize,
                center + Vector3.right * CrossSize
            );
            AddLine(vertices, colors, indices, center, center + Vector3.up * (CrossSize * 2f));
        }

        var mesh = new Mesh
        {
            name = "SpawnerTester_TestPoints",
            indexFormat = UnityEngine.Rendering.IndexFormat.UInt32,
        };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetIndices(indices.ToArray(), MeshTopology.Lines, 0);
        mesh.RecalculateBounds();
        s_mesh = mesh;

        Mod.Log.LogInfo("[Points] showing " + s_count + " test points.");
    }

    private static void AddLine(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> indices,
        Vector3 a,
        Vector3 b
    )
    {
        int start = vertices.Count;
        vertices.Add(a);
        vertices.Add(b);
        colors.Add(s_color);
        colors.Add(s_color);
        indices.Add(start);
        indices.Add(start + 1);
    }

    private static Material GetMaterial()
    {
        if (s_material)
        {
            return s_material;
        }

        Shader shader = Shader.Find("Hidden/Internal-Colored");
        if (!shader)
        {
            shader = Shader.Find("GUI/Text Shader");
        }

        if (!shader)
        {
            s_error = "No see-through shader found.";
            return null;
        }

        s_material = new Material(shader)
        {
            name = "SpawnerTester_TestPoints",
            hideFlags = HideFlags.DontSave,
        };
        s_material.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
        s_material.SetInt("_ZWrite", 0);
        s_material.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        s_material.SetColor("_Color", Color.white);
        s_material.mainTexture = Texture2D.whiteTexture;
        s_material.renderQueue = 5000;

        Mod.Log.LogInfo("[Points] shader: " + shader.name + ".");
        return s_material;
    }
}
