using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drops the skin of the arms and sides that the shirt always covers, so it cannot poke through
/// the sleeve when the patient lifts or bends an arm. Hands, wrists, neck and chest stay.
/// </summary>
public static class PatientHiddenSkin
{
    private const string BodyMesh = "PatientBody_Socks";

    public static void Apply(Animator rig)
    {
        if (!rig) return;
        foreach (SkinnedMeshRenderer skin in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Mesh mesh = skin.sharedMesh;
            if (!mesh || mesh.name != BodyMesh || !mesh.isReadable) continue;
            if (Application.isEditor)
            {
                // Never touch the project's own asset.
                var weights = new float[mesh.blendShapeCount];
                for (int i = 0; i < weights.Length; i++) weights[i] = skin.GetBlendShapeWeight(i);
                mesh = Object.Instantiate(mesh);
                skin.sharedMesh = mesh;
                for (int i = 0; i < weights.Length; i++) skin.SetBlendShapeWeight(i, weights[i]);
            }

            // Bind pose, metres, z up: arms are held out to the sides.
            var vertices = new List<Vector3>(mesh.vertexCount);
            mesh.GetVertices(vertices);
            var hidden = new bool[vertices.Count];
            for (int i = 0; i < hidden.Length; i++)
            {
                float side = Mathf.Abs(vertices[i].x);
                hidden[i] = side > 0.12f && side < 0.56f && vertices[i].z > 1.03f;
            }
            var triangles = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                mesh.GetTriangles(triangles, s);
                int kept = 0;
                for (int t = 0; t + 2 < triangles.Count; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    if (hidden[a] && hidden[b] && hidden[c]) continue;
                    triangles[kept++] = a;
                    triangles[kept++] = b;
                    triangles[kept++] = c;
                }
                if (kept == triangles.Count) continue;
                triangles.RemoveRange(kept, triangles.Count - kept);
                mesh.SetTriangles(triangles, s, false);
            }
            mesh.name = BodyMesh + " (covered skin removed)"; // once is enough
        }
    }
}
