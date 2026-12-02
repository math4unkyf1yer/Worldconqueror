using System;
using System.Collections.Generic;
using UnityEngine;


[Flags]
public enum BlockType
{
    None = 0,
    Tree = 1 << 0, // 1
    Water = 1 << 1, // 2
    Rock = 1 << 2  // 4
}

public struct PathObstacle
{
    public Vector2 worldPos;
    public float worldRadius;   // physical footprint of the tree, NOT the Poisson spacing radius
    public BlockType type;
}

/// <summary>
/// Coarse grid + A* built straight from the population points.
/// Build once per level, after every PopulateTerritory.IsReady, then feed it obstacles.
/// Paths are cached per (start cell, goal cell, troop block mask).
/// Reachability is cached per block mask as connected-region labels (flood fill),
/// so CanReach is an array lookup and is cheap enough to call every frame while dragging.
///
/// Legend:  // CHANGED = existing code that was modified,  // NEW = added code.
/// </summary>
public class PathGrid : MonoBehaviour
{
    public static PathGrid Instance { get; private set; }

    [SerializeField] float cellSize = 0.5f;     // roughly one troop wide
    [SerializeField] float agentRadius = 0.1f;  // extra clearance around every obstacle
    [SerializeField] bool drawGizmos = true;
    [SerializeField] bool logUnreachable = false; // NEW: editor-only warning when a path can't be found

    const int MaxCachedPaths = 4096; // NEW: safety cap so the cache can't grow forever

    Vector2 origin;
    int width, height;
    BlockType[] cells;

    // CHANGED: A* scratch buffers. Instead of resetting 3 whole arrays on every search,
    // each cell carries a "stamp". A cell's data is only valid if its stamp == searchId,
    // so starting a new search is just searchId++ (O(1) instead of O(width*height)).
    float[] gScore;
    int[] cameFrom;
    int[] seenStamp;
    int[] closedStamp;
    int searchId;
    readonly MinHeap open = new MinHeap();

    // NEW: reused lists so a search doesn't allocate two Lists every time
    readonly List<Vector2> rawPath = new List<Vector2>();
    readonly List<Vector2> smoothPath = new List<Vector2>();

    readonly Dictionary<long, Vector2[]> cache = new Dictionary<long, Vector2[]>();
    static readonly Vector2[] NoWaypoints = new Vector2[0];

    // Connected-region labels per block mask. Same label = reachable from each other.
    readonly Dictionary<BlockType, int[]> regionCache = new Dictionary<BlockType, int[]>();
    readonly Stack<int> floodStack = new Stack<int>();

    static readonly Vector2Int[] Dirs =
    {
        new Vector2Int( 1, 0), new Vector2Int(-1, 0), new Vector2Int(0,  1), new Vector2Int(0, -1),
        new Vector2Int( 1, 1), new Vector2Int( 1,-1), new Vector2Int(-1, 1), new Vector2Int(-1,-1),
    };

    void Awake() { Instance = this; }

    // ---------- setup ----------

    public void Build(Rect worldBounds)
    {
        origin = worldBounds.min;
        width = Mathf.CeilToInt(worldBounds.width / cellSize);
        height = Mathf.CeilToInt(worldBounds.height / cellSize);
        cells = new BlockType[width * height];
        gScore = new float[cells.Length];
        cameFrom = new int[cells.Length];
        seenStamp = new int[cells.Length];   // CHANGED: replaces the old bool[] closed
        closedStamp = new int[cells.Length];
        searchId = 0;
        cache.Clear();
        regionCache.Clear();
    }

    public void AddObstacle(PathObstacle o)
    {
        if (cells == null) return;

        float r = o.worldRadius + agentRadius;
        float half = cellSize * 0.5f;
        Vector2Int lo = WorldToCell(o.worldPos - new Vector2(r, r));
        Vector2Int hi = WorldToCell(o.worldPos + new Vector2(r, r));

        for (int y = Mathf.Max(lo.y, 0); y <= Mathf.Min(hi.y, height - 1); y++)
        {
            for (int x = Mathf.Max(lo.x, 0); x <= Mathf.Min(hi.x, width - 1); x++)
            {
                // CHANGED: the old test only checked the cell CENTER. With 0.5 cells that let up to
                // ~0.35 units of the obstacle poke into "open" cells, so troops clipped trees.
                // Now we measure from the obstacle to the nearest point of the cell's square,
                // so any cell the obstacle (plus agentRadius) touches is blocked.
                Vector2 c = CellCenter(x, y);
                float ddx = Mathf.Max(Mathf.Abs(c.x - o.worldPos.x) - half, 0f);
                float ddy = Mathf.Max(Mathf.Abs(c.y - o.worldPos.y) - half, 0f);
                if (ddx * ddx + ddy * ddy <= r * r)
                    cells[y * width + x] |= o.type;
            }
        }
        cache.Clear();       // obstacles changed, old paths may be invalid
        regionCache.Clear(); // ...and so are the region labels
    }

