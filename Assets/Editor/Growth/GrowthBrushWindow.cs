using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Conflictuss.EditorTools
{
    public sealed class GrowthBrushWindow : EditorWindow
    {
        private const string Folder = "Assets/GrowthBrushes";
        private static readonly string[] Names = { "Capillary Hex Roots", "Branch Roots and Nodes", "Crystal Growth", "Crevice Dirt / Weathering" };
        [SerializeField] private float _flatDirt = 0.04f;
        [SerializeField] private float _creviceSensitivity = 0.01f;
        private readonly CreviceDirtBrush _dirtBrush = new CreviceDirtBrush();
        [SerializeField] private int _brush;
[SerializeField] private float _radius = 2f;
        [SerializeField] private float _scale = 1f;
        [SerializeField] private float _density = 1f;
        [SerializeField] private float _spacing = 0.75f;
        [SerializeField] private float _offset = 0.015f;
        [SerializeField] private Collider _surface;
        [SerializeField] private Transform _parent;
        [SerializeField] private bool _painting;
        private Vector3 _lastPoint;
        private bool _stroke;
        private int _undoGroup;
        private int _sequence;
        private Label _status;

        [MenuItem("Tools/CONFLiCTUSS/Growth Brushes")]
        public static void Open() { GetWindow<GrowthBrushWindow>("Growth Brushes"); }

        private void OnEnable() { SceneView.duringSceneGui += DuringSceneGUI; }
        private void OnDisable() { EndStroke(); SceneView.duringSceneGui -= DuringSceneGUI; }

        public void CreateGUI()
        {
            var scroll = new ScrollView();
            rootVisualElement.Add(scroll);
            scroll.Add(new Label("GROWTH & WEATHERING BRUSHES"));
            scroll.Add(new HelpBox("Paint on collider-backed surfaces. Select a brush, enable painting, then left-drag in Scene View. Alt navigates; Escape stops painting. Ctrl+Z undoes a whole stroke. No gameplay colliders are added.", HelpBoxMessageType.Info));
            var choice = new DropdownField("Brush", new List<string>(Names), _brush);
            scroll.Add(choice);
            AddSlider(scroll, "Footprint radius (metres)", _radius, 0.25f, 12f, v => _radius = v);
            Slider radiusField = scroll.contentContainer.Q<Slider>();
            var dirtSettings = new Foldout { text = "Crevice dirt settings", value = true };
            AddSlider(dirtSettings, "Flat-face dirt (relative amount)", _flatDirt, 0f, 0.25f, v => _flatDirt = v);
            AddSlider(dirtSettings, "Indent sensitivity (metres)", _creviceSensitivity, 0.001f, 0.08f, v => _creviceSensitivity = v);
            dirtSettings.Add(new HelpBox("Dirt gathers in geometric depressions. Flat faces receive roughly one faint mark per dab at defaults. Single-sided, 6 triangles per mark; one 16-bit mesh per stroke capped at 4095 vertices. No textures, colliders or runtime scripts.", HelpBoxMessageType.Info));
            dirtSettings.value = _brush == 3;
            dirtSettings.SetEnabled(_brush == 3);
            choice.RegisterValueChangedCallback(e =>
{
                EndStroke();
                _brush = Array.IndexOf(Names, e.newValue);
                _radius = _brush == 0 ? 2f : _brush == 1 ? 4f : _brush == 2 ? 2.5f : 3f;
                radiusField.SetValueWithoutNotify(_radius);
                dirtSettings.value = _brush == 3;
                dirtSettings.SetEnabled(_brush == 3);
                if (_brush == 3 && !(_surface is MeshCollider))
{
                    _surface = null;
                    rootVisualElement.Query<UnityEditor.UIElements.ObjectField>().ForEach(field =>
                    {
                        if (field.label == "Paint surface (recommended)") field.SetValueWithoutNotify(null);
                    });
                }
                SceneView.RepaintAll();
            });
            AddSlider(scroll, "Detail scale (roots / crystals / dirt)", _scale, 0.2f, 4f, v => _scale = v);
AddSlider(scroll, "Density", _density, 0.25f, 2f, v => _density = v);
            AddSlider(scroll, "Stroke spacing (radius fraction)", _spacing, 0.25f, 2f, v => _spacing = v);
            AddSlider(scroll, "Surface lift (metres)", _offset, 0.005f, 0.1f, v => _offset = v);
            scroll.Add(dirtSettings);
            var surface = new UnityEditor.UIElements.ObjectField("Paint surface (recommended)") { objectType = typeof(Collider), allowSceneObjects = true, value = _surface };
surface.RegisterValueChangedCallback(e => _surface = (Collider)e.newValue);
            scroll.Add(surface);
            scroll.Add(new Button(() =>
            {
                EndStroke();
                if (Selection.activeGameObject == null) return;
                _surface = Selection.activeGameObject.GetComponent<Collider>();
                surface.SetValueWithoutNotify(_surface);
            }) { text = "Use Selected Object as Paint Surface" });
            scroll.Add(new HelpBox("For dirt, select the stone floor and use its MeshCollider—not the Ground box. Unassigned: paints the exposed collider under the cursor. Original floor geometry and materials are never changed.", HelpBoxMessageType.Info));
            var parent = new UnityEditor.UIElements.ObjectField("Output parent (optional)") { objectType = typeof(Transform), allowSceneObjects = true, value = _parent };
parent.RegisterValueChangedCallback(e => _parent = (Transform)e.newValue);
            scroll.Add(parent);
            var enabled = new Toggle("Enable Scene View painting") { value = _painting };
            enabled.RegisterValueChangedCallback(e => { _painting = e.newValue; EndStroke(); SceneView.RepaintAll(); });
            scroll.Add(enabled);
            scroll.Add(new Button(() => { _painting = false; enabled.SetValueWithoutNotify(false); EndStroke(); SceneView.RepaintAll(); }) { text = "Stop Painting" });
            _status = new Label("Original IridescentCrystal is preserved. Painted meshes are saved in Assets/GrowthBrushes/Meshes.");
            scroll.Add(_status);
        }

        private static void AddSlider(VisualElement root, string label, float value, float min, float max, Action<float> setter)
        {
            var field = new Slider(label, min, max) { value = value, showInputField = true };
            field.RegisterValueChangedCallback(e => setter(Mathf.Clamp(e.newValue, min, max)));
            root.Add(field);
        }

        private void DuringSceneGUI(SceneView view)
        {
            if (!_painting || EditorApplication.isPlayingOrWillChangePlaymode) { EndStroke(); return; }
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                _painting = false; EndStroke(); CreateGUIAfterClear(); e.Use(); return;
            }
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if (e.type == EventType.MouseUp && e.button == 0) { EndStroke(); e.Use(); return; }
            if (e.alt) { EndStroke(); return; }
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            RaycastHit hit;
            bool found = _surface != null ? _surface.Raycast(ray, out hit, 10000f) : Physics.Raycast(ray, out hit, 10000f, ~0, QueryTriggerInteraction.Ignore);
            if (!found) return;
            if (_brush == 3)
            {
                if (Vector3.Dot(hit.normal, -ray.direction) <= 0f) return;
            }
            else if (Vector3.Dot(hit.normal, Vector3.up) < 0.45f) return;
            Handles.color = _brush == 3 ? new Color(0.65f, 0.4f, 0.2f) : _brush == 0 ? new Color(0.8f, 0.65f, 1f) : _brush == 1 ? new Color(1f, 0.55f, 0.25f) : new Color(0.35f, 0.85f, 1f);
            Handles.DrawWireDisc(hit.point + hit.normal * (_brush == 3 ? 0.0015f : _offset), hit.normal, _radius);
if (e.type == EventType.MouseMove) view.Repaint();
            if (e.button != 0 || (e.type != EventType.MouseDown && e.type != EventType.MouseDrag)) return;
            if (!_stroke)
            {
                Undo.IncrementCurrentGroup(); _undoGroup = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Paint " + Names[_brush]);
                _stroke = true; _lastPoint = hit.point;
                Paint(hit); e.Use();
            }
            else
            {
                if (Vector3.Distance(_lastPoint, hit.point) >= _radius * _spacing) { Paint(hit); _lastPoint = hit.point; }
                e.Use();
            }
        }

        private void CreateGUIAfterClear() { rootVisualElement.Clear(); CreateGUI(); }
        private void EndStroke()
        {
            _dirtBrush.EndStroke();
            if (!_stroke) return;
            _stroke = false;
            Undo.CollapseUndoOperations(_undoGroup);
            AssetDatabase.SaveAssets();
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(scene.path)) EditorSceneManager.SaveScene(scene);
        }

        public void Paint(RaycastHit hit)
        {
            if (_brush == 3)
            {
                _status.text = _dirtBrush.Paint(hit, Environment.TickCount ^ ++_sequence, _radius, _scale, _density,
                                              _flatDirt, _creviceSensitivity, _parent);
                return;
            }
            Material material = GetMaterial(_brush);
if (material == null) { _status.text = "Missing IridescentCrystal material — no stamp created."; return; }
            Mesh mesh = BuildMesh(_brush, Environment.TickCount ^ ++_sequence, _radius, _scale, _density);
            Vector3 origin = hit.point + hit.normal * _offset;
            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, hit.normal);
            Vector3[] vertices = mesh.vertices;
            var projected = new Dictionary<Vector2, float>();
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector2 key = new Vector2(vertices[i].x, vertices[i].z);
                float y;
                if (!projected.TryGetValue(key, out y))
                {
                    Vector3 basePoint = origin + rotation * new Vector3(key.x, 0, key.y);
                    Ray down = new Ray(basePoint + Vector3.up * (_radius + 5f), Vector3.down);
                    RaycastHit surfaceHit;
                    if (!hit.collider.Raycast(down, out surfaceHit, (_radius + 5f) * 2f))
                    { DestroyImmediate(mesh); _status.text = "Stamp skipped: footprint crosses the edge of this floor. Reduce the radius."; return; }
                    y = (Quaternion.Inverse(rotation) * (surfaceHit.point + hit.normal * _offset - origin)).y;
                    projected.Add(key, y);
                }
                vertices[i].y += y;
            }
            mesh.vertices = vertices; mesh.RecalculateNormals(); mesh.RecalculateBounds();
            EnsureFolders();
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(Folder + "/Meshes/" + Names[_brush].Replace(" ", "") + ".asset"));
            var go = new GameObject(Names[_brush]);
            go.transform.SetPositionAndRotation(origin, rotation);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            Undo.RegisterCreatedObjectUndo(go, "Paint Growth");
            if (_parent != null) Undo.SetTransformParent(go.transform, _parent, "Parent Growth");
            EditorSceneManager.MarkSceneDirty(go.scene);
