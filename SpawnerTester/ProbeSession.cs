namespace SpawnerTester;

// One point to test. Point passes the game's own FindFloor and IsBlocked
// checks, so it is exactly a point the nest can use.
internal sealed class TestPoint
{
    internal Vector3 Point;
}

// The settings of one test run: the nest radius, the distance range, the
// angle range and the grid step, after the clamps and checks the test uses.
// The panel and the queue share this plan, so the estimate cannot drift from
// the run.
internal sealed class TestPlan
{
    internal float Radius;
    internal float Min;
    internal float Max;
    internal float Step;
    internal bool RangeActive;
    internal bool ContourOnly;
    internal float MinAngle;
    internal float MaxAngle;
    internal bool AngleActive;
    internal bool AngleWrap;
    internal string Error = "";

    internal float Outer => Max > 0f ? Max : Radius;

    // Share of the disc that the angle range keeps, for the estimate.
    internal float AngleFraction =>
        !AngleActive ? 1f : (AngleWrap ? 360f - MinAngle + MaxAngle : MaxAngle - MinAngle) / 360f;

    internal string AngleText => MinAngle.ToString("0.#") + "-" + MaxAngle.ToString("0.#") + " deg";

    // 0 degrees is north (+Z), 90 degrees is east (+X): a compass angle
    // around the nest centre. A wrap range crosses north.
    internal bool HasAngle(float x, float z)
    {
        if (!AngleActive)
        {
            return true;
        }

        float angle = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
        if (angle < 0f)
        {
            angle += 360f;
        }

        return AngleWrap
            ? angle >= MinAngle || angle <= MaxAngle
            : angle >= MinAngle && angle <= MaxAngle;
    }

    internal static TestPlan Create(SpawnArea nest)
    {
        var plan = new TestPlan
        {
            Radius = Mathf.Max(0.5f, nest.m_spawnRadius),
            Min = Mathf.Max(0f, Mod.MinSpawnDistance.Value),
            Max = Mathf.Max(0f, Mod.MaxSpawnDistance.Value),
            ContourOnly = Mod.SafeContourOnly.Value,
        };

        // The nest cannot spawn beyond its own radius: clamp the range before
        // the checks, so an old config with a large maximum stays coherent.
        if (plan.Max > plan.Radius)
        {
            plan.Max = plan.Radius;
        }

        plan.RangeActive = plan.Min > 0f || plan.Max > 0f;

        if (plan.Min > 0f && plan.Min >= plan.Radius)
        {
            plan.Error =
                "The minimum distance ("
                + plan.Min.ToString("0.##")
                + " m) is at or beyond the nest radius ("
                + plan.Radius.ToString("0.##")
                + " m).";
            return plan;
        }

        if (plan.Max > 0f && plan.Max < plan.Min)
        {
            plan.Error = "The maximum distance is below the minimum distance.";
            return plan;
        }

        if (plan.Max > 0f && plan.Max == plan.Min)
        {
            plan.Error = "The distance range is empty (minimum equals maximum).";
            return plan;
        }

        float minAngle = Mathf.Clamp(Mod.MinAngle.Value, 0f, 360f);
        float maxAngle = Mathf.Clamp(Mod.MaxAngle.Value, 0f, 360f);
        if (minAngle <= 0f && maxAngle >= 360f)
        {
            plan.MinAngle = 0f;
            plan.MaxAngle = 360f;
        }
        else
        {
            minAngle = Mathf.Repeat(minAngle, 360f);
            maxAngle = Mathf.Repeat(maxAngle, 360f);
            if (Mathf.Approximately(minAngle, maxAngle))
            {
                plan.Error = "The angle range is empty (minimum equals maximum).";
                return plan;
            }

            plan.MinAngle = minAngle;
            plan.MaxAngle = maxAngle;
            plan.AngleActive = true;
            plan.AngleWrap = minAngle > maxAngle;
        }

        plan.Step = Mod.GridStep;
        return plan;
    }
}

// Moves a group of invulnerable Greydwarfs on the spawn points of the nest.
// Each witness tests its own point, so a full batch of points is checked in
// the same wait. A dwarf that gets no fire damage is on a spot safe from fire.
internal sealed class ProbeSession : MonoBehaviour
{
    private readonly List<BurnProbe> _probes = new();
    private readonly List<TestPoint> _queue = new();
    private readonly List<BurnProbe> _batchProbes = new();
    private readonly List<TestPoint> _batchPoints = new();
    private int _queueIndex;
    private int _gridIndex;
    private string _buildError = "";

    // Every grid offset in the chosen distance range, outer ring first. The
    // test walks this list: no point is random and no point is tested twice.
    private readonly List<Vector2> _gridCells = new();
    private int _fixedFrames;
    private int _nextFixedFrame;
    private float _startTime;
    private int _pointsStarted;
    private bool _checking;
    private bool _nestWitnesses;
    private bool _nestWaiting;
    private TestPoint _nestPoint;
    private string _nestError = "";
    private GameObject _prefab;
    private ScanResult _scan;

    // The real AI check: one Greydwarf from the nest, watched after a safe
    // point is found. It is the only AI body the test creates.
    private bool _aiChecking;
    private Character _aiCharacter;
    private float _aiCheckDeadline;
    private float _aiHealth;
    private string _aiCheckLine = "";

    // A witness farther than this from its point is counted under "moved":
    // the body slid, but the point is still the nest's spawn point.
    private const float MoveLimit = 1f;

    // Seconds the real AI check watches the Greydwarf from the nest.
    private const float AiCheckSeconds = 10f;

    // Points built at a time. The test asks for a new chunk when the queue is
    // empty: there is no total point limit.
    private const int QueueChunk = 512;

    // Space for the body-overlap check. The mask skips every character, so
    // the other witnesses are not counted as structures.
    private static readonly Collider[] BodyHits = new Collider[8];
    private static readonly RaycastHit[] GroundHits = new RaycastHit[8];
    private static string s_lastBodyBlocker = "";

    internal bool Running { get; private set; }
    internal int Tests { get; private set; }
    internal int Burned { get; private set; }
    internal int Confirmed { get; private set; }
    internal int StatusOnly { get; private set; }
    internal int Mismatches { get; private set; }
    internal int Blocked { get; private set; }
    internal int Outside { get; private set; }
    internal int Moved { get; private set; }
    internal int NotGround { get; private set; }
    internal bool StatusAvailable { get; private set; } = true;
    internal string LastLine { get; private set; } = "";
    internal SpawnArea ResultNest { get; private set; }
    internal Vector3? SafePoint { get; private set; }
    internal BurnProbe SafeProbe { get; private set; }
    internal int ProbeTotal => _probes.Count(p => p) + (_nestWaiting ? 1 : 0);
    internal int GridRemaining => Mathf.Max(0, _gridCells.Count - _gridIndex);
    internal float ElapsedSeconds =>
        Running ? Mathf.Max(0f, Time.realtimeSinceStartup - _startTime) : 0f;

