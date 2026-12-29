#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Redline.Events;
using Redline.Vehicle;
using UnityEditor;
using UnityEngine;

namespace Redline.Racing
{
    /// <summary>
    /// Editor only (REDLINE/Train Drift Rivals). Teaches the drift driver each route with the cross-entropy method:
    /// many cars, which cannot touch each other, drive the whole route at once. Each set of genes drives it three
    /// times, from different grid slots and difficulties, so that a lucky run cannot win. Every corner keeps the genes of the cars that did best on that corner; the gains follow the best whole runs.
    /// First a common driver is learned, then each rival's style from it. The physics step is never changed, only
    /// the time scale. Progress is saved after every generation, so the menu resumes a stopped training.
    /// </summary>
    public class DriftTrainer : MonoBehaviour
    {
        const int Population = 32, Elite = 8, Patience = 10;
        // How far behind the line, how far to the side and how hard each of a genome's runs is.
        static readonly float[] StartBack = { 6f, 15f, 24f }, StartSide = { 0f, -2.7f, 2.7f };
        static readonly Difficulty[] StartLevel = { Difficulty.Hard, Difficulty.Normal, Difficulty.Easy };
        static int Starts => StartBack.Length;
        const float RetrainSeconds = 16f * 60f;
        const float RouteSeconds = 90f * 60f, BaseShare = 0.6f;
        const float Gain = 1.005f;           // a generation must beat the best by 0.5% to count as progress
        const int CarLayer = 2;
        const float WallCost = 150f;
        const int CleanHits = 1;              // the best driver is chosen from runs with no more wall hits than this

        class Weights
        {
            public float points = 0.02f, angle, smooth, late, walls = 1f, time = 6f;
            public float entry, start, target, throttle;             // where the style starts from
            public float angleMin = 17f, angleMax = 48f, startMax = 32f;
        }

        static readonly Weights[] Styles =
        {
            new Weights(),                                                            // the common driver
            new Weights { angle = 0.6f, entry = 0.5f, target = 5f, throttle = 0.08f, angleMin = 31f },        // Vega
            new Weights { smooth = 2.5f, start = 1f, target = -1f, angleMax = 36f },                          // Kairo
            new Weights { late = 0.25f, start = -5f, startMax = 9f },                                         // Nyx
            new Weights { walls = 2.5f, time = 5f, entry = -1.2f, start = 2f, target = -3f, throttle = -0.05f, angleMax = 32f },   // Marlow
            new Weights { points = 0.035f, walls = 0.7f, time = 9f, entry = 1.5f, start = -1f, target = 2f, throttle = 0.08f }     // Sol
        };

        [Serializable]
        class Saved
        {
            public int corners, phase, generation, stale;
            public float seconds, phaseSeconds, best;
            public bool done, bestClean;
            public float[] mean, spread, bestGenes, baseGenes;
            [Tooltip("Styles to train again after this one; empty for the normal order.")]
            public int[] queue;
            public bool retraining;
        }

        class Genome
        {
            public float[] genes, reward;
            public float total;
            public bool clean;
            public int finished;
        }

        class Car
        {
            public VehicleController car;
            public VehicleInput input;
            public DriftDriver driver;
            public readonly DriftRun run = new DriftRun();
            public float[] genes, reward;
            public float total, points, stuck, lastSteer;
            public int walls, spins, resets;
            public bool done;
        }

        DriftEventManager drift;
        EventManager events;
        RaceManager races;
        RivalCar prefab;
        readonly List<Car> cars = new List<Car>();
        readonly List<Genome> genomes = new List<Genome>();
        List<DriftCorner> corners;
        DriftEventData data;
        Saved saved;
        Weights weights;
        System.Random random;
        int route;
        float simTime, limit, maximumDelta;
        string exports, log;
        double mark;

        public void Begin(DriftEventManager manager, EventManager eventManager, RaceManager raceManager, RivalCar rivalPrefab,
                          VehicleController player)
        {
            drift = manager;
            events = eventManager;
            races = raceManager;
            prefab = rivalPrefab;
            exports = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceAssets/Exports"));
            log = Path.Combine(exports, "drift_training.csv");
            if (!File.Exists(log))
                File.WriteAllText(log, "route,phase,generation,elapsed_s,mean_reward,best_reward,elite_reward,finished," +
                                       "mean_drift_share,mean_walls,mean_spins,mean_time_s,mean_points\n");

            // Nothing is drawn or heard, and the player's car is out of the way of the wheels and bodies.
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                foreach (Camera c in root.GetComponentsInChildren<Camera>()) c.enabled = false;
                foreach (Canvas c in root.GetComponentsInChildren<Canvas>()) c.enabled = false;
            }
            AudioListener.volume = 0f;
            Ghost(player);
            player.Body.constraints = RigidbodyConstraints.FreezeAll;

