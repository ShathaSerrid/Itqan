using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor-only, re-runnable generator for the ITQAN blood-pressure cuff visual.
/// Produces meshes, URP materials and a collider-free prefab under
/// Assets/ITQAN_Visuals. Real-world dimensions (metres):
///   adult cuff width 0.13, wrap inner radius 0.055 (upper arm ~30-34 cm circumference),
///   aneroid gauge 0.06 diameter, inflation bulb ~0.05 long.
/// Local frame: +Y along the arm, -Z toward the student, origin = arm centre.
/// </summary>
public static class ITQANInstrumentVisualBuilder
{
    private const string Root = "Assets/ITQAN_Visuals";
    public const string PrefabPath = Root + "/Prefabs/ITQAN_BP_Cuff_Visual.prefab";

    [MenuItem("ITQAN/Visuals/Build Blood Pressure Cuff Visual")]
    public static void BuildBloodPressureCuff()
    {
        EnsureFolder(Root, "Meshes");
        EnsureFolder(Root, "Materials");
        EnsureFolder(Root, "Prefabs");

        Material fabric = Mat("ITQAN_CuffFabric", Hex("#1F3A5F"), 0f, 0.18f);
        Material velcro = Mat("ITQAN_CuffVelcro", Hex("#2A4C77"), 0f, 0.08f);
        Material marker = Mat("ITQAN_CuffMarker", Hex("#F2F2EE"), 0f, 0.3f);
        Material rubber = Mat("ITQAN_RubberDark", Hex("#1B1C1E"), 0f, 0.45f);
        Material chrome = Mat("ITQAN_Chrome", Hex("#C9CDD2"), 1f, 0.85f);
        Material face = Mat("ITQAN_GaugeFace", Hex("#F6F5F0"), 0f, 0.55f);
        Material needle = Mat("ITQAN_GaugeNeedle", Hex("#C0392B"), 0f, 0.4f);

        // The 4K patient's upper arm + shirt sleeve is ~13-15 cm across at the cuff
        // site (muscular build), so this is a LARGE-ADULT cuff (clinically correct
        // for that arm size); a standard cuff disappears inside the sleeve.
        const float inner = 0.078f, outer = 0.087f, width = 0.15f;
        const float dz = -(outer - 0.071f); // hose/gauge layout was authored for outer = 0.071
        Mesh band = SaveMesh(ArcBand("ITQAN_CuffBand", inner, outer, width, 205f, 515f, 48));
        Mesh flap = SaveMesh(ArcBand("ITQAN_CuffFlap", outer, outer + 0.004f, width * 0.96f, 185f, 255f, 12));

        var hoseA = new[] { new Vector3(-0.012f, -0.035f, -0.072f + dz), new Vector3(-0.016f, -0.075f, -0.095f + dz),
                            new Vector3(-0.03f, -0.13f, -0.10f + dz), new Vector3(-0.045f, -0.175f, -0.092f + dz) };
        var hoseB = new[] { new Vector3(0.012f, -0.035f, -0.072f + dz), new Vector3(0.018f, -0.08f, -0.09f + dz),
                            new Vector3(0.035f, -0.15f, -0.088f + dz), new Vector3(0.045f, -0.19f, -0.08f + dz) };
        Mesh hoseMeshA = SaveMesh(Tube("ITQAN_CuffHoseA", hoseA, 0.0032f, 10, 24));
        Mesh hoseMeshB = SaveMesh(Tube("ITQAN_CuffHoseB", hoseB, 0.0032f, 10, 24));

        Mesh cylinder = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
        Mesh sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

        var root = new GameObject("ITQAN_BP_Cuff_Visual");
        Part(root, "Cuff Band", band, fabric, Vector3.zero, Vector3.zero, Vector3.one);
        Part(root, "Cuff Overlap Flap", flap, velcro, Vector3.zero, Vector3.zero, Vector3.one);
        // Artery index marker printed on the cuff, facing the student.
        Part(root, "Artery Index Marker", cube, marker, new Vector3(0f, -0.035f, -(outer + 0.0006f)),
            Vector3.zero, new Vector3(0.006f, 0.04f, 0.0012f));
        Part(root, "Hose To Gauge", hoseMeshA, rubber, Vector3.zero, Vector3.zero, Vector3.one);
        Part(root, "Hose To Bulb", hoseMeshB, rubber, Vector3.zero, Vector3.zero, Vector3.one);

        // Aneroid gauge: dial faces the student (-Z).
        Vector3 gauge = hoseA[3] + new Vector3(0f, -0.03f, 0f);
        Part(root, "Gauge Bezel", cylinder, chrome, gauge, new Vector3(90f, 0f, 0f), new Vector3(0.062f, 0.009f, 0.062f));
        Part(root, "Gauge Face", cylinder, face, gauge + new Vector3(0f, 0f, -0.0095f), new Vector3(90f, 0f, 0f), new Vector3(0.054f, 0.0005f, 0.054f));
        Part(root, "Gauge Needle", cube, needle, gauge + new Vector3(0.006f, 0.008f, -0.0105f), new Vector3(0f, 0f, -35f), new Vector3(0.0018f, 0.022f, 0.0008f));
        Part(root, "Gauge Hose Fitting", cylinder, chrome, gauge + new Vector3(0f, 0.032f, 0f), Vector3.zero, new Vector3(0.008f, 0.006f, 0.008f));

        // Inflation bulb with chrome release valve.
        Vector3 bulb = hoseB[3] + new Vector3(0f, -0.035f, 0f);
        Part(root, "Inflation Bulb", sphere, rubber, bulb, Vector3.zero, new Vector3(0.032f, 0.05f, 0.032f));
        Part(root, "Release Valve", cylinder, chrome, bulb + new Vector3(0f, 0.031f, 0f), Vector3.zero, new Vector3(0.012f, 0.007f, 0.012f));

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log("ITQAN: built " + PrefabPath);
    }

