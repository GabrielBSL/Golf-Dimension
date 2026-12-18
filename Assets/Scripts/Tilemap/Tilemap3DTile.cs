using System;
using System.Collections.Generic;
using UnityEngine;

namespace GolfD.Tilemap
{
    /// <summary>
    /// Defines the grid footprint and the explicit Collider components used to bake
    /// this tile into the Tilemap's combined collision surfaces.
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

        [Header("Grid Footprint")]
        [Tooltip("X = cells along Grid X. Y = cells along Grid Z.")]
        [SerializeField] private Vector2Int footprintSize = Vector2Int.one;

        [Header("Collision Sources")]
        [Tooltip(
            "Assign the child colliders that should contribute to the combined Tilemap collision mesh. " +
            "BoxColliders contribute their top face; MeshColliders contribute upward-facing triangles. " +
            "Trigger colliders are ignored."
        )]
        [SerializeField] private List<Collider> collisionColliders = new List<Collider>();

        [SerializeField, HideInInspector]
        private List<ColliderSourceState> colliderSourceStates = new List<ColliderSourceState>();

        /// <summary>
        /// Returns the valid number of cells reserved along the local X and Z axes.
        /// </summary>
        public Vector2Int FootprintSize => new Vector2Int(
            Mathf.Max(1, footprintSize.x),
            Mathf.Max(1, footprintSize.y)
        );

        /// <summary>
        /// Provides the explicitly assigned colliders used as source geometry by the collider builder.
        /// </summary>
        public IReadOnlyList<Collider> CollisionColliders => collisionColliders;

        private void OnValidate()
        {
            footprintSize.x = Mathf.Max(1, footprintSize.x);
            footprintSize.y = Mathf.Max(1, footprintSize.y);

            if (collisionColliders == null)
            {
                collisionColliders = new List<Collider>();
            }

            if (colliderSourceStates == null)
            {
                colliderSourceStates = new List<ColliderSourceState>();
            }
        }

        /// <summary>
        /// Keeps the original enabled state for each assigned source collider.
        /// Restores current sources before rebuilding, and restores sources removed from the list.
        /// </summary>
        public void SynchronizeCollisionSourceStates()
        {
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

                ColliderSourceState state = FindColliderSourceState(sourceCollider);

                if (state == null)
                {
                    state = new ColliderSourceState
                    {
                        collider = sourceCollider,
                        originalEnabled = sourceCollider.enabled
                    };

                    colliderSourceStates.Add(state);
                }

                // Re-enable sources temporarily so a rebuild starts from their authored Prefab state.
                sourceCollider.enabled = state.originalEnabled;
            }
        }

        /// <summary>
        /// Disables a source collider after its geometry has been included in a combined MeshCollider.
        /// Its original state remains cached so removing it from the source list can restore it.
        /// </summary>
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

        private ColliderSourceState FindColliderSourceState(Collider sourceCollider)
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
    }
}
