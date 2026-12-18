using System.Collections.Generic;
using GolfD.Tilemap;
using UnityEditor;
using UnityEngine;

namespace GolfD.GameEditor.Tilemap
{
    /// <summary>
    /// Scene View painting window for the custom 3D tilemap.
    /// Prefab footprints are reserved as one placement while remaining addressable cell by cell.
    /// </summary>
    public class Tilemap3DEditorWindow : EditorWindow
    {
        private enum EditMode
        {
            Paint,
            Erase
        }

        private Tilemap3D tilemap;
        private TilePalette3D palette;
        private GameObject selectedPrefab;

        private EditMode editMode = EditMode.Paint;
        private Vector2Int brushSize = Vector2Int.one;
        private int activeLevel;

        private const int GridRadius = 20;
        private const int MaxBrushDimension = 64;

        private Vector2 paletteScroll;
        private Vector3Int? lastPaintedCell;
        private Vector3Int strokeOriginCell;

        private int activeControlId;
        private int strokeUndoGroup = -1;
        private bool colliderRebuildPending;

        // Cached GameObject Editors render the complete Prefab hierarchy, including child renderers.
        private Dictionary<EntityId, Editor> prefabPreviewEditors = new Dictionary<EntityId, Editor>();

        [MenuItem("Tools/Minigolf/Tilemap 3D")]
        private static void OpenWindow()
        {
            GetWindow<Tilemap3DEditorWindow>("Tilemap 3D");
        }

        private void OnEnable()
        {
            if (prefabPreviewEditors == null)
            {
                prefabPreviewEditors = new Dictionary<EntityId, Editor>();
            }

            SceneView.duringSceneGui += OnSceneGUI;
            Undo.undoRedoPerformed += OnUndoRedo;
            AssignSelectedTilemap();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.delayCall -= RebuildCollidersAfterUndo;

            FinishStroke();
            ClearPrefabPreviewEditors();
        }

        private void OnSelectionChange()
        {
            GameObject selectedObject = Selection.activeGameObject;
            Tilemap3D newlySelectedTilemap = selectedObject != null
                ? selectedObject.GetComponent<Tilemap3D>()
                : null;

            // End the current stroke before switching the active target Tilemap.
            if (newlySelectedTilemap != tilemap &&
                (activeControlId != 0 || strokeUndoGroup >= 0))
            {
                FinishStroke();
            }

            if (newlySelectedTilemap != null)
            {
                tilemap = newlySelectedTilemap;
            }

            Repaint();
            SceneView.RepaintAll();
        }

        private void AssignSelectedTilemap()
        {
            GameObject selectedObject = Selection.activeGameObject;

            if (selectedObject == null)
            {
                return;
            }

            Tilemap3D selectedTilemap = selectedObject.GetComponent<Tilemap3D>();

            if (selectedTilemap != null)
            {
                tilemap = selectedTilemap;
            }
        }

        private bool IsTilemapSelected()
        {
            return tilemap != null && Selection.activeGameObject == tilemap.gameObject;
        }

        private void OnUndoRedo()
        {
            SceneView.RepaintAll();
            Repaint();

            // Generated colliders are derived data, so rebuild after Undo restores tile data.
            EditorApplication.delayCall -= RebuildCollidersAfterUndo;
            EditorApplication.delayCall += RebuildCollidersAfterUndo;
        }

        private void RebuildCollidersAfterUndo()
        {
            if (this == null || tilemap == null)
            {
                return;
            }

            Tilemap3DColliderBuilder.Rebuild(tilemap);
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Tilemap 3D Editor", EditorStyles.boldLabel);

            EditorGUILayout.Space();
            DrawTilemapSelection();

            EditorGUILayout.Space();
            DrawPalette();

            EditorGUILayout.Space();
            DrawTools();

            EditorGUILayout.Space();
            DrawInstructions();
        }

