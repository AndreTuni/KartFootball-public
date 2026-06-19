using System;
using System.Collections;
using System.IO;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

public enum FootballGameMode
{
    OneVsOne = 0,
    TwoVsTwo = 1
}

public enum FootballExperimentDeliveryMode
{
    Manual = 0,
    BlindRandomized = 1,
    AiFillTest = 2
}

[Serializable]
public class FootballServerConfig
{
    public string run_id = "default_run";
    public string experiment_name = "football_bad_network_with_takeover";

    public ushort server_port = 7778;
    public int web_admin_port = 8086;

    public bool auto_start_server = true;
    public bool reject_late_clients = true;

    public int minimum_clients_to_start = 1;
    public float auto_start_delay_seconds = 5f;

    public bool blind_test_enabled = false;
    public bool auto_start_blind_test = false;
    public int blind_test_random_seed = -1;
    public bool blind_test_repeat_batches = false;
    public string[] blind_test_scenarios =
    {
        "normal",
        "bad_without_takeover",
        "bad_with_takeover"
    };

    public float packet_loss = 0.35f;
    public float min_latency = 0.10f;
    public float max_latency = 0.45f;

    public float takeover_after_seconds = 0.35f;
    public float recovery_hold_seconds = 0.75f;

    public float min_initial_stable_seconds = 2f;
    public float max_initial_stable_seconds = 5f;
    public float min_stable_seconds = 6f;
    public float max_stable_seconds = 14f;
    public float min_degraded_seconds = 4f;
    public float max_degraded_seconds = 8f;
}

public class FootballRuntimeSnapshot
{
    public bool serverRunning;
    public int connectedClients;
    public string phase;

    public ushort serverPort;
    public int webAdminPort;

    public FootballGameMode gameMode;
    public FootballExperimentDeliveryMode deliveryMode;

    public string selectedScenarioId;
    public string effectiveScenarioId;
    public string selectedModelId;

    public string oneVsOneModelId;
    public string twoVsTwoModelId;

    public bool fillEmptySlotsWithAI;
    public int minimumClientsToStart;

    public float matchDurationSeconds;
    public float countdownSeconds;
    public float goalBannerSeconds;
}

public class FootballServerBootstrap : MonoBehaviour
{
    [Header("Execution")]
    public bool runOnlyInBatchMode = true;
    public bool allowEditorExecution = false;
    public string defaultConfigPath = "config/server_config.json";

    [Header("Network Ball")]
    public GameObject networkBallPrefab;
    public Transform ballSpawnPoint;

    private NetworkBall spawnedBall;

    [Header("References")]
    public NetworkFootballRosterSpawner rosterSpawner;
    public GameManager gameManager;
    public FootballWebAdminServer webAdminServer;
    public FootballCsvLogger footballCsvLogger;
    public NetworkFootballFeedbackManager feedbackManager;
    public FootballBlindTestManager blindTestManager;

    [Header("Runtime configuration - managed by WebUI")]
    public FootballGameMode gameMode = FootballGameMode.TwoVsTwo;

    public FootballExperimentDeliveryMode deliveryMode =
        FootballExperimentDeliveryMode.Manual;

    public string selectedScenarioId = "normal";
    public string selectedModelId = "auto_by_mode";

    public bool fillEmptySlotsWithAI = true;
    public int minimumClientsToStart = 1;

    public float matchDurationSeconds = 60f;
    public float countdownSeconds = 3f;
    public float goalBannerSeconds = 2f;

    [Header("Blind randomization")]
    public int blindRandomSeed = -1;

    private readonly string[] blindScenarioPool =
    {
        "normal",
        "bad_without_takeover",
        "bad_with_takeover"
    };

    private FootballServerConfig activeConfig;
    private System.Random blindRandom;

    private bool serverRunning;
    private bool matchStartInProgress;

    private int connectedClientCount;
    private string currentPhaseName = "Offline";
    private string effectiveScenarioId = "normal";