    // Share of the expected points that the test has started. The valid share
    // of the grid cells walked so far gives the total point count, so a coarse
    // grid does not look nearly done before its first batch runs.
    internal float Progress
    {
        get
        {
            if (_gridCells.Count == 0 || _pointsStarted == 0 || _gridIndex == 0)
            {
                return 0f;
            }

            int waiting = _queue.Count - _queueIndex;
            int found = _pointsStarted + waiting;
            float ratio = (float)found / _gridIndex;
            float expected = Mathf.Max(found, _gridCells.Count * ratio);
            return Mathf.Clamp01(_pointsStarted / expected);
        }
    }
    internal string PointSource { get; private set; } = "";
    internal bool AiChecking => _aiChecking;
    internal bool AiCheckPassed { get; private set; }
    internal bool AiCheckFailed { get; private set; }
    internal string AiCheckLine => _aiCheckLine;

    // Nearest and farthest spawn point at the test step, measured when the
    // chosen range holds no point. -1 when no such search ran. The nest is
    // kept so a value from another nest is never shown.
    internal SpawnArea QueueNest { get; private set; }
    internal float QueueNearestDistance { get; private set; } = -1f;
    internal float QueueFarthestDistance { get; private set; } = -1f;
    internal float QueueDistanceStep { get; private set; } = -1f;
    internal bool QueueAngleActive { get; private set; }
    internal float QueueMinAngle { get; private set; }
    internal float QueueMaxAngle { get; private set; }
    internal bool QueueAngleWrap { get; private set; }

    // The plan captured when the running test built its queue. The panel uses
    // it so a config change during a test cannot change the readout.
    internal TestPlan ActivePlan { get; private set; }

    internal void Begin(ScanResult scan)
    {
        if (Running)
        {
            return;
        }

        if (!Mod.IsHost)
        {
            Mod.Message("The test must run on the world host.");
            return;
        }

        if (scan == null || !scan.Nest)
        {
            Mod.Message("Scan the area first.");
            return;
        }

        ResultNest = scan.Nest;
        StopAiCheck(remove: true);
        _aiCheckLine = "";
        AiCheckPassed = false;
        AiCheckFailed = false;

        _prefab = ZNetScene.instance ? ZNetScene.instance.GetPrefab("Greydwarf") : null;
        if (!_prefab)
        {
            LastLine = "Greydwarf prefab not found.";
            Mod.Message(LastLine);
            return;
        }

        _nestWitnesses = Mod.NestSpawnWitnesses.Value;
        _nestWaiting = false;
        _nestPoint = null;
        _nestError = "";
        if (_nestWitnesses)
        {
            if (Mod.BlockNestSpawns.Value)
            {
                LastLine = "Nest-spawn witnesses need Block nest spawns off.";
                Mod.Message(LastLine);
                return;
            }

            if (SpawnSystem.m_nospawn)
            {
                LastLine = "Spawning is disabled by the nospawn command.";
                Mod.Message(LastLine);
                return;
            }

            if (NestSpawn.Pending)
            {
                LastLine = "A nest spawn is already waiting.";
                Mod.Message(LastLine);
                return;
            }
        }

        _scan = scan;
        BuildQueue(scan);
        if (_queue.Count == 0)
        {
            LastLine = string.IsNullOrEmpty(_buildError)
                ? "No valid spawn point around the nest."
                : _buildError;
            Mod.Message(LastLine);
            return;
        }

        Tests = 0;
        _pointsStarted = 0;
        Burned = 0;
        Confirmed = 0;
        StatusOnly = 0;
        Mismatches = 0;
        Blocked = 0;
        Outside = 0;
        Moved = 0;
        NotGround = 0;
        SafePoint = null;
        SafeProbe = null;
        StatusAvailable = true;

        if (_nestWitnesses)
        {
            // A real nest witness cannot be reused for another point. Remove
            // the body kept on an old safe spot before the new run.
            CancelNestWitness();
            foreach (BurnProbe probe in _probes)
            {
                if (probe)
                {
                    probe.Remove();
                }
            }

            _probes.Clear();
        }
        else
        {
            // A new run must be able to reuse the dwarfs kept on old safe spots.
            foreach (BurnProbe probe in _probes)
            {
                if (probe)
                {
                    probe.Pinned = false;
                }
            }
        }

        _queueIndex = 0;
        _batchProbes.Clear();
        _batchPoints.Clear();
        _checking = false;
        _startTime = Time.realtimeSinceStartup;
        Running = true;
        _nextFixedFrame = _fixedFrames + FramesForSeconds(0.2f);
        LastLine = "Test running...";
        Mod.Message("Test started: no point limit (" + PointSource + ").");
    }

