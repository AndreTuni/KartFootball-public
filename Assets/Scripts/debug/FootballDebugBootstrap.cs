using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class FootballDebugBootstrap : MonoBehaviour
{
    [Header("Editor Debug Start")]
    public bool autoStartHostInEditor = true;
    public bool autoStartMatchInEditor = true;

    [Header("Ball Spawn")]
    public GameObject ballPrefab;
    public bool spawnBallOnServerStart = true;

    [Header("Player Spawn Debug")]
    public bool placePlayersOnArenaSpawnPoints = true;
    public float playerPlacementDelay = 0.25f;

    [Header("Debug")]
    public bool verboseLogs = true;

    [Header("Network Degradation")]
    public NetworkDegradationMode degradationMode = NetworkDegradationMode.Normal;
    [Range(0f, 1f)] public float packetLoss = 0.35f;
    public float minLatency = 0.10f;
    public float maxLatency = 0.45f;
    public float takeoverAfterSeconds = 0.35f;
    public float recoveryHoldSeconds = 0.75f;

    private NetworkManager networkManager;
    private bool callbacksRegistered;

    private IEnumerator Start()
    {
        Log("Start");

        yield return WaitForNetworkManager();

        if (networkManager == null)
        {
            Debug.LogError("[FootballDebugBootstrap] No NetworkManager found after waiting.");
            yield break;
        }

        RegisterCallbacks();
        PrintNetworkSetup();
        PrintArenaSetup();

#if UNITY_EDITOR
        if (autoStartHostInEditor && !networkManager.IsListening)
        {
            TryStartHostForDebug();
        }
        if (autoStartMatchInEditor)
        {
            StartCoroutine(AutoStartMatchAfterSetup());
        }
#endif

        // Safety: if callbacks were missed because Host started very quickly,
        // run the server setup manually.
        yield return null;

        if (networkManager.IsServer)
        {
            Log("Server is active after StartHost. Running safety server setup.");
            ServerSetupSceneObjects();
            StartCoroutine(ServerPlaceAllPlayersAfterDelay());
        }
    }

    private IEnumerator WaitForNetworkManager()
    {
        float timeout = 2f;
        float elapsed = 0f;

        while (elapsed < timeout)
        {
            networkManager = NetworkManager.Singleton;

            if (networkManager == null)
                networkManager = FindFirstObjectByType<NetworkManager>();

            if (networkManager != null)
            {
                Log($"NetworkManager resolved: {networkManager.name}");
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private void RegisterCallbacks()
    {
        if (callbacksRegistered)
            return;

        if (networkManager == null)
        {
            Debug.LogError(
                "[FootballDebugBootstrap] Cannot register callbacks: NetworkManager is null."
            );
            return;
        }

        networkManager.OnServerStarted += OnServerStarted;
        networkManager.OnClientConnectedCallback += OnClientConnected;

        callbacksRegistered = true;

        Log("Network callbacks registered.");
    }

    private void OnDestroy()
    {
        if (networkManager == null || !callbacksRegistered)
            return;

        networkManager.OnServerStarted -= OnServerStarted;
        networkManager.OnClientConnectedCallback -= OnClientConnected;

        callbacksRegistered = false;
    }

    private void TryStartHostForDebug()
    {
        if (networkManager == null)
        {
            Debug.LogError(
                "[FootballDebugBootstrap] Cannot start host: NetworkManager is null."
            );
            return;
        }

        if (networkManager.IsListening)
        {
            Log("NetworkManager is already listening. Not starting host again.");
            return;
        }

        Log("Starting Host automatically for editor debug...");

        bool started = networkManager.StartHost();

        if (!started)
        {
            Debug.LogError("[FootballDebugBootstrap] StartHost() failed.");
            return;
        }

        Log("StartHost() called successfully.");
    }

    private void OnServerStarted()
    {
        Log("OnServerStarted fired.");

        if (!networkManager.IsServer)
        {
            Log("This instance is not server. Skipping server-side setup.");
            return;
        }

        ServerSetupSceneObjects();
        StartCoroutine(ServerPlaceAllPlayersAfterDelay());
    }

    private void OnClientConnected(ulong clientId)
    {
        Log($"Client connected. clientId={clientId}");

        if (!networkManager.IsServer)
            return;

        StartCoroutine(ServerPlacePlayerAfterDelay(clientId));
    }

    private void ServerSetupSceneObjects()
    {
        if (!networkManager.IsServer)
            return;

        if (spawnBallOnServerStart)
            SpawnBallIfNeeded();
    }

    private IEnumerator ServerPlaceAllPlayersAfterDelay()
    {
        yield return new WaitForSeconds(playerPlacementDelay);

        if (!networkManager.IsServer)
            yield break;

        foreach (ulong clientId in networkManager.ConnectedClientsIds)
        {
            ServerPlacePlayer(clientId);
        }
    }

    private IEnumerator ServerPlacePlayerAfterDelay(ulong clientId)
    {
        yield return new WaitForSeconds(playerPlacementDelay);

        if (!networkManager.IsServer)
            yield break;

        ServerPlacePlayer(clientId);
    }

    private void ServerPlacePlayer(ulong clientId)
    {
        if (placedClients.Contains(clientId))
        {
            Log($"Client {clientId} already placed. Skipping duplicate placement.");
            return;
        }

        if (!placePlayersOnArenaSpawnPoints)
            return;

        NetworkObject playerObject = networkManager.SpawnManager.GetPlayerNetworkObject(clientId);

        if (playerObject == null)
        {
            Debug.LogError(
                $"[FootballDebugBootstrap] No PlayerObject for clientId={clientId}. "
                    + "Check NetworkManager > Player Prefab."
            );
            return;
        }

        PlayerTeam teamComponent = playerObject.GetComponent<PlayerTeam>();

        if (teamComponent == null)
        {
            Debug.LogError(
                $"[FootballDebugBootstrap] PlayerObject {playerObject.name} has no PlayerTeam component."
            );
            return;
        }

        AssignDebugTeamAndSlot(clientId, out FootballTeam team, out int slot);

        teamComponent.ServerConfigure(team, slot);

        SpawnPoint spawnPoint = FindSpawnPoint(team, slot);

        if (spawnPoint == null)
        {
            Debug.LogError(
                $"[FootballDebugBootstrap] No spawn point found for team={team}, slot={slot}. "
                    + "Check ArenaBuilder generated spawn points."
            );
            return;
        }

        Log(
            $"Placing player clientId={clientId}, object={playerObject.name}, "
                + $"team={team}, slot={slot}, spawn={spawnPoint.name}, pos={spawnPoint.transform.position}"
        );

        TeleportPlayerObject(playerObject.gameObject, spawnPoint.transform);
        placedClients.Add(clientId);
        NetworkFootballKartAuthority authority = playerObject.GetComponent<NetworkFootballKartAuthority>();

        if (authority != null)
        {
            int playerIndex = GetDebugClientIndex(clientId);

            authority.ServerConfigure(
                true,
                $"Player {playerIndex + 1}"
            );

            bool badConnection = degradationMode != NetworkDegradationMode.Normal;
            bool takeoverEnabled = degradationMode == NetworkDegradationMode.AsyncBadWithTakeover;

            authority.ServerConfigureNetworkConditions(
                badConnection,
                takeoverEnabled,
                packetLoss,
                minLatency,
                maxLatency,
                takeoverAfterSeconds,
                recoveryHoldSeconds
            );

            GameManager gm = GameManager.Instance;

            bool inputUnlocked =
                gm != null &&
                gm.Phase.Value == MatchPhase.Playing;

            authority.ServerSetInputUnlocked(inputUnlocked);
        }
        else
        {
            Debug.LogWarning($"[FootballDebugBootstrap] No NetworkFootballKartAuthority found on {playerObject.name}");
        }
    }

    private int GetDebugClientIndex(ulong clientId)
    {
        List<ulong> sortedClients = new List<ulong>(networkManager.ConnectedClientsIds);
        sortedClients.Sort();

        int index = sortedClients.IndexOf(clientId);

        if (index < 0)
            index = 0;

        return index;
    }

    private void AssignDebugTeamAndSlot(ulong clientId, out FootballTeam team, out int slot)
    {
        List<ulong> sortedClients = new List<ulong>(networkManager.ConnectedClientsIds);
        sortedClients.Sort();

        int index = sortedClients.IndexOf(clientId);

        if (index < 0)
            index = 0;

        // Debug distribution for 1-4 players:
        // client 0 -> Blue slot 0
        // client 1 -> Orange slot 0
        // client 2 -> Blue slot 1
        // client 3 -> Orange slot 1
        if (index == 0)
        {
            team = FootballTeam.Blue;
            slot = 0;
        }
        else if (index == 1)
        {
            team = FootballTeam.Orange;
            slot = 0;
        }
        else if (index == 2)
        {
            team = FootballTeam.Blue;
            slot = 1;
        }
        else
        {
            team = FootballTeam.Orange;
            slot = 1;
        }
    }

    private SpawnPoint FindSpawnPoint(FootballTeam team, int slot)
    {
        SpawnPoint[] spawnPoints = FindObjectsByType<SpawnPoint>(
            FindObjectsSortMode.None
        );

        foreach (SpawnPoint spawnPoint in spawnPoints)
        {
            if (spawnPoint.team == team && spawnPoint.slot == slot)
                return spawnPoint;
        }

        return null;
    }

    private void TeleportPlayerObject(GameObject playerObject, Transform spawn)
    {
        KartController kart = playerObject.GetComponent<KartController>();

        if (kart != null)
        {
            kart.ResetKart(spawn.position, spawn.rotation);
            return;
        }

        Rigidbody rb = playerObject.GetComponent<Rigidbody>();

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.position = spawn.position;
            rb.rotation = spawn.rotation;
        }

        playerObject.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
    }

    private void SpawnBallIfNeeded()
    {
        NetworkBall existingBall = FindFirstObjectByType<NetworkBall>();

        if (existingBall != null && existingBall.IsSpawned)
        {
            Log($"Ball already spawned: {existingBall.name}");
            RegisterBallInGameManager(existingBall);
            return;
        }

        if (existingBall != null && !existingBall.IsSpawned)
        {
            NetworkObject existingNetworkObject = existingBall.GetComponent<NetworkObject>();

            if (existingNetworkObject != null)
            {
                existingNetworkObject.Spawn(true);
                Log(
                    $"Existing scene ball spawned. NetworkObjectId={existingNetworkObject.NetworkObjectId}"
                );
                RegisterBallInGameManager(existingBall);
                return;
            }
        }

        if (ballPrefab == null)
        {
            Debug.LogError("[FootballDebugBootstrap] Ball prefab is not assigned.");
            return;
        }

        NetworkObject ballNetworkObject = ballPrefab.GetComponent<NetworkObject>();

        if (ballNetworkObject == null)
        {
            Debug.LogError(
                "[FootballDebugBootstrap] Ball prefab has no NetworkObject component."
            );
            return;
        }

        Vector3 spawnPosition = ResolveBallSpawnPosition();

        GameObject ballInstance = Instantiate(ballPrefab, spawnPosition, Quaternion.identity);

        NetworkObject spawnedNetworkObject = ballInstance.GetComponent<NetworkObject>();
        NetworkBall spawnedBall = ballInstance.GetComponent<NetworkBall>();

        if (spawnedNetworkObject == null)
        {
            Debug.LogError("[FootballDebugBootstrap] Instantiated ball has no NetworkObject.");
            Destroy(ballInstance);
            return;
        }

        spawnedNetworkObject.Spawn(true);

        Log(
            $"Ball spawned by server at {spawnPosition}. "
                + $"NetworkObjectId={spawnedNetworkObject.NetworkObjectId}"
        );

        if (spawnedBall != null)
        {
            spawnedBall.defaultSpawnPosition = spawnPosition;
            RegisterBallInGameManager(spawnedBall);
        }
        else
        {
            Debug.LogWarning(
                "[FootballDebugBootstrap] Spawned ball has no Ball component."
            );
        }
    }

    private Vector3 ResolveBallSpawnPosition()
    {
        BallSpawnPoint spawnPoint = FindFirstObjectByType<BallSpawnPoint>();

        if (spawnPoint != null)
        {
            Log($"BallSpawnPoint found at {spawnPoint.transform.position}");
            return spawnPoint.transform.position;
        }

        Debug.LogWarning(
            "[FootballDebugBootstrap] No BallSpawnPoint found. "
                + "Using fallback position (0, 1, 0)."
        );

        return new Vector3(0f, 1f, 0f);
    }

    private void RegisterBallInGameManager(NetworkBall spawnedBall)
    {
        GameManager gm = GameManager.Instance;

        if (gm == null)
        {
            Debug.LogWarning(
                "[FootballDebugBootstrap] No GameManager found. Ball not registered."
            );
            return;
        }

        gm.ball = spawnedBall;
        Log($"Ball registered in GameManager: {spawnedBall.name}");
    }

    private void PrintNetworkSetup()
    {
        if (networkManager == null)
        {
            Debug.LogError("[FootballDebugBootstrap] NetworkManager is null.");
            return;
        }

        Debug.Log(
            "[FootballDebugBootstrap] Network setup:\n"
                + $"- IsListening: {networkManager.IsListening}\n"
                + $"- IsServer: {networkManager.IsServer}\n"
                + $"- IsClient: {networkManager.IsClient}\n"
                + $"- IsHost: {networkManager.IsHost}\n"
                + $"- PlayerPrefab: {(networkManager.NetworkConfig.PlayerPrefab != null ? networkManager.NetworkConfig.PlayerPrefab.name : "NULL")}\n"
                + $"- Registered Network Prefabs: {networkManager.NetworkConfig.Prefabs.Prefabs.Count}"
        );
    }

    private void PrintArenaSetup()
    {
        SpawnPoint[] spawnPoints = FindObjectsByType<SpawnPoint>(
            FindObjectsSortMode.None
        );
        BallSpawnPoint ballSpawnPoint = FindFirstObjectByType<BallSpawnPoint>();

        Debug.Log(
            "[FootballDebugBootstrap] Arena setup:\n"
                + $"- Kart spawn points found: {spawnPoints.Length}\n"
                + $"- BallSpawnPoint found: {ballSpawnPoint != null}\n"
                + $"- BallSpawnPoint position: {(ballSpawnPoint != null ? ballSpawnPoint.transform.position.ToString() : "NULL")}"
        );

        foreach (SpawnPoint spawn in spawnPoints)
        {
            Debug.Log(
                $"[FootballDebugBootstrap] SpawnPoint: {spawn.name}, "
                    + $"team={spawn.team}, slot={spawn.slot}, pos={spawn.transform.position}, rot={spawn.transform.rotation.eulerAngles}"
            );
        }
    }

    private void Log(string message)
    {
        if (!verboseLogs)
            return;

        Debug.Log($"[FootballDebugBootstrap] {message}");
    }

    private readonly HashSet<ulong> placedClients = new HashSet<ulong>();

    private IEnumerator AutoStartMatchAfterSetup()
    {
        yield return new WaitForSeconds(0.5f);

        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
            yield break;

        GameManager gm = GameManager.Instance;

        if (gm == null)
        {
            Debug.LogWarning("[FootballDebugBootstrap] Cannot auto-start match: GameManager is null.");
            yield break;
        }

        if (gm.Phase.Value != MatchPhase.Lobby)
        {
            Debug.Log($"[FootballDebugBootstrap] Match already not in Lobby. Phase={gm.Phase.Value}");
            yield break;
        }

        Debug.Log("[FootballDebugBootstrap] Auto-starting football match.");
        gm.ServerStartMatch();
    }
}