        private void DrawTilemapSelection()
        {
            EditorGUILayout.LabelField("Target", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            Tilemap3D newTilemap = (Tilemap3D)EditorGUILayout.ObjectField(
                "Tilemap",
                tilemap,
                typeof(Tilemap3D),
                true
            );

            if (EditorGUI.EndChangeCheck())
            {
                FinishStroke();
                tilemap = newTilemap;

                if (tilemap != null)
                {
                    Selection.activeGameObject = tilemap.gameObject;
                }

                SceneView.RepaintAll();
            }

            if (tilemap == null)
            {
                EditorGUILayout.HelpBox(
                    "Assign a GameObject containing Tilemap3D.",
                    MessageType.Info
                );
            }
            else if (!IsTilemapSelected())
            {
                EditorGUILayout.HelpBox(
                    "Painting is paused. Select the Tilemap GameObject in the Hierarchy " +
                    "to activate the Scene painting tool.",
                    MessageType.Warning
                );
            }
        }

        private void DrawPalette()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Tile Palette", EditorStyles.boldLabel);

            palette = (TilePalette3D)EditorGUILayout.ObjectField(
                "Palette Asset",
                palette,
                typeof(TilePalette3D),
                false
            );

            if (palette == null)
            {
                if (GUILayout.Button("Create Palette Asset"))
                {
                    CreatePaletteAsset();
                }

                EditorGUILayout.EndVertical();
                return;
            }

            SerializedObject serializedPalette = new SerializedObject(palette);
            serializedPalette.Update();

            SerializedProperty prefabsProperty =
                serializedPalette.FindProperty("prefabs");

            EditorGUILayout.PropertyField(
                prefabsProperty,
                new GUIContent("Palette Prefabs"),
                true
            );

            serializedPalette.ApplyModifiedProperties();

            EditorGUILayout.Space();
            DrawPaletteButtons();
            EditorGUILayout.EndVertical();
        }


        private void DrawPaletteButtons()
        {
            if (palette.Prefabs.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "Add Prefabs to your Palette.",
                    MessageType.Info
                );

                return;
            }

            int columns = Mathf.Max(
                1,
                Mathf.FloorToInt((position.width - 24f) / 84f)
            );

            paletteScroll = EditorGUILayout.BeginScrollView(
                paletteScroll,
                GUILayout.MaxHeight(240f)
            );

