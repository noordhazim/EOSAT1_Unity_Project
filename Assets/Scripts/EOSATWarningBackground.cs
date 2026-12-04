using UnityEngine;
using UnityEngine.Rendering;

// A background-only warning pulse. Unlike an overlay Canvas, the quad is
// rendered after the opaque scene with depth testing, before normal transparent
// objects and the foreground dashboard. Each game camera gets its own draw.
[DisallowMultipleComponent]
[DefaultExecutionOrder(32700)]
public sealed class EOSATWarningBackground : MonoBehaviour
{
    private Mesh quad;
    private Material material;
    private float alpha;
    public void SetAlpha(float value) { alpha = Mathf.Clamp01(value); }

    private void Awake()
    {
        Shader shader = Resources.Load<Shader>("EOSATWarningBackground");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogWarning("EOSAT: warning background shader unavailable; warning card and haptics remain active.", this);
            return;
        }
        material = new Material(shader) { hideFlags = HideFlags.DontSave };
        quad = new Mesh { name = "EOSAT background quad", hideFlags = HideFlags.DontSave };
        quad.vertices = new[] { new Vector3(-1,-1,0), new Vector3(-1,1,0), new Vector3(1,1,0), new Vector3(1,-1,0) };
        quad.triangles = new[] { 0,1,2,0,2,3 };
        quad.RecalculateBounds();
    }

    private void LateUpdate()
    {
        if (alpha <= .0001f || material == null || quad == null) return;
        material.SetColor("_Tint", EOSATColorVision.WarningFlash(new Color(1f,.12f,.12f,alpha)));
        foreach (Camera camera in Camera.allCameras)
        {
            if (camera == null || !camera.isActiveAndEnabled || camera.cameraType != CameraType.Game) continue;
            int layer = 0;
            while (layer < 32 && (camera.cullingMask & (1 << layer)) == 0) layer++;
            if (layer == 32) continue;
            float distance = Mathf.Lerp(camera.nearClipPlane, camera.farClipPlane, .95f);
            float halfHeight = camera.orthographic ? camera.orthographicSize :
                distance * Mathf.Tan(Mathf.Clamp(camera.fieldOfView, 1f, 170f) * .5f * Mathf.Deg2Rad);
            // Overscan accommodates asymmetric stereo projections and late head pose.
            float extent = Mathf.Max(halfHeight * Mathf.Max(1f, camera.aspect), distance) * 3f;
            Vector3 center = camera.transform.position + camera.transform.forward * distance;
            Matrix4x4 matrix = Matrix4x4.TRS(center, camera.transform.rotation, new Vector3(extent, extent, 1f));
            RenderParams rp = new RenderParams(material);
            rp.camera = camera;
            rp.layer = layer;
            rp.shadowCastingMode = ShadowCastingMode.Off;
            rp.receiveShadows = false;
            rp.worldBounds = new Bounds(center, Vector3.one * (extent * 4f));
            Graphics.RenderMesh(rp, quad, 0, matrix);
        }
    }

    private void OnDisable() { alpha = 0f; }
    private void OnDestroy()
    {
        if (quad != null) Destroy(quad);
        if (material != null) Destroy(material);
    }
}