    private string cachedOneVsOneModelId = "football_1v1_final";
    private string cachedTwoVsTwoModelId = "football_2v2_final";

    public FootballServerConfig ActiveConfig => activeConfig;

    public string EffectiveScenarioId => effectiveScenarioId;

    private bool ShouldRunAsServer()
    {
        bool forceServer =
            HasArg("-server") ||
            HasArg("-dedicatedServer");

#if UNITY_EDITOR
        if (allowEditorExecution)
            return true;
#endif

        if (forceServer)
            return true;

        if (runOnlyInBatchMode)
            return Application.isBatchMode;

        return true;
    }

    private void Start()
    {
        bool forceServer =
            HasArg("-server") ||
            HasArg("-dedicatedServer");

        if (!ShouldRunAsServer())
        {
            Debug.Log(
                "[FOOTBALL SERVER] Bootstrap skipped: not running as server."
            );
            return;
        }

#if UNITY_EDITOR
        if (!allowEditorExecution && !forceServer)
        {
            Debug.Log("[FOOTBALL SERVER] Bootstrap skipped in Unity Editor.");
            return;
        }
#endif

        ResolveReferences();

        string configPath = GetArgValue("-config", defaultConfigPath);
        configPath = ResolvePath(configPath);

        activeConfig = LoadConfig(configPath);

        ApplyServerConfigDefaults();
        EnsureRuntimeExperimentComponents();

        InitializeRandomGenerator();
        CacheModelIds();

        StartWebAdmin();

        if (activeConfig.auto_start_server)
        {
            StartDedicatedServer();

            if (activeConfig.blind_test_enabled &&
                activeConfig.auto_start_blind_test &&
                blindTestManager != null)
            {
                blindTestManager.StartBlindTest(activeConfig);
            }
        }
        else
        {
            Debug.Log(
                "[FOOTBALL SERVER] auto_start_server is false. Server not started."
            );
        }
    }

    private void Update()
    {
        if (gameManager != null)
            currentPhaseName = gameManager.Phase.Value.ToString();

        if (NetworkManager.Singleton != null &&
            NetworkManager.Singleton.IsListening)
        {
            connectedClientCount =
                NetworkManager.Singleton.ConnectedClientsIds.Count;
        }
    }

    private void ResolveReferences()
    {
        if (rosterSpawner == null)
            rosterSpawner = FindFirstObjectByType<NetworkFootballRosterSpawner>();

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (webAdminServer == null)
            webAdminServer = FindFirstObjectByType<FootballWebAdminServer>();

        if (footballCsvLogger == null)
            footballCsvLogger = FindFirstObjectByType<FootballCsvLogger>();

        if (feedbackManager == null)
            feedbackManager =
                FindFirstObjectByType<NetworkFootballFeedbackManager>();

        if (blindTestManager == null)
            blindTestManager = FindFirstObjectByType<FootballBlindTestManager>();
    }

    private void ApplyServerConfigDefaults()
    {
        if (activeConfig == null)
            return;

        minimumClientsToStart =
            Mathf.Max(1, activeConfig.minimum_clients_to_start);
    }

