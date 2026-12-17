
using UnityEngine;
using UnityEngine.InputSystem;

namespace GolfD.Scenario
{
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(SphereCollider))]
    public class GolfBall : MonoBehaviour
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
        [SerializeField, Min(0.01f)] private float maxShotImpulse = 8f;
        [SerializeField, Min(0f)] private float minPullDistance = 0.05f;

        [Header("Movement")]
        [SerializeField, Min(0f)] private float deceleration = 0.5f;
        [SerializeField, Min(0f)] private float stopSpeedThreshold = 0.05f;

        [Header("Collision Detection")]
        [SerializeField] private LayerMask groundLayerMask;
        [SerializeField] private LayerMask obstacleLayerMask;
        [SerializeField, Min(0f)] private float groundDetectionDistance = 0.15f;

        [Header("Wall Detection")]
        [SerializeField, Min(0f)] private float minimumWallImpactSpeed = 0.05f;
        [SerializeField, Range(0f, 1f)] private float wallBounceMultiplier = 0.65f;
        [SerializeField, Range(0f, 1f)] private float maximumWallNormalY = 0.3f;
        [SerializeField, Range(0f, 1f)] private float frontalBounceRetention = 0.2f;
        [SerializeField, Range(0f, 1f)] private float sideBounceRetention = 0.95f;

        [Header("Debug")]
        [SerializeField] private bool showGizmos;
        [SerializeField] private bool stopBall;

        private bool isInteracting;
        private bool isGrounded;
        private Vector3 groundNormal = Vector3.up;
        private Vector3 dragStartPosition;
        private Plane interactionPlane;
        private SphereCollider ballCollider;
        private Rigidbody ballRb;

        private void Awake()
        {
            TryGetComponent(out ballCollider);
            TryGetComponent(out ballRb);
            gameplayCamera = Camera.main;

            aimIndicator.useWorldSpace = true;
            aimIndicator.enabled = false;
        }

        private void Update()
        {
            Pointer pointer = Pointer.current;
            if (pointer == null || gameplayCamera == null || ballRb == null)
            {
                return;
            }

            Vector2 pointerPosition = pointer.position.ReadValue();

            // Detects the initial press from either a mouse or touchscreen.
            if (pointer.press.wasPressedThisFrame && !IsBallMoving() && IsPointerNearBall(pointerPosition) && isGrounded)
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
            if (ballRb == null)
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
            Vector3 velocity = ballRb.linearVelocity;

            // Removes the velocity component perpendicular to the ground.
            Vector3 groundVelocity = Vector3.ProjectOnPlane(velocity, groundNormal);
            Vector3 decelerationForce = -groundVelocity.normalized * deceleration;

            ballRb.AddForce(decelerationForce, ForceMode.Acceleration);

            // Completely stops the ball when its movement becomes negligible.
            if (ballRb.linearVelocity.sqrMagnitude <= stopSpeedThreshold * stopSpeedThreshold)
            {
                ballRb.linearVelocity = Vector3.zero;
                ballRb.angularVelocity = Vector3.zero;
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
            return ballRb.linearVelocity.sqrMagnitude > stopSpeedThreshold * stopSpeedThreshold;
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

            Color aimColor = lenghtColorIndicator.Evaluate(length / maxIndicatorLength);

            Gradient gradient = aimIndicator.colorGradient;

            GradientColorKey[] colorKeys = gradient.colorKeys;
            GradientAlphaKey[] alphaKeys = gradient.alphaKeys;

            //Change the indicator color while preserving its alpha
            for (int i = 0; i < colorKeys.Length; i++)
            {
                colorKeys[i].color = new Color(aimColor.r, aimColor.g, aimColor.b, colorKeys[i].color.a);
            }

            gradient.SetKeys(colorKeys, alphaKeys);
            aimIndicator.colorGradient = gradient;
        }

        private void EndInteraction(Vector2 pointerPosition)
        {
            isInteracting = false;

            if (aimIndicator != null)
            {
                aimIndicator.enabled = false;
            }

            TryApplyShot(pointerPosition);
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
            float shotImpulse = Mathf.Min(pullDistance * lengthMultiplier, maxIndicatorLength) * maxShotImpulse / maxIndicatorLength;
            ballRb.AddForce(shotDirection * shotImpulse, ForceMode.Impulse);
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

        private void OnCollisionEnter(Collision collision)
        {
            if (ballRb == null || collision.contactCount == 0)
            {
                return;
            }

            // Only processes collisions with objects assigned to the Obstacle layer.
            if ((obstacleLayerMask.value & (1 << collision.gameObject.layer)) == 0)
            {
                return;
            }

            ContactPoint contact = collision.GetContact(0);
            Vector3 wallNormal = contact.normal;
            Vector3 incomingVelocity = collision.thisLinearVelocity;

            // Ignores contacts that are primarily horizontal.
            if (Mathf.Abs(wallNormal.y) > maximumWallNormalY)
            {
                return;
            }

            Vector3 planarVelocity = new Vector3(incomingVelocity.x, 0f, incomingVelocity.z);
            Vector3 planarNormal = new Vector3(wallNormal.x, 0f, wallNormal.z).normalized;
            Vector3 reflectedVelocity = Vector3.Reflect(planarVelocity, planarNormal);

            // Calculate how directly the ball hits the wall.
            float impactAlignment = Mathf.Abs(Vector3.Dot(incomingVelocity.normalized, wallNormal));
            // Determine how much velocity should be preserved, bigger alignment means less speed retention.
            float speedRetention = Mathf.Lerp(-sideBounceRetention, -frontalBounceRetention, impactAlignment) * -1;

            ballRb.linearVelocity = reflectedVelocity * speedRetention;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.CompareTag("LevelEnd"))
            {
                Debug.Log("Level End");
            }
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