    // The test walks a grid over the nest's spawn disc. Every point at the
    // chosen step is tested, so the whole distance range is covered. The spawn
    // rule is the game's own vector rule: FindFloor, and IsBlocked on the same
    // vector when the nest requires ground.
    private void BuildQueue(ScanResult scan)
    {
        _queue.Clear();
        _gridCells.Clear();
        _gridIndex = 0;
        PointSource = "";
        _buildError = "";
        ActivePlan = null;
        QueueNest = null;
        QueueNearestDistance = -1f;
        QueueFarthestDistance = -1f;
        QueueDistanceStep = -1f;
        QueueAngleActive = false;
        QueueMinAngle = 0f;
        QueueMaxAngle = 0f;
        QueueAngleWrap = false;

        if (scan == null || !scan.Nest)
        {
            _buildError = "No Greydwarf nest found.";
            Mod.Log.LogWarning("Test queue empty: " + _buildError);
            return;
        }

        TestPlan plan = TestPlan.Create(scan.Nest);
        if (!string.IsNullOrEmpty(plan.Error))
        {
            _buildError = plan.Error;
            Mod.Log.LogWarning("Test queue empty: " + _buildError);
            return;
        }

        ActivePlan = plan;
        float radius = plan.Radius;
        float minRange = plan.Min;
        float maxRange = plan.Max;
        bool rangeActive = plan.RangeActive;
        float step = plan.Step;

        if (!TestGrid.TryBuild(scan, plan, true, out List<Vector2> cells, out string gridError))
        {
            _buildError = gridError;
            Mod.Log.LogWarning("Test queue empty: " + _buildError);
            return;
        }

        _gridCells.AddRange(cells);

        AddChunk(QueueChunk);
        if (_queue.Count == 0)
        {
            if (plan.ContourOnly)
            {
                _buildError =
                    "No no-damage contour point in "
                    + FilterText(rangeActive, plan, minRange, maxRange)
                    + ".";
            }
            else if (rangeActive || plan.AngleActive)
            {
                string distanceInfo;
                float queueNearest;
                float queueFarthest;

                // A real scan has the same step and the same points. Use its
                // cells before a second full grid search; the scan cells can
                // be filtered by angle too.
                if (scan.Cells.Count > 0 && Mathf.Approximately(scan.CellSize, step))
                {
                    ScanStats stats = scan.GetStats(plan);
                    queueNearest = stats.SpawnNearest;
                    queueFarthest = stats.SpawnFarthest;
                    distanceInfo = DistanceText(step, queueNearest, queueFarthest);
                }
                else
                {
                    distanceInfo = DistanceInfo(
                        scan.Nest,
                        radius,
                        step,
                        plan,
                        out queueNearest,
                        out queueFarthest
                    );
                }

                QueueNest = scan.Nest;
                QueueNearestDistance = queueNearest;
                QueueFarthestDistance = queueFarthest;
                QueueDistanceStep = step;
                QueueAngleActive = plan.AngleActive;
                QueueMinAngle = plan.MinAngle;
                QueueMaxAngle = plan.MaxAngle;
                QueueAngleWrap = plan.AngleWrap;

                string filter = FilterText(rangeActive, plan, minRange, maxRange);
                _buildError =
                    queueNearest < 0f
                        ? "No spawn point in " + filter + " at step " + Mod.Meters(step, step) + "."
                        : "No spawn point in " + filter + "." + distanceInfo;
            }
            else
            {
                _buildError = "No spawn point around the nest.";
            }

            Mod.Log.LogWarning("Test queue empty: " + _buildError);
            return;
        }

        string source =
            (plan.ContourOnly ? "no-damage contour" : "grid")
            + ", step "
            + step.ToString("0.###")
            + " m";
        if (rangeActive)
        {
            source += ", distance " + RangeText(minRange, maxRange);
        }

        if (plan.AngleActive)
        {
            source += ", angles " + plan.AngleText;
        }

        PointSource = source;
        if (_nestWitnesses)
        {
            PointSource += ", nest-spawn witnesses (one at a time)";
        }

        Mod.Log.LogInfo(
            (plan.ContourOnly ? "Test contour: " : "Test grid: ")
                + _gridCells.Count
                + " cells, step "
                + step.ToString("0.###")
                + " m, range "
                + (rangeActive ? RangeText(minRange, maxRange) : "off")
                + ", angles "
                + (plan.AngleActive ? plan.AngleText : "all")
                + ", nest radius "
                + radius.ToString("0.##")
                + " m. The test has no point limit."
        );
    }

    // Finds the nearest and farthest spawn point when the selected range holds
    // none. A ring walk uses the exact test step, so the values are exact and
    // there is no full-disc list or sort. The walk stops when the next ring
    // cannot hold a closer or farther point.
    private static string DistanceInfo(
        SpawnArea nest,
        float radius,
        float step,
        TestPlan plan,
        out float nearest,
        out float farthest
    )
    {
        nearest = -1f;
        farthest = -1f;
        if (!nest)
        {
            return "";
        }

        Vector3 origin = nest.transform.position;
        float radiusSquared = radius * radius;
        int half = Mathf.CeilToInt(radius / step);
        float nearValue = -1f;
        float farValue = -1f;

        bool Test(int ix, int iz, out float distance)
        {
            float x = (ix + 0.5f) * step;
            float z = (iz + 0.5f) * step;
            distance = 0f;
            if (x * x + z * z > radiusSquared)
            {
                return false;
            }

            if (!plan.HasAngle(x, z))
            {
                return false;
            }

            Vector3 probe = origin + new Vector3(x, 0f, z);
            if (!NestUtil.TryFindSpawnPoint(nest, probe, out _))
            {
                return false;
            }

            distance = Mathf.Sqrt(x * x + z * z);
            return true;
        }

        void Visit(int ix, int iz, bool nearestPass)
        {
            if (!Test(ix, iz, out float distance))
            {
                return;
            }

            if (nearestPass)
            {
                if (nearValue < 0f || distance < nearValue)
                {
                    nearValue = distance;
                }
            }
            else if (distance > farValue)
            {
                farValue = distance;
            }
        }

        void VisitRing(int ring, bool nearestPass)
        {
            for (int ix = -ring; ix <= ring; ix++)
            {
                Visit(ix, -ring, nearestPass);
                if (ring > 0)
                {
                    Visit(ix, ring, nearestPass);
                }
            }

            for (int iz = -ring + 1; iz <= ring - 1; iz++)
            {
                Visit(-ring, iz, nearestPass);
                if (ring > 0)
                {
                    Visit(ring, iz, nearestPass);
                }
            }
        }

        for (int ring = 0; ring <= half; ring++)
        {
            // The closest cell of a ring has one coordinate at 0.5 * step
            // and the other at (ring - 0.5) * step when ring is above zero.
            float inner = ring == 0 ? 0.5f : ring - 0.5f;
            float minRing = Mathf.Sqrt(inner * inner + 0.25f) * step;
            if (nearValue >= 0f && minRing >= nearValue)
            {
                break;
            }

            VisitRing(ring, true);
        }

        if (nearValue < 0f)
        {
            return " No spawn point at step " + Mod.Meters(step, step) + ".";
        }

        farValue = nearValue;
        for (int ring = half; ring >= 0; ring--)
        {
            float maxRing = Mathf.Sqrt(2f) * (ring + 0.5f) * step;
            if (farValue >= 0f && maxRing <= farValue)
            {
                break;
            }

            VisitRing(ring, false);
        }

        nearest = nearValue;
        farthest = farValue;
        return DistanceText(step, nearest, farthest);
    }

    private static string DistanceText(float step, float nearest, float farthest)
    {
        if (nearest < 0f)
        {
            return " No spawn point at step " + Mod.Meters(step, step) + ".";
        }

        return " Nearest spawn point "
            + Mod.Meters(nearest, step)
            + ", farthest "
            + Mod.Meters(farthest, step)
            + " (step "
            + Mod.Meters(step, step)
            + ").";
    }

    private static string RangeText(float min, float max)
    {
        return (min > 0f ? min.ToString("0.##") : "0")
            + "-"
            + (max > 0f ? max.ToString("0.##") : "max")
            + " m";
    }