    private void EnsureRuntimeExperimentComponents()
    {
        if (footballCsvLogger == null)
            footballCsvLogger = gameObject.GetComponent<FootballCsvLogger>();

        if (footballCsvLogger == null)
            footballCsvLogger = gameObject.AddComponent<FootballCsvLogger>();

        footballCsvLogger.bootstrap = this;
        footballCsvLogger.gameManager = gameManager;
        footballCsvLogger.experimentName = activeConfig.experiment_name;

        if (feedbackManager == null)
            feedbackManager =
                gameObject.GetComponent<NetworkFootballFeedbackManager>();

        if (feedbackManager == null)
            feedbackManager =
                gameObject.AddComponent<NetworkFootballFeedbackManager>();

        feedbackManager.bootstrap = this;
        feedbackManager.gameManager = gameManager;
        feedbackManager.footballCsvLogger = footballCsvLogger;

        if (blindTestManager == null)
            blindTestManager = gameObject.GetComponent<FootballBlindTestManager>();

        if (blindTestManager == null)
            blindTestManager = gameObject.AddComponent<FootballBlindTestManager>();

        blindTestManager.bootstrap = this;
        blindTestManager.rosterSpawner = rosterSpawner;
        blindTestManager.gameManager = gameManager;
        blindTestManager.feedbackManager = feedbackManager;
        blindTestManager.footballCsvLogger = footballCsvLogger;
        blindTestManager.Configure(activeConfig);
    }

    private void CacheModelIds()
    {
        if (rosterSpawner == null)
            return;

        cachedOneVsOneModelId = rosterSpawner.oneVsOneModelId;
        cachedTwoVsTwoModelId = rosterSpawner.twoVsTwoModelId;
    }

    private void InitializeRandomGenerator()
    {
        if (blindRandomSeed >= 0)
        {
            blindRandom = new System.Random(blindRandomSeed);
            return;
        }

        blindRandom = new System.Random(Guid.NewGuid().GetHashCode());
    }

    private void StartWebAdmin()
    {
        if (webAdminServer == null)
        {
            Debug.LogWarning("[FOOTBALL SERVER] FootballWebAdminServer not found.");
            return;
        }

        webAdminServer.bootstrap = this;
        webAdminServer.port = activeConfig.web_admin_port;
        webAdminServer.StartWebServer();
    }

    private void StartDedicatedServer()
    {
        NetworkManager networkManager = NetworkManager.Singleton;

        if (networkManager == null)
        {
            Debug.LogError("[FOOTBALL SERVER] NetworkManager missing.");
            return;
        }

        UnityTransport transport =
            networkManager.GetComponent<UnityTransport>();

        if (transport == null)
        {
            Debug.LogError("[FOOTBALL SERVER] UnityTransport missing.");
            return;
        }

        transport.SetConnectionData(
            "0.0.0.0",
            activeConfig.server_port,
            "0.0.0.0"
        );

        networkManager.NetworkConfig.ConnectionApproval = true;

        networkManager.ConnectionApprovalCallback -= ApprovalCheck;
        networkManager.ConnectionApprovalCallback += ApprovalCheck;

        networkManager.OnClientConnectedCallback -= OnClientConnected;
        networkManager.OnClientConnectedCallback += OnClientConnected;

        networkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        networkManager.OnClientDisconnectCallback += OnClientDisconnected;

        bool started = networkManager.StartServer();
        serverRunning = started;

        Debug.Log(
            $"[FOOTBALL SERVER] StartServer={started}, " +
            $"UDP={activeConfig.server_port}, WebUI={activeConfig.web_admin_port}"
        );
    }

    public bool ApplyRuntimeConfiguration(
        FootballGameMode newGameMode,
        string newScenarioId,
        FootballExperimentDeliveryMode newDeliveryMode,
        string newModelId,
        bool newFillEmptySlotsWithAI,
        int newMinimumClients,
        float newMatchDuration,
        float newCountdownSeconds,
        float newGoalBannerSeconds,
        out string message
    )
    {
        ResolveReferences();

        if (!CanChangeConfiguration())
        {
            message =
                $"Configuration cannot be changed while phase is {currentPhaseName}.";
            return false;
        }

        gameMode = newGameMode;
        deliveryMode = newDeliveryMode;

        selectedScenarioId = NormalizeScenarioId(newScenarioId);

        selectedModelId = string.IsNullOrWhiteSpace(newModelId)
            ? "auto_by_mode"
            : newModelId.Trim();

        fillEmptySlotsWithAI =
            deliveryMode == FootballExperimentDeliveryMode.AiFillTest ||
            newFillEmptySlotsWithAI;

        minimumClientsToStart = Mathf.Max(1, newMinimumClients);

        if (activeConfig != null)
            activeConfig.minimum_clients_to_start = minimumClientsToStart;

        matchDurationSeconds = Mathf.Max(10f, newMatchDuration);
        countdownSeconds = Mathf.Max(0f, newCountdownSeconds);
        goalBannerSeconds = Mathf.Max(0f, newGoalBannerSeconds);

        effectiveScenarioId = selectedScenarioId;

        PushConfigurationToSystems(effectiveScenarioId);

        message =
            $"Configuration applied: mode={FormatGameMode(gameMode)}, " +
            $"scenario={selectedScenarioId}, delivery={deliveryMode}, " +
            $"model={selectedModelId}.";

        Debug.Log($"[FOOTBALL SERVER] {message}");

        return true;
    }

