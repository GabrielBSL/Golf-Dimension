using System;
using System.Collections.Generic;
using UnityEngine;

namespace GolfD.Tilemap
{
    /// <summary>
    /// Stores the placement data for one tile instance. A tile can occupy multiple XZ grid cells,
    /// but it is represented by a single entry in the Tilemap3D cell list.
    /// </summary>
    [Serializable]
    public class Tilemap3DCell
    {
        public Vector3Int position;
        public GameObject prefab;
        public GameObject instance;

        [Tooltip("Number of grid cells occupied along X and Z.")]
        public Vector2Int footprintSize = Vector2Int.one;

        // Kept to preserve serialized data from earlier versions that cached source colliders.
        // The current collider builder uses TileCollisionSurface meshes instead.
        [HideInInspector]
        public List<Collider> sourceColliders = new List<Collider>();

        /// <summary>
        /// Returns a valid footprint, including for legacy cells serialized before this field existed.
        /// </summary>
        public Vector2Int FootprintSize => new Vector2Int(
            Mathf.Max(1, footprintSize.x),
            Mathf.Max(1, footprintSize.y)
        );
    }

    /// <summary>
    /// Stores tilemap settings, placed tile data, and references to generated scene objects.
    /// </summary>
    [DisallowMultipleComponent]
    public class Tilemap3D : MonoBehaviour
    {
        [Header("Grid Settings")]
        [SerializeField] private Vector2 cellSize = Vector2.one;

        [SerializeField, HideInInspector]
        private float levelHeight = 0.5f;

        [Header("Generated Data")]
        [SerializeField, HideInInspector]
        private Transform generatedTilesRoot;

        [SerializeField, HideInInspector]
        private Transform generatedCollidersRoot;

        [SerializeField, HideInInspector]
        private string colliderAssetGuid;

        [SerializeField, HideInInspector]
        private List<Tilemap3DCell> cells = new List<Tilemap3DCell>();

        public Vector2 CellSize => new Vector2(
            Mathf.Max(0.01f, cellSize.x),
            Mathf.Max(0.01f, cellSize.y)
        );

        public float LevelHeight => Mathf.Max(0.01f, levelHeight);
        public Transform GeneratedTilesRoot => generatedTilesRoot;
        public Transform GeneratedCollidersRoot => generatedCollidersRoot;
        public string ColliderAssetGuid => colliderAssetGuid;
        public List<Tilemap3DCell> Cells => cells;

        /// <summary>
        /// Converts a single grid-cell coordinate into the center of that cell in local space.
        /// </summary>
        public Vector3 GetCellLocalPosition(Vector3Int position)
        {
            Vector2 size = CellSize;

            return new Vector3(
                position.x * size.x,
                position.y * LevelHeight,
                position.z * size.y
            );
        }

        /// <summary>
        /// Returns the local position for a tile whose pivot is centered on its footprint.
        /// The tile position represents the minimum X/Z cell coordinate occupied by that tile.
        /// </summary>
        public Vector3 GetTileLocalPosition(Vector3Int anchorPosition, Vector2Int footprintSize)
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
                anchorPosition.y * LevelHeight,
                (anchorPosition.z + centerOffsetZ) * size.y
            );
        }

        /// <summary>
        /// Finds the tile that occupies a given grid cell. Returns -1 when the cell is empty.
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

        /// <summary>
        /// Legacy alias retained for existing editor scripts and integrations.
        /// It now resolves any occupied cell within a multi-cell tile footprint.
        /// </summary>
        public int FindCellIndex(Vector3Int position)
        {
            return FindTileIndexAtPosition(position);
        }

        public void SetLevelHeight(float value)
        {
            levelHeight = Mathf.Max(0.01f, value);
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