    private static string FilterText(
        bool rangeActive,
        TestPlan plan,
        float minRange,
        float maxRange
    )
    {
        string text = "";
        if (rangeActive)
        {
            text = "the distance range " + RangeText(minRange, maxRange);
        }

        if (plan.AngleActive)
        {
            if (text.Length > 0)
            {
                text += " and ";
            }

            text += "the angle range " + plan.AngleText;
        }

        return text.Length > 0 ? text : "the selected range";
    }

    // Adds the next grid points that pass the nest spawn rule. Each witness
    // stands on a point the nest can really use. Returns how many were added.
    private int AddChunk(int count)
    {
        if (_scan == null || !_scan.Nest || !ZoneSystem.instance)
        {
            return 0;
        }

        var points = new List<TestPoint>();
        while (_gridIndex < _gridCells.Count && points.Count < count)
        {
            Vector2 offset = _gridCells[_gridIndex];
            _gridIndex++;

            Vector3 probe = _scan.Nest.transform.position + new Vector3(offset.x, 0f, offset.y);
            if (!NestUtil.TryFindSpawnPoint(_scan.Nest, probe, out Vector3 point))
            {
                continue;
            }

            points.Add(new TestPoint { Point = point });
        }

        _queue.AddRange(points);
        return points.Count;
    }

    // Builds the next chunk of grid points. The run stops when every point in
    // the range is tested, at a safe spot (option), or when the user stops it.
    private bool Refill()
    {
        if (_scan == null || !_scan.Nest || _gridIndex >= _gridCells.Count)
        {
            return false;
        }

        _queue.Clear();
        _queueIndex = 0;
        int added = AddChunk(QueueChunk);
        if (added > 0)
        {
            Mod.Log.LogInfo("[queue] +" + added + " grid points.");
        }

        return added > 0;
    }

    // Count fixed physics frames. The test runs in LateUpdate, after the
    // physics and fire callbacks of the frame, so a verdict cannot race them.
    private void FixedUpdate()
    {
        _fixedFrames++;
    }

    private void LateUpdate()
    {
        if (!Running)
        {
            TickAiCheck();

            // The fire can start or move after the test stops. Keep watching
            // the saved witness until the fire reaches it.
            if ((SafePoint.HasValue || SafeProbe) && !SafeSpotHolds())
            {
                InvalidateSafeSpot(announce: true);
            }

            return;
        }

        if (_nestWaiting)
        {
            return;
        }

        if (_checking)
        {
            // Every witness has a fire hit: no need to wait for the delay.
            if (AllHit() || _fixedFrames >= _nextFixedFrame)
            {
                Evaluate();
            }

            return;
        }

        if (_fixedFrames < _nextFixedFrame)
        {
            return;
        }

        if (!Step())
        {
            bool failed = !string.IsNullOrEmpty(_nestError);
            Finish(
                SafePoint.HasValue && !failed,
                failed ? _nestError : LastLine,
                allowAiCheck: !failed
            );
        }
    }

    private bool AllHit()
    {
        if (_batchProbes.Count == 0)
        {
            return false;
        }

        foreach (BurnProbe probe in _batchProbes)
        {
            if (probe && probe.FireHits == 0)
            {
                return false;
            }
        }

        return true;
    }

    // Fills the batch: one free witness per point, up to the witness count.
    // All the points of the batch are placed at the same time.
    private bool Step()
    {
        _batchProbes.Clear();
        _batchPoints.Clear();

        if (_nestWitnesses)
        {
            return StepNestWitness();
        }

        if (_queueIndex >= _queue.Count && !Refill())
        {
            LastLine = "All points in the range tested.";
            return false;
        }

        float wait = 0f;
        while (_queueIndex < _queue.Count && _batchProbes.Count < Mod.ProbeCount.Value)
        {
            BurnProbe probe = GetFreeProbe();
            if (!probe)
            {
                break;
            }

            TestPoint point = _queue[_queueIndex];
            _queueIndex++;
            _pointsStarted++;
            probe.Place(point.Point);
            _batchProbes.Add(probe);
            _batchPoints.Add(point);
            wait = Mathf.Max(wait, BurnTest.ProbeWait(point.Point));

            if (StatusAvailable && probe.Character && !probe.Character.IsOwner())
            {
                StatusAvailable = false;
            }
        }

        if (_batchProbes.Count == 0)
        {
            LastLine = "All witnesses are on safe spots.";
            return false;
        }

        _checking = true;

        // A point can count as safe only after the witness stood on it for the
        // configured fixed-frame count and enough fixed frames to cover one
        // full fire period, with no fire damage.
        int frames = Mathf.Max(Mod.StepFrameCount, FramesForSeconds(wait));
        _nextFixedFrame = _fixedFrames + frames;
        return true;
    }

    // One real nest spawn per point. The spawner cannot run in parallel: the
    // test waits for its Greydwarf, tests it, then asks for the next one.
    private bool StepNestWitness()
    {
        if (_nestPoint != null || _nestWaiting)
        {
            return true;
        }

        if (_queueIndex >= _queue.Count && !Refill())
        {
            LastLine = "All points in the range tested.";
            return false;
        }

        TestPoint point = _queue[_queueIndex];
        _queueIndex++;
        _pointsStarted++;
        _nestPoint = point;
        _nestWaiting = true;
        if (
            !NestSpawn.Request(
                _scan.Nest,
                point.Point,
                Mod.NestSpawnInterval.Value,
                OnNestWitnessSpawned,
                quiet: true
            )
        )
        {
            _nestWaiting = false;
            _nestPoint = null;
            _nestError = "Nest witness failed: " + NestSpawn.Status;
            LastLine = _nestError;
            return false;
        }

        LastLine = "Waiting for the nest to spawn a witness...";
        return true;
    }

    private void OnNestWitnessSpawned(Character character)
    {
        // CancelNestWitness clears both fields before it cancels the request.
        // A late callback must not start a new test.
        if (!_nestWaiting && _nestPoint == null)
        {
            if (character)
            {
                RemoveCharacter(character);
            }

            return;
        }

        _nestWaiting = false;
        TestPoint point = _nestPoint;
        _nestPoint = null;

        if (!Running)
        {
            if (character)
            {
                RemoveCharacter(character);
            }

            return;
        }

        if (!character || point == null)
        {
            if (character)
            {
                RemoveCharacter(character);
            }

            _nestError = "Nest witness failed: the nest did not spawn a Greydwarf.";
            LastLine = _nestError;
            Finish(false, _nestError, allowAiCheck: false);
            return;
        }

        BurnProbe probe = BurnProbe.Attach(character, point.Point);
        if (!probe)
        {
            RemoveCharacter(character);
            _nestError = "Nest witness failed: the new Greydwarf is not usable.";
            LastLine = _nestError;
            Finish(false, _nestError, allowAiCheck: false);
            return;
        }

        foreach (BurnProbe other in _probes)
        {
            if (other && other != probe)
            {
                other.IgnoreCollisions(probe);
            }
        }

        _probes.Add(probe);
        _batchProbes.Add(probe);
        _batchPoints.Add(point);
        _checking = true;

        float wait = BurnTest.ProbeWait(point.Point);
        int frames = Mathf.Max(Mod.StepFrameCount, FramesForSeconds(wait));
        _nextFixedFrame = _fixedFrames + frames;
        LastLine = "Nest witness at " + Text(point.Point) + ".";
    }