    // ------------------------------------------------------------------ helpers

    private static void Part(GameObject parent, string name, Mesh mesh, Material mat,
        Vector3 pos, Vector3 euler, Vector3 scale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition = pos;
        go.transform.localEulerAngles = euler;
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; // Quest budget
    }

    private static Material Mat(string name, Color color, float metallic, float smoothness)
    {
        string path = Root + "/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Mesh SaveMesh(Mesh mesh)
    {
        string path = Root + "/Meshes/" + mesh.name + ".asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            return existing;
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    /// <summary>Thick open cylinder segment around +Y between two angles (degrees, 0 = +X, CCW from above).</summary>
    private static Mesh ArcBand(string name, float rIn, float rOut, float height, float a0, float a1, int seg)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        float h = height * 0.5f;
        // Outer, inner, top, bottom surfaces.
        for (int pass = 0; pass < 4; pass++)
        {
            int start = v.Count;
            for (int i = 0; i <= seg; i++)
            {
                float f = (float)i / seg;
                float a = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, f);
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                // Soft rounding of the top/bottom edges reads as padded fabric.
                if (pass == 0) { Add(v, n, uv, dir * rOut + Vector3.up * h, dir, f, 1); Add(v, n, uv, dir * rOut - Vector3.up * h, dir, f, 0); }
                if (pass == 1) { Add(v, n, uv, dir * rIn + Vector3.up * h, -dir, f, 1); Add(v, n, uv, dir * rIn - Vector3.up * h, -dir, f, 0); }
                if (pass == 2) { Add(v, n, uv, dir * rOut + Vector3.up * h, Vector3.up, f, 1); Add(v, n, uv, dir * rIn + Vector3.up * h, Vector3.up, f, 0); }
                if (pass == 3) { Add(v, n, uv, dir * rIn - Vector3.up * h, Vector3.down, f, 1); Add(v, n, uv, dir * rOut - Vector3.up * h, Vector3.down, f, 0); }
            }
            // Both windings: on a thin closed band the copy facing away from the
            // viewer is always behind the visible surface, so it is never seen,
            // and each surface keeps its own correct normal.
            for (int i = 0; i < seg; i++)
            {
                int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(d);
                t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(d); t.Add(c);
            }
        }
        // End caps.
        foreach (float ang in new[] { a0, a1 })
        {
            float a = Mathf.Deg2Rad * ang;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var tangent = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)) * (ang == a0 ? -1f : 1f);
            int s = v.Count;
            Add(v, n, uv, dir * rIn + Vector3.up * h, tangent, 0, 1);
            Add(v, n, uv, dir * rOut + Vector3.up * h, tangent, 1, 1);
            Add(v, n, uv, dir * rIn - Vector3.up * h, tangent, 0, 0);
            Add(v, n, uv, dir * rOut - Vector3.up * h, tangent, 1, 0);
            // Both windings: the hidden one is always back-face culled, so caps
            // are visible from either side without a double-sided shader.
            t.Add(s); t.Add(s + 1); t.Add(s + 2); t.Add(s + 1); t.Add(s + 3); t.Add(s + 2);
            t.Add(s); t.Add(s + 2); t.Add(s + 1); t.Add(s + 1); t.Add(s + 2); t.Add(s + 3);
        }
        var mesh = new Mesh { name = name };
        mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0);
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        return mesh;
    }

    /// <summary>Smooth tube along a Catmull-Rom curve through the given points.</summary>
    private static Mesh Tube(string name, Vector3[] pts, float radius, int sides, int samples)
    {
        var path = new List<Vector3>();
        for (int i = 0; i <= samples; i++)
        {
            float f = (float)i / samples * (pts.Length - 1);
            int k = Mathf.Min(Mathf.FloorToInt(f), pts.Length - 2);
            float u = f - k;
            Vector3 p0 = pts[Mathf.Max(k - 1, 0)], p1 = pts[k], p2 = pts[k + 1], p3 = pts[Mathf.Min(k + 2, pts.Length - 1)];
            path.Add(0.5f * (2f * p1 + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u * u + (-p0 + 3f * p1 - 3f * p2 + p3) * u * u * u));
        }
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        Vector3 normal = Vector3.forward;
        for (int i = 0; i < path.Count; i++)
        {
            Vector3 tan = (path[Mathf.Min(i + 1, path.Count - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
            normal = Vector3.ProjectOnPlane(normal, tan).normalized;
            if (normal.sqrMagnitude < 0.01f) normal = Vector3.ProjectOnPlane(Vector3.right, tan).normalized;
            Vector3 bin = Vector3.Cross(tan, normal);
            for (int s = 0; s <= sides; s++)
            {
                float a = s * Mathf.PI * 2f / sides;
                Vector3 d = normal * Mathf.Cos(a) + bin * Mathf.Sin(a);
                Add(v, n, uv, path[i] + d * radius, d, (float)s / sides, (float)i / samples);
            }
        }
        int ring = sides + 1;
        for (int i = 0; i < path.Count - 1; i++)
            for (int s = 0; s < sides; s++)
            {
                int a = i * ring + s, b = a + 1, c = a + ring, d = c + 1;
                // Both windings (closed thin tube: the inward copy is never seen).
                t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(d);
                t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(d); t.Add(c);
            }
        var mesh = new Mesh { name = name };
        mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void Add(List<Vector3> v, List<Vector3> n, List<Vector2> uv, Vector3 p, Vector3 normal, float x, float y)
    {
        v.Add(p); n.Add(normal); uv.Add(new Vector2(x, y));
    }

    private static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out Color c) ? c : Color.magenta;

    private static void EnsureFolder(string parent, string child)
    {
        if (!AssetDatabase.IsValidFolder(parent))
            AssetDatabase.CreateFolder("Assets", parent.Substring("Assets/".Length));
        if (!AssetDatabase.IsValidFolder(parent + "/" + child))
            AssetDatabase.CreateFolder(parent, child);
    }
}