            for (int i = 0; i < palette.Prefabs.Count; i++)
            {
                if (i % columns == 0)
                {
                    EditorGUILayout.BeginHorizontal();
                }

                GameObject prefab = palette.Prefabs[i];

                EditorGUILayout.BeginVertical(GUILayout.Width(76f));

                if (prefab == null)
                {
                    GUILayout.Button(
                        "Missing",
                        GUILayout.Width(72f),
                        GUILayout.Height(62f)
                    );

                    EditorGUILayout.LabelField(
                        "Missing",
                        EditorStyles.centeredGreyMiniLabel
                    );
                }
                else
                {
                    Rect previewRect = GUILayoutUtility.GetRect(
                        72f,
                        62f,
                        GUILayout.Width(72f),
                        GUILayout.Height(62f)
                    );

                    // Handle selection independently from the preview rendering.
                    HandlePalettePreviewInput(prefab, previewRect);

                    DrawPrefabPreview(prefab, previewRect);

                    if (selectedPrefab == prefab)
                    {
                        DrawSelectionOutline(
                            previewRect,
                            new Color(0.15f, 0.8f, 1f, 1f)
                        );
                    }

                    Vector2Int footprint = GetPrefabFootprint(prefab);

                    EditorGUILayout.LabelField(
                        prefab.name,
                        EditorStyles.centeredGreyMiniLabel,
                        GUILayout.Width(76f)
                    );

                    EditorGUILayout.LabelField(
                        $"{footprint.x} × {footprint.y}",
                        EditorStyles.centeredGreyMiniLabel,
                        GUILayout.Width(76f)
                    );
                }

                EditorGUILayout.EndVertical();

                if (i % columns == columns - 1 ||
                    i == palette.Prefabs.Count - 1)
                {
                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.Space();

            EditorGUILayout.ObjectField(
                "Selected Tile",
                selectedPrefab,
                typeof(GameObject),
                false
            );

            if (selectedPrefab != null)
            {
                Vector2Int footprint = GetPrefabFootprint(selectedPrefab);

                EditorGUILayout.LabelField(
                    "Selected Footprint",
                    $"{footprint.x} × {footprint.y} cells"
                );
            }
        }


        /// <summary>
        /// Handles palette selection independently from the Prefab preview.
        /// This prevents preview rendering from interfering with mouse input.
        /// </summary>
        private void HandlePalettePreviewInput(
            GameObject prefab,
            Rect previewRect)
        {
            int controlId = GUIUtility.GetControlID(FocusType.Passive);

            Event currentEvent = Event.current;

            EditorGUIUtility.AddCursorRect(
                previewRect,
                MouseCursor.Link
            );

            // Capture the mouse when clicking a palette entry.
            if (currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                previewRect.Contains(currentEvent.mousePosition) &&
                GUIUtility.hotControl == 0)
            {
                GUIUtility.hotControl = controlId;
                currentEvent.Use();
            }
            // Select the Prefab when releasing the mouse over the same entry.
            else if (currentEvent.type == EventType.MouseUp &&
                     currentEvent.button == 0 &&
                     GUIUtility.hotControl == controlId)
            {
                bool clickedInside = previewRect.Contains(
                    currentEvent.mousePosition
                );

                GUIUtility.hotControl = 0;
                currentEvent.Use();

                if (clickedInside)
                {
                    FinishStroke();

                    selectedPrefab = prefab;
                    editMode = EditMode.Paint;

                    Repaint();
                    SceneView.RepaintAll();
                }
            }
        }


        private void DrawTools()
        {
            EditorGUILayout.LabelField("Painting Tools", EditorStyles.boldLabel);

            EditMode previousMode = editMode;
            editMode = (EditMode)GUILayout.Toolbar(
                (int)editMode,
                new[] { "Paint", "Erase" }
            );

            if (previousMode != editMode)
            {
                FinishStroke();
                SceneView.RepaintAll();
            }

            EditorGUILayout.Space();

            string brushLabel = editMode == EditMode.Paint
                ? "Brush Size (Tiles X × Z)"
                : "Brush Size (Cells X × Z)";

            EditorGUI.BeginChangeCheck();
            Vector2Int newBrushSize = EditorGUILayout.Vector2IntField(
                brushLabel,
                brushSize
            );

            if (EditorGUI.EndChangeCheck())
            {
                FinishStroke();
                brushSize = new Vector2Int(
                    Mathf.Clamp(newBrushSize.x, 1, MaxBrushDimension),
                    Mathf.Clamp(newBrushSize.y, 1, MaxBrushDimension)
                );

                SceneView.RepaintAll();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Grid Settings", EditorStyles.boldLabel);

            int previousLevel = activeLevel;
            activeLevel = EditorGUILayout.IntField("Active Level", activeLevel);

            if (activeLevel != previousLevel)
            {
                FinishStroke();
                SceneView.RepaintAll();
            }

            if (tilemap != null)
            {
                EditorGUI.BeginChangeCheck();
                float newLevelHeight = EditorGUILayout.DelayedFloatField(
                    "Level Height",
                    tilemap.LevelHeight
                );

                if (EditorGUI.EndChangeCheck())
                {
                    UpdateLevelHeight(newLevelHeight);
                }

                EditorGUILayout.LabelField(
                    "Active Level Y",
                    (activeLevel * tilemap.LevelHeight).ToString("F2")
                );
            }

            EditorGUILayout.Space();
            DrawCollisionTools();

            EditorGUILayout.Space();
            DrawClearAllButton();
        }

        /// <summary>
        /// Rebuilds derived collision meshes after source Colliders or their geometry are edited in Prefabs.
        /// </summary>
        private void DrawCollisionTools()
        {
            if (tilemap == null)
            {
                return;
            }

            EditorGUILayout.LabelField("Collision", EditorStyles.boldLabel);

            if (GUILayout.Button("Rebuild Collision Meshes"))
            {
                FinishStroke();
                Tilemap3DColliderBuilder.Rebuild(tilemap);
            }
        }

        private void DrawClearAllButton()
        {
            if (tilemap == null)
            {
                return;
            }

            EditorGUI.BeginDisabledGroup(!HasTilesToClear());

            Color previousColor = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.9f, 0.45f, 0.4f);

            if (GUILayout.Button("Clear All Tiles", GUILayout.Height(28f)))
            {
                ClearAllTiles();
            }

            GUI.backgroundColor = previousColor;
            EditorGUI.EndDisabledGroup();
        }

        private void DrawInstructions()
        {
            if (tilemap == null)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                "Select the Tilemap GameObject in the Hierarchy to enable painting.\n\n" +
                "Click and drag inside the Scene View to paint or erase tiles.\n\n" +
                "In Paint mode, Brush Size controls how many tile Prefabs are stamped along X and Z. " +
                "Each Prefab reserves its own footprint. In Erase mode, Brush Size is measured in cells.\n\n" +
                "The hovered cell is the lower-left anchor of the brush. Clicking any occupied cell " +
                "erases its entire tile, including multi-cell tiles.\n\n" +
                "Each edge-connected group on the same level receives its own combined MeshCollider.",
                MessageType.Info
            );
        }