    // The fire intervals stay in seconds in the game code. The test waits the
    // same span on the fixed clock, rounded up to a whole fixed frame.
    private static int FramesForSeconds(float seconds)
    {
        return Mathf.Max(1, Mathf.CeilToInt(seconds / Mathf.Max(0.001f, Time.fixedDeltaTime)));
    }

    private BurnProbe GetFreeProbe()
    {
        foreach (BurnProbe probe in _probes)
        {
            if (probe && !probe.Pinned && !_batchProbes.Contains(probe))
            {
                return probe;
            }
        }

        if (_probes.Count >= Mod.ProbeCount.Value)
        {
            return null;
        }

        BurnProbe created = BurnProbe.Spawn(_prefab, _scan.Origin);
        if (created)
        {
            // New witness: no collision with the other witnesses, so they do
            // not push each other. They still collide with the world.
            foreach (BurnProbe other in _probes)
            {
                if (other)
                {
                    other.IgnoreCollisions(created);
                }
            }

            _probes.Add(created);
        }

        return created;
    }

    private void Evaluate()
    {
        _checking = false;

        var probes = new List<BurnProbe>(_batchProbes);
        var points = new List<TestPoint>(_batchPoints);
        _batchProbes.Clear();
        _batchPoints.Clear();

        // Log the whole batch before the stop at the first safe point, so a
        // witness that ended on a roof is named even when the test stops early.
        LogWitnesses(probes, points);

        bool foundSafe = false;

        for (int i = 0; i < probes.Count; i++)
        {
            BurnProbe probe = probes[i];
            TestPoint point = points[i];

            if (!probe || !probe.IsAlive || point == null)
            {
                continue;
            }

            // The body falls and stands on its own. Test where it really is,
            // not only the spawn point.
            Vector3 testedPoint = probe.transform.position;
            // The live signals decide, not the kind the queue saw earlier: a
            // fire that is out now must not keep its points unsafe.
            bool damage = probe.FireHits > 0;
            bool bodyGeometric = BurnTest.IsInFireDamage(testedPoint);
            bool status = probe.HasBurning();
            bool unsafeSpot = damage || bodyGeometric;

            // The body can slide off its point. A safe point must still be a
            // real nest spawn point at the final body position: inside the
            // nest radius, on a floor, and not blocked above.
            bool inside = InsideNest(testedPoint);
            bool floorAtBody =
                ZoneSystem.instance
                && ZoneSystem.instance.FindFloor(testedPoint + Vector3.up * 0.5f, out _);
            bool bodyRoom = HasBodyRoom(testedPoint, probe);

            // The scan can be old, and a body can slide off the point. Run the
            // nest's own vector overload again before a point counts as safe.
            bool spawnValid = NestUtil.TryFindSpawnPoint(
                _scan.Nest,
                new Vector3(point.Point.x, _scan.Nest.transform.position.y, point.Point.z),
                out _
            );
            float moved = Vector2.Distance(
                new Vector2(testedPoint.x, testedPoint.z),
                new Vector2(point.Point.x, point.Point.z)
            );
            Vector3 nestPos = _scan.Nest.transform.position;
            float fromNest = Vector2.Distance(
                new Vector2(testedPoint.x, testedPoint.z),
                new Vector2(nestPos.x, nestPos.z)
            );
            string placeText =
                " ("
                + fromNest.ToString("0.0")
                + " m from nest, "
                + (nestPos.y - testedPoint.y).ToString("0.0")
                + " m below)";

            if (damage != bodyGeometric)
            {
                Mismatches++;
            }

            Tests++;

            if (unsafeSpot)
            {
                Burned++;
                probe.Pinned = false;
                LastLine = "In fire: " + Text(testedPoint);
            }
            else if (!inside)
            {
                Outside++;
                probe.Pinned = false;
                LastLine = "No spawn, outside the nest: " + Pos(testedPoint);
            }
            else if (!spawnValid)
            {
                Blocked++;
                probe.Pinned = false;
                LastLine = "No spawn, the nest rule rejects the point: " + Text(point.Point);
            }
            else if (!floorAtBody)
            {
                Blocked++;
                probe.Pinned = false;
                LastLine = "No spawn, no floor under the body: " + Text(point.Point);
            }
            else if (!bodyRoom)
            {
                Blocked++;
                probe.Pinned = false;
                LastLine =
                    "No spawn, body in a structure: "
                    + Pos(testedPoint)
                    + (
                        string.IsNullOrEmpty(s_lastBodyBlocker)
                            ? ""
                            : " (" + s_lastBodyBlocker + ")"
                    );
            }
            else
            {
                Piece piece = BurnScan.PieceUnder(testedPoint);
                bool onPiece = piece != null;
                Confirmed++;
                probe.Pin();
                SafePoint ??= testedPoint;
                SafeProbe ??= probe;
                foundSafe = true;

                if (moved > MoveLimit)
                {
                    Moved++;
                }

                if (onPiece)
                {
                    NotGround++;
                }

                string movedText = " (moved " + moved.ToString("0.0") + " m)";
                string pieceText = onPiece
                    ? " on " + piece.gameObject.name.Replace("(Clone)", "")
                    : "";
                if (status)
                {
                    StatusOnly++;
                    LastLine =
                        "No damage (Burning status only): "
                        + Pos(testedPoint)
                        + movedText
                        + pieceText
                        + placeText;
                }
                else
                {
                    LastLine = "Safe: " + Pos(testedPoint) + movedText + pieceText + placeText;
                }

                SceneMarkers.AddFoundSafe(testedPoint);
                Mod.Message("Safe spot found!");
            }

            if (foundSafe && Mod.StopAtFirstSafe.Value)
            {
                break;
            }
        }

        if (foundSafe && Mod.StopAtFirstSafe.Value)
        {
            Finish(true, LastLine);
            return;
        }

        RemoveNestWitnesses(probes);
    }

