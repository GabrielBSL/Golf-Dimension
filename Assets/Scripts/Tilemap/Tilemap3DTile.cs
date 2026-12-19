
using System;
using System.Collections.Generic;
using UnityEngine;

namespace GolfD.Tilemap
{
    public enum Tilemap3DRampDirection
    {
        PositiveX,
        NegativeX,
        PositiveZ,
        NegativeZ
    }

    /// <summary>
    /// Defines a tile's footprint, optional ramp behavior, and collision sources.
    /// </summary>
    [DisallowMultipleComponent]
    public class Tilemap3DTile : MonoBehaviour
    {
        [Serializable]
        private class ColliderSourceState
        {
            public Collider collider;
            public bool originalEnabled;
        }

        private const float BoundsTolerance = 0.0001f;
        private const float MinimumUpwardNormalDot = 0.001f;
        private const float MaximumFlatNormalDot = 0.9995f;
        private const float GizmoPaddingPerSide = 0.05f;

        [Header("Grid Footprint")]
        [SerializeField]
        [Tooltip(
            "Automatically calculates the footprint from all child Renderers. " +
            "Disable this to define Footprint Size and Footprint Center manually.")]
        private bool autoDetectFootprint = true;

        [SerializeField]
        [Tooltip(
            "Dimensions of one Grid cell. Keep this equal to the Cell Size configured on the Tilemap.")]
        private Vector2 autoFootprintCellSize = Vector2.one;

        [SerializeField, HideInInspector]
        private Vector2Int footprintSize = Vector2Int.one;

        [SerializeField, HideInInspector]
        private Vector2Int footprintCenter;

        [Header("Ramp Connection")]
        [SerializeField]
        [Tooltip(
            "Marks this tile as a ramp. The uphill direction is inferred from its selected sloped collision geometry.")]
        private bool isRamp;

        [Header("Collision Sources")]
        [SerializeField]
        [Tooltip(
            "Assign child colliders that contribute to the combined Tilemap collision mesh.")]
        private List<Collider> collisionColliders = new List<Collider>();

        [SerializeField, HideInInspector]
        private List<ColliderSourceState> colliderSourceStates =
            new List<ColliderSourceState>();

        [NonSerialized] private bool rampCacheValid;
        [NonSerialized] private bool cachedRampDirectionValid;
        [NonSerialized] private Tilemap3DRampDirection cachedRampDirection;

        public bool AutoDetectFootprint => autoDetectFootprint;

        public Vector2 AutoFootprintCellSize =>
            GetValidCellSize(autoFootprintCellSize);

        public IReadOnlyList<Collider> CollisionColliders =>
            collisionColliders;

        public Vector2Int FootprintSize
        {
            get
            {
                GetFootprintData(
                    AutoFootprintCellSize,
                    out Vector2Int size,
                    out _
                );

                return size;
            }
        }

        public Vector2Int FootprintCenter
        {
            get
            {
                GetFootprintData(
                    AutoFootprintCellSize,
                    out _,
                    out Vector2Int center
                );

                return center;
            }
        }

        public bool IsRamp => isRamp && HasDetectedRampDirection;

        public bool HasDetectedRampDirection
        {
            get
            {
                EnsureRampDirectionCache();
                return cachedRampDirectionValid;
            }
        }

        public Tilemap3DRampDirection RampRiseDirection
        {
            get
            {
                EnsureRampDirectionCache();
                return cachedRampDirection;
            }
        }

        public int RampRiseLevels => 1;

        private void OnValidate()
        {
            autoFootprintCellSize = GetValidCellSize(
                autoFootprintCellSize
            );

            footprintSize.x = Mathf.Max(1, footprintSize.x);
            footprintSize.y = Mathf.Max(1, footprintSize.y);

            footprintCenter.x = Mathf.Clamp(
                footprintCenter.x,
                0,
                footprintSize.x - 1
            );

            footprintCenter.y = Mathf.Clamp(
                footprintCenter.y,
                0,
                footprintSize.y - 1
            );

            if (collisionColliders == null)
            {
                collisionColliders = new List<Collider>();
            }

            if (colliderSourceStates == null)
            {
                colliderSourceStates = new List<ColliderSourceState>();
            }

            InvalidateRampDirectionCache();
        }

        #region Footprint Detection

