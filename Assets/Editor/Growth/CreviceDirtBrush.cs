using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Conflictuss.EditorTools
{
    public sealed class CreviceDirtBrush
    {
        public const int MaxVertices = 4095;
        private MeshFilter _output;
        private readonly List<Vector3> _centres = new List<Vector3>();

        public void EndStroke() { _output = null; _centres.Clear(); }

        public string Paint(RaycastHit hit, int seed, float radius, float scale, float density,
                            float flatAmount, float sensitivity, Transform parent)
        {
            if (!(hit.collider is MeshCollider)) return "Dirt needs the stone floor's MeshCollider, not the underlying Ground box.";
            if (_output != null && _output.sharedMesh.vertexCount >= MaxVertices - 7) return "Stroke mesh budget reached. Release the mouse to start another stroke.";
            int budget = _output == null ? MaxVertices : MaxVertices - _output.sharedMesh.vertexCount;
            Mesh stamp = BuildStamp(hit, seed, radius, scale, density, flatAmount, sensitivity, _centres, budget);
            if (stamp == null) return "No exposed crevices in this dab. Broad tile faces deliberately receive very little dirt.";
            if (_output == null)
            {
                GrowthBrushWindow.EnsureFolders();
                Mesh mesh = new Mesh { name = "Crevice Dirt Stroke", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
                AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath("Assets/GrowthBrushes/Meshes/CreviceDirtStroke.asset"));
                var go = new GameObject("Crevice Dirt Stroke");
                go.transform.position = hit.point;
                _output = go.AddComponent<MeshFilter>(); _output.sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = GetMaterial();
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Undo.RegisterCreatedObjectUndo(go, "Paint Crevice Dirt");
                if (parent != null) Undo.SetTransformParent(go.transform, parent, "Parent Crevice Dirt");
            }
            Mesh destination = _output.sharedMesh;
            Undo.RecordObject(destination, "Paint Crevice Dirt");
            var vertices = new List<Vector3>(destination.vertices);
            var normals = new List<Vector3>(destination.normals);
            var colors = new List<Color>(destination.colors);
            var triangles = new List<int>(destination.triangles);
            int start = vertices.Count;
            foreach (Vector3 p in stamp.vertices) vertices.Add(_output.transform.InverseTransformPoint(p + hit.point));
            foreach (Vector3 n in stamp.normals) normals.Add(_output.transform.InverseTransformDirection(n));
            colors.AddRange(stamp.colors);
            foreach (int index in stamp.triangles) triangles.Add(start + index);
            destination.SetVertices(vertices); destination.SetNormals(normals); destination.SetColors(colors); destination.SetTriangles(triangles, 0);
            destination.RecalculateBounds();
            UnityEngine.Object.DestroyImmediate(stamp);
            EditorUtility.SetDirty(destination);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(_output.gameObject.scene);
            return "Crevice dirt: " + vertices.Count / 7 + " marks, " + triangles.Count / 3 + " triangles; one shared material, one mesh for this stroke.";
        }

        public static Material GetMaterial()
        {
            const string path = "Assets/GrowthBrushes/Materials/CreviceDirt.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            GrowthBrushWindow.EnsureFolders();
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/CreviceDirt.shader");
            if (shader == null) return null;
            material = new Material(shader) { name = "Crevice Dirt", enableInstancing = true };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        public static Mesh BuildStamp(RaycastHit hit, int seed, float radius, float scale, float density,
                                      float flatAmount, float sensitivity, List<Vector3> existingCentres, int vertexBudget)
        {
            var collider = hit.collider as MeshCollider;
            if (collider == null || collider.sharedMesh == null) return null;
            // Editor-only access: imported meshes need not be marked Read/Write for player builds.
            // Temporary source arrays are discarded after each dab; no texture or mesh caches persist.
            Vector3[] source = collider.sharedMesh.vertices;
            int[] sourceTriangles = collider.sharedMesh.triangles;
            var random = new System.Random(seed);
            var vertices = new List<Vector3>(); var normals = new List<Vector3>();
            var colors = new List<Color>(); var triangles = new List<int>();
            Vector3 normal = hit.normal;
            Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
            Vector3 bitangent = Vector3.Cross(normal, tangent);
            float lift = 0.0015f;
            int maxMarks = Mathf.Min(Mathf.Clamp(Mathf.RoundToInt(24 * density), 6, 48), vertexBudget / 7);
            var candidates = new List<Candidate>();
            Matrix4x4 matrix = collider.transform.localToWorldMatrix;
            float orientation = matrix.determinant < 0 ? -1f : 1f;
            for (int t = 0; t < sourceTriangles.Length; t += 3)
            {
                Vector3 a = matrix.MultiplyPoint3x4(source[sourceTriangles[t]]);
                Vector3 b = matrix.MultiplyPoint3x4(source[sourceTriangles[t + 1]]);
                Vector3 c = matrix.MultiplyPoint3x4(source[sourceTriangles[t + 2]]);
                Vector3 faceNormal = Vector3.Cross(b - a, c - a).normalized * orientation;
                if (Vector3.Dot(faceNormal, normal) < 0.25f) continue;
                Vector3 centre = (a + b + c) / 3f;
                if ((centre - hit.point).sqrMagnitude > (radius + Mathf.Max((a-centre).magnitude, Mathf.Max((b-centre).magnitude, (c-centre).magnitude))) * (radius + Mathf.Max((a-centre).magnitude, Mathf.Max((b-centre).magnitude, (c-centre).magnitude)))) continue;
                Vector3 direction = b - a;
                if ((c-b).sqrMagnitude > direction.sqrMagnitude) direction = c-b;
                if ((a-c).sqrMagnitude > direction.sqrMagnitude) direction = a-c;
                direction = Vector3.ProjectOnPlane(direction, normal).normalized;
                for (int s = 0; s < 4; s++)
                {
                    Vector3 p = s == 0 ? centre : s == 1 ? (a+b)*0.5f : s == 2 ? (b+c)*0.5f : (c+a)*0.5f;
                    if (Vector3.ProjectOnPlane(p-hit.point,normal).sqrMagnitude > radius*radius) continue;
                    RaycastHit sample;
                    if (!Project(collider, p, normal, radius, out sample)) continue;
                    float weight = CreviceWeight(collider, sample, normal, tangent, bitangent, radius, scale, sensitivity);
                    if (weight < 0.1f) continue;
                    candidates.Add(new Candidate { point = sample.point, direction = direction, weight = weight + (float)random.NextDouble() * 0.15f });
                }
            }
            // Favor real depressions instead of triangle density, then distribute sparse marks along them.
            candidates.Sort((a,b) => b.weight.CompareTo(a.weight));
            foreach (Candidate candidate in candidates)
            {
                if (vertices.Count / 7 >= maxMarks) break;
                AddMark(collider, candidate.point, candidate.direction, true, candidate.weight, normal, tangent,
                        radius, scale, lift, random, hit.point, existingCentres, vertices, normals, colors, triangles);
            }
            int flatAttempts = Mathf.RoundToInt(24 * density * Mathf.Clamp01(flatAmount));
            for (int attempt = 0; attempt < flatAttempts && vertices.Count / 7 < maxMarks; attempt++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float distance = Mathf.Sqrt((float)random.NextDouble()) * radius;
                Vector3 p = hit.point + (tangent*Mathf.Cos(angle) + bitangent*Mathf.Sin(angle)) * distance;
                RaycastHit sample;
                if (!Project(collider, p, normal, radius, out sample)) continue;
                AddMark(collider, sample.point, tangent, false, 0.12f, normal, tangent,
                        radius, scale, lift, random, hit.point, existingCentres, vertices, normals, colors, triangles);
            }
            if (vertices.Count == 0) return null;
            var mesh = new Mesh { name = "Crevice Dirt Dab", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetColors(colors); mesh.SetTriangles(triangles,0); mesh.RecalculateBounds();
            return mesh;
        }

        private struct Candidate { public Vector3 point; public Vector3 direction; public float weight; }

        private static bool Project(MeshCollider collider, Vector3 p, Vector3 normal, float radius, out RaycastHit sample)
        {
            float reach = radius + 1f;
            if (!collider.Raycast(new Ray(p + normal * reach, -normal), out sample, reach * 2f)) return false;
            return Vector3.Dot(sample.normal, normal) > 0.25f;
        }

        public static float CreviceWeight(MeshCollider collider, RaycastHit centre, Vector3 normal, Vector3 tangent,
                                          Vector3 bitangent, float radius, float scale, float sensitivity)
        {
            float rise = 0;
            for (int ring = 0; ring < 3; ring++)
            {
                float distance = scale * (ring == 0 ? 0.08f : ring == 1 ? 0.22f : 0.55f);
                for (int direction = 0; direction < 4; direction++)
                {
                    Vector3 axis = direction < 2 ? tangent : bitangent;
                    if ((direction & 1) != 0) axis = -axis;
                    RaycastHit adjacent;
                    if (Project(collider, centre.point + axis * distance, normal, radius, out adjacent))
                        rise = Mathf.Max(rise, Vector3.Dot(adjacent.point - centre.point, normal));
                }
            }
            return Mathf.Clamp01((rise - sensitivity * 0.15f) / Mathf.Max(sensitivity, 0.0001f));
        }

        private static void AddMark(MeshCollider collider, Vector3 centre, Vector3 direction, bool crevice, float strength,
                                    Vector3 normal, Vector3 fallbackTangent, float radius, float scale, float lift,
                                    System.Random random, Vector3 origin, List<Vector3> existingCentres,
                                    List<Vector3> vertices, List<Vector3> normals, List<Color> colors, List<int> triangles)
        {
            float separation = scale * (crevice ? 0.16f : 0.4f);
            if (existingCentres != null) foreach (Vector3 previous in existingCentres)
                if ((previous-centre).sqrMagnitude < separation*separation) return;
            if (direction.sqrMagnitude < 0.1f) direction = fallbackTangent;
            Vector3 side = Vector3.Cross(normal,direction).normalized;
            float length = scale * (crevice ? 0.18f + (float)random.NextDouble()*0.22f : 0.3f + (float)random.NextDouble()*0.25f);
            float width = scale * (crevice ? 0.035f + (float)random.NextDouble()*0.055f : 0.16f);
            var points = new Vector3[7]; var pointNormals = new Vector3[7];
            RaycastHit sample;
            if (!Project(collider,centre,normal,radius,out sample)) return;
            points[0] = sample.point + sample.normal*lift - origin; pointNormals[0] = sample.normal;
            for (int i = 0; i < 6; i++)
            {
                float angle = i*Mathf.PI/3f;
                // Cross(direction, side) points outward, so these fans are front-facing.
                Vector3 p = centre + direction*Mathf.Cos(angle)*length + side*Mathf.Sin(angle)*width;
                if (Vector3.ProjectOnPlane(p-origin,normal).sqrMagnitude > radius*radius) return;
                if (!Project(collider,p,normal,radius,out sample)) return;
                points[i+1] = sample.point + sample.normal*lift - origin; pointNormals[i+1] = sample.normal;
            }
            int start = vertices.Count;
            float shade = 0.75f + (float)random.NextDouble()*0.4f;
            for (int i = 0; i < 7; i++)
            {
                vertices.Add(points[i]); normals.Add(pointNormals[i]);
                colors.Add(new Color(shade,shade,shade,i == 0 ? Mathf.Clamp01(strength) * (crevice ? 0.85f : 0.5f) : 0));
            }
            for (int i = 0; i < 6; i++) { triangles.Add(start); triangles.Add(start+i+1); triangles.Add(start+(i+1)%6+1); }
            existingCentres?.Add(centre);
        }
    }
}
