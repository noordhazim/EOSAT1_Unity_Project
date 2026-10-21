
using UnityEngine;

public class SatelliteOrbit : MonoBehaviour
{
    public Transform earth;
    public float orbitSpeed = 20f;

    void Update()
    {
        if (earth == null) return;

        Vector3 offset = transform.position - earth.position;

        Quaternion rotation = Quaternion.AngleAxis(
            orbitSpeed * Time.deltaTime,
            Vector3.up
        );

        transform.position = earth.position + rotation * offset;
    }
}
