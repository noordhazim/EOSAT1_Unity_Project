using UnityEngine;
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;

public class TelemetryReceiver : MonoBehaviour
{
    public TelemetryDisplay telemetryDisplay;

    [Header("Satellite Motion")]
    public Transform satellite;
    public float smoothSpeed = 8f;

    // ADDED: Other scripts can read the latest valid Sun direction.
    public Vector3 SunDirection { get; private set; }

    private readonly ConcurrentQueue<string> messages =
        new ConcurrentQueue<string>();

    private TcpClient client;
    private volatile bool running;

    private Vector3 targetPosition;
    private Quaternion targetRotation;
    private bool hasPosition = false;

    [Serializable]
    private class TelemetryPacket
    {
        public float met;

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

        // ADDED: Unity-coordinate components of the Sun direction.
        public float sunX;
        public float sunY;
        public float sunZ;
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
                // Retry if Python is not running.
            }

            if (running)
                Thread.Sleep(1000);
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

                // ADDED: Store the latest valid Sun direction.
                Vector3 incomingSunDirection = new Vector3(
                    packet.sunX,
                    packet.sunY,
                    packet.sunZ
                );

                if (incomingSunDirection.sqrMagnitude > 0.0001f)
                {
                    SunDirection = incomingSunDirection.normalized;
                }

                // Update the existing telemetry dashboard.
                if (telemetryDisplay != null)
                {
                    telemetryDisplay.SetTelemetry(
                        packet.altitude,
                        packet.velocity,
                        packet.inEclipse
                    );
                }

                // Store the latest satellite position.
                targetPosition = new Vector3(
                    packet.posX,
                    packet.posY,
                    packet.posZ
                );

                // Store the latest satellite orientation.
                targetRotation = new Quaternion(
                    packet.rotX,
                    packet.rotY,
                    packet.rotZ,
                    packet.rotW
                ).normalized;

                // Snap to the first received position.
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

        // Smoothly move the satellite toward the latest
        // simulator position and orientation.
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

    void OnDestroy()
    {
        running = false;
        client?.Close();
    }
}