namespace SpawnerTester;

// Builds the grid offsets that the test can try. The test and the point
// preview use this one builder, so a filter change cannot make them disagree.
// The spawn rule itself is applied later, point by point.
internal static class TestGrid
{
    internal static bool TryBuild(
        ScanResult scan,
        TestPlan plan,
        bool outerFirst,
        out List<Vector2> cells,
        out string error
    )
    {
        cells = new List<Vector2>();
        error = "";

        if (plan == null)
        {
            error = "No test plan.";
            return false;
        }

        if (!string.IsNullOrEmpty(plan.Error))
        {
            error = plan.Error;
            return false;
        }

        HashSet<Vector2Int> contour = null;
        if (plan.ContourOnly)
        {
            if (
                scan == null
                || !scan.Nest
                || scan.Cells.Count == 0
                || !Mathf.Approximately(scan.CellSize, plan.Step)
            )
            {
                error = "The contour test needs Scan area at the current step.";
                return false;
            }

            contour = scan.GetNoDamageContour();
            if (contour.Count == 0)
            {
                error = "No no-damage contour in the scan.";
                return false;
            }
        }

        float step = plan.Step;
        float radius = plan.Radius;
        float radiusSquared = radius * radius;
        int half = Mathf.CeilToInt(radius / step);

        for (int ix = -half; ix <= half; ix++)
        {
            float x = (ix + 0.5f) * step;
            for (int iz = -half; iz <= half; iz++)
            {
                float z = (iz + 0.5f) * step;
                float squared = x * x + z * z;
                if (squared > radiusSquared)
                {
                    continue;
                }

                float distance = Mathf.Sqrt(squared);
                if (distance < plan.Min || (plan.Max > 0f && distance > plan.Max))
                {
                    continue;
                }

                if (!plan.HasAngle(x, z))
                {
                    continue;
                }

                if (contour != null && !contour.Contains(new Vector2Int(ix, iz)))
                {
                    continue;
                }

                cells.Add(new Vector2(x, z));
            }
        }

        // The test walks the outer ring first: those points have the best
        // chance to stay out of the fire. The preview keeps the plain order.
        if (outerFirst)
        {
            cells.Sort((a, b) => b.sqrMagnitude.CompareTo(a.sqrMagnitude));
        }

        return true;
    }
}