        public void GetFootprintData(
            Vector2 gridCellSize,
            out Vector2Int size,
            out Vector2Int center)
        {
            if (!autoDetectFootprint)
            {
                size = new Vector2Int(
                    Mathf.Max(1, footprintSize.x),
                    Mathf.Max(1, footprintSize.y)
                );

                center = new Vector2Int(
                    Mathf.Clamp(footprintCenter.x, 0, size.x - 1),
                    Mathf.Clamp(footprintCenter.y, 0, size.y - 1)
                );

                return;
            }

            gridCellSize = GetValidCellSize(gridCellSize);

            if (!TryGetCombinedRendererBoundsLocal(out Bounds rendererBounds))
            {
                size = Vector2Int.one;
                center = Vector2Int.zero;
                return;
            }

            // Calculate occupied cells using the physical Renderer dimensions.
            float widthInCells =
                rendererBounds.size.x / gridCellSize.x;

            float depthInCells =
                rendererBounds.size.z / gridCellSize.y;

            size = new Vector2Int(
                Mathf.Max(
                    1,
                    Mathf.CeilToInt(widthInCells - BoundsTolerance)
                ),
                Mathf.Max(
                    1,
                    Mathf.CeilToInt(depthInCells - BoundsTolerance)
                )
            );

            // Determine the reference cell aligned with the root pivot.
            int minimumCellX = Mathf.FloorToInt(
                rendererBounds.min.x / gridCellSize.x + 0.5f + BoundsTolerance
            );

            int minimumCellZ = Mathf.FloorToInt(
                rendererBounds.min.z / gridCellSize.y + 0.5f + BoundsTolerance
            );

            center = new Vector2Int(
                Mathf.Clamp(-minimumCellX, 0, size.x - 1),
                Mathf.Clamp(-minimumCellZ, 0, size.y - 1)
            );
        }

        private bool TryGetCombinedRendererBoundsLocal(
            out Bounds combinedBounds)
        {
            combinedBounds = default;

            Renderer[] renderers =
                GetComponentsInChildren<Renderer>(true);

            bool hasBounds = false;

            Matrix4x4 worldToTile = transform.worldToLocalMatrix;

            // Restore root scale because worldToLocalMatrix cancels it.
            Matrix4x4 rootScaleMatrix =
                Matrix4x4.Scale(transform.localScale);

            foreach (Renderer childRenderer in renderers)
            {
                if (childRenderer == null)
                {
                    continue;
                }

                Bounds localBounds = childRenderer.localBounds;

                Matrix4x4 rendererToTile =
                    rootScaleMatrix *
                    worldToTile *
                    childRenderer.transform.localToWorldMatrix;

                // Transform all eight corners to account for rotated children.
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 localCorner = new Vector3(
                        (corner & 1) == 0
                            ? localBounds.min.x
                            : localBounds.max.x,

                        (corner & 2) == 0
                            ? localBounds.min.y
                            : localBounds.max.y,

                        (corner & 4) == 0
                            ? localBounds.min.z
                            : localBounds.max.z
                    );

                    Vector3 tileLocalCorner =
                        rendererToTile.MultiplyPoint3x4(localCorner);

                    if (!hasBounds)
                    {
                        combinedBounds = new Bounds(
                            tileLocalCorner,
                            Vector3.zero
                        );

                        hasBounds = true;
                    }
                    else
                    {
                        combinedBounds.Encapsulate(tileLocalCorner);
                    }
                }
            }

            return hasBounds;
        }

        private static Vector2 GetValidCellSize(Vector2 cellSize)
        {
            return new Vector2(
                Mathf.Max(0.01f, Mathf.Abs(cellSize.x)),
                Mathf.Max(0.01f, Mathf.Abs(cellSize.y))
            );
        }

        #endregion

        #region Footprint Gizmo