    // ---------- query ----------

    // The ids are kept so existing callers still compile, but they are no longer part of the cache key
    // (see GetCachedPath for why).
    public float GetPathDistance(int fromId, int toId, Vector2 from, Vector2 to, BlockType mask)
    {
        return PathLength(from, GetCachedPath(from, to, mask), to);
    }

    /// <summary>
    /// Interior waypoints between from and to (start and end not included).
    /// Empty array = walk straight. Always safe to use: if the target is walled off
    /// it also returns empty, so troops fall back to a straight line instead of freezing.
    /// </summary>
    public Vector2[] GetWaypoints(int fromId, int toId, Vector2 from, Vector2 to, BlockType mask)
    {
        return GetCachedPath(from, to, mask);
    }

    /// <summary>Uncached path. Use for one-off requests (chasing, returning after a fight).</summary>
    public Vector2[] GetPathTo(Vector2 from, Vector2 to, BlockType mask)
    {
        if (cells == null) return NoWaypoints;
        return Compute(from, to, mask);
    }

    // NEW: shared by GetWaypoints and both GetPathDistance overloads.
    Vector2[] GetCachedPath(Vector2 from, Vector2 to, BlockType mask)
    {
        if (cells == null) return NoWaypoints;

        // CHANGED (the main bug): the old key was (fromId, toId, mask). Every troop leaving the same
        // territory got the path computed for the FIRST troop's position, so a troop that spawned on
        // the other side of a tree reused a first leg that was only valid for someone else.
        // Now the key is the actual start cell + goal cell + mask.
        long startIndex = ClampedCellIndex(from);
        long goalIndex = ClampedCellIndex(to);
        long key = ((startIndex * cells.Length + goalIndex) << 8) | (long)mask;

        Vector2[] cached;
        if (cache.TryGetValue(key, out cached))
        {
            // Two points in the same cell are not the same point, so re-validate the first and last leg
            // for THIS troop. Cheap, and it removes the "walked through the tree" case.
            bool valid = LineClear(from, cached.Length > 0 ? cached[0] : to, mask);
            if (valid && cached.Length > 0)
                valid = LineClear(cached[cached.Length - 1], to, mask);
            if (valid) return cached;
        }

        Vector2[] result = Compute(from, to, mask);

        if (cache.Count >= MaxCachedPaths) cache.Clear();
        cache[key] = result;
        return result;
    }

    // NEW: the single place that decides "straight / A* / give up".
    Vector2[] Compute(Vector2 from, Vector2 to, BlockType mask)
    {
        if (LineClear(from, to, mask)) return NoWaypoints;

        // CHANGED: before running A* check the region labels. If the goal is walled off, A* used to
        // explore the ENTIRE reachable area and then fail. Now that case costs an array lookup.
        Vector2Int s, g;
        if (!TryGetConnectedCells(from, to, mask, out s, out g))
        {
            LogUnreachable(from, to, mask);
            return NoWaypoints; // callers fall back to a straight line
        }
        return FindPath(from, to, mask, s, g);
    }

    // ---------- reachability ----------

    /// <summary>
    /// True if troops with this block mask can get from 'from' to 'to'.
    /// Uses cached region labels, so it is an array lookup after the first call per mask.
    /// </summary>
    public bool CanReach(Vector2 from, Vector2 to, BlockType mask)
    {
        if (cells == null)
            return true;

        // Straight line works (this is also what troops do when GetWaypoints returns empty)
        if (LineClear(from, to, mask))
            return true;

        Vector2Int s, g;
        return TryGetConnectedCells(from, to, mask, out s, out g);
    }

    // NEW: shared by CanReach and Compute so the open-cell snapping + region compare lives in one place.
    bool TryGetConnectedCells(Vector2 from, Vector2 to, BlockType mask, out Vector2Int s, out Vector2Int g)
    {
        g = default(Vector2Int);
        if (!TryGetOpenCell(from, mask, out s)) return false;
        if (!TryGetOpenCell(to, mask, out g)) return false;

        int[] regions = GetRegions(mask);
        return regions[s.y * width + s.x] == regions[g.y * width + g.x];
    }