        /// <summary>
        /// Draws the selected Prefab using its GameObject Editor preview so child MeshRenderers
        /// are included even when the Prefab root has no Renderer of its own.
        /// </summary>
        private void DrawPrefabPreview(GameObject prefab, Rect previewRect)
        {
            EditorGUI.DrawRect(previewRect, new Color(0.17f, 0.17f, 0.17f, 1f));

            Editor previewEditor = GetPrefabPreviewEditor(prefab);

            if (previewEditor != null)
            {
                previewEditor.OnPreviewGUI(previewRect, EditorStyles.helpBox);
            }
            else
            {
                GUI.Label(
                    previewRect,
                    AssetPreview.GetMiniThumbnail(prefab),
                    EditorStyles.centeredGreyMiniLabel
                );
            }
        }

        /// <summary>
        /// Creates and caches a GameObject Editor for each Prefab shown in the palette.
        /// Unity's GameObject preview renders the complete hierarchy, not just the root object.
        /// </summary>
        private Editor GetPrefabPreviewEditor(GameObject prefab)
        {
            if (prefab == null)
            {
                return null;
            }

            EntityId instanceId = prefab.GetEntityId();

            if (prefabPreviewEditors.TryGetValue(instanceId, out Editor cachedEditor) &&
                cachedEditor != null)
            {
                return cachedEditor;
            }

            Editor createdEditor = Editor.CreateEditor(prefab);
            prefabPreviewEditors[instanceId] = createdEditor;

            return createdEditor;
        }

        /// <summary>
        /// Releases cached preview Editors when the window closes or project assets change.
        /// </summary>
        private void ClearPrefabPreviewEditors()
        {
            if (prefabPreviewEditors == null)
            {
                prefabPreviewEditors = new Dictionary<EntityId, Editor>();
                return;
            }

            foreach (Editor previewEditor in prefabPreviewEditors.Values)
            {
                if (previewEditor != null)
                {
                    DestroyImmediate(previewEditor);
                }
            }

            prefabPreviewEditors.Clear();
        }

        /// <summary>
        /// Draws a thin border around the currently selected palette entry.
        /// </summary>
        private static void DrawSelectionOutline(Rect rect, Color color)
        {
            const float thickness = 2f;

            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        private void OnProjectChange()
        {
            ClearPrefabPreviewEditors();
            Repaint();
        }

        private void CreatePaletteAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "Create Tile Palette",
                "TilePalette3D",
                "asset",
                "Choose a location for your Tile Palette."
            );

            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            TilePalette3D newPalette = CreateInstance<TilePalette3D>();
            AssetDatabase.CreateAsset(newPalette, path);
            AssetDatabase.SaveAssets();
            palette = newPalette;
        }

        private void UpdateLevelHeight(float newLevelHeight)
        {
            if (tilemap == null)
            {
                return;
            }

            newLevelHeight = Mathf.Max(0.01f, newLevelHeight);

            if (Mathf.Approximately(newLevelHeight, tilemap.LevelHeight))
            {
                return;
            }

            FinishStroke();
            Undo.IncrementCurrentGroup();

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Change Tilemap Level Height");
            Undo.RecordObject(tilemap, "Change Tilemap Level Height");

            tilemap.SetLevelHeight(newLevelHeight);

            foreach (Tilemap3DCell cell in tilemap.Cells)
            {
                if (cell == null || cell.instance == null)
                {
                    continue;
                }

                Transform tileTransform = cell.instance.transform;
                Undo.RecordObject(tileTransform, "Update Tile Height");

                tileTransform.localPosition = tilemap.GetTileLocalPosition(
                    cell.position,
                    cell.FootprintSize
                );

                PrefabUtility.RecordPrefabInstancePropertyModifications(tileTransform);
            }

            PrefabUtility.RecordPrefabInstancePropertyModifications(tilemap);
            Undo.CollapseUndoOperations(undoGroup);
            EditorUtility.SetDirty(tilemap);

            // Rebuild generated collision surfaces using the updated transforms.
            Tilemap3DColliderBuilder.Rebuild(tilemap);

            SceneView.RepaintAll();
            Repaint();
        }

