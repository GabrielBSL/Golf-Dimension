
using System.Collections.Generic;
using GolfD.Tilemap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GolfD.GameEditor.Tilemap
{
    /// <summary>
    /// Scene View painting window for the custom 3D Tilemap.
    /// Collision meshes are built manually to avoid expensive rebuilds during painting.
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
        private int activeRotationQuarterTurns;

        private const int GridRadius = 20;
        private const int MaxBrushDimension = 64;

        private Vector2 paletteScroll;
        private bool showPaletteContents;

        private Vector3Int? lastPaintedCell;
        private Vector3Int strokeOriginCell;
        private Vector3Int strokeBrushOrigin;

        private int activeControlId;
        private int strokeUndoGroup = -1;
        private int lastKnownTilemapStateHash;

        [MenuItem("Tools/Minigolf/Tilemap 3D")]
        private static void OpenWindow()
        {
            GetWindow<Tilemap3DEditorWindow>("Tilemap 3D");
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            Undo.undoRedoPerformed += OnUndoRedo;

            AssignSelectedTilemap();
            UpdateKnownTilemapStateHash();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            Undo.undoRedoPerformed -= OnUndoRedo;

            FinishStroke();
        }

        private void OnSelectionChange()
        {
            GameObject selectedObject = Selection.activeGameObject;

            Tilemap3D newlySelectedTilemap = selectedObject != null
                ? selectedObject.GetComponent<Tilemap3D>()
                : null;

            if (newlySelectedTilemap != tilemap &&
                (activeControlId != 0 || strokeUndoGroup >= 0))
            {
                FinishStroke();
            }

            if (newlySelectedTilemap != null)
            {
                tilemap = newlySelectedTilemap;
                UpdateKnownTilemapStateHash();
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

            Tilemap3D selectedTilemap =
                selectedObject.GetComponent<Tilemap3D>();

            if (selectedTilemap != null)
            {
                tilemap = selectedTilemap;
            }
        }

        private bool IsTilemapSelected()
        {
            return tilemap != null &&
                   Selection.activeGameObject == tilemap.gameObject;
        }

        #region Collision Build Status

        /// <summary>
        /// Detects Undo/Redo changes without rebuilding collision geometry.
        /// Unrelated Undo operations do not mark the Tilemap as dirty.
        /// </summary>
        private void OnUndoRedo()
        {
            if (tilemap == null)
            {
                return;
            }

            int currentHash = CalculateTilemapStateHash();

            if (currentHash != lastKnownTilemapStateHash)
            {
                MarkCollisionMeshesDirty();
            }

            UpdateKnownTilemapStateHash();

            Repaint();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Marks collision geometry as outdated without running the collider builder.
        /// </summary>
        private void MarkCollisionMeshesDirty()
        {
            if (tilemap == null)
            {
                return;
            }

            tilemap.MarkCollisionMeshesDirty();

            EditorUtility.SetDirty(tilemap);

            PrefabUtility.RecordPrefabInstancePropertyModifications(
                tilemap
            );

            EditorSceneManager.MarkSceneDirty(
                tilemap.gameObject.scene
            );

            UpdateKnownTilemapStateHash();

            Repaint();
        }

        /// <summary>
        /// Calculates a lightweight signature of tile data and placed transforms.
        /// Used to detect whether Undo/Redo modified this Tilemap.
        /// </summary>
        private int CalculateTilemapStateHash()
        {
            if (tilemap == null)
            {
                return 0;
            }

            unchecked
            {
                int hash = 17;

                hash = hash * 31 + tilemap.Cells.Count;

                foreach (Tilemap3DCell cell in tilemap.Cells)
                {
                    if (cell == null)
                    {
                        hash *= 31;
                        continue;
                    }

                    hash = hash * 31 + cell.position.GetHashCode();
                    hash = hash * 31 + cell.FootprintSize.GetHashCode();
                    hash = hash * 31 + cell.FootprintCenter.GetHashCode();
                    hash = hash * 31 + cell.RotationQuarterTurns;

                    hash = hash * 31 +
                        (cell.prefab != null
                            ? cell.prefab.GetHashCode()
                            : 0);

                    if (cell.instance != null)
                    {
                        Transform tileTransform = cell.instance.transform;

                        hash = hash * 31 +
                            tileTransform.localPosition.GetHashCode();

                        hash = hash * 31 +
                            tileTransform.localRotation.GetHashCode();

                        hash = hash * 31 +
                            tileTransform.localScale.GetHashCode();
                    }
                }

                return hash;
            }
        }

        private void UpdateKnownTilemapStateHash()
        {
            lastKnownTilemapStateHash = CalculateTilemapStateHash();
        }

        /// <summary>
        /// Runs the expensive collider builder only after explicit user confirmation.
        /// </summary>
        private void BuildCollisionMeshes()
        {
            if (tilemap == null)
            {
                return;
            }

            FinishStroke();

            try
            {
                Tilemap3DColliderBuilder.Rebuild(tilemap);

                tilemap.MarkCollisionMeshesBuilt();

                EditorUtility.SetDirty(tilemap);

                PrefabUtility.RecordPrefabInstancePropertyModifications(
                    tilemap
                );

                EditorSceneManager.MarkSceneDirty(
                    tilemap.gameObject.scene
                );

                UpdateKnownTilemapStateHash();

                Repaint();
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, tilemap);

                tilemap.MarkCollisionMeshesDirty();

                EditorUtility.SetDirty(tilemap);

                EditorSceneManager.MarkSceneDirty(
                    tilemap.gameObject.scene
                );
            }
        }

        /// <summary>
        /// Updates existing generated collider layers without rebuilding their meshes.
        /// </summary>
        private void ApplyGeneratedColliderLayer()
        {
            if (tilemap == null ||
                tilemap.GeneratedCollidersRoot == null)
            {
                return;
            }

            int targetLayer = tilemap.GeneratedColliderLayer;

            Transform[] generatedTransforms =
                tilemap.GeneratedCollidersRoot
                    .GetComponentsInChildren<Transform>(true);

            foreach (Transform generatedTransform in generatedTransforms)
            {
                if (generatedTransform == null)
                {
                    continue;
                }

                GameObject generatedObject = generatedTransform.gameObject;

                if (generatedObject.layer == targetLayer)
                {
                    continue;
                }

                Undo.RecordObject(
                    generatedObject,
                    "Change Generated Collider Layer"
                );

                generatedObject.layer = targetLayer;

                EditorUtility.SetDirty(generatedObject);
            }

            EditorSceneManager.MarkSceneDirty(
                tilemap.gameObject.scene
            );
        }

        #endregion

        #region Window GUI

        private void OnGUI()
        {
            EditorGUILayout.LabelField(
                "Tilemap 3D Editor",
                EditorStyles.boldLabel
            );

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
            EditorGUILayout.LabelField(
                "Target",
                EditorStyles.boldLabel
            );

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

                UpdateKnownTilemapStateHash();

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

        #endregion

        #region Palette

        private void DrawPalette()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.LabelField(
                "Tile Palette",
                EditorStyles.boldLabel
            );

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

            SerializedObject serializedPalette =
                new SerializedObject(palette);

            serializedPalette.Update();

            SerializedProperty prefabsProperty =
                serializedPalette.FindProperty("prefabs");

            showPaletteContents = EditorGUILayout.Foldout(
                showPaletteContents,
                "Edit Palette Contents",
                true
            );

            if (showPaletteContents)
            {
                EditorGUI.indentLevel++;

                EditorGUILayout.PropertyField(
                    prefabsProperty,
                    new GUIContent("Prefabs"),
                    true
                );

                EditorGUI.indentLevel--;
            }

            serializedPalette.ApplyModifiedProperties();

            EditorGUILayout.Space();

            DrawPaletteSelectionList();

            EditorGUILayout.EndVertical();
        }

        /// <summary>
        /// Displays Prefabs in a compact, text-only Inspector-style selection list.
        /// </summary>
        private void DrawPaletteSelectionList()
        {
            if (palette.Prefabs.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "No tiles have been added to this Palette. " +
                    "Expand Edit Palette Contents to add Prefabs.",
                    MessageType.Info
                );

                return;
            }

            EditorGUILayout.LabelField(
                "Select a Tile",
                EditorStyles.boldLabel
            );

            paletteScroll = EditorGUILayout.BeginScrollView(
                paletteScroll,
                GUILayout.MaxHeight(220f)
            );

            for (int i = 0; i < palette.Prefabs.Count; i++)
            {
                GameObject prefab = palette.Prefabs[i];

                if (prefab == null)
                {
                    continue;
                }

                bool isSelected = selectedPrefab == prefab;

                Vector2Int footprint = GetRotatedPrefabFootprint(
                    prefab,
                    activeRotationQuarterTurns
                );

                EditorGUILayout.BeginHorizontal();

                bool newSelection = GUILayout.Toggle(
                    isSelected,
                    prefab.name,
                    EditorStyles.radioButton,
                    GUILayout.ExpandWidth(true),
                    GUILayout.Height(EditorGUIUtility.singleLineHeight)
                );

                if (newSelection && !isSelected)
                {
                    SelectPrefab(prefab);
                }

                EditorGUILayout.LabelField(
                    $"{footprint.x} × {footprint.y}",
                    EditorStyles.miniLabel,
                    GUILayout.Width(55f)
                );

                EditorGUILayout.EndHorizontal();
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
                Vector2Int footprint = GetRotatedPrefabFootprint(
                    selectedPrefab,
                    activeRotationQuarterTurns
                );

                Vector2Int referenceCell = GetRotatedPrefabFootprintCenter(
                    selectedPrefab,
                    activeRotationQuarterTurns
                );

                EditorGUILayout.LabelField(
                    "Selected Footprint",
                    $"{footprint.x} × {footprint.y} cells"
                );

                EditorGUILayout.LabelField(
                    "Reference Cell",
                    $"({referenceCell.x}, {referenceCell.y})"
                );
            }
        }

        private void SelectPrefab(GameObject prefab)
        {
            if (prefab == null)
            {
                return;
            }

            FinishStroke();

            selectedPrefab = prefab;
            editMode = EditMode.Paint;

            Repaint();
            SceneView.RepaintAll();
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

            TilePalette3D newPalette =
                CreateInstance<TilePalette3D>();

            AssetDatabase.CreateAsset(newPalette, path);
            AssetDatabase.SaveAssets();

            palette = newPalette;
        }

        #endregion

        #region Tools

        private void DrawTools()
        {
            EditorGUILayout.LabelField(
                "Painting Tools",
                EditorStyles.boldLabel
            );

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

            if (editMode == EditMode.Paint &&
                selectedPrefab != null)
            {
                EditorGUI.BeginChangeCheck();

                int newRotation = EditorGUILayout.Popup(
                    "Tile Rotation",
                    activeRotationQuarterTurns,
                    new[] { "0°", "90°", "180°", "270°" }
                );

                if (EditorGUI.EndChangeCheck())
                {
                    FinishStroke();

                    activeRotationQuarterTurns = newRotation;

                    Repaint();
                    SceneView.RepaintAll();
                }
            }

            EditorGUI.BeginChangeCheck();

            string brushLabel = editMode == EditMode.Paint
                ? "Brush Size (Tiles X × Z)"
                : "Brush Size (Cells X × Z)";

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

            EditorGUILayout.LabelField(
                "Grid Settings",
                EditorStyles.boldLabel
            );

            int previousLevel = activeLevel;

            activeLevel = EditorGUILayout.IntField(
                "Active Level",
                activeLevel
            );

            if (activeLevel != previousLevel)
            {
                FinishStroke();
                SceneView.RepaintAll();
            }

            // Vertical spacing is fixed at one world unit per level.
            EditorGUILayout.LabelField(
                "Active Level Y",
                activeLevel.ToString("F2")
            );

            EditorGUILayout.Space();

            DrawCollisionTools();

            EditorGUILayout.Space();

            DrawClearAllButton();
        }

        private void DrawCollisionTools()
        {
            if (tilemap == null)
            {
                return;
            }

            EditorGUILayout.LabelField(
                "Collision",
                EditorStyles.boldLabel
            );

            if (tilemap.CollisionMeshesDirty)
            {
                EditorGUILayout.HelpBox(
                    "The course has changed. Build Collision Meshes to update its collision geometry.",
                    MessageType.Warning
                );
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "Collision meshes are up to date.",
                    MessageType.Info
                );
            }

            EditorGUI.BeginChangeCheck();

            bool useTilemapLayer = EditorGUILayout.Toggle(
                "Use Tilemap Layer",
                tilemap.UseTilemapLayerForGeneratedColliders
            );

            if (EditorGUI.EndChangeCheck())
            {
                FinishStroke();

                Undo.RecordObject(
                    tilemap,
                    "Change Generated Collider Layer"
                );

                tilemap.SetUseTilemapLayerForGeneratedColliders(
                    useTilemapLayer
                );

                PrefabUtility.RecordPrefabInstancePropertyModifications(tilemap);
                EditorUtility.SetDirty(tilemap);

                // Changing the GameObject layer does not require rebuilding geometry.
                ApplyGeneratedColliderLayer();

                EditorSceneManager.MarkSceneDirty(
                    tilemap.gameObject.scene
                );
            }

            using (new EditorGUI.DisabledScope(useTilemapLayer))
            {
                EditorGUI.BeginChangeCheck();

                int newLayer = EditorGUILayout.LayerField(
                    "Generated Collider Layer",
                    tilemap.CustomGeneratedColliderLayer
                );

                if (EditorGUI.EndChangeCheck())
                {
                    FinishStroke();

                    Undo.RecordObject(
                        tilemap,
                        "Change Generated Collider Layer"
                    );

                    tilemap.SetGeneratedColliderLayer(newLayer);

                    PrefabUtility.RecordPrefabInstancePropertyModifications(tilemap);
                    EditorUtility.SetDirty(tilemap);

                    // Apply the new layer to existing objects without rebuilding their meshes.
                    ApplyGeneratedColliderLayer();

                    EditorSceneManager.MarkSceneDirty(
                        tilemap.gameObject.scene
                    );
                }
            }

            if (GUILayout.Button("Build Collision Meshes"))
            {
                BuildCollisionMeshes();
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
                "Select a Prefab from the Palette list, then click or drag in the Scene View.\n\n" +
                "In Paint mode, Brush Size controls how many tile Prefabs are stamped along X and Z. " +
                "Tiles can be rotated in 90-degree increments.\n\n" +
                "In Erase mode, Brush Size is measured in individual cells.\n\n" +
                "The hovered cell is the reference point for the brush. The selected tile's Footprint Center " +
                "determines which occupied cell aligns with the cursor.\n\n" +
                "After modifying the course, use Build Collision Meshes to regenerate its collision geometry.",
                MessageType.Info
            );
        }

        #endregion

        #region Scene View Painting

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
                DrawGrid(
                    sceneView,
                    hasHoveredCell,
                    hoveredCell
                );
            }

            bool canEdit = editMode == EditMode.Erase ||
                           selectedPrefab != null;

            if (currentEvent.type == EventType.MouseMove)
            {
                sceneView.Repaint();
            }

            if (!canEdit)
            {
                return;
            }

            if (hasHoveredCell &&
                currentEvent.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(controlId);
            }

            // Start a single Undo group for one painting or erasing stroke.
            if (hasHoveredCell &&
                currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                !currentEvent.alt)
            {
                Undo.IncrementCurrentGroup();

                strokeUndoGroup = Undo.GetCurrentGroup();

                Undo.SetCurrentGroupName(
                    editMode == EditMode.Paint
                        ? "Paint Tiles"
                        : "Erase Tiles"
                );

                activeControlId = controlId;
                GUIUtility.hotControl = controlId;

                strokeOriginCell = hoveredCell;
                strokeBrushOrigin = GetCenteredBrushOrigin(hoveredCell);

                ApplyBrush(strokeBrushOrigin);

                lastPaintedCell = strokeBrushOrigin;

                currentEvent.Use();
                return;
            }

            // Continue painting while dragging.
            if (currentEvent.type == EventType.MouseDrag &&
                currentEvent.button == 0 &&
                activeControlId != 0 &&
                GUIUtility.hotControl == activeControlId)
            {
                if (hasHoveredCell)
                {
                    Vector3Int brushOrigin =
                        GetSnappedBrushOrigin(hoveredCell);

                    if (!lastPaintedCell.HasValue ||
                        lastPaintedCell.Value != brushOrigin)
                    {
                        ApplyBrush(brushOrigin);
                        lastPaintedCell = brushOrigin;
                    }
                }

                currentEvent.Use();
            }
        }

        private bool TryGetHoveredCell(
            Vector2 mousePosition,
            out Vector3Int cell)
        {
            cell = default;

            Vector3 planeOrigin = tilemap.transform.TransformPoint(
                new Vector3(
                    0f,
                    activeLevel * tilemap.LevelHeight,
                    0f
                )
            );

            Plane gridPlane = new Plane(
                tilemap.transform.up,
                planeOrigin
            );

            Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);

            if (!gridPlane.Raycast(ray, out float distance) ||
                distance < 0f)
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

        /// <summary>
        /// Draws the grid and brush boundary. No Prefab previews are rendered.
        /// </summary>
        private void DrawGrid(
            SceneView sceneView,
            bool hasHoveredCell,
            Vector3Int hoveredCell)
        {
            if (sceneView.camera == null)
            {
                return;
            }

            Vector2 size = tilemap.CellSize;

            Vector3 cameraLocalPosition =
                tilemap.transform.InverseTransformPoint(
                    sceneView.camera.transform.position
                );

            int centerX = Mathf.RoundToInt(cameraLocalPosition.x / size.x);
            int centerZ = Mathf.RoundToInt(cameraLocalPosition.z / size.y);

            float planeY = activeLevel * tilemap.LevelHeight;

            Matrix4x4 previousMatrix = Handles.matrix;
            Color previousColor = Handles.color;

            Handles.matrix = tilemap.transform.localToWorldMatrix;
            Handles.color = new Color(0.7f, 0.8f, 0.9f, 0.45f);

            for (int x = centerX - GridRadius;
                 x <= centerX + GridRadius;
                 x++)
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

            for (int z = centerZ - GridRadius;
                 z <= centerZ + GridRadius;
                 z++)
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
                Vector2Int brushFootprint = GetBrushSizeInCells();

                Vector3Int brushOrigin =
                    GetCenteredBrushOrigin(hoveredCell);

                if (activeControlId != 0 &&
                    GUIUtility.hotControl == activeControlId)
                {
                    brushOrigin = GetSnappedBrushOrigin(hoveredCell);
                }

                Vector3 bottomLeft = new Vector3(
                    (brushOrigin.x - 0.5f) * size.x,
                    planeY + 0.002f,
                    (brushOrigin.z - 0.5f) * size.y
                );

                Vector3 bottomRight = bottomLeft +
                    new Vector3(brushFootprint.x * size.x, 0f, 0f);

                Vector3 topRight = bottomLeft +
                    new Vector3(
                        brushFootprint.x * size.x,
                        0f,
                        brushFootprint.y * size.y
                    );

                Vector3 topLeft = bottomLeft +
                    new Vector3(0f, 0f, brushFootprint.y * size.y);

                Vector3[] brushCorners =
                {
                    bottomLeft,
                    bottomRight,
                    topRight,
                    topLeft
                };

                Color brushColor = editMode == EditMode.Paint
                    ? new Color(0.1f, 0.85f, 1f, 0.08f)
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

        #endregion

        #region Brush and Footprint

        private Vector2Int GetBrushSizeInCells()
        {
            if (editMode == EditMode.Paint && selectedPrefab != null)
            {
                Vector2Int footprint = GetRotatedPrefabFootprint(
                    selectedPrefab,
                    activeRotationQuarterTurns
                );

                return new Vector2Int(
                    footprint.x * brushSize.x,
                    footprint.y * brushSize.y
                );
            }

            return brushSize;
        }

        /// <summary>
        /// Aligns the selected tile's reference cell with the hovered Grid cell.
        /// </summary>
        private Vector3Int GetCenteredBrushOrigin(Vector3Int centerCell)
        {
            if (editMode == EditMode.Paint && selectedPrefab != null)
            {
                Vector2Int footprint = GetRotatedPrefabFootprint(
                    selectedPrefab,
                    activeRotationQuarterTurns
                );

                Vector2Int footprintCenter =
                    GetRotatedPrefabFootprintCenter(
                        selectedPrefab,
                        activeRotationQuarterTurns
                    );

                // For even brush counts, use the upper/right-middle tile as reference.
                int referenceTileIndexX = brushSize.x / 2;
                int referenceTileIndexZ = brushSize.y / 2;

                return new Vector3Int(
                    centerCell.x -
                    referenceTileIndexX * footprint.x -
                    footprintCenter.x,

                    centerCell.y,

                    centerCell.z -
                    referenceTileIndexZ * footprint.y -
                    footprintCenter.y
                );
            }

            return new Vector3Int(
                centerCell.x - brushSize.x / 2,
                centerCell.y,
                centerCell.z - brushSize.y / 2
            );
        }

        /// <summary>
        /// Snaps paint strokes to tile-footprint increments while preserving the centered start.
        /// Erase strokes remain cell-based.
        /// </summary>
        private Vector3Int GetSnappedBrushOrigin(Vector3Int hoveredCell)
        {
            if (editMode == EditMode.Erase || selectedPrefab == null)
            {
                return GetCenteredBrushOrigin(hoveredCell);
            }

            Vector2Int footprint = GetRotatedPrefabFootprint(
                selectedPrefab,
                activeRotationQuarterTurns
            );

            int offsetX = Mathf.RoundToInt(
                (hoveredCell.x - strokeOriginCell.x) / (float)footprint.x
            ) * footprint.x;

            int offsetZ = Mathf.RoundToInt(
                (hoveredCell.z - strokeOriginCell.z) / (float)footprint.y
            ) * footprint.y;

            return new Vector3Int(
                strokeBrushOrigin.x + offsetX,
                hoveredCell.y,
                strokeBrushOrigin.z + offsetZ
            );
        }

        private static Vector2Int GetBasePrefabFootprint(GameObject prefab)
        {
            if (prefab == null)
            {
                return Vector2Int.one;
            }

            Tilemap3DTile tileDefinition =
                prefab.GetComponent<Tilemap3DTile>();

            return tileDefinition != null
                ? tileDefinition.FootprintSize
                : Vector2Int.one;
        }

        private static Vector2Int GetRotatedPrefabFootprint(
            GameObject prefab,
            int rotationQuarterTurns)
        {
            Vector2Int footprint = GetBasePrefabFootprint(prefab);

            int normalizedRotation =
                ((rotationQuarterTurns % 4) + 4) % 4;

            return normalizedRotation % 2 == 0
                ? footprint
                : new Vector2Int(footprint.y, footprint.x);
        }

        private static Vector2Int GetRotatedPrefabFootprintCenter(
            GameObject prefab,
            int rotationQuarterTurns)
        {
            if (prefab == null)
            {
                return Vector2Int.zero;
            }

            Tilemap3DTile tileDefinition =
                prefab.GetComponent<Tilemap3DTile>();

            if (tileDefinition == null)
            {
                return Vector2Int.zero;
            }

            Vector2Int baseSize = tileDefinition.FootprintSize;
            Vector2Int baseCenter = tileDefinition.FootprintCenter;

            int normalizedRotation =
                ((rotationQuarterTurns % 4) + 4) % 4;

            switch (normalizedRotation)
            {
                case 1:
                    return new Vector2Int(
                        baseCenter.y,
                        baseSize.x - 1 - baseCenter.x
                    );

                case 2:
                    return new Vector2Int(
                        baseSize.x - 1 - baseCenter.x,
                        baseSize.y - 1 - baseCenter.y
                    );

                case 3:
                    return new Vector2Int(
                        baseSize.y - 1 - baseCenter.y,
                        baseCenter.x
                    );

                default:
                    return baseCenter;
            }
        }

        #endregion

        #region Tile Placement

        private void ApplyBrush(Vector3Int origin)
        {
            if (editMode == EditMode.Paint)
            {
                if (selectedPrefab == null)
                {
                    return;
                }

                Vector2Int footprint = GetRotatedPrefabFootprint(
                    selectedPrefab,
                    activeRotationQuarterTurns
                );

                Vector2Int footprintCenter =
                    GetRotatedPrefabFootprintCenter(
                        selectedPrefab,
                        activeRotationQuarterTurns
                    );

                for (int x = 0; x < brushSize.x; x++)
                {
                    for (int z = 0; z < brushSize.y; z++)
                    {
                        Vector3Int tileAnchor = new Vector3Int(
                            origin.x + x * footprint.x,
                            origin.y,
                            origin.z + z * footprint.y
                        );

                        PaintTile(
                            tileAnchor,
                            selectedPrefab,
                            footprint,
                            footprintCenter,
                            activeRotationQuarterTurns
                        );
                    }
                }

                return;
            }

            // Erase brush dimensions are measured in individual Grid cells.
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
            Vector2Int footprint,
            Vector2Int footprintCenter,
            int rotationQuarterTurns)
        {
            if (prefab == null)
            {
                return;
            }

            int tileAtCursor =
                tilemap.FindTileIndexAtPosition(anchorPosition);

            if (tileAtCursor >= 0)
            {
                Tilemap3DCell existingCell = tilemap.Cells[tileAtCursor];

                if (existingCell.prefab == prefab &&
                    existingCell.FootprintSize == footprint &&
                    existingCell.FootprintCenter == footprintCenter &&
                    existingCell.RotationQuarterTurns == rotationQuarterTurns &&
                    existingCell.instance != null)
                {
                    return;
                }
            }

            List<int> overlappingTileIndices =
                FindOverlappingTileIndices(anchorPosition, footprint);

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

            Undo.SetTransformParent(
                instance.transform,
                generatedRoot,
                "Parent Tile"
            );

            Undo.RecordObject(
                instance.transform,
                "Position Tile"
            );

            instance.transform.localPosition =
                tilemap.GetTileLocalPositionFromFootprintCenter(
                    anchorPosition,
                    footprintCenter
                );

            instance.transform.localRotation = Quaternion.Euler(
                0f,
                rotationQuarterTurns * 90f,
                0f
            );

            PrefabUtility.RecordPrefabInstancePropertyModifications(
                instance.transform
            );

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
                footprintSize = footprint,
                footprintCenter = footprintCenter,
                usesReferenceCellPlacement = true,
                rotationQuarterTurns = rotationQuarterTurns
            });

            EditorUtility.SetDirty(tilemap);
            MarkCollisionMeshesDirty();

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

                if (existingCell == null ||
                    existingCell.position.y != anchorPosition.y)
                {
                    continue;
                }

                Vector2Int existingFootprint = existingCell.FootprintSize;

                int existingMaxX =
                    existingCell.position.x + existingFootprint.x;

                int existingMaxZ =
                    existingCell.position.z + existingFootprint.y;

                bool overlapsX =
                    anchorPosition.x < existingMaxX &&
                    candidateMaxX > existingCell.position.x;

                bool overlapsZ =
                    anchorPosition.z < existingMaxZ &&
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

            EditorUtility.SetDirty(tilemap);
            MarkCollisionMeshesDirty();

            SceneView.RepaintAll();
        }

        private Transform GetOrCreateGeneratedRoot()
        {
            if (tilemap.GeneratedTilesRoot != null)
            {
                return tilemap.GeneratedTilesRoot;
            }

            GameObject root = new GameObject("Generated Tiles");

            Undo.RegisterCreatedObjectUndo(root, "Create Generated Tiles");

            Undo.SetTransformParent(
                root.transform,
                tilemap.transform,
                "Parent Generated Tiles"
            );

            Undo.RecordObject(root.transform, "Reset Root Transform");

            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            Undo.RecordObject(tilemap, "Assign Generated Root");

            tilemap.SetGeneratedTilesRoot(root.transform);

            EditorUtility.SetDirty(tilemap);

            return root.transform;
        }

        #endregion

        #region Clear All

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

            Transform generatedRoot = tilemap.GeneratedTilesRoot;

            HashSet<GameObject> trackedInstances =
                new HashSet<GameObject>();

            foreach (Tilemap3DCell cell in tilemap.Cells)
            {
                if (cell == null ||
                    cell.instance == null ||
                    !trackedInstances.Add(cell.instance))
                {
                    continue;
                }

                Undo.DestroyObjectImmediate(cell.instance);
            }

            // Also remove generated children not present in the serialized tile list.
            if (generatedRoot != null)
            {
                for (int i = generatedRoot.childCount - 1; i >= 0; i--)
                {
                    Undo.DestroyObjectImmediate(
                        generatedRoot.GetChild(i).gameObject
                    );
                }
            }

            tilemap.Cells.Clear();

            MarkCollisionMeshesDirty();

            EditorUtility.SetDirty(tilemap);
            Undo.CollapseUndoOperations(undoGroup);

            // Existing colliders are left untouched until Build Collision Meshes is clicked.
            SceneView.RepaintAll();
            Repaint();
        }

        #endregion

        #region Stroke and Cleanup

        /// <summary>
        /// Ends the current mouse stroke. It deliberately does not rebuild collision meshes.
        /// </summary>
        private void FinishStroke()
        {
            if (strokeUndoGroup >= 0)
            {
                Undo.CollapseUndoOperations(strokeUndoGroup);
                strokeUndoGroup = -1;
            }

            if (activeControlId != 0 &&
                GUIUtility.hotControl == activeControlId)
            {
                GUIUtility.hotControl = 0;
            }

            activeControlId = 0;
            lastPaintedCell = null;

            SceneView.RepaintAll();
        }

        #endregion
    }
}
