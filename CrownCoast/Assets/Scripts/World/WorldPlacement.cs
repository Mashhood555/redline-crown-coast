using System;

namespace Redline.World
{
    /// <summary>
    /// crown_coast_placement.json: where every kit model and paving slab stands. Used by the editor dressing step
    /// and the editor tests; not needed by a build.
    /// </summary>
    [Serializable]
    public class WorldPlacement
    {
        public const string JsonPath = "Assets/World/Data/crown_coast_placement.json";
        public const int Fields = 6;   // model, x, y, z, yaw, scale

        [Serializable] public class Slab { public float x, z, width, depth, top, height; public string material; }

        public string[] models;
        public Slab[] slabs;
        public float[] items;

        public int Count => items.Length / Fields;

        public static WorldPlacement Parse(string json) => UnityEngine.JsonUtility.FromJson<WorldPlacement>(json);
    }
}
