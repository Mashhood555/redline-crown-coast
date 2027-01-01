using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Redline.EditorTools
{
    /// <summary>
    /// The car model gives its rear LED strip the front headlamp material, so it shone white and sparkled
    /// at the back of the car. On import, rear triangles of the front lamps move to the red rear lamps.
    /// </summary>
    public class CarLightImport : AssetPostprocessor
    {
        const float RearOfCar = -1.5f;   // metres along the model's forward axis

        public override uint GetVersion() => 1;

        void OnPostprocessModel(GameObject root)
        {
            if (!assetPath.StartsWith("Assets/Models/Vehicles/")) return;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Material[] materials = renderer.sharedMaterials;
                int front = System.Array.FindIndex(materials, m => m != null && m.name == "RL_Light_Front");
                int rear = System.Array.FindIndex(materials, m => m != null && m.name == "RL_Light_Rear");
                if (front < 0 || rear < 0) continue;

                Mesh mesh = filter.sharedMesh;
                Vector3[] vertices = mesh.vertices;
                Matrix4x4 toRoot = root.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                int[] source = mesh.GetTriangles(front);
                var kept = new List<int>(source.Length);
                var moved = new List<int>(mesh.GetTriangles(rear));
                for (int i = 0; i < source.Length; i += 3)
                {
                    bool behind = toRoot.MultiplyPoint3x4(vertices[source[i]]).z < RearOfCar;
                    List<int> to = behind ? moved : kept;
                    to.Add(source[i]);
                    to.Add(source[i + 1]);
                    to.Add(source[i + 2]);
                }
                mesh.SetTriangles(kept, front);
                mesh.SetTriangles(moved, rear);
            }
        }
    }
}
