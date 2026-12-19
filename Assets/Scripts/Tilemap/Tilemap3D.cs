
using System.Collections.Generic;
using UnityEngine;

namespace GolfD.Tilemap
{
    /// <summary>
    /// Stores the placement data for one tile instance.
    /// Footprint coordinates are stored after applying the tile's rotation.
    /// </summary>
    [System.Serializable]
    public class Tilemap3DCell
    {
        public Vector3Int position;
        public GameObject prefab;
        public GameObject instance;

        [Tooltip("Occupied grid cells along X and Z after applying the tile rotation.")]
        public Vector2Int footprintSize = Vector2Int.one;

        [Tooltip("Zero-based reference cell inside the tile footprint.")]
        public Vector2Int footprintCenter;

        [HideInInspector]
        public bool usesReferenceCellPlacement;

        [Range(0, 3)]
        [Tooltip("Rotation around the local Y axis in quarter turns: 0, 90, 180 or 270 degrees.")]
        public int rotationQuarterTurns;

        // Retained for serialized compatibility with older Tilemap versions.
        [HideInInspector]
        public List<Collider> sourceColliders = new List<Collider>();

        public Vector2Int FootprintSize => new Vector2Int(
            Mathf.Max(1, footprintSize.x),
            Mathf.Max(1, footprintSize.y)
        );

        public bool HasStoredFootprintCenter => usesReferenceCellPlacement;

        public Vector2Int FootprintCenter
        {
            get
            {
                Vector2Int size = FootprintSize;

                if (!HasStoredFootprintCenter)
                {
                    return new Vector2Int(
                        (size.x - 1) / 2,
                        (size.y - 1) / 2
                    );
                }

                return new Vector2Int(
                    Mathf.Clamp(footprintCenter.x, 0, size.x - 1),
                    Mathf.Clamp(footprintCenter.y, 0, size.y - 1)
                );
            }
        }

        public int RotationQuarterTurns =>
            ((rotationQuarterTurns % 4) + 4) % 4;

        public int RotationDegrees => RotationQuarterTurns * 90;
    }

    /// <summary>
    /// Stores grid settings, placed tiles, generated objects, and collision build status.
    /// Vertical spacing between levels is fixed at one world unit.
    /// </summary>
    [DisallowMultipleComponent]
    public class Tilemap3D : MonoBehaviour
    {
        private const float FixedLevelHeight = 1f;

        [Header("Grid Settings")]
        [SerializeField] private Vector2 cellSize = Vector2.one;

        [Header("Generated Collider Layer")]
        [SerializeField] private bool useTilemapLayerForGeneratedColliders = true;
        [SerializeField] private int generatedColliderLayer;

        [Header("Generated Data")]
        [SerializeField, HideInInspector] private Transform generatedTilesRoot;
        [SerializeField, HideInInspector] private Transform generatedCollidersRoot;
        [SerializeField, HideInInspector] private string colliderAssetGuid;

        [SerializeField, HideInInspector]
        private List<Tilemap3DCell> cells = new List<Tilemap3DCell>();

        [Header("Collision Build Status")]
        [SerializeField, HideInInspector]
        private bool collisionMeshesDirty = true;

        public Vector2 CellSize => new Vector2(
            Mathf.Max(0.01f, cellSize.x),
            Mathf.Max(0.01f, cellSize.y)
        );

        // Compatibility property. The vertical spacing is fixed and not configurable.
        public float LevelHeight => FixedLevelHeight;

        public Transform GeneratedTilesRoot => generatedTilesRoot;
        public Transform GeneratedCollidersRoot => generatedCollidersRoot;
        public string ColliderAssetGuid => colliderAssetGuid;
        public List<Tilemap3DCell> Cells => cells;

        public bool UseTilemapLayerForGeneratedColliders =>
            useTilemapLayerForGeneratedColliders;

        public int CustomGeneratedColliderLayer =>
            Mathf.Clamp(generatedColliderLayer, 0, 31);

