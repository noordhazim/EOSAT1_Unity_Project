
using UnityEngine;

public class SatelliteOrbit : MonoBehaviour
{
    public Transform earth;
    public float orbitSpeed = 20f;

    private EOSATUnifiedReplay replay;
    private void Start() { replay = FindFirstObjectByType<EOSATUnifiedReplay>(); }

    void Update()
    {
        // Official replay owns this transform; the legacy demo must not also rotate it.
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (replay != null && replay.isActiveAndEnabled && replay.satellite == transform) return;
        if (earth == null) return;

        Vector3 offset = transform.position - earth.position;

        Quaternion rotation = Quaternion.AngleAxis(
            orbitSpeed * Time.deltaTime,
            Vector3.up
        );

        transform.position = earth.position + rotation * offset;
    }
}