    // A nest witness is a real spawn. Keep the first safe one for the saved
    // point and remove every other body after its point, so a full run does
    // not leave one real Greydwarf per tested point in the world.
    private void RemoveNestWitnesses(List<BurnProbe> probes)
    {
        if (!_nestWitnesses)
        {
            return;
        }

        foreach (BurnProbe probe in probes)
        {
            if (!probe || probe == SafeProbe)
            {
                continue;
            }

            probe.Pinned = false;
            probe.Remove();
            _probes.Remove(probe);
        }
    }

    // True when the witness capsule does not overlap a solid structure. The
    // vanilla rule only checks the floor and the piece above; a body can still
    // stand inside a wall. The character layer, every character, the terrain,
    // the floor under the feet, the fire/warmth volumes and the brazier are
    // skipped. The body is the final body: the nest can spawn it on a pole and
    // the game pushes it out. A real nest Greydwarf stands next to the brazier,
    // so the brazier is not a body blocker.
    private static bool HasBodyRoom(Vector3 groundPoint, BurnProbe probe)
    {
        s_lastBodyBlocker = "";
        if (!probe)
        {
            return false;
        }

        int mask = ~(1 << probe.gameObject.layer);
        Vector3 feet = groundPoint;
        Vector3 low = feet + Vector3.up * 0.2f;
        Vector3 high = feet + Vector3.up * 1.7f;

        // The surface under the feet is not an obstruction. Skip the witness's
        // own colliders and every character, wherever the prefab layer is.
        Collider standing = null;
        float standingDistance = float.MaxValue;
        int groundCount = Physics.RaycastNonAlloc(
            feet + Vector3.up * 0.5f,
            Vector3.down,
            GroundHits,
            1f,
            mask,
            QueryTriggerInteraction.Ignore
        );

        for (int i = 0; i < groundCount; i++)
        {
            Collider hit = GroundHits[i].collider;
            if (
                !hit
                || hit.transform.IsChildOf(probe.transform)
                || hit.GetComponentInParent<Character>() != null
                || GroundHits[i].distance >= standingDistance
            )
            {
                continue;
            }

            standingDistance = GroundHits[i].distance;
            standing = hit;
        }

        int count = Physics.OverlapCapsuleNonAlloc(
            low,
            high,
            0.35f,
            BodyHits,
            mask,
            QueryTriggerInteraction.Ignore
        );

        for (int i = 0; i < count; i++)
        {
            Collider other = BodyHits[i];
            if (!other || other == standing)
            {
                continue;
            }

            if (other.transform.IsChildOf(probe.transform))
            {
                continue;
            }

            if (
                other.GetComponentInParent<Character>() != null
                || other.GetComponentInParent<Ragdoll>() != null
                || other.GetComponentInParent<Heightmap>() != null
                || other.GetComponentInParent<Terrain>() != null
                || IsBodyPart(other)
            )
            {
                continue;
            }

            if (IsAreaVolume(other) || IsBrazier(other) || IsVisualEffect(other))
            {
                continue;
            }

            s_lastBodyBlocker = other.gameObject.name + " (" + other.GetType().Name + ")";
            return false;
        }

        return true;
    }

    // Any collider under an Aoe or an EffectArea is a damage or warmth volume,
    // not a solid piece. The area component can sit on the collider's object,
    // a parent or a child. Solid walls, floors and poles stay blockers.
    private static bool IsAreaVolume(Collider collider)
    {
        return collider.GetComponentInParent<Aoe>() != null
            || collider.GetComponentInParent<EffectArea>() != null
            || collider.GetComponentInChildren<Aoe>() != null
            || collider.GetComponentInChildren<EffectArea>() != null;
    }

