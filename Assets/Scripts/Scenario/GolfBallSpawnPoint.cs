using GolfD.Events;
using UnityEngine;

namespace GolfD.Scenario
{
    public class GolfBallSpawnPoint : MonoBehaviour
    {
        private void Start()
        {
            GameEvents.RequestBallSpawn(transform.position);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.position, .5f);
        }
    }
}