        private bool HasTilesToClear()
        {
            return tilemap != null &&
                   (tilemap.Cells.Count > 0 ||
                    (tilemap.GeneratedTilesRoot != null &&
                     tilemap.GeneratedTilesRoot.childCount > 0));
        }

        private void ClearAllTiles()
        {
            if (!HasTilesToClear())
            {
                return;
            }

            int tileCount = tilemap.Cells.Count;
            bool confirmed = EditorUtility.DisplayDialog(
                "Clear Entire Tilemap?",
                $"This will remove all {tileCount} placed tile(s) from '{tilemap.name}'.\n\n" +
                "This operation can be undone with Ctrl+Z.",
                "Clear All",
                "Cancel"
            );

            if (!confirmed)
            {
                return;
            }

            FinishStroke();
            Undo.IncrementCurrentGroup();

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Clear Entire Tilemap");
            Undo.RecordObject(tilemap, "Clear Entire Tilemap");

            // Remove every generated tile object, including any orphaned child not present in the data list.
            Transform generatedRoot = tilemap.GeneratedTilesRoot;

            HashSet<GameObject> trackedInstances = new HashSet<GameObject>();

            foreach (Tilemap3DCell cell in tilemap.Cells)
            {
                if (cell == null || cell.instance == null ||
                    !trackedInstances.Add(cell.instance))
                {
                    continue;
                }

                Undo.DestroyObjectImmediate(cell.instance);
            }

            // Also remove orphaned generated children that are not present in the serialized tile list.
            if (generatedRoot != null)
            {
                for (int i = generatedRoot.childCount - 1; i >= 0; i--)
                {
                    Undo.DestroyObjectImmediate(generatedRoot.GetChild(i).gameObject);
                }
            }

            tilemap.Cells.Clear();
            EditorUtility.SetDirty(tilemap);
            Undo.CollapseUndoOperations(undoGroup);

            // Generated collider objects and mesh assets are derived data; rebuilding an empty map clears them.
            Tilemap3DColliderBuilder.Rebuild(tilemap);

            SceneView.RepaintAll();
            Repaint();
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            Event currentEvent = Event.current;

            if (currentEvent.type == EventType.MouseUp &&
                currentEvent.button == 0 &&
                activeControlId != 0 &&
                GUIUtility.hotControl == activeControlId)
            {
                FinishStroke();
                currentEvent.Use();
                return;
            }

            // Only intercept Scene View input while the Tilemap object is selected.
            if (tilemap == null ||
                !tilemap.isActiveAndEnabled ||
                !IsTilemapSelected())
            {
                if (activeControlId != 0 || strokeUndoGroup >= 0)
                {
                    FinishStroke();
                }

                return;
            }

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            bool hasHoveredCell = TryGetHoveredCell(
                currentEvent.mousePosition,
                out Vector3Int hoveredCell
            );

            if (currentEvent.type == EventType.Repaint)
            {
                DrawGrid(sceneView, hasHoveredCell, hoveredCell);
            }

            bool canEdit = editMode == EditMode.Erase || selectedPrefab != null;

            if (currentEvent.type == EventType.MouseMove)
            {
                sceneView.Repaint();
            }

            if (!canEdit)
            {
                return;
            }

            if (hasHoveredCell && currentEvent.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(controlId);
            }

            // Begin one Undo group for the complete mouse stroke.
            if (hasHoveredCell &&
                currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                !currentEvent.alt)
            {
                Undo.IncrementCurrentGroup();
                strokeUndoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(
                    editMode == EditMode.Paint ? "Paint Tiles" : "Erase Tiles"
                );

                activeControlId = controlId;
                GUIUtility.hotControl = controlId;
                strokeOriginCell = hoveredCell;

                Vector3Int brushOrigin = GetSnappedBrushOrigin(hoveredCell);
                ApplyBrush(brushOrigin);
                lastPaintedCell = brushOrigin;

                currentEvent.Use();
                return;
            }

            // For multi-cell Prefabs, snap drag stamps to the selected tile's footprint
            // relative to the first mouse-down cell to avoid overlapping placements.
            if (currentEvent.type == EventType.MouseDrag &&
                currentEvent.button == 0 &&
                activeControlId != 0 &&
                GUIUtility.hotControl == activeControlId)
            {
                if (hasHoveredCell)
                {
                    Vector3Int brushOrigin = GetSnappedBrushOrigin(hoveredCell);

                    if (!lastPaintedCell.HasValue || lastPaintedCell.Value != brushOrigin)
                    {
                        ApplyBrush(brushOrigin);
                        lastPaintedCell = brushOrigin;
                    }
                }

                currentEvent.Use();
            }
        }

