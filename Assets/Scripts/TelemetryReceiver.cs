
using UnityEngine;
using CesiumForUnity;
using Unity.Mathematics;
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;

public class TelemetryReceiver : MonoBehaviour
{
    [Header("Telemetry UI")]
    public TelemetryDisplay telemetryDisplay;

    [Header("Satellite Motion")]
    public Transform satellite;
    public float smoothSpeed = 3f;

    [Header("Cesium")]
    public CesiumGlobeAnchor satelliteGlobeAnchor;

    public Vector3 SunDirection { get; private set; }

    private readonly ConcurrentQueue<string> messages =
        new ConcurrentQueue<string>();

    private TcpClient client;
    private volatile bool running;

    private double3 targetLongitudeLatitudeHeight;
    private Quaternion targetRotation;

    private bool hasPosition = false;

    [Serializable]
    private class TelemetryPacket
    {
        public float met;

        public float altitude;
        public float velocity;
        public bool inEclipse;

        // Original Unity position fields
        public float posX;
        public float posY;
        public float posZ;

        // Geographic position for Cesium
        public double latitude;
        public double longitude;
        public double height;

        // Satellite attitude
        public float rotX;
        public float rotY;
        public float rotZ;
        public float rotW;

        // Sun direction
        public float sunX;
        public float sunY;
        public float sunZ;
    }

    void Awake()
    {
        if (satellite != null && satelliteGlobeAnchor == null)
        {
            satelliteGlobeAnchor =
                satellite.GetComponent<CesiumGlobeAnchor>();
        }
    }

    void Start()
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

                        while (running &&
                               (line = reader.ReadLine()) != null)
                        {
                            messages.Enqueue(line);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Retry when the Python streamer is unavailable.
            }

            if (running)
            {
                Thread.Sleep(1000);
            }
        }
    }

    void Update()
    {
        while (messages.TryDequeue(out string message))
        {
            try
            {
                TelemetryPacket packet =
                    JsonUtility.FromJson<TelemetryPacket>(message);

                if (packet == null)
                    continue;

                Vector3 incomingSunDirection = new Vector3(
                    packet.sunX,
                    packet.sunY,
                    packet.sunZ
                );

                if (incomingSunDirection.sqrMagnitude > 0.0001f)
                {
                    SunDirection =
                        incomingSunDirection.normalized;
                }

                if (telemetryDisplay != null)
                {
                    telemetryDisplay.SetTelemetry(
                        packet.altitude,
                        packet.velocity,
                        packet.inEclipse
                    );
                }

                // Cesium expects:
                // X = longitude in degrees
                // Y = latitude in degrees
                // Z = height in metres
                targetLongitudeLatitudeHeight = new double3(
                    packet.longitude,
                    packet.latitude,
                    packet.height
                );

                targetRotation = new Quaternion(
                    packet.rotX,
                    packet.rotY,
                    packet.rotZ,
                    packet.rotW
                ).normalized;

                if (!hasPosition && satelliteGlobeAnchor != null)
                {
                    satelliteGlobeAnchor.longitudeLatitudeHeight =
                        targetLongitudeLatitudeHeight;
                }

                hasPosition = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    "Telemetry error: " + e.Message
                );
            }
        }

        if (hasPosition && satelliteGlobeAnchor != null)
        {
            double blend = 1.0 - Math.Exp(
                -smoothSpeed * Time.deltaTime
            );

            double3 current =
                satelliteGlobeAnchor.longitudeLatitudeHeight;

            // Interpolate longitude along the shortest arc.
            double longitudeDifference =
                targetLongitudeLatitudeHeight.x - current.x;

            longitudeDifference =
                (longitudeDifference + 540.0) % 360.0 - 180.0;

            double3 next = new double3(
                current.x + longitudeDifference * blend,
                current.y +
                    (targetLongitudeLatitudeHeight.y - current.y)
                    * blend,
                current.z +
                    (targetLongitudeLatitudeHeight.z - current.z)
                    * blend
            );

            satelliteGlobeAnchor.longitudeLatitudeHeight = next;
        }
    }

    void OnDestroy()
    {
        running = false;
        client?.Close();
    }
}
