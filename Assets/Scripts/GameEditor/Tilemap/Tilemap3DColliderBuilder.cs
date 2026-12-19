using System;
using System.Collections.Generic;
using GolfD.Tilemap;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace GolfD.GameEditor.Tilemap
{
    /// <summary>
    /// Builds one static MeshCollider for each connected group of tiles. Normal tiles connect
    /// across same-level edges, while ramp tiles connect only through their lower edge and
    /// their configured upper landing edge.
    /// </summary>
    public static class Tilemap3DColliderBuilder
    {
        private const string GeneratedFolderRoot = "Assets/GeneratedTilemap3DColliders";
        private const float MinimumUpwardNormalDot = 0.001f;

        /// <summary>
        /// Rebuilds the combined collision surfaces from the current Tilemap contents.
        /// </summary>
        public static void Rebuild(Tilemap3D tilemap)
        {
            if (tilemap == null)
            {
                return;
            }

            SynchronizeTileCollisionSources(tilemap);

            string assetFolder = GetOrCreateAssetFolder(tilemap);
            ClearGeneratedColliderObjects(tilemap);
            DeleteGeneratedMeshAssets(assetFolder);

            List<List<Tilemap3DCell>> islands = FindConnectedIslands(tilemap);

            if (islands.Count == 0)
            {
                AssetDatabase.SaveAssets();
                EditorUtility.SetDirty(tilemap);
                SceneView.RepaintAll();
                return;
            }

            Transform colliderRoot = CreateColliderRoot(tilemap);
            int generatedIslandCount = 0;
            HashSet<Collider> sourceCollidersToDisable = new HashSet<Collider>();

            for (int i = 0; i < islands.Count; i++)
            {
                HashSet<Collider> islandSourceColliders = new HashSet<Collider>();

                if (!TryCreateCombinedMesh(
                    tilemap,
                    islands[i],
                    islandSourceColliders,
                    out Mesh combinedMesh))
                {
                    continue;
                }

                if (combinedMesh == null || combinedMesh.vertexCount == 0)
                {
                    if (combinedMesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(combinedMesh);
                    }

                    continue;
                }

                GetIslandLevelRange(islands[i], out int minimumLevel, out int maximumLevel);
                string levelLabel = minimumLevel == maximumLevel
                    ? $"Level_{minimumLevel}"
                    : $"Levels_{minimumLevel}_to_{maximumLevel}";

                string assetPath = AssetDatabase.GenerateUniqueAssetPath(
                    $"{assetFolder}/Island_{generatedIslandCount:D3}_{levelLabel}.asset"
                );

                combinedMesh.name = $"TilemapCollision_Island_{generatedIslandCount:D3}_{levelLabel}";
                AssetDatabase.CreateAsset(combinedMesh, assetPath);

                GameObject colliderObject = new GameObject(
                    $"Collider Island {generatedIslandCount + 1} ({levelLabel})"
                );

                colliderObject.layer = tilemap.GeneratedColliderLayer;
                colliderObject.transform.SetParent(colliderRoot, false);

                MeshCollider meshCollider = colliderObject.AddComponent<MeshCollider>();
                meshCollider.sharedMesh = combinedMesh;
                meshCollider.convex = false;
                meshCollider.cookingOptions =
                    MeshColliderCookingOptions.CookForFasterSimulation |
                    MeshColliderCookingOptions.EnableMeshCleaning |
                    MeshColliderCookingOptions.WeldColocatedVertices |
                    MeshColliderCookingOptions.UseFastMidphase;

                foreach (Collider sourceCollider in islandSourceColliders)
                {
                    sourceCollidersToDisable.Add(sourceCollider);
                }

                generatedIslandCount++;
            }

            DisableBakedSourceColliders(sourceCollidersToDisable);

            if (generatedIslandCount == 0)
            {
                UnityEngine.Object.DestroyImmediate(colliderRoot.gameObject);
                tilemap.SetGeneratedCollidersRoot(null);
            }

            AssetDatabase.SaveAssets();
            EditorUtility.SetDirty(tilemap);
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Captures source collider states and restores any collider that was removed from a tile's list.
        /// </summary>
        private static void SynchronizeTileCollisionSources(Tilemap3D tilemap)
        {
            foreach (Tilemap3DCell cell in tilemap.Cells)
            {
                if (cell == null || cell.instance == null)
                {
                    continue;
                }

                Tilemap3DTile tileDefinition = cell.instance.GetComponent<Tilemap3DTile>();

                if (tileDefinition == null)
                {
                    continue;
                }

                tileDefinition.SynchronizeCollisionSourceStates();
                EditorUtility.SetDirty(tileDefinition);
                PrefabUtility.RecordPrefabInstancePropertyModifications(tileDefinition);
            }
        }

        /// <summary>
        /// Disables the source colliders after their geometry has been baked, preventing duplicate physics contacts.
        /// The Tilemap3DTile component stores their original enabled state.
        /// </summary>
        private static void DisableBakedSourceColliders(
            HashSet<Collider> sourceColliders)
        {
            foreach (Collider sourceCollider in sourceColliders)
            {
                if (sourceCollider == null)
                {
                    continue;
                }

                Tilemap3DTile tileDefinition = sourceCollider.GetComponentInParent<Tilemap3DTile>();

                if (tileDefinition == null)
                {
                    continue;
                }

                tileDefinition.DisableBakedSourceCollider(sourceCollider);
                EditorUtility.SetDirty(tileDefinition);
                EditorUtility.SetDirty(sourceCollider);
                PrefabUtility.RecordPrefabInstancePropertyModifications(tileDefinition);
                PrefabUtility.RecordPrefabInstancePropertyModifications(sourceCollider);
            }
        }

        /// <summary>
        /// Expands tile footprints into occupied cells and builds a graph of tile connections.
        /// Same-level connections use four-way XZ adjacency; ramp metadata can connect an
        /// uphill edge to a tile on a different level. Each tile is included only once per island.
        /// </summary>
        private static List<List<Tilemap3DCell>> FindConnectedIslands(Tilemap3D tilemap)
        {
            Dictionary<Vector3Int, Tilemap3DCell> occupiedCells =
                new Dictionary<Vector3Int, Tilemap3DCell>();

            HashSet<Tilemap3DCell> placedTiles = new HashSet<Tilemap3DCell>();

            // Expand each tile footprint into occupied cells. A multi-cell tile remains one graph node.
            foreach (Tilemap3DCell cell in tilemap.Cells)
            {
                if (cell == null || cell.instance == null || !placedTiles.Add(cell))
                {
                    continue;
                }

                Vector2Int footprint = cell.FootprintSize;

                for (int x = 0; x < footprint.x; x++)
                {
                    for (int z = 0; z < footprint.y; z++)
                    {
                        Vector3Int occupiedPosition = new Vector3Int(
                            cell.position.x + x,
                            cell.position.y,
                            cell.position.z + z
                        );

                        if (occupiedCells.ContainsKey(occupiedPosition))
                        {
                            Debug.LogWarning(
                                $"More than one tile reserves grid cell {occupiedPosition}. " +
                                "Check for overlapping tile footprints.",
                                tilemap
                            );

                            continue;
                        }

                        occupiedCells.Add(occupiedPosition, cell);
                    }
                }
            }

            Dictionary<Tilemap3DCell, HashSet<Tilemap3DCell>> adjacency =
                new Dictionary<Tilemap3DCell, HashSet<Tilemap3DCell>>();

            foreach (Tilemap3DCell tile in placedTiles)
            {
                adjacency.Add(tile, new HashSet<Tilemap3DCell>());
            }

            Vector3Int[] sameLevelDirections =
            {
                Vector3Int.right,
                Vector3Int.left,
                new Vector3Int(0, 0, 1),
                new Vector3Int(0, 0, -1)
            };

            // Connect tiles whose occupied cells share an XZ edge on the same level.
            foreach (KeyValuePair<Vector3Int, Tilemap3DCell> occupiedCell in occupiedCells)
            {
                foreach (Vector3Int direction in sameLevelDirections)
                {
                    Vector3Int neighbourPosition = occupiedCell.Key + direction;

                    if (!occupiedCells.TryGetValue(neighbourPosition, out Tilemap3DCell neighbourTile) ||
                        neighbourTile == occupiedCell.Value)
                    {
                        continue;
                    }

                    if (!CanConnectAtSameLevel(
                        occupiedCell.Value,
                        neighbourTile,
                        new Vector2Int(direction.x, direction.z)
                    ))
                    {
                        continue;
                    }

                    AddTileConnection(adjacency, occupiedCell.Value, neighbourTile);
                }
            }

            // A ramp explicitly links its uphill edge to tiles at the configured upper level.
            foreach (Tilemap3DCell tile in placedTiles)
            {
                if (tile.instance == null)
                {
                    continue;
                }

                Tilemap3DTile tileDefinition = tile.instance.GetComponent<Tilemap3DTile>();

                if (tileDefinition == null || !tileDefinition.IsRamp)
                {
                    continue;
                }

                ConnectRampToUpperTiles(
                    tile,
                    tileDefinition,
                    occupiedCells,
                    adjacency
                );
            }

            // Build connected components over tile nodes rather than individual cells.
            HashSet<Tilemap3DCell> visited = new HashSet<Tilemap3DCell>();
            List<List<Tilemap3DCell>> islands = new List<List<Tilemap3DCell>>();

            foreach (Tilemap3DCell startTile in placedTiles)
            {
                if (visited.Contains(startTile))
                {
                    continue;
                }

                Queue<Tilemap3DCell> queue = new Queue<Tilemap3DCell>();
                List<Tilemap3DCell> island = new List<Tilemap3DCell>();

                queue.Enqueue(startTile);
                visited.Add(startTile);

                while (queue.Count > 0)
                {
                    Tilemap3DCell currentTile = queue.Dequeue();
                    island.Add(currentTile);

                    foreach (Tilemap3DCell neighbour in adjacency[currentTile])
                    {
                        if (visited.Add(neighbour))
                        {
                            queue.Enqueue(neighbour);
                        }
                    }
                }

                islands.Add(island);
            }

            return islands;
        }

        /// <summary>
        /// Allows ordinary tiles to connect along any shared edge. A ramp tile only connects
        /// to a same-level neighbour along its downhill edge; its uphill edge is connected
        /// separately to the landing at the higher level.
        /// </summary>
        private static bool CanConnectAtSameLevel(
            Tilemap3DCell first,
            Tilemap3DCell second,
            Vector2Int directionFromFirstToSecond)
        {
            if (!RampAllowsLowerEdgeConnection(first, directionFromFirstToSecond))
            {
                return false;
            }

            return RampAllowsLowerEdgeConnection(second, -directionFromFirstToSecond);
        }

        private static bool RampAllowsLowerEdgeConnection(
            Tilemap3DCell cell,
            Vector2Int directionToNeighbour)
        {
            if (cell.instance == null)
            {
                return false;
            }

            Tilemap3DTile definition = cell.instance.GetComponent<Tilemap3DTile>();

            if (definition == null || !definition.IsRamp)
            {
                return true;
            }

            Vector2Int uphillDirection = GetRotatedRampDirection(
                definition.RampRiseDirection,
                cell.RotationQuarterTurns
            );

            Vector2Int downhillDirection = -uphillDirection;
            return directionToNeighbour == downhillDirection;
        }

        /// <summary>
        /// Adds an undirected connection between two distinct tile nodes.
        /// </summary>
        private static void AddTileConnection(
            Dictionary<Tilemap3DCell, HashSet<Tilemap3DCell>> adjacency,
            Tilemap3DCell first,
            Tilemap3DCell second)
        {
            if (first == null || second == null || first == second)
            {
                return;
            }

            if (!adjacency.TryGetValue(first, out HashSet<Tilemap3DCell> firstNeighbours) ||
                !adjacency.TryGetValue(second, out HashSet<Tilemap3DCell> secondNeighbours))
            {
                return;
            }

            firstNeighbours.Add(second);
            secondNeighbours.Add(first);
        }

        /// <summary>
        /// Connects a ramp tile to occupied cells immediately beyond its uphill edge, at the upper level.
        /// The ramp is anchored at its lower level; its direction is authored in Prefab-local space and
        /// rotated by the placement's quarter-turn value.
        /// </summary>
        private static void ConnectRampToUpperTiles(
            Tilemap3DCell rampCell,
            Tilemap3DTile rampDefinition,
            Dictionary<Vector3Int, Tilemap3DCell> occupiedCells,
            Dictionary<Tilemap3DCell, HashSet<Tilemap3DCell>> adjacency)
        {
            Vector2Int direction = GetRotatedRampDirection(
                rampDefinition.RampRiseDirection,
                rampCell.RotationQuarterTurns
            );

            Vector2Int footprint = rampCell.FootprintSize;
            int upperLevel = rampCell.position.y + rampDefinition.RampRiseLevels;

            if (direction.x > 0)
            {
                int upperEdgeX = rampCell.position.x + footprint.x;

                for (int z = 0; z < footprint.y; z++)
                {
                    ConnectUpperCell(
                        rampCell,
                        new Vector3Int(upperEdgeX, upperLevel, rampCell.position.z + z),
                        occupiedCells,
                        adjacency
                    );
                }
            }
            else if (direction.x < 0)
            {
                int upperEdgeX = rampCell.position.x - 1;

                for (int z = 0; z < footprint.y; z++)
                {
                    ConnectUpperCell(
                        rampCell,
                        new Vector3Int(upperEdgeX, upperLevel, rampCell.position.z + z),
                        occupiedCells,
                        adjacency
                    );
                }
            }
            else if (direction.y > 0)
            {
                int upperEdgeZ = rampCell.position.z + footprint.y;

                for (int x = 0; x < footprint.x; x++)
                {
                    ConnectUpperCell(
                        rampCell,
                        new Vector3Int(rampCell.position.x + x, upperLevel, upperEdgeZ),
                        occupiedCells,
                        adjacency
                    );
                }
            }
            else
            {
                int upperEdgeZ = rampCell.position.z - 1;

                for (int x = 0; x < footprint.x; x++)
                {
                    ConnectUpperCell(
                        rampCell,
                        new Vector3Int(rampCell.position.x + x, upperLevel, upperEdgeZ),
                        occupiedCells,
                        adjacency
                    );
                }
            }
        }

        /// <summary>
        /// Adds a ramp-to-landing connection when an occupied tile exists at the target upper cell.
        /// </summary>
        private static void ConnectUpperCell(
            Tilemap3DCell rampCell,
            Vector3Int upperPosition,
            Dictionary<Vector3Int, Tilemap3DCell> occupiedCells,
            Dictionary<Tilemap3DCell, HashSet<Tilemap3DCell>> adjacency)
        {
            if (occupiedCells.TryGetValue(upperPosition, out Tilemap3DCell upperTile))
            {
                AddTileConnection(adjacency, rampCell, upperTile);
            }
        }

        /// <summary>
        /// Rotates the Prefab-local cardinal uphill direction into Tilemap-local grid coordinates.
        /// A positive Unity Y quarter-turn maps local +X to -Z and local +Z to +X.
        /// </summary>
        private static Vector2Int GetRotatedRampDirection(
            Tilemap3DRampDirection rampDirection,
            int rotationQuarterTurns)
        {
            Vector2Int direction;

            switch (rampDirection)
            {
                case Tilemap3DRampDirection.PositiveX:
                    direction = Vector2Int.right;
                    break;
                case Tilemap3DRampDirection.NegativeX:
                    direction = Vector2Int.left;
                    break;
                case Tilemap3DRampDirection.NegativeZ:
                    direction = Vector2Int.down;
                    break;
                default:
                    direction = Vector2Int.up;
                    break;
            }

            int normalizedTurns = ((rotationQuarterTurns % 4) + 4) % 4;

            for (int i = 0; i < normalizedTurns; i++)
            {
                direction = new Vector2Int(direction.y, -direction.x);
            }

            return direction;
        }

        /// <summary>
        /// Returns the lowest and highest logical levels represented by the island, including ramp destinations.
        /// </summary>
        private static void GetIslandLevelRange(
            List<Tilemap3DCell> island,
            out int minimumLevel,
            out int maximumLevel)
        {
            minimumLevel = int.MaxValue;
            maximumLevel = int.MinValue;

            foreach (Tilemap3DCell cell in island)
            {
                minimumLevel = Mathf.Min(minimumLevel, cell.position.y);
                maximumLevel = Mathf.Max(maximumLevel, cell.position.y);

                if (cell.instance == null)
                {
                    continue;
                }

                Tilemap3DTile definition = cell.instance.GetComponent<Tilemap3DTile>();

                if (definition != null && definition.IsRamp)
                {
                    maximumLevel = Mathf.Max(
                        maximumLevel,
                        cell.position.y + definition.RampRiseLevels
                    );
                }
            }

            if (minimumLevel == int.MaxValue)
            {
                minimumLevel = 0;
            }

            if (maximumLevel == int.MinValue)
            {
                maximumLevel = minimumLevel;
            }
        }

        /// <summary>
        /// Combines the selected Collider sources (or legacy TileCollisionSurface meshes)
        /// into one upward-facing surface mesh in Tilemap-local space.
        /// </summary>
        private static bool TryCreateCombinedMesh(
            Tilemap3D tilemap,
            List<Tilemap3DCell> island,
            HashSet<Collider> sourceCollidersUsed,
            out Mesh combinedMesh)
        {
            combinedMesh = null;

            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            Matrix4x4 tilemapWorldToLocal = tilemap.transform.worldToLocalMatrix;

            foreach (Tilemap3DCell cell in island)
            {
                if (cell.instance == null)
                {
                    continue;
                }

                Tilemap3DTile tileDefinition = cell.instance.GetComponent<Tilemap3DTile>();
                bool hasExplicitColliderList =
                    tileDefinition != null &&
                    tileDefinition.CollisionColliders != null &&
                    tileDefinition.CollisionColliders.Count > 0;

                if (hasExplicitColliderList)
                {
                    AppendExplicitColliderSources(
                        cell.instance,
                        tileDefinition,
                        tilemapWorldToLocal,
                        vertices,
                        triangles,
                        sourceCollidersUsed
                    );
                }
                else
                {
                    // Backwards compatibility for Prefabs using the previous TileCollisionSurface component.
                    AppendLegacyCollisionSurfaces(
                        cell.instance,
                        tilemapWorldToLocal,
                        vertices,
                        triangles
                    );
                }
            }

            if (triangles.Count == 0)
            {
                return false;
            }

            combinedMesh = new Mesh
            {
                name = "Combined Tilemap Collision Surface",
                indexFormat = vertices.Count > 65535
                    ? IndexFormat.UInt32
                    : IndexFormat.UInt16
            };

            try
            {
                combinedMesh.SetVertices(vertices);
                combinedMesh.SetTriangles(triangles, 0, true);
                combinedMesh.RecalculateNormals();
                combinedMesh.RecalculateBounds();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, tilemap);
                UnityEngine.Object.DestroyImmediate(combinedMesh);
                combinedMesh = null;
                return false;
            }

            if (combinedMesh.vertexCount == 0)
            {
                UnityEngine.Object.DestroyImmediate(combinedMesh);
                combinedMesh = null;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Reads only the Collider references explicitly assigned on Tilemap3DTile.
        /// BoxCollider contributes its top quad; MeshCollider contributes upward-facing triangles.
        /// </summary>
        private static void AppendExplicitColliderSources(
            GameObject tileRoot,
            Tilemap3DTile tileDefinition,
            Matrix4x4 tilemapWorldToLocal,
            List<Vector3> vertices,
            List<int> triangles,
            HashSet<Collider> sourceCollidersUsed)
        {
            IReadOnlyList<Collider> sourceColliders = tileDefinition.CollisionColliders;

            foreach (Collider sourceCollider in sourceColliders)
            {
                if (sourceCollider == null)
                {
                    continue;
                }

                if (sourceCollider.transform != tileRoot.transform &&
                    !sourceCollider.transform.IsChildOf(tileRoot.transform))
                {
                    Debug.LogWarning(
                        $"Collider '{sourceCollider.name}' is not a child of tile '{tileRoot.name}'. " +
                        "Only colliders belonging to the tile Prefab can be used.",
                        tileDefinition
                    );

                    continue;
                }

                if (!sourceCollider.gameObject.activeInHierarchy)
                {
                    Debug.LogWarning(
                        $"Collider '{sourceCollider.name}' is on an inactive GameObject and was ignored.",
                        sourceCollider
                    );

                    continue;
                }

                if (sourceCollider.isTrigger)
                {
                    Debug.LogWarning(
                        $"Trigger '{sourceCollider.name}' was ignored. Keep gameplay triggers separate from the baked surface.",
                        sourceCollider
                    );

                    continue;
                }

                int previousTriangleCount = triangles.Count;
                Matrix4x4 colliderToTilemap =
                    tilemapWorldToLocal * sourceCollider.transform.localToWorldMatrix;

                if (sourceCollider is BoxCollider boxCollider)
                {
                    AppendBoxTopFace(
                        boxCollider,
                        colliderToTilemap,
                        vertices,
                        triangles
                    );
                }
                else if (sourceCollider is MeshCollider meshCollider)
                {
                    if (meshCollider.sharedMesh == null)
                    {
                        Debug.LogWarning(
                            $"MeshCollider '{meshCollider.name}' has no shared Mesh.",
                            meshCollider
                        );

                        continue;
                    }

                    AppendMeshUpwardFacingTriangles(
                        meshCollider.sharedMesh,
                        colliderToTilemap,
                        vertices,
                        triangles,
                        meshCollider
                    );
                }
                else
                {
                    Debug.LogWarning(
                        $"Collider type '{sourceCollider.GetType().Name}' on '{sourceCollider.name}' " +
                        "is not supported as a baked surface. Use BoxCollider or MeshCollider.",
                        sourceCollider
                    );

                    continue;
                }

                if (triangles.Count > previousTriangleCount)
                {
                    sourceCollidersUsed.Add(sourceCollider);
                }
                else
                {
                    Debug.LogWarning(
                        $"Collider '{sourceCollider.name}' did not provide any upward-facing surface triangles.",
                        sourceCollider
                    );
                }
            }
        }

        /// <summary>
        /// Adds only the top face of a BoxCollider, excluding its four sides and bottom.
        /// </summary>
        private static void AppendBoxTopFace(
            BoxCollider boxCollider,
            Matrix4x4 colliderToTilemap,
            List<Vector3> vertices,
            List<int> triangles)
        {
            Vector3 halfSize = boxCollider.size * 0.5f;
            Vector3 center = boxCollider.center;

            Vector3 bottomLeft = center + new Vector3(-halfSize.x, halfSize.y, -halfSize.z);
            Vector3 topLeft = center + new Vector3(-halfSize.x, halfSize.y, halfSize.z);
            Vector3 topRight = center + new Vector3(halfSize.x, halfSize.y, halfSize.z);
            Vector3 bottomRight = center + new Vector3(halfSize.x, halfSize.y, -halfSize.z);

            Vector3 p0 = colliderToTilemap.MultiplyPoint3x4(bottomLeft);
            Vector3 p1 = colliderToTilemap.MultiplyPoint3x4(topLeft);
            Vector3 p2 = colliderToTilemap.MultiplyPoint3x4(topRight);
            Vector3 p3 = colliderToTilemap.MultiplyPoint3x4(bottomRight);

            AppendUpwardTriangle(p0, p1, p2, vertices, triangles);
            AppendUpwardTriangle(p0, p2, p3, vertices, triangles);
        }

        /// <summary>
        /// Copies only triangles whose transformed normal points upward in Tilemap-local space.
        /// This keeps flat tops and slopes while discarding sides and undersides of closed meshes.
        /// </summary>
        private static void AppendMeshUpwardFacingTriangles(
            Mesh sourceMesh,
            Matrix4x4 sourceToTilemap,
            List<Vector3> vertices,
            List<int> triangles,
            UnityEngine.Object context)
        {
            if (sourceMesh == null || sourceMesh.subMeshCount == 0)
            {
                return;
            }

            if (!sourceMesh.isReadable)
            {
                Debug.LogWarning(
                    $"Mesh '{sourceMesh.name}' is not readable. Enable Read/Write on the source mesh asset.",
                    context
                );

                return;
            }

            List<Vector3> sourceVertices = new List<Vector3>();
            sourceMesh.GetVertices(sourceVertices);

            for (int subMeshIndex = 0;
                 subMeshIndex < sourceMesh.subMeshCount;
                 subMeshIndex++)
            {
                int[] sourceTriangles = sourceMesh.GetTriangles(subMeshIndex);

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

                    Vector3 p0 = sourceToTilemap.MultiplyPoint3x4(sourceVertices[index0]);
                    Vector3 p1 = sourceToTilemap.MultiplyPoint3x4(sourceVertices[index1]);
                    Vector3 p2 = sourceToTilemap.MultiplyPoint3x4(sourceVertices[index2]);

                    AppendUpwardTriangle(p0, p1, p2, vertices, triangles);
                }
            }
        }

        /// <summary>
        /// Adds a triangle only when its normal faces upward enough to represent a walkable surface.
        /// </summary>
        private static void AppendUpwardTriangle(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            List<Vector3> vertices,
            List<int> triangles)
        {
            Vector3 normal = Vector3.Cross(p1 - p0, p2 - p0);

            if (normal.sqrMagnitude < 0.00000001f)
            {
                return;
            }

            float upwardDot = Vector3.Dot(normal.normalized, Vector3.up);

            if (upwardDot <= MinimumUpwardNormalDot)
            {
                return;
            }

            int startIndex = vertices.Count;
            vertices.Add(p0);
            vertices.Add(p1);
            vertices.Add(p2);

            triangles.Add(startIndex);
            triangles.Add(startIndex + 1);
            triangles.Add(startIndex + 2);
        }

        /// <summary>
        /// Supports the previous MeshFilter-based TileCollisionSurface component for existing Prefabs.
        /// </summary>
        private static void AppendLegacyCollisionSurfaces(
            GameObject tileRoot,
            Matrix4x4 tilemapWorldToLocal,
            List<Vector3> vertices,
            List<int> triangles)
        {
            TileCollisionSurface[] surfaces =
                tileRoot.GetComponentsInChildren<TileCollisionSurface>(true);

            if (surfaces.Length == 0)
            {
                Debug.LogWarning(
                    $"Tile '{tileRoot.name}' has no Collider sources or TileCollisionSurface component. " +
                    "It will not contribute to the combined collision mesh.",
                    tileRoot
                );

                return;
            }

            foreach (TileCollisionSurface surface in surfaces)
            {
                if (surface == null || !surface.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Mesh sourceMesh = surface.CollisionMesh;

                if (sourceMesh == null)
                {
                    Debug.LogWarning(
                        $"TileCollisionSurface on '{surface.name}' has no valid MeshFilter mesh.",
                        surface
                    );

                    continue;
                }

                Matrix4x4 surfaceToTilemap =
                    tilemapWorldToLocal * surface.transform.localToWorldMatrix;

                AppendMeshUpwardFacingTriangles(
                    sourceMesh,
                    surfaceToTilemap,
                    vertices,
                    triangles,
                    surface
                );
            }
        }

        private static Transform CreateColliderRoot(Tilemap3D tilemap)
        {
            GameObject root = new GameObject("Generated Colliders");
            root.layer = tilemap.GeneratedColliderLayer;
            root.transform.SetParent(tilemap.transform, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            tilemap.SetGeneratedCollidersRoot(root.transform);
            EditorUtility.SetDirty(tilemap);

            return root.transform;
        }

        private static void ClearGeneratedColliderObjects(Tilemap3D tilemap)
        {
            if (tilemap.GeneratedCollidersRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(
                    tilemap.GeneratedCollidersRoot.gameObject
                );
            }

            tilemap.SetGeneratedCollidersRoot(null);
            EditorUtility.SetDirty(tilemap);
        }

        private static string GetOrCreateAssetFolder(Tilemap3D tilemap)
        {
            EnsureFolder("Assets", "GeneratedTilemap3DColliders");

            string guid = EnsureUniqueColliderAssetGuid(tilemap);
            string folderPath = $"{GeneratedFolderRoot}/{guid}";

            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                AssetDatabase.CreateFolder(GeneratedFolderRoot, guid);
            }

            return folderPath;
        }

        private static string EnsureUniqueColliderAssetGuid(Tilemap3D tilemap)
        {
            string guid = tilemap.ColliderAssetGuid;
            bool guidInUse = false;

            if (!string.IsNullOrEmpty(guid))
            {
                Tilemap3D[] allTilemaps = Resources.FindObjectsOfTypeAll<Tilemap3D>();

                foreach (Tilemap3D otherTilemap in allTilemaps)
                {
                    if (otherTilemap == null ||
                        otherTilemap == tilemap ||
                        !otherTilemap.gameObject.scene.IsValid())
                    {
                        continue;
                    }

                    if (otherTilemap.ColliderAssetGuid == guid)
                    {
                        guidInUse = true;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(guid) || guidInUse)
            {
                guid = Guid.NewGuid().ToString("N");
                tilemap.SetColliderAssetGuid(guid);
                EditorUtility.SetDirty(tilemap);
            }

            return guid;
        }

        private static void EnsureFolder(string parentFolder, string folderName)
        {
            string folderPath = $"{parentFolder}/{folderName}";

            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                AssetDatabase.CreateFolder(parentFolder, folderName);
            }
        }

        private static void DeleteGeneratedMeshAssets(string folderPath)
        {
            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string[] meshGuids = AssetDatabase.FindAssets("t:Mesh", new[] { folderPath });

            foreach (string meshGuid in meshGuids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(meshGuid);
                AssetDatabase.DeleteAsset(assetPath);
            }
        }
    }
}
