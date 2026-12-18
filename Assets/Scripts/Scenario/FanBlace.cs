using UnityEngine;

namespace GolfD.Scenario
{
    public class FanBlace : MonoBehaviour
    {
        private Fan fanParent;

        private void Awake()
        {
            transform.parent.TryGetComponent(out fanParent);
        }

        private void OnCollisionStay(Collision collision)
        {
            fanParent.FanCollision(collision);
        }
    }
}
