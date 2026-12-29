using System.Collections.Generic;
using Redline.Events;
using UnityEngine;

namespace Redline.Police
{
    /// <summary>
    /// The road centrelines as a graph: a node every few metres, roads joined where they cross or end on each
    /// other. Built once; searching it allocates nothing.
    /// </summary>
    public class RoadGraph
    {
        const float Spacing = 9f, MergeWithin = 6f, EndReach = 15f, LevelWithin = 3f;

        public readonly Vector3[] pos;
        public readonly float[] half;
        readonly int[] first, links;
        readonly float[] cost, total;
        readonly int[] from, heap, mark, closed;
        int heapCount, search;

        public int Count => pos.Length;
        public int Degree(int node) => first[node + 1] - first[node];
        public int Link(int node, int i) => links[first[node] + i];

        public RoadGraph(RoadMap map)
        {
            var points = new List<Vector3>();
            var widths = new List<float>();
            var road = new List<int>();
            var edges = new List<HashSet<int>>();
            var ends = new List<(int node, int road)>();

            for (int r = 0; r < map.roads.Length; r++)
            {
                Vector3[] p = map.roads[r].points;
                bool loop = map.roads[r].closed;
                var samples = new List<Vector3> { p[0] };
                float gone = 0f;
                for (int i = 1; i < p.Length; i++)
                {
                    gone += Vector3.Distance(p[i - 1], p[i]);
                    if (gone >= Spacing || (!loop && i == p.Length - 1)) { samples.Add(p[i]); gone = 0f; }
                }
                int previous = -1, start = -1;
                foreach (Vector3 q in samples)
                {
                    int node = -1;
                    for (int i = 0; i < points.Count && node < 0; i++)
                        if (road[i] != r && Level(points[i], q) && Flat(points[i], q) < MergeWithin) node = i;
                    if (node < 0)
                    {
                        node = points.Count;
                        points.Add(q);
                        widths.Add(map.roads[r].width * 0.5f);
                        road.Add(r);
                        edges.Add(new HashSet<int>());
                    }
                    if (previous >= 0 && previous != node) { edges[previous].Add(node); edges[node].Add(previous); }
                    if (start < 0) start = node;
                    previous = node;
                }
                if (loop && previous != start) { edges[previous].Add(start); edges[start].Add(previous); }
                if (!loop) { ends.Add((start, r)); ends.Add((previous, r)); }
            }
            // A road that stops just short of another one.
            foreach ((int node, int r) in ends)
            {
                int best = -1;
                float reach = EndReach;
                for (int i = 0; i < points.Count; i++)
                {
                    float d = Flat(points[i], points[node]);
                    if (road[i] != r && i != node && d < reach && Level(points[i], points[node])) { best = i; reach = d; }
                }
                if (best >= 0) { edges[node].Add(best); edges[best].Add(node); }
            }

            pos = points.ToArray();
            half = widths.ToArray();
            first = new int[pos.Length + 1];
            var all = new List<int>();
            for (int i = 0; i < pos.Length; i++)
            {
                first[i] = all.Count;
                all.AddRange(edges[i]);
            }
            first[pos.Length] = all.Count;
            links = all.ToArray();
            cost = new float[pos.Length];
            total = new float[pos.Length];
            from = new int[pos.Length];
            mark = new int[pos.Length];
            closed = new int[pos.Length];
            heap = new int[all.Count + pos.Length + 1];
        }

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        static bool Level(Vector3 a, Vector3 b) => Mathf.Abs(a.y - b.y) < LevelWithin;

        /// <summary>The node closest to q. Height counts more, so a car under a bridge is not put on it.</summary>
        public int Nearest(Vector3 q)
        {
            int best = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < pos.Length; i++)
            {
                float dx = pos[i].x - q.x, dy = (pos[i].y - q.y) * 3f, dz = pos[i].z - q.z;
                float sq = dx * dx + dy * dy + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return best;
        }

        /// <summary>Walks the road from a node, each time taking the link that best keeps the heading.</summary>
        public int Walk(int node, Vector3 heading, float distance, out Vector3 arrived)
        {
            int previous = -1;
            heading.y = 0f;
            heading.Normalize();
            for (float gone = 0f; gone < distance;)
            {
                int next = -1;
                float best = -0.2f;
                for (int i = 0; i < Degree(node); i++)
                {
                    int n = Link(node, i);
                    if (n == previous) continue;
                    Vector3 d = pos[n] - pos[node];
                    d.y = 0f;
                    float dot = Vector3.Dot(d.normalized, heading);
                    if (dot > best) { best = dot; next = n; }
                }
                if (next < 0) break;
                Vector3 step = pos[next] - pos[node];
                gone += step.magnitude;
                step.y = 0f;
                heading = step.normalized;
                previous = node;
                node = next;
            }
            arrived = heading;
            return node;
        }

        /// <summary>A* from one node to another into path; returns how many nodes, 0 if there is no way.</summary>
        public int Path(int start, int goal, int[] path)
        {
            search++;
            heapCount = 0;
            cost[start] = 0f;
            total[start] = 0f;
            from[start] = -1;
            mark[start] = search;
            Push(start);
            while (heapCount > 0)
            {
                int node = Pop();
                if (node == goal) break;
                if (closed[node] == search) continue;
                closed[node] = search;
                for (int k = first[node]; k < first[node + 1]; k++)
                {
                    int n = links[k];
                    if (closed[n] == search) continue;
                    float c = cost[node] + Vector3.Distance(pos[node], pos[n]);
                    if (mark[n] == search && c >= cost[n]) continue;
                    mark[n] = search;
                    cost[n] = c;
                    total[n] = c + Vector3.Distance(pos[n], pos[goal]);
                    from[n] = node;
                    Push(n);
                }
            }
            if (mark[goal] != search) return 0;
            int length = 0;
            for (int n = goal; n >= 0; n = from[n]) length++;
            int skip = Mathf.Max(0, length - path.Length);     // keep the near end of a very long way
            int at = length - 1;
            for (int n = goal; n >= 0; n = from[n], at--)
                if (at < path.Length) path[at] = n;
            return length - skip;
        }

        void Push(int node)
        {
            if (heapCount >= heap.Length - 1) return;
            int i = ++heapCount;
            while (i > 1 && total[heap[i >> 1]] > total[node]) { heap[i] = heap[i >> 1]; i >>= 1; }
            heap[i] = node;
        }

        int Pop()
        {
            int top = heap[1], last = heap[heapCount--], i = 1;
            while (i * 2 <= heapCount)
            {
                int c = i * 2;
                if (c < heapCount && total[heap[c + 1]] < total[heap[c]]) c++;
                if (total[heap[c]] >= total[last]) break;
                heap[i] = heap[c];
                i = c;
            }
            heap[i] = last;
            return top;
        }
    }
}
