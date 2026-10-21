
using UnityEngine;

public class OrbitFollowCamera : MonoBehaviour
{
    public Transform satellite;
    public Transform earth;

    public float distance = 2.5f;
    public float height = 1.5f;
    public float trailingDistance = 1.5f;
    public float smoothSpeed = 5f;

    void LateUpdate()
    {
        if (satellite == null || earth == null) return;

        // Direction away from Earth's centre
        Vector3 outward =
            (satellite.position - earth.position).normalized;

        // Direction the satellite travels around Earth
        Vector3 forward =
            Vector3.Cross(Vector3.up, outward).normalized;

        // Camera stays outside and behind the satellite
        Vector3 targetPosition =
            satellite.position
            + outward * distance
            - forward * trailingDistance
            + Vector3.up * height;

        float smooth = 1f - Mathf.Exp(
            -smoothSpeed * Time.deltaTime
        );

        transform.position = Vector3.Lerp(
            transform.position,
            targetPosition,
            smooth
        );

        // Keep the camera aimed at the satellite
        Vector3 direction =
            satellite.position - transform.position;

        if (direction.sqrMagnitude > 0.0001f)
        {
            Quaternion targetRotation =
                Quaternion.LookRotation(direction, Vector3.up);

            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                targetRotation,
                smooth
            );
        }
    }
}