    // The hanging brazier is a fire source, not a wall. A real nest Greydwarf
    // stands next to it; its solid collider can still touch a wide test body.
    private static bool IsBrazier(Collider collider)
    {
        Piece piece = collider.GetComponentInParent<Piece>();
        return piece != null
            && piece.gameObject.name.IndexOf("brazier", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // A dead Greydwarf leaves ragdoll bones named l_leg1, mixamorig:... and a
    // head hitbox named "head". They are body parts, not a structure, and can
    // lie on the saved point. The Ragdoll parent check catches every bone.
    private static bool IsBodyPart(Collider collider)
    {
        string name = collider.gameObject.name;
        return name.Equals("head", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf("mixamorig", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("ragdoll", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Smoke and other particle effects have colliders that are not solid. The
    // brazier smoke sits next to the safe point and must not block the body.
    private static bool IsVisualEffect(Collider collider)
    {
        string name = collider.gameObject.name;
        if (
            name.IndexOf("SmokeBall", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("smoke", StringComparison.OrdinalIgnoreCase) >= 0
        )
        {
            return true;
        }

        return collider.GetComponentInParent<ParticleSystem>() != null;
    }

    // True when the point is inside the nest's own spawn radius (horizontal).
    private bool InsideNest(Vector3 point)
    {
        if (_scan == null || !_scan.Nest)
        {
            return false;
        }

        Vector3 center = _scan.Nest.transform.position;
        float dx = point.x - center.x;
        float dz = point.z - center.z;
        float radius = _scan.Nest.m_spawnRadius;
        return dx * dx + dz * dz <= radius * radius + 0.0001f;
    }

    private void LogWitnesses(List<BurnProbe> probes, List<TestPoint> points)
    {
        for (int i = 0; i < probes.Count && i < points.Count; i++)
        {
            BurnProbe probe = probes[i];
            TestPoint point = points[i];
            if (!probe || !probe.IsAlive || point == null)
            {
                continue;
            }

            Vector3 final = probe.transform.position;
            Piece piece = BurnScan.PieceUnder(final);
            float moved = Vector2.Distance(
                new Vector2(final.x, final.z),
                new Vector2(point.Point.x, point.Point.z)
            );
            bool outside = !InsideNest(final);
            bool bodyRoom = HasBodyRoom(final, probe);
            if (!piece && moved <= MoveLimit && !outside && bodyRoom)
            {
                continue;
            }

            bool inFire = probe.FireHits > 0 || BurnTest.IsInFireDamage(final);
            bool spawnValid = NestUtil.TryFindSpawnPoint(
                _scan.Nest,
                new Vector3(point.Point.x, _scan.Nest.transform.position.y, point.Point.z),
                out _
            );

            string verdict;
            if (inFire)
            {
                verdict = "in fire";
            }
            else if (outside)
            {
                verdict = "outside the nest";
            }
            else if (!spawnValid)
            {
                verdict = "the nest rule rejects the point";
            }
            else if (!bodyRoom)
            {
                verdict = string.IsNullOrEmpty(s_lastBodyBlocker)
                    ? "body in a structure"
                    : "body in a structure: " + s_lastBodyBlocker;
            }
            else if (probe.HasBurning())
            {
                verdict = "burning status only";
            }
            else if (piece)
            {
                verdict = moved > MoveLimit ? "safe on a piece (body moved)" : "safe on a piece";
            }
            else
            {
                verdict = "safe (body moved)";
            }

            Mod.Log.LogInfo(
                "[Witness] test witness spawn "
                    + Pos(point.Point)
                    + " -> "
                    + Pos(final)
                    + (piece ? " on " + piece.gameObject.name.Replace("(Clone)", "") : "")
                    + ", moved "
                    + moved.ToString("0.0")
                    + " m; "
                    + verdict
            );
        }
    }

    private static string Text(Vector3 point)
    {
        return point.x.ToString("0.0") + " / " + point.z.ToString("0.0");
    }

    private static string Pos(Vector3 point)
    {
        return point.x.ToString("0.0")
            + " / "
            + point.y.ToString("0.0")
            + " / "
            + point.z.ToString("0.0");
    }

    // After a safe point, one real level 1 Greydwarf with AI checks the point.
    // The 100 witnesses stay without AI: one AI body is cheap, 100 are not.
    private void StartAiCheck()
    {
        _aiCheckLine = "";
        AiCheckPassed = false;
        AiCheckFailed = false;

        if (!Mod.RealAiCheck.Value || !SafePoint.HasValue || _scan == null || !_scan.Nest)
        {
            return;
        }

        if (!Mod.IsHost)
        {
            _aiCheckLine = "Real AI check skipped: the test must run on the host.";
            return;
        }

        if (Mod.BlockNestSpawns.Value)
        {
            _aiCheckLine = "Real AI check skipped: Block nest spawns is on.";
            return;
        }

        if (NestSpawn.Pending)
        {
            _aiCheckLine = "Real AI check skipped: a nest spawn is already waiting.";
            return;
        }

        _aiChecking = true;
        _aiCheckLine = "Real AI check: waiting for one Greydwarf from the nest...";
        Mod.Log.LogInfo(
            "[AI check] asking the nest for one real Greydwarf at " + Pos(SafePoint.Value) + "."
        );

        if (
            !NestSpawn.Request(
                _scan.Nest,
                SafePoint.Value,
                Mod.NestSpawnInterval.Value,
                OnRealAiSpawned
            )
        )
        {
            _aiChecking = false;
            _aiCheckLine = "Real AI check: " + NestSpawn.Status;
            AiCheckFailed = true;
            Mod.Log.LogWarning("[AI check] " + _aiCheckLine);
        }
    }

    private void OnRealAiSpawned(Character character)
    {
        if (!_aiChecking)
        {
            if (character)
            {
                RemoveCharacter(character);
            }

            return;
        }

        if (!character)
        {
            _aiChecking = false;
            _aiCheckLine = "Real AI check: the nest did not spawn a Greydwarf.";
            AiCheckFailed = true;
            Mod.Log.LogWarning("[AI check] " + _aiCheckLine);
            Mod.Message(_aiCheckLine);
            return;
        }

        _aiCharacter = character;
        _aiCheckDeadline = Time.time + AiCheckSeconds;
        _aiHealth = character.GetHealth();
        _aiCheckLine =
            "Real AI check: watching the "
            + character.gameObject.name
            + " level "
            + character.GetLevel()
            + " for "
            + AiCheckSeconds.ToString("0")
            + " s ("
            + _aiHealth.ToString("0")
            + " HP)...";
        Mod.Log.LogInfo(
            "[AI check] the nest spawned "
                + character.gameObject.name
                + " level "
                + character.GetLevel()
                + " at "
                + Pos(character.transform.position)
                + " with "
                + _aiHealth.ToString("0")
                + " HP. Watching for "
                + AiCheckSeconds.ToString("0")
                + " s."
        );
    }

    private void TickAiCheck()
    {
        if (!_aiChecking)
        {
            return;
        }

        if (!_aiCharacter)
        {
            if (NestSpawn.Pending)
            {
                return;
            }

            _aiChecking = false;
            _aiCheckLine = "Real AI check: the nest did not spawn a Greydwarf.";
            AiCheckFailed = true;
            return;
        }

        if (_aiCharacter.IsDead())
        {
            FinishAiCheck(false, "the real Greydwarf died.");
            return;
        }

        float health = _aiCharacter.GetHealth();
        bool burning = HasBurning(_aiCharacter);
        if (burning || health < _aiHealth - 0.01f)
        {
            FinishAiCheck(
                false,
                burning ? "the real Greydwarf took fire damage." : "the real Greydwarf lost health."
            );
            return;
        }

        if (Time.time >= _aiCheckDeadline)
        {
            FinishAiCheck(
                true,
                "the real Greydwarf stayed "
                    + AiCheckSeconds.ToString("0")
                    + " s alive with no fire damage."
            );
        }
    }

    private void FinishAiCheck(bool passed, string text)
    {
        _aiChecking = false;
        AiCheckPassed = passed;
        AiCheckFailed = !passed;

        float moved = 0f;
        if (_aiCharacter && SafePoint.HasValue)
        {
            Vector3 at = _aiCharacter.transform.position;
            Vector3 point = SafePoint.Value;
            moved = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(point.x, point.z));
        }

        string movedText = _aiCharacter ? " (moved " + moved.ToString("0.0") + " m)" : "";
        _aiCheckLine = "Real AI check: " + text + movedText;
        Mod.Log.LogInfo(
            "[AI check] "
                + text
                + movedText
                + (_aiCharacter ? " At " + Pos(_aiCharacter.transform.position) + "." : "")
        );
        Mod.Message(_aiCheckLine);
        RemoveAiCharacter();
    }

    private void StopAiCheck(bool remove)
    {
        bool pending = _aiChecking && NestSpawn.Pending;
        _aiChecking = false;
        if (pending)
        {
            NestSpawn.Cancel(false);
        }

        if (remove)
        {
            RemoveAiCharacter();
        }

        _aiCharacter = null;
    }

    private void RemoveAiCharacter()
    {
        if (!_aiCharacter)
        {
            return;
        }

        RemoveCharacter(_aiCharacter);
        _aiCharacter = null;
    }

    private static void RemoveCharacter(Character character)
    {
        if (!character)
        {
            return;
        }

        var nview = character.GetComponent<ZNetView>();
        if (nview && nview.IsValid() && ZNetScene.instance)
        {
            nview.Destroy();
        }
        else
        {
            UnityEngine.Object.Destroy(character.gameObject);
        }
    }

    private static bool HasBurning(Character character)
    {
        if (!character)
        {
            return false;
        }

        SEMan seman = character.GetSEMan();
        return seman != null && seman.HaveStatusEffect(SEMan.s_statusEffectBurning);
    }

    internal void StopAndClean()
    {
        Finish(SafePoint.HasValue, LastLine, allowAiCheck: false);
        RemoveAll();
    }

    private void Finish(bool success, string reason, bool allowAiCheck = true)
    {
        Running = false;
        CancelNestWitness();
        ActivePlan = null;
        _checking = false;
        _batchProbes.Clear();
        _batchPoints.Clear();

        // The fire can start or move while the test runs. Recheck the saved
        // point before it is announced as safe.
        if (success && !SafeSpotHolds())
        {
            string problem = SafeSpotProblem();
            InvalidateSafeSpot(announce: false);
            success = false;
            reason = "Safe spot invalidated: " + problem + ".";
        }

        if (success)
        {
            LastLine =
                "Safe spot found. "
                + Confirmed
                + " safe, "
                + Burned
                + " in fire"
                + (Moved > 0 ? ", " + Moved + " moved" : "")
                + ".";
        }
        else
        {
            string onStructure = NotGround > 0 ? ", " + NotGround + " on a piece" : "";
            string outsideText = Outside > 0 ? ", " + Outside + " outside" : "";
            LastLine =
                "No safe spot found ("
                + Burned
                + " in fire"
                + outsideText
                + onStructure
                + ", "
                + Blocked
                + " blocked, "
                + Moved
                + " moved, "
                + Tests
                + " tests).";
        }

        Mod.Message("Test finished: " + LastLine);

        if (success && Mod.StopAtFirstSafe.Value)
        {
            RemoveProbesExcept(SafeProbe);
        }

        if (!string.IsNullOrEmpty(reason))
        {
            Mod.Log.LogInfo(reason);
        }

        if (success && allowAiCheck)
        {
            StartAiCheck();
        }
    }

    // The saved safe spot is valid only while its witness is alive and sees no
    // fire. Test the saved point, not the witness body: a body that slid a few
    // centimetres must not clear a point that the nest can still use.
    private bool SafeSpotHolds()
    {
        if (!SafeProbe || !SafePoint.HasValue)
        {
            return false;
        }

        Vector3 at = SafePoint.Value;
        return InsideNest(at)
            && HasBodyRoom(at, SafeProbe)
            && SafeProbe.FireHits == 0
            && !BurnTest.IsInFireDamage(at);
    }

    // Names the first failed rule, so the log and the panel say why a safe
    // spot was cleared.
    private string SafeSpotProblem()
    {
        if (!SafeProbe)
        {
            return "the witness is gone";
        }

        if (!SafePoint.HasValue)
        {
            return "the point is no longer set";
        }

        Vector3 at = SafePoint.Value;
        if (!InsideNest(at))
        {
            return "the point is outside the nest";
        }

        if (!HasBodyRoom(at, SafeProbe))
        {
            return string.IsNullOrEmpty(s_lastBodyBlocker)
                ? "the point is inside a structure"
                : "the point is inside a structure (" + s_lastBodyBlocker + ")";
        }

        if (SafeProbe.FireHits > 0)
        {
            return "the witness took " + SafeProbe.FireHits + " fire hit(s)";
        }

        if (BurnTest.IsInFireDamage(at))
        {
            return "the point is in a fire damage area";
        }

        return "the point is no longer safe";
    }

    // Removes the saved witness and its marker, and forgets the safe point.
    private void InvalidateSafeSpot(bool announce)
    {
        string problem = SafeSpotProblem();
        if (SafePoint.HasValue)
        {
            Vector3 at = SafeProbe ? SafeProbe.transform.position : SafePoint.Value;
            Mod.Log.LogWarning("[Safe] invalidated at " + Pos(at) + ": " + problem + ".");
        }

        SceneMarkers.Clear();

        if (SafeProbe)
        {
            SafeProbe.Pinned = false;
            SafeProbe.Remove();
        }

        bool aiChecking = _aiChecking;
        StopAiCheck(remove: true);
        if (aiChecking)
        {
            _aiCheckLine = "Real AI check stopped: the safe spot is no longer safe.";
            AiCheckPassed = false;
            AiCheckFailed = true;
        }

        SafeProbe = null;
        SafePoint = null;

        if (announce)
        {
            LastLine = "Safe spot invalidated: " + problem + ".";
            Mod.Message("The safe spot is no longer safe: " + problem + ".");
        }
    }

    // Keep only the witness that found the safe spot. The others are removed
    // when the test stops on the first safe point.
    private void RemoveProbesExcept(BurnProbe keep)
    {
        for (int i = _probes.Count - 1; i >= 0; i--)
        {
            BurnProbe probe = _probes[i];
            if (probe == keep)
            {
                continue;
            }

            if (probe)
            {
                probe.Remove();
            }

            _probes.RemoveAt(i);
        }

        _batchProbes.Clear();
        _batchPoints.Clear();
    }

    internal void RemoveAll()
    {
        CancelNestWitness();
        StopAiCheck(remove: true);

        foreach (BurnProbe probe in _probes)
        {
            if (probe)
            {
                probe.Remove();
            }
        }

        _probes.Clear();
        _batchProbes.Clear();
        _batchPoints.Clear();
        _checking = false;
        Running = false;
        ActivePlan = null;
    }

    // Stops a pending nest witness request before its body can arrive. The
    // fields are cleared first, so a late callback does not start a test.
    private void CancelNestWitness()
    {
        bool pending = _nestWaiting;
        _nestWaiting = false;
        _nestPoint = null;
        if (pending && NestSpawn.Pending)
        {
            NestSpawn.Cancel(false);
        }
    }

    internal void ResetResults()
    {
        CancelNestWitness();
        StopAiCheck(remove: true);
        _aiCheckLine = "";
        AiCheckPassed = false;
        AiCheckFailed = false;
        Tests = 0;
        _pointsStarted = 0;
        Burned = 0;
        Confirmed = 0;
        StatusOnly = 0;
        Mismatches = 0;
        Blocked = 0;
        Outside = 0;
        Moved = 0;
        NotGround = 0;
        SafePoint = null;
        SafeProbe = null;
        LastLine = "";
        QueueNest = null;
        QueueNearestDistance = -1f;
        QueueFarthestDistance = -1f;
        QueueDistanceStep = -1f;
        QueueAngleActive = false;
        QueueMinAngle = 0f;
        QueueMaxAngle = 0f;
        QueueAngleWrap = false;
        ActivePlan = null;
        ResultNest = null;
    }

    private void OnDestroy()
    {
        RemoveAll();
    }
}