    // Flood fill the whole grid once per mask. Uses the same neighbour rules as A*
    // (including no diagonal squeezing), so CanReach and FindPath always agree.
    int[] GetRegions(BlockType mask)
    {
        int[] regions;
        if (regionCache.TryGetValue(mask, out regions)) return regions;

        regions = new int[cells.Length];
        for (int i = 0; i < regions.Length; i++) regions[i] = -1;

        int nextId = 0;
        for (int i = 0; i < regions.Length; i++)
        {
            if (regions[i] != -1) continue;
            if (Blocked(i % width, i / width, mask)) continue;

            regions[i] = nextId;
            floodStack.Clear();
            floodStack.Push(i);

            while (floodStack.Count > 0)
            {
                int cur = floodStack.Pop();
                int cx = cur % width;
                int cy = cur / width;

                for (int d = 0; d < Dirs.Length; d++)
                {
                    int dx = Dirs[d].x;
                    int dy = Dirs[d].y;
                    int nx = cx + dx;
                    int ny = cy + dy;

                    if (Blocked(nx, ny, mask)) continue;

                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && (Blocked(cx + dx, cy, mask) || Blocked(cx, cy + dy, mask))) continue;

                    int n = ny * width + nx;
                    if (regions[n] != -1) continue;

                    regions[n] = nextId;
                    floodStack.Push(n);
                }
            }
            nextId++;
        }