        /// <summary>
        /// Draws the footprint beneath the tile while editing its Prefab.
        /// Automatically detected footprints are centered on Renderer bounds,
        /// avoiding half-cell offsets for even footprint dimensions.
        /// </summary>
        private void OnDrawGizmosSelected()
        {
            if (Application.isPlaying ||
                GetComponentInParent<Tilemap3D>() != null)
            {
                return;
            }

            GetFootprintData(
                AutoFootprintCellSize,
                out Vector2Int size,
                out Vector2Int center
            );

            if (!TryGetCombinedRendererBoundsLocal(out Bounds rendererBounds))
            {
                return;
            }

            float baseY = rendererBounds.min.y - 0.01f;

            Vector2 cellSize = AutoFootprintCellSize;

            float minX;
            float maxX;
            float minZ;
            float maxZ;

            if (autoDetectFootprint)
            {
                // Center the automatic footprint on the actual geometry bounds.
                // This is important for even dimensions such as 2x1, 4x2 or 6x6.
                Vector3 boundsCenter = rendererBounds.center;

                float halfWidth = size.x * cellSize.x * 0.5f;
                float halfDepth = size.y * cellSize.y * 0.5f;

                minX = boundsCenter.x - halfWidth;
                maxX = boundsCenter.x + halfWidth;

                minZ = boundsCenter.z - halfDepth;
                maxZ = boundsCenter.z + halfDepth;
            }
            else
            {
                // Manual mode continues to use the configured reference cell.
                minX = (-center.x - 0.5f) * cellSize.x;
                maxX = (size.x - center.x - 0.5f) * cellSize.x;

                minZ = (-center.y - 0.5f) * cellSize.y;
                maxZ = (size.y - center.y - 0.5f) * cellSize.y;
            }

            float paddingX = cellSize.x * GizmoPaddingPerSide;
            float paddingZ = cellSize.y * GizmoPaddingPerSide;

            minX -= paddingX;
            maxX += paddingX;

            minZ -= paddingZ;
            maxZ += paddingZ;

            Vector3 bottomLeft = new Vector3(minX, baseY, minZ);
            Vector3 bottomRight = new Vector3(maxX, baseY, minZ);
            Vector3 topRight = new Vector3(maxX, baseY, maxZ);
            Vector3 topLeft = new Vector3(minX, baseY, maxZ);

            Matrix4x4 previousMatrix = Gizmos.matrix;
            Color previousColor = Gizmos.color;

            // Prevent root scale from being applied twice.
            Gizmos.matrix = GetFootprintGizmoMatrix();

            Gizmos.color = new Color(1f, 0.72f, 0.12f, 0.95f);

            Gizmos.DrawLine(bottomLeft, bottomRight);
            Gizmos.DrawLine(bottomRight, topRight);
            Gizmos.DrawLine(topRight, topLeft);
            Gizmos.DrawLine(topLeft, bottomLeft);

            Gizmos.matrix = previousMatrix;
            Gizmos.color = previousColor;
        }

        /// <summary>
        /// Preserves Prefab position and rotation while removing root scale.
        /// </summary>
        private Matrix4x4 GetFootprintGizmoMatrix()
        {
            Vector3 localScale = transform.localScale;

            Vector3 inverseScale = new Vector3(
                GetSafeInverseScale(localScale.x),
                GetSafeInverseScale(localScale.y),
                GetSafeInverseScale(localScale.z)
            );

            return transform.localToWorldMatrix *
                   Matrix4x4.Scale(inverseScale);
        }

        private static float GetSafeInverseScale(float scale)
        {
            return Mathf.Abs(scale) > 0.0001f
                ? 1f / scale
                : 0f;
        }

        #endregion

        #region Ramp Direction Detection

        public void InvalidateRampDirectionCache()
        {
            rampCacheValid = false;
        }

        private void EnsureRampDirectionCache()
        {
            if (rampCacheValid)
            {
                return;
            }

            rampCacheValid = true;

            cachedRampDirectionValid =
                TryCalculateRampRiseDirection(out cachedRampDirection);
        }