        public int GeneratedColliderLayer =>
            useTilemapLayerForGeneratedColliders
                ? gameObject.layer
                : CustomGeneratedColliderLayer;

        /// <summary>
        /// True when tile placement has changed since the last collision mesh build.
        /// </summary>
        public bool CollisionMeshesDirty => collisionMeshesDirty;

        /// <summary>
        /// Marks generated collision geometry as outdated.
        /// </summary>
        public void MarkCollisionMeshesDirty()
        {
            collisionMeshesDirty = true;
        }

        /// <summary>
        /// Marks generated collision geometry as up to date after a successful build.
        /// </summary>
        public void MarkCollisionMeshesBuilt()
        {
            collisionMeshesDirty = false;
        }

        /// <summary>
        /// Converts grid coordinates to the local-space center of a single cell.
        /// </summary>
        public Vector3 GetCellLocalPosition(Vector3Int position)
        {
            Vector2 size = CellSize;

            return new Vector3(
                position.x * size.x,
                position.y * FixedLevelHeight,
                position.z * size.y
            );
        }

        /// <summary>
        /// Legacy placement method. Positions a tile at the geometric center of its footprint.
        /// </summary>
        public Vector3 GetTileLocalPosition(
            Vector3Int anchorPosition,
            Vector2Int footprintSize)
        {
            Vector2 size = CellSize;

            Vector2Int footprint = new Vector2Int(
                Mathf.Max(1, footprintSize.x),
                Mathf.Max(1, footprintSize.y)
            );

            float centerOffsetX = (footprint.x - 1) * 0.5f;
            float centerOffsetZ = (footprint.y - 1) * 0.5f;

            return new Vector3(
                (anchorPosition.x + centerOffsetX) * size.x,
                anchorPosition.y * FixedLevelHeight,
                (anchorPosition.z + centerOffsetZ) * size.y
            );
        }

        /// <summary>
        /// Positions the Prefab root at the center of its configured reference cell.
        /// </summary>
        public Vector3 GetTileLocalPositionFromFootprintCenter(
            Vector3Int anchorPosition,
            Vector2Int footprintCenter)
        {
            Vector2 size = CellSize;

            return new Vector3(
                (anchorPosition.x + footprintCenter.x) * size.x,
                anchorPosition.y * FixedLevelHeight,
                (anchorPosition.z + footprintCenter.y) * size.y
            );
        }

        /// <summary>
        /// Finds the tile occupying a grid cell. Returns -1 when the cell is empty.
        /// </summary>
        public int FindTileIndexAtPosition(Vector3Int position)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                Tilemap3DCell cell = cells[i];

                if (cell == null || cell.position.y != position.y)
                {
                    continue;
                }

                Vector2Int footprint = cell.FootprintSize;

                bool insideX = position.x >= cell.position.x &&
                               position.x < cell.position.x + footprint.x;

                bool insideZ = position.z >= cell.position.z &&
                               position.z < cell.position.z + footprint.y;

                if (insideX && insideZ)
                {
                    return i;
                }
            }

            return -1;
        }

        // Legacy alias retained for integrations using the previous method name.
        public int FindCellIndex(Vector3Int position)
        {
            return FindTileIndexAtPosition(position);
        }

        public void SetUseTilemapLayerForGeneratedColliders(bool value)
        {
            useTilemapLayerForGeneratedColliders = value;
        }

        public void SetGeneratedColliderLayer(int value)
        {
            generatedColliderLayer = Mathf.Clamp(value, 0, 31);
        }

        public void SetGeneratedTilesRoot(Transform root)
        {
            generatedTilesRoot = root;
        }

        public void SetGeneratedCollidersRoot(Transform root)
        {
            generatedCollidersRoot = root;
        }

        public void SetColliderAssetGuid(string value)
        {
            colliderAssetGuid = value;
        }
    }
}
