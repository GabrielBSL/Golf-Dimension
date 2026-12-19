using System;
using UnityEngine;

namespace GolfD.Events
{
    public static class GameEvents
    {
        public static event Action<Vector3> BallSpawnRequested;

        public static void RequestBallSpawn(Vector3 spawnPosition)
        {
            BallSpawnRequested?.Invoke(spawnPosition);
        }
    }
}