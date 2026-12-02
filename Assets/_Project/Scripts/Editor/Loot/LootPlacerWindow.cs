using System.Collections.Generic;
using System.Linq;
using Project.Definitions.Loot;
using Project.Logging;
using Project.Loot.Spawning;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project.Loot.Editor
{
/// <summary>
/// Click in the Scene view to place loot spawn points on any surface.
/// Shift + click removes a point. Esc stops placing.
/// </summary>
internal class LootPlacerWindow : EditorWindow
{
    private const string DefaultRootName = "Loot Spawns";
    private const float PickRadiusPixels = 18f;

    [SerializeField] private LootPool _pool;
    [SerializeField] private float _spawnChance = 1f;
    [SerializeField] private Transform _parent;
    [SerializeField] private bool _alignToSurface;
    [SerializeField] private bool _randomYaw = true;
    [SerializeField] private float _heightOffset;
    [SerializeField] private bool _paint;
    [SerializeField] private float _paintSpacing = 1f;

    private bool _placing;
    private Vector3 _lastPaintPosition;
    private readonly List<LootTable> _previewTables = new(1);

    private VisualElement _poolPreviewContainer;
    private Button _placeButton;
    private HelpBox _placeHelpBox;
    private Label _selectedHeader;
    private VisualElement _selectedButtonsGroup;
    private Button _selectUsingPoolButton;
    private Label _sceneHeader;
    private VisualElement _sceneSummaryList;

    [MenuItem("Tools/Loot/Loot Placer")]
    private static void Open() => GetWindow<LootPlacerWindow>("Loot Placer");

    private void OnEnable()
    {
        SceneView.duringSceneGui += OnSceneGUI;
        EditorApplication.hierarchyChanged += HandleHierarchyChanged;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        EditorApplication.hierarchyChanged -= HandleHierarchyChanged;
        _placing = false;
    }

    private void OnSelectionChange() => RefreshSelectionSection();

    private void HandleHierarchyChanged()
    {
        RefreshSelectionSection();
        RefreshSceneSummary();
    }

    private void CreateGUI()
    {
        rootVisualElement.Clear();

        var scroll = new ScrollView();
        scroll.style.paddingLeft = 8;
        scroll.style.paddingRight = 8;
        scroll.style.paddingTop = 8;
        scroll.style.paddingBottom = 8;
        rootVisualElement.Add(scroll);

        BuildPlacementSettings(scroll);
        BuildPlaceControls(scroll);
        BuildSelectionTools(scroll);
        BuildSceneSummary(scroll);

        RefreshPoolPreview();
        RefreshPlaceControls();
        RefreshSelectionSection();
        RefreshSceneSummary();
    }

    private void BuildPlacementSettings(VisualElement parent)
    {
        parent.Add(CreateSectionHeader("New points"));

        var poolField = new ObjectField("Pool")
        {
            objectType = typeof(LootPool),
            allowSceneObjects = false,
            value = _pool
        };
        poolField.RegisterValueChangedCallback(evt =>
        {
            _pool = evt.newValue as LootPool;
            RefreshPoolPreview();
            RefreshPlaceControls();
            RefreshSelectionSection();
        });
        parent.Add(poolField);

        var chanceSlider = new Slider("Spawn Chance", 0f, 1f)
        {
            value = _spawnChance,
            showInputField = true
        };
        chanceSlider.RegisterValueChangedCallback(evt => _spawnChance = evt.newValue);
        parent.Add(chanceSlider);

        var parentField = new ObjectField("Parent")
        {
            objectType = typeof(Transform),
            allowSceneObjects = true,
            value = _parent,
            tooltip = $"Where new points go. Empty = a '{DefaultRootName}' object. Drop a Loot Spawn Group here to fill it."
        };
        parentField.RegisterValueChangedCallback(evt => _parent = evt.newValue as Transform);
        parent.Add(parentField);

        var placementHeader = CreateSectionHeader("Placement");
        placementHeader.style.marginTop = 8;
        parent.Add(placementHeader);

        var alignToggle = new Toggle("Align To Surface")
        {
            value = _alignToSurface,
            tooltip = "Tilt points to match walls and slopes."
        };
        alignToggle.RegisterValueChangedCallback(evt => _alignToSurface = evt.newValue);
        parent.Add(alignToggle);

        var yawToggle = new Toggle("Random Rotation")
        {
            value = _randomYaw,
            tooltip = "Random spin around the up axis so loot doesn't all face the same way."
        };
        yawToggle.RegisterValueChangedCallback(evt => _randomYaw = evt.newValue);
        parent.Add(yawToggle);

        var offsetField = new FloatField("Height Offset")
        {
            value = _heightOffset,
            tooltip = "Lift points off the surface (meters)."
        };
        offsetField.RegisterValueChangedCallback(evt => _heightOffset = evt.newValue);
        parent.Add(offsetField);

        var spacingField = new FloatField("Paint Spacing")
        {
            value = _paintSpacing
        };
        spacingField.SetEnabled(_paint);
        spacingField.RegisterValueChangedCallback(evt =>
        {
            _paintSpacing = Mathf.Max(0.1f, evt.newValue);
            spacingField.SetValueWithoutNotify(_paintSpacing);
        });

        var paintToggle = new Toggle("Paint (drag)")
        {
            value = _paint,
            tooltip = "Drag to place a trail of points."
        };
        paintToggle.RegisterValueChangedCallback(evt =>
        {
            _paint = evt.newValue;
            spacingField.SetEnabled(_paint);
        });
        parent.Add(paintToggle);
        parent.Add(spacingField);

        _poolPreviewContainer = new VisualElement();
        _poolPreviewContainer.style.marginTop = 6;
        parent.Add(_poolPreviewContainer);
    }

    private void BuildPlaceControls(VisualElement parent)
    {
        _placeButton = new Button(() =>
        {
            _placing = !_placing;
            if (_placing && SceneView.lastActiveSceneView)
                SceneView.lastActiveSceneView.Focus();
            RefreshPlaceControls();
            SceneView.RepaintAll();
        });
        _placeButton.style.height = 32;
        _placeButton.style.marginTop = 8;
        _placeButton.style.unityFontStyleAndWeight = FontStyle.Bold;
        parent.Add(_placeButton);

        _placeHelpBox = new HelpBox(string.Empty, HelpBoxMessageType.None);
        _placeHelpBox.style.marginTop = 4;
        parent.Add(_placeHelpBox);
    }

    private void BuildSelectionTools(VisualElement parent)
    {
        _selectedHeader = CreateSectionHeader("Selected points (0)");
        _selectedHeader.style.marginTop = 12;
        parent.Add(_selectedHeader);

        _selectedButtonsGroup = new VisualElement();

        var row1 = CreateButtonRow();
        row1.Add(CreateFlexButton("Apply Pool", () => ApplyToSelected(SelectedPoints(), applyPool: true, applyChance: false)));
        row1.Add(CreateFlexButton("Apply Chance", () => ApplyToSelected(SelectedPoints(), applyPool: false, applyChance: true)));
        _selectedButtonsGroup.Add(row1);

        var row2 = CreateButtonRow();
        var groupBtn = CreateFlexButton("Group Selected", () => GroupSelected(SelectedPoints()));
        groupBtn.tooltip = "Put them under a new Loot Spawn Group that picks 1 of them.";
        var dropBtn = CreateFlexButton("Drop To Ground", () => DropToGround(SelectedPoints()));
        dropBtn.tooltip = "Move each point down onto the collider below it.";
        row2.Add(groupBtn);
        row2.Add(dropBtn);
        _selectedButtonsGroup.Add(row2);

        parent.Add(_selectedButtonsGroup);

        _selectUsingPoolButton = new Button(() =>
        {
            if (!_pool) return;
            Selection.objects = AllPoints()
                .Where(p => p.Pool == _pool)
                .Select(p => (UnityEngine.Object)p.gameObject)
                .ToArray();
        });
        _selectUsingPoolButton.style.marginTop = 4;
        parent.Add(_selectUsingPoolButton);
    }

    private void BuildSceneSummary(VisualElement parent)
    {
        _sceneHeader = CreateSectionHeader("Scene: 0 points");
        _sceneHeader.style.marginTop = 12;
        parent.Add(_sceneHeader);

        _sceneSummaryList = new VisualElement();
        parent.Add(_sceneSummaryList);
    }

    private void RefreshPoolPreview()
    {
        if (_poolPreviewContainer == null)
            return;

        _poolPreviewContainer.Clear();
        if (!_pool)
            return;

        _previewTables.Clear();
        _previewTables.Add(_pool.Table);
        LootOddsGUI.PopulateOdds(_poolPreviewContainer, _previewTables, LootRollModifiers.Neutral);
    }

    private void RefreshPlaceControls()
    {
        if (_placeButton == null || _placeHelpBox == null)
            return;

        _placeButton.text = _placing ? "Stop Placing (Esc)" : "Start Placing";
        _placeButton.style.backgroundColor = _placing
            ? new Color(0.75f, 0.32f, 0.25f)
            : new Color(0.24f, 0.56f, 0.28f);

        if (_placing)
        {
            _placeHelpBox.text = "Click: place a point.  Shift + click: remove a point.  Esc: stop.";
            _placeHelpBox.messageType = HelpBoxMessageType.Info;
            _placeHelpBox.style.display = DisplayStyle.Flex;
        }
        else if (!_pool)
        {
            _placeHelpBox.text = "No pool set: points will be placed empty (shown red). You can assign a pool later.";
            _placeHelpBox.messageType = HelpBoxMessageType.None;
            _placeHelpBox.style.display = DisplayStyle.Flex;
        }
        else
        {
            _placeHelpBox.style.display = DisplayStyle.None;
        }
    }

    private void RefreshSelectionSection()
    {
        if (_selectedHeader == null || _selectedButtonsGroup == null || _selectUsingPoolButton == null)
            return;

        var selected = SelectedPoints();
        _selectedHeader.text = $"Selected points ({selected.Count})";
        _selectedButtonsGroup.SetEnabled(selected.Count > 0);

        if (_pool)
        {
            _selectUsingPoolButton.text = $"Select All Points Using '{_pool.name}'";
            _selectUsingPoolButton.style.display = DisplayStyle.Flex;
        }
        else
        {
            _selectUsingPoolButton.style.display = DisplayStyle.None;
        }
    }

    private void RefreshSceneSummary()
    {
        if (_sceneHeader == null || _sceneSummaryList == null)
            return;

        var points = AllPoints();
        _sceneHeader.text = $"Scene: {points.Count} points";
        _sceneSummaryList.Clear();

        foreach (var group in points.GroupBy(p => p.Pool).OrderByDescending(g => g.Count()))
        {
            string label = group.Key ? group.Key.name : "No pool";
            var groupObjects = group.Select(p => (UnityEngine.Object)p.gameObject).ToArray();

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 2;

            var nameLabel = new Label(label);
            nameLabel.style.flexGrow = 1;
            row.Add(nameLabel);

            var countLabel = new Label(groupObjects.Length.ToString());
            countLabel.style.width = 40;
            countLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            countLabel.style.marginRight = 6;
            row.Add(countLabel);

            var selectBtn = new Button(() => Selection.objects = groupObjects) { text = "Select" };
            selectBtn.style.width = 60;
            row.Add(selectBtn);

            _sceneSummaryList.Add(row);
        }
    }

    private static Label CreateSectionHeader(string text)
    {
        var label = new Label(text);
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.marginBottom = 4;
        return label;
    }

    private static VisualElement CreateButtonRow()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.marginBottom = 2;
        return row;
    }

    private static Button CreateFlexButton(string text, System.Action onClick)
    {
        var btn = new Button(onClick) { text = text };
        btn.style.flexGrow = 1;
        return btn;
    }

    private void OnSceneGUI(SceneView view)
    {
        if (!_placing) return;

        var e = Event.current;
        int controlId = GUIUtility.GetControlID(FocusType.Passive);
        if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);

        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            _placing = false;
            e.Use();
            RefreshPlaceControls();
            return;
        }

        if (e.alt) return;

        if (e.shift) HandleRemove(e);
        else HandlePlace(e);

        if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag) view.Repaint();
    }

    private void HandlePlace(Event e)
    {
        if (!HandleUtility.PlaceObject(e.mousePosition, out var position, out var normal)) return;

        var rotation = SurfaceRotation(normal, 0f);
        position += normal * _heightOffset;

        Handles.color = _pool ? new Color(0.5f, 1f, 0.5f) : Color.red;
        using (new Handles.DrawingScope(Handles.color, Matrix4x4.TRS(position, rotation, Vector3.one)))
        {
            Handles.DrawWireCube(Vector3.up * 0.15f, Vector3.one * 0.3f);
            Handles.DrawLine(Vector3.zero, Vector3.up * 0.6f);
        }
        Handles.Label(position + Vector3.up * 0.7f, _pool ? $"{_pool.name}  {_spawnChance:P0}" : "No pool");

        bool click = e.type == EventType.MouseDown && e.button == 0;
        bool paint = _paint && e.type == EventType.MouseDrag && e.button == 0 &&
                     Vector3.Distance(position, _lastPaintPosition) >= _paintSpacing;

        if (click || paint)
        {
            Place(position, normal);
            _lastPaintPosition = position;
            e.Use();
        }
    }

    private void HandleRemove(Event e)
    {
        var target = PointUnderMouse(e.mousePosition);
        if (!target) return;

        Handles.color = Color.red;
        Handles.DrawWireDisc(target.transform.position, Vector3.up, 0.35f);
        Handles.Label(target.transform.position + Vector3.up * 0.7f, "Remove");

        if (e.type == EventType.MouseDown && e.button == 0)
        {
            Undo.DestroyObjectImmediate(target.gameObject);
            e.Use();
            RefreshSceneSummary();
        }
    }

    private void Place(Vector3 position, Vector3 normal)
    {
        var parent = ResolveParent();
        int index = parent ? parent.GetComponentsInChildren<LootSpawnPoint>(true).Length + 1 : 1;

        var go = new GameObject($"Loot - {(_pool ? _pool.name.Replace("POOL_", "") : "Empty")} {index:00}");
        Undo.RegisterCreatedObjectUndo(go, "Place loot spawn point");
        if (parent) Undo.SetTransformParent(go.transform, parent, "Place loot spawn point");

        go.transform.SetPositionAndRotation(position, SurfaceRotation(normal, _randomYaw ? Random.Range(0f, 360f) : 0f));

        var point = go.AddComponent<LootSpawnPoint>();
        var so = new SerializedObject(point);
        so.FindProperty("_pool").objectReferenceValue = _pool;
        so.FindProperty("_spawnChance").floatValue = _spawnChance;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(go.scene);
        RefreshSceneSummary();
    }

    private Quaternion SurfaceRotation(Vector3 normal, float yaw)
    {
        var up = _alignToSurface ? normal : Vector3.up;
        return Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, yaw, 0f);
    }

    private Transform ResolveParent()
    {
        if (_parent) return _parent;

        var scene = SceneManagerActiveScene();
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == DefaultRootName) return root.transform;

        var created = new GameObject(DefaultRootName);
        Undo.RegisterCreatedObjectUndo(created, "Create loot root");
        return created.transform;
    }

    private static UnityEngine.SceneManagement.Scene SceneManagerActiveScene() =>
        UnityEngine.SceneManagement.SceneManager.GetActiveScene();

    private static LootSpawnPoint PointUnderMouse(Vector2 mouse)
    {
        LootSpawnPoint best = null;
        float bestDistance = PickRadiusPixels;
        foreach (var point in AllPoints())
        {
            float d = Vector2.Distance(HandleUtility.WorldToGUIPoint(point.transform.position + Vector3.up * 0.15f), mouse);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = point;
            }
        }
        return best;
    }

    private void ApplyToSelected(List<LootSpawnPoint> points, bool applyPool, bool applyChance)
    {
        foreach (var point in points)
        {
            var so = new SerializedObject(point);
            if (applyPool) so.FindProperty("_pool").objectReferenceValue = _pool;
            if (applyChance) so.FindProperty("_spawnChance").floatValue = _spawnChance;
            so.ApplyModifiedProperties();
        }

        RefreshSceneSummary();
    }

    private static void GroupSelected(List<LootSpawnPoint> points)
    {
        if (points.Count == 0) return;

        var center = points.Aggregate(Vector3.zero, (sum, p) => sum + p.transform.position) / points.Count;
        var commonParent = points[0].transform.parent;

        var go = new GameObject("Loot Spawn Group");
        Undo.RegisterCreatedObjectUndo(go, "Group loot spawn points");
        if (commonParent) Undo.SetTransformParent(go.transform, commonParent, "Group loot spawn points");
        go.transform.position = center;
        go.AddComponent<LootSpawnGroup>();

        foreach (var point in points)
            Undo.SetTransformParent(point.transform, go.transform, "Group loot spawn points");

        Selection.activeGameObject = go;
    }

    private static void DropToGround(List<LootSpawnPoint> points)
    {
        int missed = 0;
        foreach (var point in points)
        {
            var origin = point.transform.position + Vector3.up * 0.5f;
            if (Physics.Raycast(origin, Vector3.down, out var hit, 50f, ~0, QueryTriggerInteraction.Ignore))
            {
                Undo.RecordObject(point.transform, "Drop loot points to ground");
                point.transform.position = hit.point;
            }
            else missed++;
        }

        if (missed > 0)
            AppLog.LogWarning(LogChannel.Editor, $"[LootPlacer] {missed} point(s) had no collider below them and were not moved.");
    }

    private static List<LootSpawnPoint> SelectedPoints() =>
        Selection.gameObjects.Select(g => g.GetComponent<LootSpawnPoint>()).Where(p => p).ToList();

    private static List<LootSpawnPoint> AllPoints() =>
        FindObjectsByType<LootSpawnPoint>(FindObjectsInactive.Include).ToList();
}
}
