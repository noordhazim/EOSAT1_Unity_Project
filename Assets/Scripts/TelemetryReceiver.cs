using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using UnityEngine;

public class TelemetryReceiver : MonoBehaviour
{
    public TelemetryDisplay telemetryDisplay;

    [Header("Satellite Motion")]
    public Transform satellite;
    public float smoothSpeed = 8f;

    [Header("Flight Path Map")]
    public RectTransform flightPathMap;
    public RectTransform satelliteMapMarker;

    public Vector3 SunDirection { get; private set; }

    private readonly ConcurrentQueue<string> messages =
        new ConcurrentQueue<string>();

    private TcpClient client;
    private volatile bool running;

    private Vector3 targetPosition;
    private Quaternion targetRotation;
    private bool hasPosition;

    [Serializable]
    private class TelemetryPacket
    {
        public float met;
        public float latitude;
        public float longitude;

        public float altitude;
        public float velocity;
        public bool inEclipse;

        public float posX;
        public float posY;
        public float posZ;

        public float rotX;
        public float rotY;
        public float rotZ;
        public float rotW;

        public float sunX;
        public float sunY;
        public float sunZ;
    }

    private void Start()
    {
        running = true;
        Task.Run(ReceiveData);
    }

    private void ReceiveData()
    {
        while (running)
        {
            try
            {
                using (TcpClient connection = new TcpClient())
                {
                    client = connection;
                    connection.Connect("127.0.0.1", 8100);

                    using (StreamReader reader =
                           new StreamReader(connection.GetStream()))
                    {
                        string line;

                        while (running && (line = reader.ReadLine()) != null)
                        {
                            messages.Enqueue(line);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Retry if the Python telemetry sender is not running.
            }

            if (running)
            {
                Thread.Sleep(1000);
            }
        }
    }

    private void Update()
    {
        while (messages.TryDequeue(out string message))
        {
            try
            {
                TelemetryPacket packet =
                    JsonUtility.FromJson<TelemetryPacket>(message);

                if (packet == null)
                {
                    continue;
                }

                Vector3 incomingSunDirection = new Vector3(
                    packet.sunX,
                    packet.sunY,
                    packet.sunZ
                );

                if (incomingSunDirection.sqrMagnitude > 0.0001f)
                {
                    SunDirection = incomingSunDirection.normalized;
                }

                if (telemetryDisplay != null)
                {
                    telemetryDisplay.SetTelemetry(
                        packet.altitude,
                        packet.velocity,
                        packet.inEclipse
                    );
                }

                UpdateMapMarker(packet.latitude, packet.longitude);

                targetPosition = new Vector3(
                    packet.posX,
                    packet.posY,
                    packet.posZ
                );

                targetRotation = new Quaternion(
                    packet.rotX,
                    packet.rotY,
                    packet.rotZ,
                    packet.rotW
                ).normalized;

                if (!hasPosition && satellite != null)
                {
                    satellite.position = targetPosition;
                    satellite.rotation = targetRotation;
                }

                hasPosition = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Telemetry error: " + e.Message);
            }
        }

        if (hasPosition && satellite != null)
        {
            float blend = 1f - Mathf.Exp(
                -smoothSpeed * Time.deltaTime
            );

            satellite.position = Vector3.Lerp(
                satellite.position,
                targetPosition,
                blend
            );

            satellite.rotation = Quaternion.Slerp(
                satellite.rotation,
                targetRotation,
                blend
            );
        }
    }

    private void UpdateMapMarker(float latitude, float longitude)
    {
        if (flightPathMap == null || satelliteMapMarker == null)
        {
            return;
        }

        float wrappedLongitude =
            Mathf.Repeat(longitude + 180f, 360f) - 180f;

        float halfWidth = Mathf.Max(
            0f,
            (flightPathMap.rect.width - satelliteMapMarker.rect.width) * 0.5f
        );

        float halfHeight = Mathf.Max(
            0f,
            (flightPathMap.rect.height - satelliteMapMarker.rect.height) * 0.5f
        );

        float x = (wrappedLongitude / 180f) * halfWidth;
        float y = (Mathf.Clamp(latitude, -90f, 90f) / 90f) * halfHeight;

        satelliteMapMarker.anchoredPosition = new Vector2(x, y);
    }

    private void OnDestroy()
    {
        running = false;
        client?.Close();
    }
}