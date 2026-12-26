using System.Collections.Generic;
using System.IO;
using Redline.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Editor-only builder for the vehicle proving ground (1 unit = 1 m, +Z is north).
/// Re-running it replaces only the "VehicleTest" root object; other scene content is left alone.
///
/// Surface model: one flat grass ground collider (top at y = 0) lies under everything. Each asphalt
/// area has its own mesh collider 2 mm above it, so wheels can tell road from grass without a step.
/// Paint is visual only. Raised features (bumps, ramp) add their own colliders.
/// </summary>
public static class ProvingGroundGenerator
{
    const string ScenePath = "Assets/Scenes/VehicleTest.unity";
    const string MaterialDir = "Assets/Materials/Testing";
    const string PrefabDir = "Assets/Prefabs/Testing";
    const string RootName = "VehicleTest";

    // Visual lifts above the collision surface.
    const float AsphaltY = 0.01f;
    const float PaintY = 0.02f;
    const float RoadColliderY = 0.002f;   // just above the grass collider

    const float StraightLength = 2500f;
    const float StraightRunoff = 400f;    // room to stop from full speed
    const float StraightBarrierZ = StraightLength + StraightRunoff;
    const float StraightAsphaltEnd = StraightBarrierZ - 10f;
    const float GroundMinZ = -400f, GroundMaxZ = StraightBarrierZ + 200f, GroundWidth = 1100f;
    const float StraightHalfWidth = 10f;
    const float HandlingWidth = 12f;
    const float LineWidth = 0.2f;
    const float TextureMetres = 4f;   // one texture repeat
    const string TextureDir = "Assets/Textures";

    static readonly string[] ProjectFolders =
    {
        "Scripts/Vehicle", "Scripts/Camera", "Scripts/World", "Scripts/Editor", "Scenes",
        "Materials/Testing", "Prefabs/Testing", "Models/Vehicles", "Textures", "Audio"
    };

    static Material asphalt, grass, paint, red, white, concrete, yellow, orange;

    [MenuItem("REDLINE/Build Vehicle Proving Ground")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("Proving ground can only be built in Edit Mode.");
            return;
        }

        foreach (string folder in ProjectFolders) EnsureFolder("Assets/" + folder);
        if (!OpenTargetScene()) return;
        CreateMaterials();

        Scene scene = SceneManager.GetActiveScene();
        foreach (GameObject existing in scene.GetRootGameObjects())
            if (existing.name == RootName) Object.DestroyImmediate(existing);

        Transform root = Group(RootName, null);
        Transform environment = Group("Environment", root);
        Transform lighting = Group("Lighting", root);
        Transform track = Group("TestTrack", root);
        Transform straight = Group("AccelerationStraight", track);
        Transform skidpad = Group("Skidpad", track);
        Transform handling = Group("HandlingSection", track);
        Transform suspension = Group("SuspensionSection", track);
        Transform markings = Group("RoadMarkings", root);
        Transform barriers = Group("Barriers", root);

        BuildGround(environment);
        BuildStraight(straight, markings);
        BuildSkidpad(skidpad, markings);
        BuildHandling(handling, markings, barriers);
        BuildSuspension(suspension, markings);
        BuildEndBarriers(barriers);
        BuildRoadsidePosts(straight);

        // Spawn sits on the southern runoff, 6 m behind the 0 m line, facing north.
        Transform spawn = Group("VehicleSpawn", root);
        spawn.SetPositionAndRotation(new Vector3(0f, 0.5f, -6f), Quaternion.identity);

