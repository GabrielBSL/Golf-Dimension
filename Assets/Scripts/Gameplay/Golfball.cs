
using UnityEngine;
using UnityEngine.InputSystem;

namespace GolfD.Gameplay
{
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(SphereCollider))]
    public class Golfball : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera gameplayCamera;
        [SerializeField] private LineRenderer aimIndicator;

        [Header("Interaction Settings")]
        [SerializeField, Range(0.02f, 0.15f)] private float interactionRadius = 0.07f;

        [Header("Aim Settings")]
        [SerializeField, Min(0.01f)] private float lengthMultiplier = 1.5f;
        [SerializeField, Min(0.1f)] private float maxIndicatorLength = 2.5f;
        [SerializeField] private Gradient lenghtColorIndicator;

        [Header("Arrow Aim")]
        [SerializeField, Min(0.01f)] private float arrowHeadLength = 0.25f;
        [SerializeField, Min(0.01f)] private float arrowHeadWidth = 0.12f;
        [SerializeField, Min(0f)] private float indicatorHeight = 0.04f;

        [Header("Shot Settings")]
        [SerializeField, Min(0.01f)] private float forceMultiplier = 3f;
        [SerializeField, Min(0.01f)] private float maxShotImpulse = 8f;
        [SerializeField, Min(0f)] private float minPullDistance = 0.05f;

        [Header("Movement")]
        [SerializeField, Min(0f)] private float deceleration = 0.5f;
        [SerializeField, Min(0f)] private float stopSpeedThreshold = 0.05f;

        [Header("Ground Detection")]
        [SerializeField] private LayerMask groundLayerMask;
        [SerializeField, Min(0f)] private float groundDetectionDistance = 0.15f;

        [Header("Debug")]
        [SerializeField] private bool showGizmos;
        [SerializeField] private bool stopBall;

        private SphereCollider ballCollider;
        private bool isInteracting;
        private bool isGrounded;
        private Vector3 groundNormal = Vector3.up;
        private Vector3 dragStartPosition;
        private Plane interactionPlane;
        private Rigidbody ballRigidbody;

        private void Awake()
        {
            groundLayerMask = LayerMask.GetMask("Ground");

            TryGetComponent(out ballCollider);
            TryGetComponent(out ballRigidbody);
            gameplayCamera = Camera.main;

            aimIndicator.useWorldSpace = true;
            aimIndicator.enabled = false;
        }

        private void Update()
        {
            Pointer pointer = Pointer.current;
            if (pointer == null || gameplayCamera == null || ballRigidbody == null)
            {
                return;
            }

            Vector2 pointerPosition = pointer.position.ReadValue();

            // Detects the initial press from either a mouse or touchscreen.
            if (pointer.press.wasPressedThisFrame && !IsBallMoving() && IsPointerNearBall(pointerPosition))
            {
                BeginInteraction(pointerPosition);
            }
            if (!isInteracting)
            {
                return;
            }

            // Continuously updates the aiming direction while the pointer is held.
            if (pointer.press.isPressed)
            {
                UpdateAimIndicator(pointerPosition);
            }
            // Applies the shot when the player releases the pointer.
            if (pointer.press.wasReleasedThisFrame)
            {
                EndInteraction(pointerPosition);
            }
        }

        private void FixedUpdate()
        {
            if (ballRigidbody == null)
            {
                return;
            }

            UpdateGroundDetection();

            if (!isGrounded)
            {
                return;
            }

            ApplyDeaceleration();
        }

        private void ApplyDeaceleration()
        {
            Vector3 velocity = ballRigidbody.linearVelocity;

            // Removes the velocity component perpendicular to the ground.
            Vector3 groundVelocity = Vector3.ProjectOnPlane(velocity, groundNormal);
            Vector3 decelerationForce = -groundVelocity.normalized * deceleration;

            ballRigidbody.AddForce(decelerationForce, ForceMode.Acceleration);

            // Completely stops the ball when its movement becomes negligible.
            if (ballRigidbody.linearVelocity.sqrMagnitude <= stopSpeedThreshold * stopSpeedThreshold)
            {
                ballRigidbody.linearVelocity = Vector3.zero;
                ballRigidbody.angularVelocity = Vector3.zero;
            }
        }

        private void UpdateGroundDetection()
        {
            if (ballCollider == null)
            {
                isGrounded = false;
                return;
            }

            // Calculates the detection radius using the ball's world scale.
            float ballRadius = ballCollider.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);

            // Raycast checks for ground within a volume down the golfball.
            bool sphereHit = Physics.Raycast(transform.position, Vector3.down, out RaycastHit hit, ballRadius + groundDetectionDistance, groundLayerMask, QueryTriggerInteraction.Ignore);

            isGrounded = sphereHit;
            groundNormal = isGrounded ? hit.normal : Vector3.up;
        }

        private bool IsBallMoving()
        {
            return ballRigidbody.linearVelocity.sqrMagnitude > stopSpeedThreshold * stopSpeedThreshold;
        }

        private bool IsPointerNearBall(Vector2 pointerPosition)
        {
            Vector3 ballScreenPosition = gameplayCamera.WorldToScreenPoint(transform.position);

            Vector2 ballPosition = new Vector2(ballScreenPosition.x, ballScreenPosition.y);
            float radius = Screen.height * interactionRadius;

            // Squared distance avoids calculating a square root.
            bool isNearBall = (pointerPosition - ballPosition).sqrMagnitude <= radius * radius;
            return isNearBall;
        }

        private void BeginInteraction(Vector2 pointerPosition)
        {
            // Creates a horizontal plane at the ball's height.
            // This allows pointer positions to be converted into world coordinates.
            interactionPlane = new Plane(Vector3.up, transform.position);

            if (!TryGetWorldPosition(pointerPosition, out dragStartPosition))
            {
                return;
            }

            isInteracting = true;
            if (aimIndicator != null)
            {
                aimIndicator.enabled = true;
            }

            Debug.Log("Golf ball selected");
        }

        private void UpdateAimIndicator(Vector2 pointerPosition)
        {
            if (aimIndicator == null)
            {
                return;
            }

            if (!TryGetWorldPosition(pointerPosition, out Vector3 currentPosition))
            {
                return;
            }

            // Calculates the drag vector on the horizontal interaction plane.
            Vector3 pullDirection = currentPosition - dragStartPosition;
            pullDirection.y = 0f;

            float pullDistance = pullDirection.magnitude;

            if (pullDistance <= 0.001f)
            {
                aimIndicator.enabled = false;
                return;
            }

            // The aiming direction is opposite to the player's drag direction.
            Vector3 aimDirection = -pullDirection.normalized;

            // Scales the indicator according to drag distance while enforcing a maximum length.
            float indicatorLength = Mathf.Min(pullDistance * lengthMultiplier, maxIndicatorLength);

            DrawAimArrow(aimDirection, indicatorLength);

            aimIndicator.enabled = true;
        }

        private void DrawAimArrow(Vector3 direction, float length)
        {
            // Projects the aiming direction onto the camera-facing plane.
            Vector3 cameraFacingDirection = Vector3.ProjectOnPlane(direction, gameplayCamera.transform.forward).normalized;

            // Slightly raises the indicator to prevent visual overlap with the ground.
            Vector3 startPosition = transform.position;
            startPosition.y += indicatorHeight;

            // Draws the indicator using a camera-facing direction.
            Vector3 tipPosition = startPosition + cameraFacingDirection * length;

            aimIndicator.SetPosition(0, startPosition);
            aimIndicator.SetPosition(1, tipPosition);
        }

        private void EndInteraction(Vector2 pointerPosition)
        {
            isInteracting = false;

            if (aimIndicator != null)
            {
                aimIndicator.enabled = false;
            }

            TryApplyShot(pointerPosition);

            Debug.Log("Golf ball interaction ended");
        }

        private void TryApplyShot(Vector2 pointerPosition)
        {
            if (!TryGetWorldPosition(pointerPosition, out Vector3 currentPosition))
            {
                return;
            }

            // Calculates the pull direction and distance.
            Vector3 pullDirection = currentPosition - dragStartPosition;
            pullDirection.y = 0f;

            float pullDistance = pullDirection.magnitude;

            // Ignores accidental or excessively short drags.
            if (pullDistance < minPullDistance)
            {
                return;
            }

            // The shot direction is opposite to the pull direction.
            Vector3 shotDirection = -pullDirection.normalized;

            // Converts drag distance into impulse while enforcing a maximum.
            float shotImpulse = Mathf.Min(pullDistance * forceMultiplier, maxShotImpulse);
            ballRigidbody.AddForce(shotDirection * shotImpulse, ForceMode.Impulse);

            Debug.Log($"Golf shot applied. Impulse: {shotImpulse:F2}");
        }

        private bool TryGetWorldPosition(Vector2 screenPosition, out Vector3 worldPosition)
        {
            Ray ray = gameplayCamera.ScreenPointToRay(screenPosition);

            // Finds where the camera ray intersects the horizontal interaction plane.
            if (interactionPlane.Raycast(ray, out float distance))
            {
                worldPosition = ray.GetPoint(distance);
                return true;
            }

            worldPosition = Vector3.zero;
            return false;
        }

        private void OnDrawGizmosSelected()
        {
            if (!showGizmos)
            {
                return;
            }

            Camera cam = gameplayCamera != null ? gameplayCamera : Camera.main;

            if (cam == null)
            {
                return;
            }

            // Gets the ball's position in screen coordinates.
            Vector3 centerScreen = cam.WorldToScreenPoint(transform.position);

            // Matches the interaction radius used by the input detection.
            float radiusPixels = Screen.height * interactionRadius;

            const int segments = 48;

            Color previousColor = Gizmos.color;
            Gizmos.color = Color.cyan;

            Vector3 previousPoint = Vector3.zero;

            for (int i = 0; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;

                Vector3 screenPoint = new Vector3(
                    centerScreen.x + Mathf.Cos(angle) * radiusPixels,
                    centerScreen.y + Mathf.Sin(angle) * radiusPixels,
                    centerScreen.z
                );

                Vector3 worldPoint = cam.ScreenToWorldPoint(screenPoint);

                if (i > 0)
                {
                    Gizmos.DrawLine(previousPoint, worldPoint);
                }

                previousPoint = worldPoint;
            }

            Gizmos.color = previousColor;

            TryGetComponent(out ballCollider);
            if (ballCollider != null)
            {
                float ballRadius = ballCollider.radius * Mathf.Max(
                    transform.lossyScale.x,
                    transform.lossyScale.y,
                    transform.lossyScale.z
                );

                Vector3 endPoint = transform.position + Vector3.down * (ballRadius + groundDetectionDistance);

                Gizmos.color = isGrounded ? Color.red : Color.yellow;
                Gizmos.DrawLine(transform.position, endPoint);
            }
        }
    }
}