        private bool TryCalculateRampRiseDirection(
            out Tilemap3DRampDirection direction)
        {
            direction = Tilemap3DRampDirection.PositiveZ;

            List<Vector3> slopedVertices = new List<Vector3>();
            Matrix4x4 worldToTile = transform.worldToLocalMatrix;

            if (collisionColliders == null || collisionColliders.Count == 0)
            {
                TileCollisionSurface[] legacySurfaces =
                    GetComponentsInChildren<TileCollisionSurface>(true);

                foreach (TileCollisionSurface surface in legacySurfaces)
                {
                    if (surface == null ||
                        !surface.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Matrix4x4 surfaceToTile =
                        worldToTile * surface.transform.localToWorldMatrix;

                    AppendSlopedUpwardMeshVertices(
                        surface.CollisionMesh,
                        surfaceToTile,
                        slopedVertices
                    );
                }

                return TryGetRampDirectionFromVertices(
                    slopedVertices,
                    out direction
                );
            }

            foreach (Collider sourceCollider in collisionColliders)
            {
                if (sourceCollider == null ||
                    !sourceCollider.gameObject.activeInHierarchy ||
                    sourceCollider.isTrigger)
                {
                    continue;
                }

                Matrix4x4 colliderToTile =
                    worldToTile * sourceCollider.transform.localToWorldMatrix;

                if (sourceCollider is MeshCollider meshCollider &&
                    meshCollider.sharedMesh != null)
                {
                    AppendSlopedUpwardMeshVertices(
                        meshCollider.sharedMesh,
                        colliderToTile,
                        slopedVertices
                    );
                }
                else if (sourceCollider is BoxCollider boxCollider)
                {
                    AppendSlopedBoxTopVertices(
                        boxCollider,
                        colliderToTile,
                        slopedVertices
                    );
                }
            }

            return TryGetRampDirectionFromVertices(
                slopedVertices,
                out direction
            );
        }

        private bool TryGetRampDirectionFromVertices(
            List<Vector3> slopedVertices,
            out Tilemap3DRampDirection direction)
        {
            direction = Tilemap3DRampDirection.PositiveZ;

            if (slopedVertices == null || slopedVertices.Count < 3)
            {
                return false;
            }

            float minimumY = float.PositiveInfinity;
            float maximumY = float.NegativeInfinity;

            foreach (Vector3 vertex in slopedVertices)
            {
                minimumY = Mathf.Min(minimumY, vertex.y);
                maximumY = Mathf.Max(maximumY, vertex.y);
            }

            float rise = maximumY - minimumY;

            if (rise < 0.001f)
            {
                return false;
            }

            float heightTolerance = Mathf.Max(0.001f, rise * 0.08f);

            Vector2 lowEdgeCenter = Vector2.zero;
            Vector2 highEdgeCenter = Vector2.zero;

            int lowVertexCount = 0;
            int highVertexCount = 0;

            foreach (Vector3 vertex in slopedVertices)
            {
                if (vertex.y <= minimumY + heightTolerance)
                {
                    lowEdgeCenter += new Vector2(vertex.x, vertex.z);
                    lowVertexCount++;
                }

                if (vertex.y >= maximumY - heightTolerance)
                {
                    highEdgeCenter += new Vector2(vertex.x, vertex.z);
                    highVertexCount++;
                }
            }

            if (lowVertexCount == 0 || highVertexCount == 0)
            {
                return false;
            }

            lowEdgeCenter /= lowVertexCount;
            highEdgeCenter /= highVertexCount;

            Vector2 uphillVector = highEdgeCenter - lowEdgeCenter;

            if (uphillVector.sqrMagnitude < 0.000001f)
            {
                return false;
            }

            if (Mathf.Abs(uphillVector.x) >= Mathf.Abs(uphillVector.y))
            {
                direction = uphillVector.x >= 0f
                    ? Tilemap3DRampDirection.PositiveX
                    : Tilemap3DRampDirection.NegativeX;
            }
            else
            {
                direction = uphillVector.y >= 0f
                    ? Tilemap3DRampDirection.PositiveZ
                    : Tilemap3DRampDirection.NegativeZ;
            }

            return true;
        }

        private static void AppendSlopedBoxTopVertices(
            BoxCollider boxCollider,
            Matrix4x4 colliderToTile,
            List<Vector3> vertices)
        {
            Vector3 halfSize = boxCollider.size * 0.5f;
            Vector3 center = boxCollider.center;

            Vector3 p0 = colliderToTile.MultiplyPoint3x4(
                center + new Vector3(-halfSize.x, halfSize.y, -halfSize.z)
            );

            Vector3 p1 = colliderToTile.MultiplyPoint3x4(
                center + new Vector3(-halfSize.x, halfSize.y, halfSize.z)
            );

            Vector3 p2 = colliderToTile.MultiplyPoint3x4(
                center + new Vector3(halfSize.x, halfSize.y, halfSize.z)
            );

            Vector3 p3 = colliderToTile.MultiplyPoint3x4(
                center + new Vector3(halfSize.x, halfSize.y, -halfSize.z)
            );

            AppendSlopedTriangleVertices(p0, p1, p2, vertices);
            AppendSlopedTriangleVertices(p0, p2, p3, vertices);
        }

        private static void AppendSlopedUpwardMeshVertices(
            Mesh sourceMesh,
            Matrix4x4 sourceToTile,
            List<Vector3> vertices)
        {
            if (sourceMesh == null ||
                sourceMesh.subMeshCount == 0 ||
                !sourceMesh.isReadable)
            {
                return;
            }

            List<Vector3> sourceVertices = new List<Vector3>();
            sourceMesh.GetVertices(sourceVertices);

            for (int subMeshIndex = 0;
                 subMeshIndex < sourceMesh.subMeshCount;
                 subMeshIndex++)
            {
                int[] sourceTriangles =
                    sourceMesh.GetTriangles(subMeshIndex);

                for (int i = 0; i + 2 < sourceTriangles.Length; i += 3)
                {
                    int index0 = sourceTriangles[i];
                    int index1 = sourceTriangles[i + 1];
                    int index2 = sourceTriangles[i + 2];

                    if (index0 >= sourceVertices.Count ||
                        index1 >= sourceVertices.Count ||
                        index2 >= sourceVertices.Count)
                    {
                        continue;
                    }

                    Vector3 p0 = sourceToTile.MultiplyPoint3x4(
                        sourceVertices[index0]
                    );

                    Vector3 p1 = sourceToTile.MultiplyPoint3x4(
                        sourceVertices[index1]
                    );

                    Vector3 p2 = sourceToTile.MultiplyPoint3x4(
                        sourceVertices[index2]
                    );

                    AppendSlopedTriangleVertices(p0, p1, p2, vertices);
                }
            }
        }

        private static void AppendSlopedTriangleVertices(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            List<Vector3> vertices)
        {
            Vector3 normal = Vector3.Cross(p1 - p0, p2 - p0);

            if (normal.sqrMagnitude < 0.00000001f)
            {
                return;
            }

            float upwardDot = Vector3.Dot(normal.normalized, Vector3.up);

            if (upwardDot <= MinimumUpwardNormalDot ||
                upwardDot >= MaximumFlatNormalDot)
            {
                return;
            }

            vertices.Add(p0);
            vertices.Add(p1);
            vertices.Add(p2);
        }

        #endregion

        #region Collision Source State

        public void SynchronizeCollisionSourceStates()
        {
            InvalidateRampDirectionCache();

            if (collisionColliders == null)
            {
                collisionColliders = new List<Collider>();
            }

            if (colliderSourceStates == null)
            {
                colliderSourceStates = new List<ColliderSourceState>();
            }

            for (int i = colliderSourceStates.Count - 1; i >= 0; i--)
            {
                ColliderSourceState state = colliderSourceStates[i];

                if (state == null || state.collider == null)
                {
                    colliderSourceStates.RemoveAt(i);
                    continue;
                }

                if (!collisionColliders.Contains(state.collider))
                {
                    state.collider.enabled = state.originalEnabled;
                    colliderSourceStates.RemoveAt(i);
                }
            }

            foreach (Collider sourceCollider in collisionColliders)
            {
                if (sourceCollider == null)
                {
                    continue;
                }

                ColliderSourceState state =
                    FindColliderSourceState(sourceCollider);

                if (state == null)
                {
                    state = new ColliderSourceState
                    {
                        collider = sourceCollider,
                        originalEnabled = sourceCollider.enabled
                    };

                    colliderSourceStates.Add(state);
                }

                sourceCollider.enabled = state.originalEnabled;
            }
        }

        public void DisableBakedSourceCollider(Collider sourceCollider)
        {
            if (sourceCollider == null)
            {
                return;
            }

            if (FindColliderSourceState(sourceCollider) == null)
            {
                colliderSourceStates.Add(new ColliderSourceState
                {
                    collider = sourceCollider,
                    originalEnabled = sourceCollider.enabled
                });
            }

            sourceCollider.enabled = false;
        }

        private ColliderSourceState FindColliderSourceState(
            Collider sourceCollider)
        {
            for (int i = 0; i < colliderSourceStates.Count; i++)
            {
                ColliderSourceState state = colliderSourceStates[i];

                if (state != null && state.collider == sourceCollider)
                {
                    return state;
                }
            }

            return null;
        }

        #endregion
    }
}
