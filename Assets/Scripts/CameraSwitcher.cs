using UnityEngine;

public class CameraSwitcher : MonoBehaviour
{
    // The two existing cameras
    public Camera satelliteCamera;
    public Camera earthCamera;

    // Controller for the four camera views
    public FourViewCameraController fourViewCameraController;

    void Start()
    {
        if (fourViewCameraController != null)
        {
            satelliteCamera.gameObject.SetActive(true);
            earthCamera.gameObject.SetActive(false);
        }
        else
        {
            // Keep the original two-camera setup as a fallback.
            satelliteCamera.gameObject.SetActive(false);
            earthCamera.gameObject.SetActive(true);
        }
    }

    // The UI button calls this method to change the view.
    public void SwitchCamera()
    {
        if (fourViewCameraController != null)
        {
            fourViewCameraController.NextView();
            return;
        }

        bool showingEarth = earthCamera.gameObject.activeSelf;

        earthCamera.gameObject.SetActive(!showingEarth);
        satelliteCamera.gameObject.SetActive(showingEarth);
    }
}