            for (int i = 0; i < Population; i++) genomes.Add(new Genome());
            for (int i = 0; i < Population * Starts; i++)
            {
                RivalCar made = Instantiate(prefab, transform);
                made.name = "Trainee " + i;
                made.enabled = false;
                foreach (AudioSource a in made.GetComponentsInChildren<AudioSource>()) a.enabled = false;
                foreach (Renderer r in made.GetComponentsInChildren<Renderer>()) r.enabled = false;
                if (made.TryGetComponent(out TyreSmoke smoke)) smoke.enabled = false;
                if (made.TryGetComponent(out SkidmarkRenderer marks)) marks.enabled = false;
                if (made.TryGetComponent(out VehicleVisuals visuals)) visuals.enabled = false;
                Ghost(made.car);
                cars.Add(new Car { car = made.car, input = made.input, driver = made.GetComponent<DriftDriver>() });
            }

            maximumDelta = Time.maximumDeltaTime;
            Time.maximumDeltaTime = 1.5f;            // many physics steps per frame; the step itself stays 0.02 s
            Time.timeScale = 100f;
            Application.runInBackground = true;
            route = -1;
            NextRoute();
        }

        /// <summary>Lets training cars pass through each other: neither bodies nor wheels see the car layer.</summary>
        static void Ghost(VehicleController car)
        {
            car.Body.excludeLayers = 1 << CarLayer;
            foreach (Collider c in car.GetComponentsInChildren<Collider>(true)) c.excludeLayers = 1 << CarLayer;
        }

        void OnDestroy()
        {
            Time.timeScale = 1f;
            if (maximumDelta > 0f) Time.maximumDeltaTime = maximumDelta;
            AudioListener.volume = 1f;
        }

        string StatePath => Path.Combine(exports, $"drift_training_state_{data.id}.json");

        void NextRoute()
        {
            while (++route < drift.Events.Count)
            {
                if (data != null && data.barriers >= 0) races.ShowBarriers(data.barriers, false);
                data = drift.Events[route];
                corners = DriftDriver.FindCorners(data.route);
                saved = File.Exists(StatePath) ? JsonUtility.FromJson<Saved>(File.ReadAllText(StatePath)) : null;
                if (saved == null || saved.corners != corners.Count)
                {
                    saved = new Saved { corners = corners.Count };
                    StartPhase(0);
                }
                if (!saved.done && saved.retraining && (saved.mean == null || saved.mean.Length == 0)) StartPhase(saved.phase);
                if (saved.done) { Debug.Log($"[DriftTrainer] {data.title} already trained."); continue; }
                if (data.barriers >= 0) races.ShowBarriers(data.barriers, true);
                weights = Styles[saved.phase];
                limit = data.route.lapLength / 10f + 20f;
                random = new System.Random(1000 * route + 100 * saved.phase + saved.generation);
                Debug.Log($"[DriftTrainer] {data.title}: {corners.Count} corners, phase {saved.phase}, generation {saved.generation}");
                NextGeneration();
                return;
            }
            Debug.Log("[DriftTrainer] RUN COMPLETE");
            File.WriteAllText(Path.Combine(exports, "drift_training_done.txt"), DateTime.Now.ToString("s"));
            enabled = false;
            EditorApplication.isPlaying = false;
        }

