using System;
using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

public class FootballClientBootstrap : MonoBehaviour
{
    [Header("Default server endpoint")]
    public string defaultServerAddress = "192.168.1.11";
    public ushort defaultServerPort = 7778;

    [Header("Startup")]
    public bool autoStartClient = true;
    public float startupDelaySeconds = 0.25f;

    [Header("Debug")]
    public bool verboseLogs = true;

    private IEnumerator Start()
    {
        // Questo componente è solo per il client grafico.
        if (Application.isBatchMode)
            yield break;

        yield return new WaitForSecondsRealtime(startupDelaySeconds);

        if (autoStartClient)
            StartClient();
    }

    public void StartClient()
    {
        NetworkManager networkManager = NetworkManager.Singleton;

        if (networkManager == null)
        {
            Debug.LogError("[FOOTBALL CLIENT] NetworkManager not found.");
            return;
        }

        if (networkManager.IsListening)
        {
            Debug.LogWarning(
                "[FOOTBALL CLIENT] NetworkManager is already listening."
            );

            return;
        }

        UnityTransport transport =
            networkManager.GetComponent<UnityTransport>();

        if (transport == null)
        {
            Debug.LogError(
                "[FOOTBALL CLIENT] UnityTransport not found on NetworkManager."
            );

            return;
        }

        string serverAddress =
            GetArgumentValue("-address", defaultServerAddress);

        string portArgument =
            GetArgumentValue("-port", defaultServerPort.ToString());

        if (!ushort.TryParse(portArgument, out ushort serverPort))
        {
            Debug.LogWarning(
                $"[FOOTBALL CLIENT] Invalid port '{portArgument}'. " +
                $"Using {defaultServerPort}."
            );

            serverPort = defaultServerPort;
        }

        transport.SetConnectionData(serverAddress, serverPort);

        // Deve coincidere con il valore impostato dal server
        // prima dell'avvio della sessione NGO.
        networkManager.NetworkConfig.ConnectionApproval = true;

        networkManager.OnClientConnectedCallback -= OnClientConnected;
        networkManager.OnClientConnectedCallback += OnClientConnected;

        networkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        networkManager.OnClientDisconnectCallback += OnClientDisconnected;

        bool started = networkManager.StartClient();

        Debug.Log(
            $"[FOOTBALL CLIENT] StartClient={started}, " +
            $"endpoint={serverAddress}:{serverPort}, " +
            $"ConnectionApproval=" +
            $"{networkManager.NetworkConfig.ConnectionApproval}"
        );
    }

    private void OnClientConnected(ulong clientId)
    {
        Debug.Log(
            $"[FOOTBALL CLIENT] Connected successfully. " +
            $"LocalClientId={NetworkManager.Singleton.LocalClientId}, " +
            $"callbackClientId={clientId}"
        );
    }

    private void OnClientDisconnected(ulong clientId)
    {
        string reason = NetworkManager.Singleton != null
            ? NetworkManager.Singleton.DisconnectReason
            : string.Empty;

        Debug.LogError(
            $"[FOOTBALL CLIENT] Disconnected. " +
            $"clientId={clientId}, reason='{reason}'"
        );
    }

    private void OnDestroy()
    {
        NetworkManager networkManager = NetworkManager.Singleton;

        if (networkManager == null)
            return;

        networkManager.OnClientConnectedCallback -= OnClientConnected;
        networkManager.OnClientDisconnectCallback -= OnClientDisconnected;
    }

    private string GetArgumentValue(string key, string fallback)
    {
        string[] args = Environment.GetCommandLineArgs();

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(
                args[i],
                key,
                StringComparison.OrdinalIgnoreCase
            ))
            {
                return args[i + 1];
            }
        }

        return fallback;
    }

    private void Log(string message)
    {
        if (verboseLogs)
            Debug.Log($"[FOOTBALL CLIENT] {message}");
    }
}