    public bool StartConfiguredMatch(out string message)
    {
        ResolveReferences();

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer)
        {
            message = "The Football server is not running.";
            return false;
        }

        if (matchStartInProgress)
        {
            message = "Match setup is already in progress.";
            return false;
        }

        if (gameManager == null || rosterSpawner == null)
        {
            message = "GameManager or RosterSpawner is missing.";
            return false;
        }

        MatchPhase phase = gameManager.Phase.Value;

        if (phase != MatchPhase.Lobby &&
            phase != MatchPhase.Finished)
        {
            message = $"Cannot start a match while phase is {phase}.";
            return false;
        }

        int connectedClients =
            NetworkManager.Singleton.ConnectedClientsIds.Count;

        if (connectedClients < minimumClientsToStart)
        {
            message =
                $"Not enough clients: {connectedClients}/" +
                $"{minimumClientsToStart}.";
            return false;
        }

        if (deliveryMode == FootballExperimentDeliveryMode.BlindRandomized)
        {
            if (blindTestManager == null)
                EnsureRuntimeExperimentComponents();

            if (blindTestManager == null)
            {
                message = "Blind test manager is missing.";
                return false;
            }

            if (blindTestManager.IsRunning)
            {
                message = "Blind test is already running.";
                return true;
            }

            blindTestManager.StartBlindTest(activeConfig);

            message =
                $"Blind test started: mode={FormatGameMode(gameMode)}, " +
                $"model={selectedModelId}.";

            return true;
        }

        effectiveScenarioId = SelectEffectiveScenario();
        PushConfigurationToSystems(effectiveScenarioId);

        StartCoroutine(PrepareRosterAndStartMatch());

        message =
            $"Match preparation started: mode={FormatGameMode(gameMode)}, " +
            $"model={selectedModelId}, delivery={deliveryMode}.";

