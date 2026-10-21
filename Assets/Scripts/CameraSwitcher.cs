
using UnityEngine;

public class CameraSwitcher : MonoBehaviour
{
    // The two cameras in our scene
    public Camera satelliteCamera;
    public Camera earthCamera;

    void Start()
    {
        // Start with the Earth view
        satelliteCamera.gameObject.SetActive(false);
        earthCamera.gameObject.SetActive(true);
    }

    void Update()
    {
        // Press C to change the camera
        if (Input.GetKeyDown(KeyCode.C))
        {
            SwitchCamera();
        }
    }

    // This method works with both the button and C key
    public void SwitchCamera()
    {
        bool showingEarth = earthCamera.gameObject.activeSelf;

        earthCamera.gameObject.SetActive(!showingEarth);
        satelliteCamera.gameObject.SetActive(showingEarth);
    }
}