        BuildOverviewCamera(Group("Cameras", root));
        BuildLighting(lighting);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("Proving ground built and saved to " + ScenePath);
    }

    static bool OpenTargetScene()
    {
        Scene active = SceneManager.GetActiveScene();
        if (active.path == ScenePath) return true;
        if (active.isDirty)
        {
            Debug.LogError($"Save or discard changes in '{active.name}' before building.");
            return false;
        }

        if (File.Exists(ScenePath))
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }
        else
        {
            Scene created = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(created, ScenePath);
        }
        return true;
    }

    // ---------------------------------------------------------------- sections

    static void BuildGround(Transform parent)
    {
        // Top face at y = 0. Road colliders sit just above it.
        GameObject ground = Box("Ground", parent, new Vector3(-50f, -0.5f, (GroundMinZ + GroundMaxZ) * 0.5f),
                                new Vector3(GroundWidth, 1f, GroundMaxZ - GroundMinZ), grass, true);
        ground.AddComponent<DrivingSurface>().type = SurfaceType.Grass;
    }

    static void BuildStraight(Transform track, Transform markings)
    {
        var surface = new MeshBuilder();
        // In pieces: PhysX collision is unreliable on very long triangles.
        for (float z = -40f; z < StraightAsphaltEnd; z += 50f)
            surface.Rect(-StraightHalfWidth, StraightHalfWidth, z, Mathf.Min(z + 50f, StraightAsphaltEnd), AsphaltY);
        surface.CreateRoad("StraightAsphalt", track);

        var lines = new MeshBuilder();
        // Edge lines, broken where side roads join.
        float edge = StraightHalfWidth - 0.4f;
        LineAlongZ(lines, edge, -40f, 128f);
        LineAlongZ(lines, edge, 142f, 764f);
        LineAlongZ(lines, edge, 776f, StraightAsphaltEnd);
        LineAlongZ(lines, -edge, -40f, 160f);
        LineAlongZ(lines, -edge, 190f, 480f);
        LineAlongZ(lines, -edge, 510f, StraightAsphaltEnd);

        for (float z = 4f; z < StraightLength - 3f; z += 9f)
        {
            // Skip dashes that would run into a distance line.
            float toMarker = Mathf.Abs(z + 1.5f - Mathf.Round((z + 1.5f) / 100f) * 100f);
            if (toMarker > 2.5f) lines.Rect(-0.075f, 0.075f, z, z + 3f, PaintY);
        }

        for (int metres = 0; metres <= (int)StraightLength; metres += 100)
        {
            lines.Rect(-edge, edge, metres - 0.2f, metres + 0.2f, PaintY);
            if (metres > 0) Number(lines, metres, new Vector2(4.8f, metres - 7f), 4f);
        }
        lines.Create("StraightMarkings", markings, paint);
    }

    static void BuildSkidpad(Transform track, Transform markings)
    {
        var surface = new MeshBuilder();
        surface.Rect(60f, 210f, 60f, 210f, AsphaltY);
        surface.Rect(StraightHalfWidth, 60f, 128f, 142f, AsphaltY); // link to the straight
        surface.CreateRoad("SkidpadAsphalt", track);

        var lines = new MeshBuilder();
        var centre = new Vector2(135f, 135f);
        foreach (int radius in new[] { 15, 30, 45, 60, 70 })
        {
            Ring(lines, centre, radius, LineWidth);
            Number(lines, radius, centre + new Vector2(0f, radius - 4f), 2.5f);
        }
        lines.Rect(centre.x - 1f, centre.x + 1f, centre.y - 0.1f, centre.y + 0.1f, PaintY);
        lines.Rect(centre.x - 0.1f, centre.x + 0.1f, centre.y - 1f, centre.y - 0.1f, PaintY);
        lines.Rect(centre.x - 0.1f, centre.x + 0.1f, centre.y + 0.1f, centre.y + 1f, PaintY);
        lines.Create("SkidpadMarkings", markings, paint);
    }

    static void BuildHandling(Transform track, Transform markings, Transform barriers)
    {
        // Loop from the north end of the straight down to the skidpad.
        var path = new PathTracer(new Vector2(StraightHalfWidth, 770f), 90f);
        path.Straight(40f);
        int firstSweeper = path.Points.Count - 1;
        path.Arc(60f, 90f);                  // sweeping right
        int firstSweeperEnd = path.Points.Count - 1;
        path.Straight(40f);
        path.Arc(70f, -45f);                 // flowing S bends
        path.Arc(70f, 90f);
        path.Arc(70f, -45f);
        path.StraightTo(440f);
        path.Straight(150f);                 // slalom, z 440 to 290
        int hairpinA = path.Points.Count - 1;
        path.Arc(14f, -180f);
        int hairpinAEnd = path.Points.Count - 1;
        path.Straight(40f);
        int hairpinB = path.Points.Count - 1;
        path.Arc(14f, 180f);
        int hairpinBEnd = path.Points.Count - 1;
        path.StraightTo(210f);               // meets the skidpad's north edge

        var surface = new MeshBuilder();
        surface.Ribbon(path.Points, 0f, HandlingWidth, AsphaltY);
        surface.CreateRoad("HandlingAsphalt", track);

        var lines = new MeshBuilder();
        float edge = HandlingWidth * 0.5f - 0.3f;
        lines.Ribbon(path.Points, edge, LineWidth, PaintY);
        lines.Ribbon(path.Points, -edge, LineWidth, PaintY);
        lines.Create("HandlingMarkings", markings, paint);

        // Barriers on the outside of the tight or fast corners (positive offset = right of travel).
        float outer = HandlingWidth * 0.5f + 3f;
        Barrier("Barrier_Sweeper", barriers, Offset(path.Points, firstSweeper, firstSweeperEnd, -outer));
        Barrier("Barrier_HairpinSouth", barriers, Offset(path.Points, hairpinA, hairpinAEnd, outer));
        Barrier("Barrier_HairpinNorth", barriers, Offset(path.Points, hairpinB, hairpinBEnd, -outer));

        GameObject cone = ConePrefab();
        Transform slalom = Group("Slalom", track);
        for (int i = 0; i < 7; i++)
            PlaceCone(cone, slalom, new Vector3(110f, 0f, 420f - i * 18f));
    }

    static void BuildSuspension(Transform track, Transform markings)
    {
        const float testMin = -37f, testMax = -27f;   // bumps and ramp lane
        const float bypassMin = -70f, bypassMax = -60f;

        var surface = new MeshBuilder();
        surface.Rect(-75f, -StraightHalfWidth, 480f, 510f, AsphaltY);   // north apron
        surface.Rect(-75f, -StraightHalfWidth, 160f, 190f, AsphaltY);   // south apron
        surface.Rect(bypassMin, bypassMax, 190f, 480f, AsphaltY);
        surface.Rect(testMin, testMax, 190f, 270f, AsphaltY);
        surface.Rect(testMin, testMax, 360f, 480f, AsphaltY);           // ramp fills 270 to 360
        surface.CreateRoad("SuspensionAsphalt", track);

        var lines = new MeshBuilder();
        foreach (float x in new[] { bypassMin + 0.4f, bypassMax - 0.4f })
            LineAlongZ(lines, x, 190f, 480f);
        foreach (float x in new[] { testMin + 0.4f, testMax - 0.4f })
        {
            LineAlongZ(lines, x, 190f, 270f);
            LineAlongZ(lines, x, 360f, 480f);
        }
        lines.Create("SuspensionMarkings", markings, paint);

        // Five rounded bumps: 6 cm high, 1.2 m long, 10 m apart.
        for (int i = 0; i < 5; i++)
        {
            float start = 440f - i * 10f;
            var profile = new List<Vector2>();
            for (int s = 0; s <= 16; s++)
            {
                float t = s / 16f;
                profile.Add(new Vector2(start + t * 1.2f, 0.03f * (1f - Mathf.Cos(t * Mathf.PI * 2f))));
            }
            RaisedFeature($"Bump_{i + 1}", track, testMin, testMax, profile, yellow);
        }

        // Ramp up (30 m), 2 m plateau (30 m), ramp down (30 m). Eased ends, about 10% peak grade.
        var ramp = new List<Vector2>();
        for (int s = 0; s <= 90; s++)
        {
            float d = s;
            float up = Mathf.SmoothStep(0f, 2f, Mathf.Clamp01(d / 30f));
            float down = Mathf.SmoothStep(0f, 2f, Mathf.Clamp01((90f - d) / 30f));
            ramp.Add(new Vector2(270f + d, Mathf.Min(up, down)));
        }
        RaisedFeature("Ramp", track, testMin, testMax, ramp, asphalt);
    }

    /// <summary>Speed reference posts every 20 m on both sides of the straight, one combined mesh, no colliders.</summary>
    static void BuildRoadsidePosts(Transform parent)
    {
        var posts = new MeshBuilder();
        const float half = 0.06f, height = 1f, x = StraightHalfWidth + 1f;
        // Side roads leave the straight here (min z, max z per side).
        Vector2[] eastGaps = { new Vector2(128f, 142f), new Vector2(764f, 776f) };
        Vector2[] westGaps = { new Vector2(160f, 190f), new Vector2(480f, 510f) };

        for (int z = 0; z <= (int)StraightLength; z += 20)
            foreach (float side in new[] { -1f, 1f })
            {
                bool inGap = false;
                foreach (Vector2 gap in side > 0f ? eastGaps : westGaps)
                    inGap |= z >= gap.x && z <= gap.y;
                if (inGap) continue;

                float x0 = side * x - half, x1 = side * x + half, z0 = z - half, z1 = z + half;
                posts.Face(new Vector3(x0, 0f, z0), new Vector3(x0, height, z0), new Vector3(x1, height, z0), new Vector3(x1, 0f, z0), Vector3.back);
                posts.Face(new Vector3(x0, 0f, z1), new Vector3(x0, height, z1), new Vector3(x1, height, z1), new Vector3(x1, 0f, z1), Vector3.forward);
                posts.Face(new Vector3(x0, 0f, z0), new Vector3(x0, height, z0), new Vector3(x0, height, z1), new Vector3(x0, 0f, z1), Vector3.left);
                posts.Face(new Vector3(x1, 0f, z0), new Vector3(x1, height, z0), new Vector3(x1, height, z1), new Vector3(x1, 0f, z1), Vector3.right);
                posts.Quad(new Vector3(x0, height, z0), new Vector3(x0, height, z1), new Vector3(x1, height, z1), new Vector3(x1, height, z0));
            }
        posts.Create("RoadsidePosts", parent, white);
    }

    static void BuildEndBarriers(Transform parent)
    {
        Barrier("Barrier_StraightSouth", parent, Line(-14f, -46f, 14f, -46f));
        Barrier("Barrier_StraightNorth", parent, Line(-14f, StraightBarrierZ, 14f, StraightBarrierZ));
        Barrier("Barrier_SkidpadSouth", parent, Line(60f, 54f, 216f, 54f));
        Barrier("Barrier_SkidpadEast", parent, Line(216f, 54f, 216f, 210f));
    }

    static void BuildOverviewCamera(Transform parent)
    {
        var go = new GameObject("OverviewCamera", typeof(Camera));
        go.transform.SetParent(parent, false);

        // Looks west from high up so north runs left to right across the Game view.
        var focus = new Vector3(60f, 0f, 420f);
        Quaternion rotation = Quaternion.Euler(55f, -90f, 0f);
        go.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * 830f, rotation);

        var camera = go.GetComponent<Camera>();
        camera.fieldOfView = 40f;
        camera.nearClipPlane = 5f;
        camera.farClipPlane = 3000f;
        go.AddComponent<UniversalAdditionalCameraData>();
        camera.enabled = false;   // VehicleRigSetup adds the driving camera
    }

    static void BuildLighting(Transform parent)
    {
        var go = new GameObject("Sun", typeof(Light));
        go.transform.SetParent(parent, false);
        go.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        var sun = go.GetComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.95f, 0.86f);
        sun.intensity = 1.2f;
        sun.shadows = LightShadows.Soft;

        // Gradient ambient avoids needing a lighting bake.
        RenderSettings.sun = sun;
        RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.55f, 0.65f, 0.8f);
        RenderSettings.ambientEquatorColor = new Color(0.45f, 0.46f, 0.46f);
        RenderSettings.ambientGroundColor = new Color(0.22f, 0.2f, 0.17f);
    }

    // ---------------------------------------------------------------- features

    /// <summary>Extrudes a (z, height) profile across x, with side walls down to the ground.</summary>
    static void RaisedFeature(string name, Transform parent, float minX, float maxX,
        List<Vector2> profile, Material material)
    {
        var top = new MeshBuilder();
        var sides = new MeshBuilder();
        var collision = new MeshBuilder();
        for (int i = 0; i < profile.Count - 1; i++)
        {
            float z0 = profile[i].x, h0 = profile[i].y, z1 = profile[i + 1].x, h1 = profile[i + 1].y;
            top.Quad(new Vector3(minX, h0 + AsphaltY + 0.002f, z0), new Vector3(minX, h1 + AsphaltY + 0.002f, z1),
                     new Vector3(maxX, h1 + AsphaltY + 0.002f, z1), new Vector3(maxX, h0 + AsphaltY + 0.002f, z0));
            collision.Quad(new Vector3(minX, h0, z0), new Vector3(minX, h1, z1),
                           new Vector3(maxX, h1, z1), new Vector3(maxX, h0, z0));
            foreach (float x in new[] { minX, maxX })
            {
                Vector3 a = new Vector3(x, 0f, z0), b = new Vector3(x, h0 + AsphaltY, z0);
                Vector3 c = new Vector3(x, h1 + AsphaltY, z1), d = new Vector3(x, 0f, z1);
                Vector3 outward = x == minX ? Vector3.left : Vector3.right;
                sides.Face(a, b, c, d, outward);
                collision.Face(a, new Vector3(x, h0, z0), new Vector3(x, h1, z1), d, outward);
            }
        }

        GameObject go = top.Create(name, parent, material);
        go.AddComponent<MeshCollider>().sharedMesh = collision.ToMesh(name + "_Collision");
        sides.Create(name + "_Sides", go.transform, concrete);
    }

    /// <summary>Continuous red/white wall along a path, with one mesh collider so nothing snags.</summary>
    static void Barrier(string name, Transform parent, List<Vector2> path)
    {
        const float height = 0.7f, halfThickness = 0.2f, stripe = 2f;
        var redPart = new MeshBuilder();
        var whitePart = new MeshBuilder();
        var all = new MeshBuilder();
        float travelled = 0f;

        List<Vector2> points = Subdivide(path, stripe);
        for (int i = 0; i < points.Count - 1; i++)
        {
            Vector2 a = points[i], b = points[i + 1];
            Vector2 forward = (b - a).normalized;
            var side = new Vector2(forward.y, -forward.x) * halfThickness;
            MeshBuilder part = Mathf.FloorToInt((travelled + 0.01f) / stripe) % 2 == 0 ? redPart : whitePart;
            travelled += Vector2.Distance(a, b);

            foreach (MeshBuilder builder in new[] { part, all })
            {
                Vector3 r = new Vector3(side.x, 0f, side.y), up = Vector3.up * height;
                Vector3 p = V(a), q = V(b);
                builder.Face(p + r, p + r + up, q + r + up, q + r, r);
                builder.Face(p - r, p - r + up, q - r + up, q - r, -r);
                builder.Face(p - r + up, q - r + up, q + r + up, p + r + up, Vector3.up);
                if (i == 0) builder.Face(p - r, p - r + up, p + r + up, p + r, -V(forward));
                if (i == points.Count - 2) builder.Face(q - r, q - r + up, q + r + up, q + r, V(forward));
            }
        }

        Transform barrier = Group(name, parent);
        redPart.Create(name + "_Red", barrier, red);
        whitePart.Create(name + "_White", barrier, white);
        barrier.gameObject.AddComponent<MeshCollider>().sharedMesh = all.ToMesh(name + "_Collision");
    }

    static GameObject ConePrefab()
    {
        string prefabPath = PrefabDir + "/Cone.prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (existing != null) return existing;

        const int sides = 12;
        var builder = new MeshBuilder();
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides, b = (i + 1) * Mathf.PI * 2f / sides;
            var da = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var db = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b));
            Vector3 top = Vector3.up * 0.75f;
            builder.Face(da * 0.22f, da * 0.03f + top, db * 0.03f + top, db * 0.22f, da + db);
            builder.Face(top, top + da * 0.03f, top + db * 0.03f, top, Vector3.up);
        }
        Mesh mesh = builder.ToMesh("ConeMesh");
        AssetDatabase.CreateAsset(mesh, PrefabDir + "/ConeMesh.asset");

        var go = new GameObject("Cone", typeof(MeshFilter), typeof(MeshRenderer));
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = orange;
        var collider = go.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        collider.convex = true;
        var body = go.AddComponent<Rigidbody>();
        body.mass = 2f;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
        Object.DestroyImmediate(go);
        return prefab;
    }

    static void PlaceCone(GameObject prefab, Transform parent, Vector3 position)
    {
        var cone = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        cone.transform.position = position;
    }

    // ---------------------------------------------------------------- painting helpers

    static void LineAlongZ(MeshBuilder b, float x, float z0, float z1) =>
        b.Rect(x - LineWidth * 0.5f, x + LineWidth * 0.5f, z0, z1, PaintY);

    static void Ring(MeshBuilder b, Vector2 centre, float radius, float width)
    {
        var points = new List<Vector2>();
        int count = Mathf.CeilToInt(radius * Mathf.PI * 2f);
        for (int i = 0; i <= count; i++)
        {
            float a = i * Mathf.PI * 2f / count;
            points.Add(centre + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * radius);
        }
        b.Ribbon(points, 0f, width, PaintY);
    }

    /// <summary>Seven-segment digits painted flat, readable when driving north.</summary>
    static void Number(MeshBuilder b, int value, Vector2 centre, float height)
    {
        // Segment bits: top, upper right, lower right, bottom, lower left, upper left, middle.
        int[] digits = { 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F };
        string text = value.ToString();
        float w = height * 0.3f, t = height * 0.08f, gap = height * 0.15f, h = height * 0.5f;
        float x = centre.x - (text.Length * w + (text.Length - 1) * gap) * 0.5f;
        float z = centre.y - h;

        foreach (char c in text)
        {
            int mask = digits[c - '0'];
            void Seg(int bit, float x0, float x1, float z0, float z1)
            {
                if ((mask & (1 << bit)) != 0) b.Rect(x + x0, x + x1, z + z0, z + z1, PaintY);
            }
            // Vertical segments stop short of the horizontal ones to avoid coplanar overlap.
            Seg(0, 0f, w, 2f * h - t, 2f * h);
            Seg(1, w - t, w, h + t * 0.5f, 2f * h - t);
            Seg(2, w - t, w, t, h - t * 0.5f);
            Seg(3, 0f, w, 0f, t);
            Seg(4, 0f, t, t, h - t * 0.5f);
            Seg(5, 0f, t, h + t * 0.5f, 2f * h - t);
            Seg(6, 0f, w, h - t * 0.5f, h + t * 0.5f);
            x += w + gap;
        }
    }

    // ---------------------------------------------------------------- path helpers

    static Vector3 V(Vector2 p) => new Vector3(p.x, 0f, p.y);

    static List<Vector2> Line(float x0, float z0, float x1, float z1) =>
        new List<Vector2> { new Vector2(x0, z0), new Vector2(x1, z1) };

    static Vector2 RightOf(IList<Vector2> points, int i)
    {
        Vector2 forward = (points[Mathf.Min(i + 1, points.Count - 1)] - points[Mathf.Max(i - 1, 0)]).normalized;
        return new Vector2(forward.y, -forward.x);
    }

    static List<Vector2> Offset(List<Vector2> points, int from, int to, float offset)
    {
        var result = new List<Vector2>();
        for (int i = from; i <= to; i++) result.Add(points[i] + RightOf(points, i) * offset);
        return result;
    }

    static List<Vector2> Subdivide(List<Vector2> path, float maxLength)
    {
        var result = new List<Vector2> { path[0] };
        for (int i = 1; i < path.Count; i++)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(path[i - 1], path[i]) / maxLength - 0.01f));
            for (int s = 1; s <= steps; s++)
                result.Add(Vector2.Lerp(path[i - 1], path[i], s / (float)steps));
        }
        return result;
    }

    /// <summary>Turtle-style centre line. Heading is in degrees clockwise from north.</summary>
    class PathTracer
    {
        public readonly List<Vector2> Points = new List<Vector2>();
        Vector2 position;
        float heading;

        public PathTracer(Vector2 start, float startHeading)
        {
            position = start;
            heading = startHeading;
            Points.Add(start);
        }

        static Vector2 Direction(float degrees) =>
            new Vector2(Mathf.Sin(degrees * Mathf.Deg2Rad), Mathf.Cos(degrees * Mathf.Deg2Rad));

        public void Straight(float length)
        {
            position += Direction(heading) * length;
            Points.Add(position);
        }

        /// <summary>Drives on (heading south) until the given z.</summary>
        public void StraightTo(float z) => Straight(position.y - z);

        /// <summary>Positive degrees turns right.</summary>
        public void Arc(float radius, float degrees)
        {
            float sign = Mathf.Sign(degrees);
            Vector2 centre = position + Direction(heading + 90f * sign) * radius;
            int steps = Mathf.CeilToInt(Mathf.Abs(degrees) * Mathf.Deg2Rad * radius); // about 1 m
            float startAngle = heading - 90f * sign;
            for (int i = 1; i <= steps; i++)
                Points.Add(centre + Direction(startAngle + degrees * i / steps) * radius);
            position = Points[Points.Count - 1];
            heading += degrees;
        }
    }

    // ---------------------------------------------------------------- objects and assets

    class MeshBuilder
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<int> triangles = new List<int>();

        /// <summary>Adds a quad (corners in order), wound so it faces the given direction.</summary>
        public void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a) + Vector3.Cross(c - a, d - a);
            if (normal.sqrMagnitude < 1e-12f) return;
            if (Vector3.Dot(normal, facing) < 0f) (b, d) = (d, b);

            int i = vertices.Count;
            vertices.AddRange(new[] { a, b, c, d });
            triangles.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => Face(a, b, c, d, Vector3.up);

        public void Rect(float x0, float x1, float z0, float z1, float y) =>
            Quad(new Vector3(x0, y, z0), new Vector3(x0, y, z1), new Vector3(x1, y, z1), new Vector3(x1, y, z0));

        public void Ribbon(IList<Vector2> points, float offset, float width, float y)
        {
            Vector3 lift = Vector3.up * y;
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector2 r0 = RightOf(points, i), r1 = RightOf(points, i + 1);
                float left = offset - width * 0.5f, right = offset + width * 0.5f;
                Quad(V(points[i] + r0 * left) + lift, V(points[i + 1] + r1 * left) + lift,
                     V(points[i + 1] + r1 * right) + lift, V(points[i] + r0 * right) + lift);
            }
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            var uvs = new List<Vector2>(vertices.Count);
            foreach (Vector3 v in vertices) uvs.Add(new Vector2(v.x, v.z) / TextureMetres);   // planar
            mesh.SetUVs(0, uvs);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Flat asphalt: the renderer plus its own tyre collider tagged as asphalt.</summary>
        public void CreateRoad(string name, Transform parent)
        {
            GameObject go = Create(name, parent, asphalt);
            var collision = new MeshBuilder();
            foreach (Vector3 v in vertices) collision.vertices.Add(new Vector3(v.x, RoadColliderY, v.z));
            collision.triangles.AddRange(triangles);
            go.AddComponent<MeshCollider>().sharedMesh = collision.ToMesh(name + "_Collision");
            go.AddComponent<DrivingSurface>();
        }

        /// <summary>Creates a static, collider-free renderer for the collected geometry.</summary>
        public GameObject Create(string name, Transform parent, Material material)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = ToMesh(name);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (material == asphalt || material == paint) renderer.shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }
    }

    static Transform Group(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    static GameObject Box(string name, Transform parent, Vector3 position, Vector3 size, Material material, bool isStatic)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    static void CreateMaterials()
    {
        asphalt = LoadOrCreateMaterial("Asphalt", new Color(0.13f, 0.135f, 0.145f), 0.15f);
        grass = LoadOrCreateMaterial("Grass", new Color(0.27f, 0.37f, 0.17f), 0.02f);
        paint = LoadOrCreateMaterial("RoadPaintWhite", new Color(0.88f, 0.88f, 0.85f), 0.2f);
        red = LoadOrCreateMaterial("BarrierRed", new Color(0.72f, 0.06f, 0.05f), 0.3f);
        white = LoadOrCreateMaterial("BarrierWhite", new Color(0.9f, 0.9f, 0.9f), 0.3f);
        concrete = LoadOrCreateMaterial("Concrete", new Color(0.5f, 0.49f, 0.46f), 0.1f);
        yellow = LoadOrCreateMaterial("BumpYellow", new Color(0.85f, 0.62f, 0.05f), 0.2f);
        orange = LoadOrCreateMaterial("ConeOrange", new Color(1f, 0.36f, 0.02f), 0.35f);

        // Meshes carry metre-based UVs; the ground is a scaled cube, so it needs explicit tiling.
        ApplyNoiseTexture(asphalt, "AsphaltNoise", 0.55f, 64, Vector2.one);
        ApplyNoiseTexture(grass, "GrassNoise", 0.25f, 24, new Vector2(GroundWidth, GroundMaxZ - GroundMinZ) / TextureMetres);
    }

    static Material LoadOrCreateMaterial(string name, Color color, float smoothness)
    {
        string path = $"{MaterialDir}/{name}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material; // keep any manual tuning

        material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.enableInstancing = true;
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static void ApplyNoiseTexture(Material material, string name, float contrast, int cells, Vector2 tiling)
    {
        string path = $"{TextureDir}/{name}.asset";
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        const int size = 256;
        {
            bool isNew = texture == null;
            if (isNew) texture = new Texture2D(size, size, TextureFormat.RGB24, true) { name = name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            var random = new System.Random(name.Length);
            var coarse = new float[cells * cells];
            for (int i = 0; i < coarse.Length; i++) coarse[i] = (float)random.NextDouble();

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // Soft patches plus fine grain; both tile seamlessly. Centred below white so tint stays close.
                    float fx = x * cells / (float)size, fy = y * cells / (float)size;
                    int x0 = (int)fx, y0 = (int)fy, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
                    float patch = Mathf.Lerp(
                        Mathf.Lerp(coarse[y0 * cells + x0], coarse[y0 * cells + x1], fx - x0),
                        Mathf.Lerp(coarse[y1 * cells + x0], coarse[y1 * cells + x1], fx - x0), fy - y0);
                    float noise = 0.5f * patch + 0.5f * (float)random.NextDouble();
                    byte v = (byte)(255f * Mathf.Clamp01(1f - contrast * noise));
                    pixels[y * size + x] = new Color32(v, v, v, 255);
                }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            if (isNew)
            {
                EnsureFolder(TextureDir);
                AssetDatabase.CreateAsset(texture, path);
            }
            else EditorUtility.SetDirty(texture);
        }
        material.SetTexture("_BaseMap", texture);
        material.SetTextureScale("_BaseMap", tiling);
        EditorUtility.SetDirty(material);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
