using UnityEngine;

namespace GolfD.Scenario
{
    public class Fan : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float fanVelocity;
        [SerializeField, Min(0f)] private float golfBallVelocityGain;
        [SerializeField] private LayerMask golfBallLayerMask;

        // Update is called once per frame
        void Update()
        {
            SpinFan();
        }

        private void SpinFan()
        {
            float rotationSpeed = 90f * fanVelocity * Time.deltaTime;
            transform.Rotate(Vector3.up, rotationSpeed);
        }

        public void FanCollision(Collision collision)
        {
            Debug.Log(1);

            // Only processes collisions with the Golf Ball
            if ((golfBallLayerMask.value & (1 << collision.gameObject.layer)) == 0)
            {
                return;
            }

            ContactPoint contact = collision.GetContact(0);
            Vector3 repelDirection = new Vector3(contact.normal.x, 0, contact.normal.z) * -1;
            collision.gameObject.TryGetComponent(out Rigidbody ballRb);

            //Apply force to the ball on the normal direction of the collision
            ballRb.AddForce(repelDirection * golfBallVelocityGain, ForceMode.Impulse);
        }
    }
}