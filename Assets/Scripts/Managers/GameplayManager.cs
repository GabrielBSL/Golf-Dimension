using GolfD.Events;
using Unity.Cinemachine;
using UnityEngine;

namespace GolfD.Managers
{
    public class GameplayManager : MonoBehaviour
    {
        [Header("Golf Ball")]
        [SerializeField] private GameObject golfBallPrefab;

        [Header("Camera")]
        [SerializeField] private CinemachineCamera gameplayCamera;

        private GameObject currentGolfBall;

        private void OnEnable()
        {
            GameEvents.BallSpawnRequested += SpawnGolfBall;
        }

        private void OnDisable()
        {
            GameEvents.BallSpawnRequested -= SpawnGolfBall;
        }

        private void SpawnGolfBall(Vector3 spawnPosition)
        {
            if (golfBallPrefab == null)
            {
                Debug.LogError("Golf Ball Prefab is missing.", this);
                return;
            }

            if (gameplayCamera == null)
            {
                Debug.LogError("Gameplay Camera is missing.", this);
                return;
            }

            if (currentGolfBall != null)
            {
                Destroy(currentGolfBall);
            }

            currentGolfBall = Instantiate(golfBallPrefab, spawnPosition, Quaternion.identity);

            // Update the camera to follow the newly spawned ball.
            gameplayCamera.Follow = currentGolfBall.transform;
            gameplayCamera.LookAt = currentGolfBall.transform;
        }
    }
}