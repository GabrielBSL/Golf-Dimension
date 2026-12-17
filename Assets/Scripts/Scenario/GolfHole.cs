using System;
using UnityEngine;

namespace GolfD.Scenario
{
    public class GolfHole : MonoBehaviour
    {
        [Header("Pole Animation")]
        [SerializeField] private Transform pole;
        [SerializeField] private float poleAnimationLoopDuration = 1.4f;
        [SerializeField] private float poleAnimationAmplitude = .2f;

        private Vector3 poleInitialPosition;

        private void Awake()
        {
            if (pole != null)
            {
                poleInitialPosition = pole.position;
            }
        }

        // Update is called once per frame
        void Update()
        {
            UpdatePoleAnimation();
        }

        private void UpdatePoleAnimation()
        {
            //Sine wave type animation, going up and down
            float frequency = 2f * Mathf.PI / Mathf.Max(poleAnimationLoopDuration, 0.01f);
            float offset = Mathf.Sin(Time.time * frequency) * poleAnimationAmplitude;

            pole.position = poleInitialPosition + Vector3.up * offset;
        }
    }
}
