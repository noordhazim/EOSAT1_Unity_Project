
using UnityEngine;

public class OrbitFollowCamera : MonoBehaviour
{
    // Objects the camera needs to follow
    public Transform satellite;
    public Transform earth;

    // Camera position settings
    public float distance = 2.5f;
    public float height = 1.5f;
    public float trailingDistance = 1.5f;
    public float smoothSpeed = 5f;

    // Zoom settings
    public float zoomSpeed = 1f;
    public float minDistance = 0.5f;
    public float maxDistance = 8f;

    void Update()
    {
        // Get the mouse scroll input
        float scroll = Input.mouseScrollDelta.y;

        // Change the camera distance when scrolling
        distance -= scroll * zoomSpeed;

        // Keep the camera within the zoom limits
        distance = Mathf.Clamp(distance, minDistance, maxDistance);
    }

    void LateUpdate()
    {
        // Stop if the satellite or Earth is missing
        if (satellite == null || earth == null)
        {
            return;
        }

        // Find the direction away from Earth's centre
        Vector3 outward = (satellite.position - earth.position).normalized;

        // Find the direction the satellite is travelling
        Vector3 forward = Vector3.Cross(Vector3.up, outward).normalized;

        // Calculate where the camera should be
        Vector3 targetPosition = satellite.position
            + outward * distance
            - forward * trailingDistance
            + Vector3.up * height;

        // Make the camera movement smooth
        float smooth = 1f - Mathf.Exp(-smoothSpeed * Time.deltaTime);

        // Move the camera towards its target position
        transform.position = Vector3.Lerp(
            transform.position,
            targetPosition,
            smooth
        );

        // Find the direction from the camera to the satellite
        Vector3 direction = satellite.position - transform.position;

        // Keep the camera looking at the satellite
        if (direction.sqrMagnitude > 0.0001f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(
                direction,
                Vector3.up
            );

            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                targetRotation,
                smooth
            );
        }
    }
}
