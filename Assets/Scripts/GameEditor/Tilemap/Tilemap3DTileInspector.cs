
using GolfD.Tilemap;
using UnityEditor;
using UnityEngine;

namespace GolfD.GameEditor.Tilemap
{
    /// <summary>
    /// Displays automatic or manual footprint configuration
    /// and the detected ramp connection information.
    /// </summary>
    [CustomEditor(typeof(Tilemap3DTile))]
    [CanEditMultipleObjects]
    public class Tilemap3DTileInspector : Editor
    {
        private SerializedProperty autoDetectFootprintProperty;
        private SerializedProperty autoFootprintCellSizeProperty;
        private SerializedProperty footprintSizeProperty;
        private SerializedProperty footprintCenterProperty;
        private SerializedProperty isRampProperty;
        private SerializedProperty collisionCollidersProperty;

        private void OnEnable()
        {
            autoDetectFootprintProperty =
                serializedObject.FindProperty("autoDetectFootprint");

            autoFootprintCellSizeProperty =
                serializedObject.FindProperty("autoFootprintCellSize");

            footprintSizeProperty =
                serializedObject.FindProperty("footprintSize");

            footprintCenterProperty =
                serializedObject.FindProperty("footprintCenter");

            isRampProperty =
                serializedObject.FindProperty("isRamp");

            collisionCollidersProperty =
                serializedObject.FindProperty("collisionColliders");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawFootprintSettings();

            EditorGUILayout.Space();

            DrawRampSettings();

            EditorGUILayout.Space();

            DrawCollisionSettings();

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawFootprintSettings()
        {
            EditorGUILayout.LabelField(
                "Grid Footprint",
                EditorStyles.boldLabel
            );

            EditorGUILayout.PropertyField(
                autoDetectFootprintProperty,
                new GUIContent("Auto Detect Footprint")
            );

            if (autoDetectFootprintProperty.boolValue)
            {
                EditorGUILayout.PropertyField(
                    autoFootprintCellSizeProperty,
                    new GUIContent(
                        "Grid Cell Size",
                        "Physical dimensions of one Grid cell. Must match the Tilemap Cell Size."
                    )
                );

                EditorGUILayout.HelpBox(
                    "Automatic detection measures the tile's scaled Renderer bounds " +
                    "and converts those dimensions into Grid cells using Grid Cell Size.\n\n" +
                    "For a standard 1x1 Grid, use (1, 1).",
                    MessageType.Info
                );

                if (targets.Length == 1)
                {
                    Tilemap3DTile tile = (Tilemap3DTile)target;

                    tile.GetFootprintData(
                        tile.AutoFootprintCellSize,
                        out Vector2Int detectedSize,
                        out Vector2Int detectedCenter
                    );

                    EditorGUILayout.LabelField(
                        "Detected Footprint",
                        $"{detectedSize.x} × {detectedSize.y}"
                    );

                    EditorGUILayout.LabelField(
                        "Detected Center",
                        $"({detectedCenter.x}, {detectedCenter.y})"
                    );
                }
            }
            else
            {
                EditorGUILayout.PropertyField(
                    footprintSizeProperty,
                    new GUIContent("Footprint Size")
                );

                EditorGUILayout.PropertyField(
                    footprintCenterProperty,
                    new GUIContent("Footprint Center")
                );

                EditorGUILayout.HelpBox(
                    "The Prefab root pivot must be positioned at the center " +
                    "of the cell selected by Footprint Center.",
                    MessageType.Info
                );
            }
        }

        private void DrawRampSettings()
        {
            EditorGUILayout.LabelField(
                "Ramp Connection",
                EditorStyles.boldLabel
            );

            EditorGUILayout.PropertyField(
                isRampProperty,
                new GUIContent("Is Ramp")
            );

            if (!isRampProperty.boolValue)
            {
                return;
            }

            if (targets.Length == 1)
            {
                Tilemap3DTile tile = (Tilemap3DTile)target;

                if (tile.HasDetectedRampDirection)
                {
                    EditorGUILayout.LabelField(
                        "Detected Uphill Direction",
                        tile.RampRiseDirection.ToString()
                    );

                    EditorGUILayout.LabelField(
                        "Rise Levels",
                        "1"
                    );
                }
                else
                {
                    EditorGUILayout.HelpBox(
                        "No uphill direction was detected. Assign a sloped BoxCollider " +
                        "or readable MeshCollider to Collision Colliders.",
                        MessageType.Warning
                    );
                }
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "The uphill direction is inferred from the collision geometry. " +
                    "Every ramp connects exactly one level.",
                    MessageType.Info
                );
            }
        }

        private void DrawCollisionSettings()
        {
            EditorGUILayout.LabelField(
                "Collision Sources",
                EditorStyles.boldLabel
            );

            EditorGUILayout.PropertyField(
                collisionCollidersProperty,
                new GUIContent("Collision Colliders"),
                true
            );
        }
    }
}