_status.text = "Painted " + Names[_brush] + " — " + (mesh.vertexCount / 3) + " triangles. Ctrl+Z undoes the stroke.";
        }

        public static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "GrowthBrushes");
            if (!AssetDatabase.IsValidFolder(Folder + "/Meshes")) AssetDatabase.CreateFolder(Folder, "Meshes");
            if (!AssetDatabase.IsValidFolder(Folder + "/Materials")) AssetDatabase.CreateFolder(Folder, "Materials");
        }

        public static Material GetMaterial(int brush)
        {
            string path = Folder + "/Materials/" + Names[brush].Replace(" ", "") + ".mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var source = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/IridescentCrystal.mat");
            if (source == null) return null;
            EnsureFolders();
            var material = new Material(source) { name = Names[brush], enableInstancing = true };
            material.SetFloat("_Opacity", brush == 0 ? 0.94f : brush == 1 ? 0.78f : 0.82f);
            material.SetFloat("_EdgeOpacity", brush == 0 ? 0.98f : 0.92f);
            material.SetFloat("_GrainStrength", brush == 0 ? 0.85f : brush == 1 ? 0.55f : 0.35f);
            material.SetFloat("_Smoothness", brush == 0 ? 0.26f : brush == 1 ? 0.42f : 0.72f);
            material.SetFloat("_Saturation", brush == 0 ? 0.72f : brush == 1 ? 0.94f : 1f);
            material.SetFloat("_Faceted", 1f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // Local-space mesh generation is deterministic for a given seed and independent of gameplay.
        public static Mesh BuildMesh(int brush, int seed, float radius, float scale, float density)
        {
            var random = new System.Random(seed);
            var builder = new GrowthMeshBuilder();
            float yaw = Next(random, 0, Mathf.PI * 2f);
            if (brush == 0)
            {
                float cell = Mathf.Clamp(0.3f * scale, radius / 12f, radius / 2f);
                int range = Mathf.CeilToInt(radius / (cell * 1.5f));
                var edges = new HashSet<string>();
                for (int q = -range; q <= range; q++)
                for (int r = -range * 2; r <= range * 2; r++)
                {
                    Vector3 centre = new Vector3(cell * 1.5f * q, 0, cell * Mathf.Sqrt(3) * (r + q * 0.5f));
                    if (centre.magnitude > radius - cell || random.NextDouble() > Mathf.Clamp01(0.58f * density)) continue;
                    Vector3[] ring = new Vector3[6];
                    for (int i = 0; i < 6; i++)
                    {
                        float angle = i * Mathf.PI / 3;
                        Vector3 p = centre + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * cell;
                        // Shared position-based jitter keeps adjacent hexes connected without a perfect grid.
                        float noise = Mathf.PerlinNoise(p.x * 8f + seed % 100, p.z * 8f + 100f);
                        p += new Vector3(noise - 0.5f, 0, Mathf.PerlinNoise(p.z * 9f, p.x * 9f) - 0.5f) * cell * 0.28f;
                        ring[i] = Quaternion.Euler(0, yaw * Mathf.Rad2Deg, 0) * p;
                    }
                    for (int i = 0; i < 6; i++)
                    {
                        Vector3 a = ring[i], b = ring[(i + 1) % 6];
                        string ka = Mathf.RoundToInt(a.x * 10000) + ":" + Mathf.RoundToInt(a.z * 10000);
                        string kb = Mathf.RoundToInt(b.x * 10000) + ":" + Mathf.RoundToInt(b.z * 10000);
                        string key = string.CompareOrdinal(ka, kb) < 0 ? ka + "/" + kb : kb + "/" + ka;
                        if (edges.Add(key)) builder.Root(a, b, Next(random, 0.014f, 0.028f) * scale, 0.025f * scale);
                    }
                }
            }
            else if (brush == 1)
            {
                int branches = Mathf.Clamp(Mathf.RoundToInt(6 * density), 3, 12);
                builder.Node(Vector3.zero, 0.22f * scale, random);
                for (int arm = 0; arm < branches; arm++)
                {
                    float angle = yaw + arm * Mathf.PI * 2 / branches + Next(random, -0.3f, 0.3f);
                    Vector3 p = Vector3.zero;
                    int steps = random.Next(4, 7);
                    float length = radius * Next(random, 0.65f, 0.92f);
                    for (int step = 0; step < steps; step++)
                    {
                        angle += Next(random, -0.6f, 0.6f);
                        Vector3 next = p + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (length / steps);
                        if (next.magnitude > radius) next = next.normalized * radius;
                        float width = scale * Mathf.Lerp(0.13f, 0.045f, (float)step / steps);
                        builder.Root(p, next, width, width * 1.25f);
                        if (random.NextDouble() < 0.4) builder.Node(next, Next(random, 0.13f, 0.25f) * scale, random);
                        if (step > 0 && random.NextDouble() < 0.5)
                        {
                            float split = angle + (random.NextDouble() > 0.5 ? 1 : -1) * Next(random, 0.7f, 1.2f);
                            Vector3 tip = next + new Vector3(Mathf.Cos(split), 0, Mathf.Sin(split)) * length * 0.25f;
                            if (tip.magnitude > radius) tip = tip.normalized * radius;
                            builder.Root(next, tip, width * 0.65f, width * 0.8f);
                        }
                        p = next;
                    }
                }
            }
            else
            {
                int count = Mathf.Clamp(Mathf.RoundToInt(10 * density), 3, 20);
                for (int i = 0; i < count; i++)
                {
                    float angle = yaw + Next(random, 0, Mathf.PI * 2);
                    float distance = i == 0 ? 0 : Mathf.Sqrt(Next(random, 0, 1)) * radius * 0.65f;
                    Vector3 p = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * distance;
                    float height = Next(random, 0.5f, 1.5f) * scale * (i == 0 ? 1.7f : Mathf.Lerp(1.2f, 0.4f, distance / radius));
                    builder.Crystal(p, Next(random, 0.12f, 0.3f) * scale, height, random);
                    if (random.NextDouble() < 0.65) builder.Node(p, Next(random, 0.12f, 0.23f) * scale, random);
                }
            }
            return builder.Finish(Names[Mathf.Clamp(brush, 0, 2)]);
        }

        private static float Next(System.Random random, float min, float max) { return min + (float)random.NextDouble() * (max - min); }

        private sealed class GrowthMeshBuilder
        {
            private readonly List<Vector3> _vertices = new List<Vector3>();
            private readonly List<int> _triangles = new List<int>();
            private void Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                int i = _vertices.Count; _vertices.Add(a); _vertices.Add(b); _vertices.Add(c);
                _triangles.Add(i); _triangles.Add(i + 1); _triangles.Add(i + 2);
            }
            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Triangle(a, b, c); Triangle(a, c, d); }
            public void Root(Vector3 a, Vector3 b, float width, float height)
            {
                if ((b - a).sqrMagnitude < 0.000001f) return;
                Vector3 side = Vector3.Cross(Vector3.up, (b - a).normalized) * width;
                Vector3 lift = Vector3.up * height;
                Quad(a - side, a + lift, b + lift, b - side);
                Quad(a + lift, a + side, b + side, b + lift);
                Quad(a + side, a - side, b - side, b + side);
                Triangle(a - side, a + side, a + lift);
                Triangle(b + side, b - side, b + lift);
            }
            public void Crystal(Vector3 p, float width, float height, System.Random random)
            {
                int sides = random.Next(5, 8);
                float yaw = Next(random, 0, Mathf.PI * 2);
                Vector3 lean = new Vector3(Next(random, -0.25f, 0.25f), 0, Next(random, -0.25f, 0.25f)) * height;
                var bottom = new Vector3[sides]; var shoulder = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float angle = yaw + i * Mathf.PI * 2 / sides;
                    Vector3 radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    bottom[i] = p + radial * width * Next(random, 0.7f, 1f) - Vector3.up * 0.025f;
                    shoulder[i] = p + radial * width * Next(random, 0.65f, 1.1f) + Vector3.up * height * Next(random, 0.65f, 0.82f) + lean * 0.7f;
                }
                Vector3 tip = p + Vector3.up * height + lean;
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    Quad(bottom[i], shoulder[i], shoulder[j], bottom[j]);
                    Triangle(shoulder[i], tip, shoulder[j]);
                    Triangle(p - Vector3.up * 0.025f, bottom[i], bottom[j]);
                }
            }
            public void Node(Vector3 p, float radius, System.Random random)
            {
                int sides = random.Next(5, 8);
                float yaw = Next(random, 0, Mathf.PI * 2);
                var low = new Vector3[sides]; var high = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float angle = yaw + i * Mathf.PI * 2 / sides;
                    Vector3 radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    low[i] = p + radial * radius * Next(random, 0.8f, 1.15f);
                    high[i] = p + radial * radius * Next(random, 0.45f, 0.8f) + Vector3.up * radius * Next(random, 0.8f, 1.2f);
                }
                Vector3 top = p + Vector3.up * radius * 1.4f;
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    Quad(low[i], high[i], high[j], low[j]); Triangle(high[i], top, high[j]); Triangle(p, low[i], low[j]);
                }
            }
            public Mesh Finish(string name)
            {
                var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(_vertices); mesh.SetTriangles(_triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
