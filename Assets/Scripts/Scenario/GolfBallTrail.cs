
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GolfD.Scenario
{
    public class GolfBallTrail : MonoBehaviour
    {
        [Header("Trail Settings")]
        [SerializeField] private LineRenderer lineRenderer;
        [SerializeField] private float linePositionCreationRate = .025f;
        [SerializeField] private float linePositionDuration = .3f;
        [SerializeField] private float minimalSquDistanceBetweenPoints = .00001f;

        private readonly List<Vector3> positions = new();

        private void Awake()
        {
            if(lineRenderer == null)
            {
                return;
            }

            lineRenderer.positionCount = 0;
            StartCoroutine(LineRendererUpdate());
        }

        private IEnumerator LineRendererUpdate()
        {
            Vector3 lastPosition = Vector3.zero;

            while (true)
            {
                //Checks if the points in two sufficiently different positions, it avoids generating trail on a still golfball
                if (Vector3.SqrMagnitude(transform.position - lastPosition) > minimalSquDistanceBetweenPoints)
                {
                    lineRenderer.positionCount++;

                    for (int i = lineRenderer.positionCount - 1; i > 0; i--)
                    {
                        lineRenderer.SetPosition(i, lineRenderer.GetPosition(i - 1));
                    }

                    lineRenderer.SetPosition(0, transform.position);
                    StartCoroutine(DelayPositionDeletion());
                }

                lastPosition = transform.position;
                yield return new WaitForSeconds(linePositionCreationRate);
            }
        }

        private IEnumerator DelayPositionDeletion()
        {
            yield return new WaitForSeconds(linePositionDuration);
            lineRenderer.positionCount--;
        }

        public void ClearTrail()
        {
            positions.Clear();
            lineRenderer.positionCount = 0;
        }
    }
}