        private bool TryGetHoveredCell(Vector2 mousePosition, out Vector3Int cell)
        {
            cell = default;

            Vector3 planeOrigin = tilemap.transform.TransformPoint(
                new Vector3(0f, activeLevel * tilemap.LevelHeight, 0f)
            );

            Plane gridPlane = new Plane(tilemap.transform.up, planeOrigin);
            Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);

            if (!gridPlane.Raycast(ray, out float distance) || distance < 0f)
            {
                return false;
            }

            Vector3 localPoint = tilemap.transform.InverseTransformPoint(
                ray.GetPoint(distance)
            );

            Vector2 size = tilemap.CellSize;
            int x = Mathf.RoundToInt(localPoint.x / size.x);
            int z = Mathf.RoundToInt(localPoint.z / size.y);

            cell = new Vector3Int(x, activeLevel, z);
            return true;
        }

        private void DrawGrid(
            SceneView sceneView,
            bool hasHoveredCell,
            Vector3Int hoveredCell)
        {
            Vector2 size = tilemap.CellSize;

            Vector3 cameraLocalPosition = tilemap.transform.InverseTransformPoint(
                sceneView.camera.transform.position
            );

            int centerX = Mathf.RoundToInt(cameraLocalPosition.x / size.x);
            int centerZ = Mathf.RoundToInt(cameraLocalPosition.z / size.y);
            float planeY = activeLevel * tilemap.LevelHeight;

            Matrix4x4 previousMatrix = Handles.matrix;
            Color previousColor = Handles.color;

            Handles.matrix = tilemap.transform.localToWorldMatrix;
            Handles.color = new Color(0.7f, 0.8f, 0.9f, 0.45f);

            // Draw only the grid area around the Scene View camera.
            for (int x = centerX - GridRadius; x <= centerX + GridRadius; x++)
            {
                float boundaryX = (x + 0.5f) * size.x;
                Vector3 start = new Vector3(
                    boundaryX,
                    planeY,
                    (centerZ - GridRadius - 0.5f) * size.y
                );
                Vector3 end = new Vector3(
                    boundaryX,
                    planeY,
                    (centerZ + GridRadius + 0.5f) * size.y
                );

                Handles.DrawLine(start, end);
            }

            for (int z = centerZ - GridRadius; z <= centerZ + GridRadius; z++)
            {
                float boundaryZ = (z + 0.5f) * size.y;
                Vector3 start = new Vector3(
                    (centerX - GridRadius - 0.5f) * size.x,
                    planeY,
                    boundaryZ
                );
                Vector3 end = new Vector3(
                    (centerX + GridRadius + 0.5f) * size.x,
                    planeY,
                    boundaryZ
                );

                Handles.DrawLine(start, end);
            }

            if (hasHoveredCell)
            {
                Vector2Int previewSize = GetPreviewSizeInCells();
                Vector3Int previewOrigin = hoveredCell;

                if (activeControlId != 0 && GUIUtility.hotControl == activeControlId)
                {
                    previewOrigin = GetSnappedBrushOrigin(hoveredCell);
                }

                Vector3 bottomLeft = new Vector3(
                    (previewOrigin.x - 0.5f) * size.x,
                    planeY + 0.002f,
                    (previewOrigin.z - 0.5f) * size.y
                );

                Vector3 bottomRight = bottomLeft +
                    new Vector3(previewSize.x * size.x, 0f, 0f);
                Vector3 topRight = bottomLeft +
                    new Vector3(previewSize.x * size.x, 0f, previewSize.y * size.y);
                Vector3 topLeft = bottomLeft +
                    new Vector3(0f, 0f, previewSize.y * size.y);

                Vector3[] brushCorners =
                {
                    bottomLeft,
                    bottomRight,
                    topRight,
                    topLeft
                };

                Color brushColor = editMode == EditMode.Paint
                    ? new Color(0.1f, 0.85f, 1f, 0.14f)
                    : new Color(1f, 0.25f, 0.15f, 0.14f);

                Color outlineColor = editMode == EditMode.Paint
                    ? Color.cyan
                    : new Color(1f, 0.35f, 0.2f, 1f);

                Handles.DrawSolidRectangleWithOutline(
                    brushCorners,
                    brushColor,
                    outlineColor
                );
            }

            Handles.matrix = previousMatrix;
            Handles.color = previousColor;
        }

        private Vector2Int GetPreviewSizeInCells()
        {
            if (editMode == EditMode.Paint && selectedPrefab != null)
            {
                Vector2Int footprint = GetPrefabFootprint(selectedPrefab);

                return new Vector2Int(
                    footprint.x * brushSize.x,
                    footprint.y * brushSize.y
                );
            }

            return brushSize;
        }

        private Vector3Int GetSnappedBrushOrigin(Vector3Int hoveredCell)
        {
            if (editMode == EditMode.Erase || selectedPrefab == null)
            {
                return hoveredCell;
            }

            Vector2Int footprint = GetPrefabFootprint(selectedPrefab);

            int offsetX = Mathf.FloorToInt(
                (hoveredCell.x - strokeOriginCell.x) / (float)footprint.x
            ) * footprint.x;

            int offsetZ = Mathf.FloorToInt(
                (hoveredCell.z - strokeOriginCell.z) / (float)footprint.y
            ) * footprint.y;

            return new Vector3Int(
                strokeOriginCell.x + offsetX,
                hoveredCell.y,
                strokeOriginCell.z + offsetZ
            );
        }

        private void ApplyBrush(Vector3Int origin)
        {
            if (editMode == EditMode.Paint)
            {
                if (selectedPrefab == null)
                {
                    return;
                }

                // Brush dimensions are measured in tile placements, not reserved grid cells.
                Vector2Int footprint = GetPrefabFootprint(selectedPrefab);

                for (int x = 0; x < brushSize.x; x++)
                {
                    for (int z = 0; z < brushSize.y; z++)
                    {
                        Vector3Int tileAnchor = new Vector3Int(
                            origin.x + x * footprint.x,
                            origin.y,
                            origin.z + z * footprint.y
                        );

                        PaintTile(tileAnchor, selectedPrefab, footprint);
                    }
                }

                return;
            }

            // Erase brush dimensions are measured in individual grid cells.
            for (int x = 0; x < brushSize.x; x++)
            {
                for (int z = 0; z < brushSize.y; z++)
                {
                    EraseTileAtCell(new Vector3Int(
                        origin.x + x,
                        origin.y,
                        origin.z + z
                    ));
                }
            }
        }

        private void PaintTile(
            Vector3Int anchorPosition,
            GameObject prefab,
            Vector2Int footprint)
        {
            if (prefab == null)
            {
                return;
            }

            // Clicking inside a tile already using this Prefab does not create a duplicate.
            int tileAtCursor = tilemap.FindTileIndexAtPosition(anchorPosition);

            if (tileAtCursor >= 0 &&
                tilemap.Cells[tileAtCursor].prefab == prefab &&
                tilemap.Cells[tileAtCursor].instance != null)
            {
                return;
            }

            List<int> overlappingTileIndices = FindOverlappingTileIndices(
                anchorPosition,
                footprint
            );

            Transform generatedRoot = GetOrCreateGeneratedRoot();
            GameObject instance = PrefabUtility.InstantiatePrefab(
                prefab,
                tilemap.gameObject.scene
            ) as GameObject;

            if (instance == null)
            {
                Debug.LogError(
                    "Could not instantiate the selected tile Prefab.",
                    tilemap
                );

                return;
            }

            Undo.RegisterCreatedObjectUndo(instance, "Create Tile");
            Undo.SetTransformParent(instance.transform, generatedRoot, "Parent Tile");
            Undo.RecordObject(instance.transform, "Position Tile");

            instance.transform.localPosition = tilemap.GetTileLocalPosition(
                anchorPosition,
                footprint
            );
            instance.transform.localRotation = Quaternion.identity;

            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            Undo.RecordObject(tilemap, "Update Tilemap Data");

            // Replacing any part of an existing multi-cell tile removes that entire tile.
            overlappingTileIndices.Sort();

            for (int i = overlappingTileIndices.Count - 1; i >= 0; i--)
            {
                int existingIndex = overlappingTileIndices[i];
                Tilemap3DCell existingCell = tilemap.Cells[existingIndex];

                if (existingCell.instance != null)
                {
                    Undo.DestroyObjectImmediate(existingCell.instance);
                }

                tilemap.Cells.RemoveAt(existingIndex);
            }

            tilemap.Cells.Add(new Tilemap3DCell
            {
                position = anchorPosition,
                prefab = prefab,
                instance = instance,
                footprintSize = footprint
            });

            colliderRebuildPending = true;
            EditorUtility.SetDirty(tilemap);
            SceneView.RepaintAll();
        }

        private List<int> FindOverlappingTileIndices(
            Vector3Int anchorPosition,
            Vector2Int footprint)
        {
            List<int> overlappingIndices = new List<int>();

            int candidateMaxX = anchorPosition.x + footprint.x;
            int candidateMaxZ = anchorPosition.z + footprint.y;

            for (int i = 0; i < tilemap.Cells.Count; i++)
            {
                Tilemap3DCell existingCell = tilemap.Cells[i];

                if (existingCell == null || existingCell.position.y != anchorPosition.y)
                {
                    continue;
                }

                Vector2Int existingFootprint = existingCell.FootprintSize;
                int existingMaxX = existingCell.position.x + existingFootprint.x;
                int existingMaxZ = existingCell.position.z + existingFootprint.y;

                bool overlapsX = anchorPosition.x < existingMaxX &&
                                 candidateMaxX > existingCell.position.x;
                bool overlapsZ = anchorPosition.z < existingMaxZ &&
                                 candidateMaxZ > existingCell.position.z;

                if (overlapsX && overlapsZ)
                {
                    overlappingIndices.Add(i);
                }
            }

            return overlappingIndices;
        }

        private void EraseTileAtCell(Vector3Int position)
        {
            int index = tilemap.FindTileIndexAtPosition(position);

            if (index < 0)
            {
                return;
            }

            Undo.RecordObject(tilemap, "Erase Tile");

            Tilemap3DCell cell = tilemap.Cells[index];

            if (cell.instance != null)
            {
                Undo.DestroyObjectImmediate(cell.instance);
            }

            tilemap.Cells.RemoveAt(index);
            colliderRebuildPending = true;
            EditorUtility.SetDirty(tilemap);
            SceneView.RepaintAll();
        }

        private static Vector2Int GetPrefabFootprint(GameObject prefab)
        {
            if (prefab == null)
            {
                return Vector2Int.one;
            }

            Tilemap3DTile tileDefinition = prefab.GetComponent<Tilemap3DTile>();
            return tileDefinition != null
                ? tileDefinition.FootprintSize
                : Vector2Int.one;
        }

        private Transform GetOrCreateGeneratedRoot()
        {
            if (tilemap.GeneratedTilesRoot != null)
            {
                return tilemap.GeneratedTilesRoot;
            }

            GameObject root = new GameObject("Generated Tiles");
            Undo.RegisterCreatedObjectUndo(root, "Create Generated Tiles");
            Undo.SetTransformParent(root.transform, tilemap.transform, "Parent Generated Tiles");
            Undo.RecordObject(root.transform, "Reset Root Transform");

            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            Undo.RecordObject(tilemap, "Assign Generated Root");
            tilemap.SetGeneratedTilesRoot(root.transform);

            EditorUtility.SetDirty(tilemap);
            return root.transform;
        }

        private void FinishStroke()
        {
            if (strokeUndoGroup >= 0)
            {
                Undo.CollapseUndoOperations(strokeUndoGroup);
                strokeUndoGroup = -1;
            }

            if (activeControlId != 0 && GUIUtility.hotControl == activeControlId)
            {
                GUIUtility.hotControl = 0;
            }

            activeControlId = 0;
            lastPaintedCell = null;

            if (colliderRebuildPending && tilemap != null)
            {
                colliderRebuildPending = false;
                Tilemap3DColliderBuilder.Rebuild(tilemap);
            }

            SceneView.RepaintAll();
        }
    }
}