        regionCache[mask] = regions;
        return regions;
    }

    // ---------- A* ----------

    // CHANGED: takes the already-snapped start/goal cells from Compute (no second TryGetOpenCell),
    // and uses stamps instead of clearing the scratch arrays.
    Vector2[] FindPath(Vector2 from, Vector2 to, BlockType mask, Vector2Int s, Vector2Int g)
    {
        int start = s.y * width + s.x;
        int goal = g.y * width + g.x;

        searchId++;
        open.Clear();

        seenStamp[start] = searchId;
        gScore[start] = 0f;
        cameFrom[start] = -1;
        open.Push(start, Heuristic(s, g));

        while (open.Count > 0)
        {
            int cur = open.Pop();
            if (closedStamp[cur] == searchId) continue;
            closedStamp[cur] = searchId;

            if (cur == goal)
                return Smooth(Reconstruct(goal), from, to, mask);

            int cx = cur % width;
            int cy = cur / width;
            float curG = gScore[cur];

            for (int d = 0; d < Dirs.Length; d++)
            {
                int dx = Dirs[d].x;
                int dy = Dirs[d].y;
                int nx = cx + dx;
                int ny = cy + dy;

                if (Blocked(nx, ny, mask)) continue;

                bool diagonal = dx != 0 && dy != 0;
                // no squeezing diagonally between two blocked cells
                if (diagonal && (Blocked(cx + dx, cy, mask) || Blocked(cx, cy + dy, mask))) continue;

                int n = ny * width + nx;
                if (closedStamp[n] == searchId) continue;

                float ng = curG + (diagonal ? 1.4142f : 1f);
                if (seenStamp[n] == searchId && ng >= gScore[n]) continue;

                seenStamp[n] = searchId;
                gScore[n] = ng;
                cameFrom[n] = cur;
                open.Push(n, ng + Heuristic(new Vector2Int(nx, ny), g));
            }
        }

        return NoWaypoints; // should not happen after the region check, kept as a safety net
    }

    static float Heuristic(Vector2Int a, Vector2Int b)
    {
        int dx = Mathf.Abs(a.x - b.x);
        int dy = Mathf.Abs(a.y - b.y);
        return (dx + dy) + (1.4142f - 2f) * Mathf.Min(dx, dy); // octile distance
    }

    // CHANGED: fills a reused list instead of allocating a new one per search.
    List<Vector2> Reconstruct(int goal)
    {
        rawPath.Clear();
        for (int c = goal; c != -1; c = cameFrom[c])
            rawPath.Add(CellCenter(c % width, c / width));
        rawPath.Reverse();
        return rawPath;
    }

    // Greedy string-pulling: skip every point we can already see past, so troops don't zig-zag along the grid.
    // CHANGED: reuses smoothPath; only the final array that gets handed out is allocated.
    Vector2[] Smooth(List<Vector2> raw, Vector2 from, Vector2 to, BlockType mask)
    {
        raw[0] = from;
        raw[raw.Count - 1] = to;

        smoothPath.Clear();

        int i = 0;
        while (i < raw.Count - 1)
        {
            int j = raw.Count - 1;
            while (j > i + 1 && !LineClear(raw[i], raw[j], mask)) j--;
            if (j < raw.Count - 1) smoothPath.Add(raw[j]);
            i = j;
        }
        return smoothPath.Count == 0 ? NoWaypoints : smoothPath.ToArray();
    }

    // ---------- grid helpers ----------

    Vector2Int WorldToCell(Vector2 p)
    {
        return new Vector2Int(
            Mathf.FloorToInt((p.x - origin.x) / cellSize),
            Mathf.FloorToInt((p.y - origin.y) / cellSize));
    }

    // NEW: cell index clamped inside the grid, only used to build cache keys.
    int ClampedCellIndex(Vector2 p)
    {
        Vector2Int c = WorldToCell(p);
        int x = Mathf.Clamp(c.x, 0, width - 1);
        int y = Mathf.Clamp(c.y, 0, height - 1);
        return y * width + x;
    }

    Vector2 CellCenter(int x, int y)
    {
        return origin + new Vector2((x + 0.5f) * cellSize, (y + 0.5f) * cellSize);
    }

    bool Blocked(int x, int y, BlockType mask)
    {
        if (x < 0 || y < 0 || x >= width || y >= height) return true;
        return (cells[y * width + x] & mask) != BlockType.None;
    }

    bool LineClear(Vector2 a, Vector2 b, BlockType mask)
    {
        Vector2 delta = b - a;
        int steps = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / (cellSize * 0.2f)));
        Vector2Int ca = WorldToCell(a);
        Vector2Int cb = WorldToCell(b);

        Vector2Int prev = ca;
        for (int k = 0; k <= steps; k++)
        {
            Vector2Int c = WorldToCell(a + delta * (k / (float)steps));

            if (c != ca && c != cb && Blocked(c.x, c.y, mask))
                return false;

            int dx = c.x - prev.x;
            int dy = c.y - prev.y;
            if (dx != 0 && dy != 0 &&
                (Blocked(prev.x + dx, prev.y, mask) || Blocked(prev.x, prev.y + dy, mask)))
                return false;

            prev = c;
        }
        return true;
    }

    // If a start/end point lands in a blocked cell, snap to the nearest open one.
    bool TryGetOpenCell(Vector2 p, BlockType mask, out Vector2Int cell)
    {
        Vector2Int c = WorldToCell(p);
        for (int r = 0; r <= 4; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue; // ring only
                    if (!Blocked(c.x + dx, c.y + dy, mask))
                    {
                        cell = new Vector2Int(c.x + dx, c.y + dy);
                        return true;
                    }
                }
            }
        }
        cell = default(Vector2Int);
        return false;
    }

    // NEW: one length helper for both GetPathDistance overloads. An empty waypoint list
    // naturally gives the straight-line distance.
    static float PathLength(Vector2 from, Vector2[] waypoints, Vector2 to)
    {
        float distance = 0f;
        Vector2 current = from;
        for (int i = 0; i < waypoints.Length; i++)
        {
            distance += Vector2.Distance(current, waypoints[i]);
            current = waypoints[i];
        }
        return distance + Vector2.Distance(current, to);
    }

    // for ai
    // CHANGED: was uncached (GetPathTo). The AI asks about the same territory pairs over and over,
    // so it now goes through the cache.
    public float GetPathDistance(Vector2 from, Vector2 to, BlockType mask)
    {
        return PathLength(from, GetCachedPath(from, to, mask), to);
    }

    // NEW: editor-only (the call is stripped from builds). Turn on "Log Unreachable" on the PathGrid
    // to see every time troops are being sent in a straight line because no path exists.
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    void LogUnreachable(Vector2 from, Vector2 to, BlockType mask)
    {
        if (logUnreachable)
            Debug.LogWarning("PathGrid: no path " + from + " -> " + to + " (mask " + mask + "), troops will walk straight.");
    }

    // ---------- debug ----------

    void OnDrawGizmosSelected()
    {
        if (!drawGizmos || cells == null) return;
        Gizmos.color = new Color(1f, 0f, 0f, 0.35f);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (cells[y * width + x] != BlockType.None)
                    Gizmos.DrawCube(CellCenter(x, y), Vector3.one * cellSize * 0.9f);
            }
        }
    }

    // ---------- tiny binary min-heap ----------

    class MinHeap
    {
        readonly List<int> items = new List<int>();
        readonly List<float> prios = new List<float>();

        public int Count { get { return items.Count; } }

        public void Clear() { items.Clear(); prios.Clear(); }

        public void Push(int item, float p)
        {
            items.Add(item);
            prios.Add(p);
            int i = items.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (prios[parent] <= prios[i]) break;
                Swap(i, parent);
                i = parent;
            }
        }

        public int Pop()
        {
            int top = items[0];
            int last = items.Count - 1;
            items[0] = items[last];
            prios[0] = prios[last];
            items.RemoveAt(last);
            prios.RemoveAt(last);

            int i = 0;
            while (true)
            {
                int l = 2 * i + 1;
                int r = l + 1;
                int m = i;
                if (l < items.Count && prios[l] < prios[m]) m = l;
                if (r < items.Count && prios[r] < prios[m]) m = r;
                if (m == i) break;
                Swap(i, m);
                i = m;
            }
            return top;
        }

        void Swap(int a, int b)
        {
            int ti = items[a]; items[a] = items[b]; items[b] = ti;
            float tp = prios[a]; prios[a] = prios[b]; prios[b] = tp;
        }
    }
}