        return true;
    }

    private IEnumerator PrepareRosterAndStartMatch()
    {
        matchStartInProgress = true;


        if (!ServerEnsureBallSpawned())
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Match aborted because ball setup failed."
            );

            matchStartInProgress = false;
            yield break;
        }

        rosterSpawner.ServerBuildOrRebuildRoster();

        float timeout = 10f;

        while (!rosterSpawner.IsRosterReady && timeout > 0f)
        {
            timeout -= Time.unscaledDeltaTime;
            yield return null;
        }

        if (!rosterSpawner.IsRosterReady)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Roster setup timed out. Match not started."
            );

            matchStartInProgress = false;
            yield break;
        }

        yield return new WaitForFixedUpdate();

        gameManager.ServerStartMatch();

        matchStartInProgress = false;

        Debug.Log(
            $"[FOOTBALL SERVER] Match started. " +
            $"Mode={gameMode}, Scenario={effectiveScenarioId}, " +
            $"Model={selectedModelId}"
        );
    }

    private void PushConfigurationToSystems(string scenarioId)
    {
        if (rosterSpawner != null)
        {
            bool effectiveAiFill =
                deliveryMode == FootballExperimentDeliveryMode.AiFillTest ||
                fillEmptySlotsWithAI;

            ApplyNetworkDegradationConfigToRosterSpawner();

            rosterSpawner.ApplyRuntimeConfiguration(
                gameMode,
                selectedModelId,
                ResolveDegradationMode(scenarioId),
                effectiveAiFill
            );
        }

        if (gameManager != null)
        {
            gameManager.matchDurationSeconds = matchDurationSeconds;
            gameManager.countdownSeconds = countdownSeconds;
            gameManager.goalBannerSeconds = goalBannerSeconds;
        }
    }

    private void ApplyNetworkDegradationConfigToRosterSpawner()
    {
        if (rosterSpawner == null || activeConfig == null)
            return;

        rosterSpawner.packetLoss =
            Mathf.Clamp01(activeConfig.packet_loss);

        rosterSpawner.minLatency =
            Mathf.Max(0f, activeConfig.min_latency);

        rosterSpawner.maxLatency =
            Mathf.Max(rosterSpawner.minLatency, activeConfig.max_latency);

        rosterSpawner.takeoverAfterSeconds =
            Mathf.Max(0f, activeConfig.takeover_after_seconds);

        rosterSpawner.recoveryHoldSeconds =
            Mathf.Max(0f, activeConfig.recovery_hold_seconds);

        rosterSpawner.minInitialStableSeconds =
            Mathf.Max(0f, activeConfig.min_initial_stable_seconds);

        rosterSpawner.maxInitialStableSeconds =
            Mathf.Max(
                rosterSpawner.minInitialStableSeconds,
                activeConfig.max_initial_stable_seconds
            );

        rosterSpawner.minStableSeconds =
            Mathf.Max(0f, activeConfig.min_stable_seconds);

        rosterSpawner.maxStableSeconds =
            Mathf.Max(
                rosterSpawner.minStableSeconds,
                activeConfig.max_stable_seconds
            );

        rosterSpawner.minDegradedSeconds =
            Mathf.Max(0f, activeConfig.min_degraded_seconds);

        rosterSpawner.maxDegradedSeconds =
            Mathf.Max(
                rosterSpawner.minDegradedSeconds,
                activeConfig.max_degraded_seconds
            );
    }

    private string SelectEffectiveScenario()
    {
        if (deliveryMode != FootballExperimentDeliveryMode.BlindRandomized)
            return selectedScenarioId;

        int index = blindRandom.Next(0, blindScenarioPool.Length);
        string selected = blindScenarioPool[index];

        Debug.Log(
            $"[FOOTBALL SERVER] Blind scenario selected internally: {selected}"
        );

        return selected;
    }

    private bool CanChangeConfiguration()
    {
        if (gameManager == null)
            return true;

        MatchPhase phase = gameManager.Phase.Value;

        return phase == MatchPhase.Lobby ||
               phase == MatchPhase.Finished;
    }

    private NetworkDegradationMode ResolveDegradationMode(string scenarioId)
    {
        string normalized = NormalizeScenarioId(scenarioId);

        if (normalized == "bad_with_takeover")
            return NetworkDegradationMode.AsyncBadWithTakeover;

        if (normalized == "bad_without_takeover")
            return NetworkDegradationMode.AsyncBadWithoutTakeover;

        return NetworkDegradationMode.Normal;
    }

    private string NormalizeScenarioId(string scenarioId)
    {
        if (string.IsNullOrWhiteSpace(scenarioId))
            return "normal";

        string normalized = scenarioId.Trim().ToLowerInvariant();

        if (normalized.Contains("with_takeover"))
            return "bad_with_takeover";

        if (normalized.Contains("bad") ||
            normalized.Contains("degraded"))
        {
            return "bad_without_takeover";
        }

        return "normal";
    }

    private void ApprovalCheck(
        NetworkManager.ConnectionApprovalRequest request,
        NetworkManager.ConnectionApprovalResponse response
    )
    {
        bool approved = true;
        string reason = string.Empty;

        if (activeConfig != null &&
            activeConfig.reject_late_clients &&
            gameManager != null)
        {
            MatchPhase phase = gameManager.Phase.Value;

            bool matchInProgress =
                phase == MatchPhase.Countdown ||
                phase == MatchPhase.Playing ||
                phase == MatchPhase.GoalPause;

            if (matchInProgress)
            {
                approved = false;
                reason =
                    "Match already in progress. Retry after the match finishes.";
            }
        }

        response.Approved = approved;

        // The roster spawner creates human PlayerObjects and AI bots.
        response.CreatePlayerObject = false;

        response.Position = null;
        response.Rotation = null;
        response.Reason = reason;
        response.Pending = false;

        Debug.Log(
            approved
                ? $"[FOOTBALL SERVER] Client {request.ClientNetworkId} approved."
                : $"[FOOTBALL SERVER] Client {request.ClientNetworkId} rejected: {reason}"
        );
    }

    private void OnClientConnected(ulong clientId)
    {
        connectedClientCount =
            NetworkManager.Singleton != null
                ? NetworkManager.Singleton.ConnectedClientsIds.Count
                : 0;

        Debug.Log(
            $"[FOOTBALL SERVER] Client connected: {clientId}. " +
            $"Connected={connectedClientCount}"
        );
    }

    private void OnClientDisconnected(ulong clientId)
    {
        connectedClientCount =
            NetworkManager.Singleton != null
                ? NetworkManager.Singleton.ConnectedClientsIds.Count
                : 0;

        Debug.LogWarning(
            $"[FOOTBALL SERVER] Client disconnected: {clientId}. " +
            $"Connected={connectedClientCount}"
        );
    }

    public FootballRuntimeSnapshot GetRuntimeSnapshot()
    {
        return new FootballRuntimeSnapshot
        {
            serverRunning = serverRunning,
            connectedClients = connectedClientCount,
            phase = currentPhaseName,

            serverPort =
                activeConfig != null
                    ? activeConfig.server_port
                    : (ushort)7778,

            webAdminPort =
                activeConfig != null
                    ? activeConfig.web_admin_port
                    : 8086,

            gameMode = gameMode,
            deliveryMode = deliveryMode,

            selectedScenarioId = selectedScenarioId,
            effectiveScenarioId = effectiveScenarioId,
            selectedModelId = selectedModelId,

            oneVsOneModelId = cachedOneVsOneModelId,
            twoVsTwoModelId = cachedTwoVsTwoModelId,

            fillEmptySlotsWithAI = fillEmptySlotsWithAI,
            minimumClientsToStart = minimumClientsToStart,

            matchDurationSeconds = matchDurationSeconds,
            countdownSeconds = countdownSeconds,
            goalBannerSeconds = goalBannerSeconds
        };
    }

    private string FormatGameMode(FootballGameMode mode)
    {
        return mode == FootballGameMode.OneVsOne ? "1v1" : "2v2";
    }

    private FootballServerConfig LoadConfig(string path)
    {
        if (!File.Exists(path))
        {
            Debug.LogWarning(
                $"[FOOTBALL SERVER] Config not found at {path}. Using defaults."
            );

            return new FootballServerConfig();
        }

        string json = File.ReadAllText(path);

        FootballServerConfig loaded =
            JsonUtility.FromJson<FootballServerConfig>(json);

        return loaded ?? new FootballServerConfig();
    }

    private string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path))
            return path;

        string root = Path.Combine(Application.dataPath, "..");

        return Path.GetFullPath(Path.Combine(root, path));
    }

    private string GetArgValue(string key, string fallback)
    {
        string[] args = Environment.GetCommandLineArgs();

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == key)
                return args[i + 1];
        }

        return fallback;
    }

    private bool HasArg(string key)
    {
        string[] args = Environment.GetCommandLineArgs();

        foreach (string arg in args)
        {
            if (arg == key)
                return true;
        }

        return false;
    }

    private bool ServerEnsureBallSpawned()
    {
        Debug.Log(
            $"[FOOTBALL SERVER] ServerEnsureBallSpawned called. " +
            $"Prefab={(networkBallPrefab != null ? networkBallPrefab.name : "NULL")}, " +
            $"IsServer={(NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)}"
        );

        NetworkManager networkManager = NetworkManager.Singleton;

        if (networkManager == null || !networkManager.IsServer)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Cannot spawn ball: server is not active."
            );

            return false;
        }

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (gameManager == null)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Cannot spawn ball: GameManager missing."
            );

            return false;
        }

        NetworkBall existingBall =
            FindFirstObjectByType<NetworkBall>();

        if (existingBall != null)
        {
            NetworkObject existingNetworkObject =
                existingBall.GetComponent<NetworkObject>();

            if (existingNetworkObject != null &&
                existingNetworkObject.IsSpawned)
            {
                gameManager.ServerRegisterBall(existingBall);

                Debug.Log(
                    $"[FOOTBALL SERVER] Existing ball reused: " +
                    $"{existingBall.name}, id={existingNetworkObject.NetworkObjectId}"
                );

                return true;
            }
        }

        if (networkBallPrefab == null)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Network Ball Prefab is NULL. " +
                "Assign the Ball prefab on FootballServerBootstrap."
            );

            return false;
        }

        Transform spawn = ResolveBallSpawnPoint();

        if (spawn == null)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] BallSpawnPoint not found."
            );

            return false;
        }

        Debug.Log(
            $"[FOOTBALL SERVER] Instantiating ball prefab " +
            $"{networkBallPrefab.name} at {spawn.position}."
        );

        GameObject instance = Instantiate(
            networkBallPrefab,
            spawn.position,
            spawn.rotation
        );

        NetworkObject networkObject =
            instance.GetComponent<NetworkObject>();

        NetworkBall networkBall =
            instance.GetComponent<NetworkBall>();

        if (networkObject == null)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Spawned Ball has no NetworkObject."
            );

            Destroy(instance);
            return false;
        }

        if (networkBall == null)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] Spawned Ball has no NetworkBall."
            );

            Destroy(instance);
            return false;
        }

        networkObject.Spawn(true);

        gameManager.ServerRegisterBall(networkBall);

        Debug.Log(
            $"[FOOTBALL SERVER] Ball spawned successfully. " +
            $"Name={instance.name}, " +
            $"NetworkObjectId={networkObject.NetworkObjectId}, " +
            $"Position={instance.transform.position}"
        );

        return true;
    }

    private Transform ResolveBallSpawnPoint()
    {
        if (ballSpawnPoint != null)
        {
            Debug.Log(
                $"[FOOTBALL SERVER] Using assigned BallSpawnPoint: " +
                $"{ballSpawnPoint.name} at {ballSpawnPoint.position}"
            );

            return ballSpawnPoint;
        }

        GameObject spawnObject = GameObject.Find("BallSpawnPoint");

        if (spawnObject == null)
        {
            Debug.LogError(
                "[FOOTBALL SERVER] No GameObject named BallSpawnPoint found."
            );

            return null;
        }

        ballSpawnPoint = spawnObject.transform;

        Debug.Log(
            $"[FOOTBALL SERVER] BallSpawnPoint found automatically at " +
            $"{ballSpawnPoint.position}"
        );

        return ballSpawnPoint;
    }

    private void OnDestroy()
    {
        if (NetworkManager.Singleton == null)
            return;

        NetworkManager.Singleton.ConnectionApprovalCallback -= ApprovalCheck;
        NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
        NetworkManager.Singleton.OnClientDisconnectCallback -= OnClientDisconnected;
    }
}