        void StartPhase(int phase)
        {
            saved.phase = phase;
            saved.generation = saved.stale = 0;
            saved.phaseSeconds = 0f;
            saved.best = float.MinValue;
            saved.bestGenes = null;
            saved.bestClean = false;
            int n = DriftGenes.Length(corners.Count);
            bool again = saved.retraining && phase > 0;
            saved.mean = again ? (float[])data.drivers.styles[phase - 1].genes.Clone() : phase == 0 ? DriftGenes.Untrained(corners) : (float[])saved.baseGenes.Clone();
            saved.spread = new float[n];
            Weights w = Styles[phase];
            for (int i = 0; i < n; i++)
            {
                DriftGenes.Bounds(i, corners.Count, out _, out _, out float spread);
                saved.spread[i] = spread * (phase == 0 ? 1f : again ? 0.6f : 0.45f);
            }
            for (int c = 0; c < corners.Count && !again; c++)
            {
                int i = c * DriftGenes.PerCorner;
                saved.mean[i + DriftGenes.Entry] += w.entry;
                saved.mean[i + DriftGenes.Start] += w.start;
                saved.mean[i + DriftGenes.Angle] += w.target;
                saved.mean[i + DriftGenes.Throttle] += w.throttle;
            }
            if (phase == 2 && !again)
            {
                int g = corners.Count * DriftGenes.PerCorner;
                saved.mean[g + DriftGenes.KAngle] *= 0.8f;
                saved.mean[g + DriftGenes.KRate] *= 1.5f;
            }
            Clamp(saved.mean, w);
        }

        void Clamp(float[] genes, Weights w)
        {
            for (int i = 0; i < genes.Length; i++)
            {
                DriftGenes.Bounds(i, corners.Count, out float min, out float max, out _);
                if (i < corners.Count * DriftGenes.PerCorner)
                {
                    int k = i % DriftGenes.PerCorner;
                    if (k == DriftGenes.Angle) { min = w.angleMin; max = w.angleMax; }
                    if (k == DriftGenes.Start) max = w.startMax;
                }
                genes[i] = Mathf.Clamp(genes[i], min, max);
            }
        }

        float Normal()
        {
            double a = 1.0 - random.NextDouble(), b = random.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(a)) * Math.Cos(2.0 * Math.PI * b));
        }

        void NextGeneration()
        {
            mark = EditorApplication.timeSinceStartup;
            simTime = 0f;
            RaceRouteData r = data.route;
            for (int i = 0; i < genomes.Count; i++)
            {
                Genome g = genomes[i];
                if (i == 0) g.genes = (float[])saved.mean.Clone();
                else if (i == 1 && saved.bestGenes != null && saved.bestGenes.Length == saved.mean.Length)
                    g.genes = (float[])saved.bestGenes.Clone();
                else
                {
                    g.genes = new float[saved.mean.Length];
                    for (int k = 0; k < g.genes.Length; k++) g.genes[k] = saved.mean[k] + saved.spread[k] * Normal();
                    Clamp(g.genes, weights);
                }
            }
            for (int i = 0; i < cars.Count; i++)
            {
                Car t = cars[i];
                int start = i % Starts;
                t.genes = genomes[i / Starts].genes;
                float s = r.Wrap(r.startS - StartBack[start]);
                t.car.Teleport(r.Point(s, StartSide[start]) + Vector3.up * 0.1f, Quaternion.LookRotation(r.Direction(s)));
                t.run.Start(t.car, r, corners, events.Map);
                t.driver.Begin(r, corners, t.genes, t.run.Progress);
                data.drivers.Apply(t.driver, StartLevel[start]);
                if (t.reward == null || t.reward.Length != corners.Count) t.reward = new float[corners.Count];
                Array.Clear(t.reward, 0, t.reward.Length);
                t.total = t.points = t.stuck = t.lastSteer = 0f;
                t.walls = t.spins = t.resets = 0;
                t.done = false;
            }
        }

        /// <summary>The corner a car's reward belongs to: from just before its earliest flick to the next one's.</summary>
        int Segment(float progress)
        {
            for (int c = corners.Count - 1; c > 0; c--)
                if (progress >= corners[c].from - 20f) return c;
            return 0;
        }

        void FixedUpdate()
        {
            if (saved == null || corners == null) return;
            float dt = Time.fixedDeltaTime;
            simTime += dt;
            bool running = false;
            foreach (Car t in cars)
            {
                if (t.done) continue;
                Step(t, dt);
                running |= !t.done;
            }
            if (!running || simTime >= limit) EndGeneration();
        }

        void Step(Car t, float dt)
        {
            DriftRun run = t.run;
            float before = run.Progress, drifted = run.DriftDistance;
            run.Step(dt);
            int k = Segment(run.Progress);
            float total = run.scorer.Banked + run.scorer.Current;
            float metres = run.DriftDistance - drifted;
            float r = weights.points * (total - t.points) + metres * (1f + (t.car.DriftAngle > 30f ? weights.angle : 0f))
                      + 0.1f * Mathf.Clamp(run.Progress - before, -2f, 2f) - weights.time * dt;
            t.points = total;
            if (run.WallHits > t.walls) { r -= WallCost * weights.walls * (run.WallHits - t.walls); t.walls = run.WallHits; }
            if (run.Spins > t.spins) { r -= 80f * weights.walls; t.spins = run.Spins; }
            if (run.OffRoad) r -= 25f * weights.walls * dt;
            if (t.car.Speed < 4f && run.Time > 3f) r -= 12f * dt;
            float steer = t.input.Steer;
            r -= weights.smooth * Mathf.Abs(steer - t.lastSteer);
            t.lastSteer = steer;

            // A car that is lost is put back further on, at a cost, so the later corners still teach something.
            t.stuck = t.car.Speed < 2f && run.Time > 3f ? t.stuck + dt : 0f;
            r += Reset(t, k);
            t.reward[k] += r;
            t.total += r;
            if (run.Finished) Finish(t);
        }

        float Reset(Car t, int segment)
        {
            RaceRouteData r = data.route;
            float s = r.Nearest(t.car.Body.position, t.run.S, 16f, out float lateral);
            bool lost = t.stuck > 3f || Mathf.Abs(lateral) > r.HalfWidthAt(s) + 5f || t.car.Body.position.y < -2f
                        || (t.car.Speed > 3f && Vector3.Dot(t.car.Body.linearVelocity, r.Direction(s)) < -0.5f * t.car.Speed);
            if (!lost) return 0f;
            int next = segment + 1;
            float to = next < corners.Count ? corners[next].from - 18f : r.lapLength;
            to = Mathf.Max(to, t.run.Progress + 20f);
            if (++t.resets > 6 || to >= r.lapLength - 5f) { t.done = true; t.driver.Stop(); Park(t); return -250f; }
            float at = r.Wrap(r.startS + to);
            t.car.Teleport(r.At(at) + Vector3.up * 0.15f, Quaternion.LookRotation(r.Direction(at)));
            t.car.Body.linearVelocity = r.Direction(at) * 16f;
            t.run.Jump(to);
            t.driver.Begin(r, corners, t.genes, to);
            t.points = t.run.scorer.Banked;
            t.stuck = 0f;
            return -200f;
        }

        void Finish(Car t)
        {
            t.done = true;
            t.driver.Stop();
            Park(t);
        }

        static void Park(Car t) => t.input.SetOverride(0f, 1f, 0f, true);

        static bool Clean(Car t) => t.run.Finished && t.resets == 0 && t.run.WallHits <= CleanHits;

        void EndGeneration()
        {
            foreach (Car t in cars)
            {
                if (!t.done) { t.total -= 300f; t.driver.Stop(); Park(t); }       // never got there
                if (weights.late > 0f)
                    for (int c = 0; c < corners.Count; c++)
                    {
                        float cost = weights.late * Mathf.Max(0f, t.genes[c * DriftGenes.PerCorner + DriftGenes.Start]);
                        t.reward[c] -= cost;
                        t.total -= cost;
                    }
            }
            for (int i = 0; i < genomes.Count; i++)
            {
                Genome g = genomes[i];
                if (g.reward == null || g.reward.Length != corners.Count) g.reward = new float[corners.Count];
                Array.Clear(g.reward, 0, g.reward.Length);
                g.total = 0f;
                g.finished = 0;
                g.clean = true;
                for (int k = 0; k < Starts; k++)
                {
                    Car t = cars[i * Starts + k];
                    g.total += t.total / Starts;
                    for (int c = 0; c < corners.Count; c++) g.reward[c] += t.reward[c] / Starts;
                    g.clean &= Clean(t);
                    if (t.run.Finished) g.finished++;
                }
            }
            // The log shows the mean genes' first run (Hard, from pole).
            Car first = cars[0];
            float meanReward = genomes[0].total, share = first.run.Share, time = first.run.Time, points = first.run.Total;
            int meanWalls = first.run.WallHits, meanSpins = first.run.Spins;
            int finished = 0;
            Genome best = genomes[0];
            foreach (Genome g in genomes)
            {
                finished += g.finished;
                if (g.clean && !best.clean || g.clean == best.clean && g.total > best.total) best = g;
            }
            bool none = saved.bestGenes == null || saved.bestGenes.Length == 0;
            bool cleaner = best.clean && !saved.bestClean;
            bool comparable = best.clean == saved.bestClean;
            bool progress = none || cleaner || comparable && best.total > saved.best + Mathf.Abs(saved.best) * (Gain - 1f);
            saved.stale = progress ? 0 : saved.stale + 1;
            if (none || cleaner || comparable && best.total > saved.best)
            {
                saved.best = best.total;
                saved.bestGenes = (float[])best.genes.Clone();
                saved.bestClean = best.clean;
            }

            var order = new List<Genome>(genomes);
            for (int c = 0; c < corners.Count; c++)
            {
                int corner = c;
                order.Sort((a, b) => b.reward[corner].CompareTo(a.reward[corner]));
                Update(order, c * DriftGenes.PerCorner, DriftGenes.PerCorner);
            }
            order.Sort((a, b) => b.total.CompareTo(a.total));
            Update(order, corners.Count * DriftGenes.PerCorner, DriftGenes.Gains);
            float elite = 0f;
            for (int i = 0; i < Elite; i++) elite += order[i].total / Elite;

            saved.generation++;
            float spent = (float)(EditorApplication.timeSinceStartup - mark);
            saved.seconds += spent;
            saved.phaseSeconds += spent;
            File.AppendAllText(log, string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3:F0},{4:F0},{5:F0},{6:F0},{7},{8:F3},{9},{10},{11:F1},{12:F0}\n",
                data.id, saved.phase == 0 ? "common" : DriverStyle.All[saved.phase - 1].name, saved.generation, saved.seconds,
                meanReward, saved.best, elite, finished, share, meanWalls, meanSpins, time, points));

            float phaseLimit = saved.retraining ? RetrainSeconds
                : saved.phase == 0 ? RouteSeconds * BaseShare : RouteSeconds * (1f - BaseShare) / 5f;
            if (saved.stale >= Patience || saved.phaseSeconds >= phaseLimit || saved.seconds >= RouteSeconds) EndPhase();
            else
            {
                Save();
                NextGeneration();
            }
        }

        /// <summary>Moves mean and spread of a block of genes toward the elite of the sorted cars.</summary>
        void Update(List<Genome> order, int from, int count)
        {
            for (int g = from; g < from + count; g++)
            {
                float mean = 0f, square = 0f;
                for (int i = 0; i < Elite; i++) mean += order[i].genes[g] / Elite;
                for (int i = 0; i < Elite; i++) { float d = order[i].genes[g] - mean; square += d * d / Elite; }
                DriftGenes.Bounds(g, corners.Count, out _, out _, out float spread);
                saved.mean[g] = Mathf.Lerp(saved.mean[g], mean, 0.7f);
                saved.spread[g] = Mathf.Max(spread * 0.12f, Mathf.Lerp(saved.spread[g], Mathf.Sqrt(square), 0.5f));
            }
        }

        void EndPhase()
        {
            if (saved.phase == 0) saved.baseGenes = (float[])saved.bestGenes.Clone();
            else Store(saved.phase - 1, saved.bestGenes);
            Debug.Log($"[DriftTrainer] {data.title} phase {saved.phase} done after {saved.generation} generations, best {saved.best:F0}");
            int then = saved.phase + 1;
            if (saved.queue != null && saved.queue.Length > 0)
            {
                then = saved.queue[0];
                Array.Copy(saved.queue, 1, saved.queue = new int[saved.queue.Length - 1], 0, saved.queue.Length);
            }
            else if (saved.retraining) then = Styles.Length;
            if (then >= Styles.Length)
            {
                saved.done = true;
                Save();
                AssetDatabase.SaveAssets();
                NextRoute();
                return;
            }
            StartPhase(then);
            weights = Styles[saved.phase];
            Save();
            NextGeneration();
        }

        void Store(int rival, float[] genes)
        {
            DriftDriverData asset = data.drivers;
            if (asset.styles.Length != DriverStyle.All.Length)
            {
                asset.styles = new DriftDriverData.Style[DriverStyle.All.Length];
                for (int i = 0; i < asset.styles.Length; i++)
                    asset.styles[i] = new DriftDriverData.Style { rival = DriverStyle.All[i].name, genes = new float[0] };
            }
            asset.styles[rival].genes = (float[])genes.Clone();
            asset.styles[rival].trained = true;
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
        }

        void Save() => File.WriteAllText(StatePath, JsonUtility.ToJson(saved));
    }
}
#endif
