using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum FootballBlindTestState
{
    Idle,
    WaitingForPlayers,
    WaitingToStartMatch,
    MatchRunning,
    WaitingForFeedback,
    Completed
}

public class FootballBlindTestManager : MonoBehaviour
{
    [Header("References")]
    public FootballServerBootstrap bootstrap;
    public NetworkFootballRosterSpawner rosterSpawner;
    public GameManager gameManager;
    public NetworkFootballFeedbackManager feedbackManager;
    public FootballCsvLogger footballCsvLogger;

    [Header("Runtime State")]
    public FootballBlindTestState state = FootballBlindTestState.Idle;

    private FootballServerConfig serverConfig;
    private readonly List<string> scenarioQueue = new List<string>();

    private int currentScenarioIndex = -1;
    private float startTimer;
    private bool startTimerScheduled;
    private MatchPhase lastPhase = MatchPhase.Lobby;

    public bool IsRunning =>
        state != FootballBlindTestState.Idle &&
        state != FootballBlindTestState.Completed;

    public string CurrentBlindScenarioId =>
        currentScenarioIndex >= 0 &&
        currentScenarioIndex < scenarioQueue.Count
            ? scenarioQueue[currentScenarioIndex]
            : "none";

    public int CurrentScenarioNumber =>
        currentScenarioIndex >= 0 ? currentScenarioIndex + 1 : 0;

    public int TotalScenarioCount => scenarioQueue.Count;
    public string CurrentBlindTestId { get; private set; } = "";

    private void Awake()
    {
        FindReferences();
    }

    private void Update()
    {
        FindReferences();

        if (serverConfig == null)
            return;

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        if (gameManager == null)
            return;

        MatchPhase phase = gameManager.Phase.Value;

        if (state == FootballBlindTestState.MatchRunning &&
            phase == MatchPhase.Finished &&
            lastPhase != MatchPhase.Finished)
        {
            OnBlindMatchFinished();
        }

        if (state == FootballBlindTestState.WaitingForFeedback)
        {
            if (feedbackManager != null)
            {
                feedbackManager.PruneDisconnectedRequiredClients(
                    GetConnectedClientIds()
                );

                if (feedbackManager.AllRequiredFeedbackSubmitted)
                {
                    Debug.Log(
                        "[FOOTBALL BLIND TEST] All required feedback " +
                        "submitted. Advancing."
                    );

                    AdvanceAfterFeedback();
                }
            }
        }

        if (state == FootballBlindTestState.WaitingForPlayers ||
            state == FootballBlindTestState.WaitingToStartMatch)
        {
            TickStartLogic();
        }

        lastPhase = phase;
    }

    private void FindReferences()
    {
        if (bootstrap == null)
            bootstrap = FindFirstObjectByType<FootballServerBootstrap>();

        if (rosterSpawner == null)
            rosterSpawner = FindFirstObjectByType<NetworkFootballRosterSpawner>();

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (feedbackManager == null)
            feedbackManager =
                FindFirstObjectByType<NetworkFootballFeedbackManager>();

        if (footballCsvLogger == null)
            footballCsvLogger = FindFirstObjectByType<FootballCsvLogger>();
    }

    public void Configure(FootballServerConfig config)
    {
        serverConfig = config;
    }

    public void StartBlindTest(FootballServerConfig config)
    {
        Configure(config);
        FindReferences();

        if (serverConfig == null)
        {
            Debug.LogError(
                "[FOOTBALL BLIND TEST] Cannot start: config is null."
            );
            return;
        }

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer)
        {
            Debug.LogWarning(
                "[FOOTBALL BLIND TEST] Cannot start: this instance is not server."
            );
            return;
        }

        if (bootstrap == null || gameManager == null)
        {
            Debug.LogError(
                "[FOOTBALL BLIND TEST] Cannot start: missing bootstrap or GameManager."
            );
            return;
        }

        MatchPhase phase = gameManager.Phase.Value;

        if (phase != MatchPhase.Lobby &&
            phase != MatchPhase.Finished)
        {
            Debug.LogWarning(
                $"[FOOTBALL BLIND TEST] Cannot start while phase is {phase}."
            );
            return;
        }

        feedbackManager?.CancelFeedbackCollection();

        System.Random rng = CreateRng(serverConfig);

        CurrentBlindTestId =
            $"bt_{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}_{Guid.NewGuid():N}";

        if (footballCsvLogger != null)
            footballCsvLogger.SetBlindTestId(CurrentBlindTestId);

        BuildScenarioQueue(serverConfig, rng);

        currentScenarioIndex = -1;
        startTimer = 0f;
        startTimerScheduled = false;

        Debug.Log(
            $"[FOOTBALL BLIND TEST] Started. " +
            $"Order=[{string.Join(", ", scenarioQueue)}]"
        );

        AdvanceToNextScenario();
    }

    public void StopBlindTest()
    {
        Debug.Log("[FOOTBALL BLIND TEST] Stopped.");

        state = FootballBlindTestState.Idle;
        scenarioQueue.Clear();
        currentScenarioIndex = -1;
        startTimerScheduled = false;

        if (footballCsvLogger != null)
            footballCsvLogger.SetBlindTestId("");

        feedbackManager?.CancelFeedbackCollection();
    }

    private System.Random CreateRng(FootballServerConfig config)
    {
        if (config.blind_test_random_seed >= 0)
            return new System.Random(config.blind_test_random_seed);

        return new System.Random(Guid.NewGuid().GetHashCode());
    }

    private void BuildScenarioQueue(
        FootballServerConfig config,
        System.Random rng
    )
    {
        scenarioQueue.Clear();

        string[] scenarios = config.blind_test_scenarios;

        if (scenarios == null || scenarios.Length == 0)
        {
            scenarios = new[]
            {
                "normal",
                "bad_without_takeover",
                "bad_with_takeover"
            };
        }

        foreach (string scenario in scenarios)
        {
            if (!string.IsNullOrWhiteSpace(scenario))
                scenarioQueue.Add(scenario.Trim());
        }

        Shuffle(scenarioQueue, rng);

        Debug.Log(
            $"[FOOTBALL BLIND TEST] Scenario queue: " +
            $"{string.Join(", ", scenarioQueue)}"
        );
    }

    private void Shuffle<T>(IList<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private void AdvanceToNextScenario()
    {
        currentScenarioIndex++;

        if (currentScenarioIndex >= scenarioQueue.Count)
        {
            if (serverConfig.blind_test_repeat_batches)
            {
                System.Random rng = CreateRng(serverConfig);
                BuildScenarioQueue(serverConfig, rng);
                currentScenarioIndex = 0;
            }
            else
            {
                state = FootballBlindTestState.Completed;
                Debug.Log("[FOOTBALL BLIND TEST] Completed all scenarios.");
                return;
            }
        }

        string scenarioId = scenarioQueue[currentScenarioIndex];

        bool applied = bootstrap.ApplyRuntimeConfiguration(
            bootstrap.gameMode,
            scenarioId,
            FootballExperimentDeliveryMode.Manual,
            bootstrap.selectedModelId,
            bootstrap.fillEmptySlotsWithAI,
            bootstrap.minimumClientsToStart,
            bootstrap.matchDurationSeconds,
            bootstrap.countdownSeconds,
            bootstrap.goalBannerSeconds,
            out string message
        );

        if (!applied)
        {
            Debug.LogError(
                $"[FOOTBALL BLIND TEST] Failed to apply scenario: {message}"
            );

            state = FootballBlindTestState.Idle;
            return;
        }

        state = FootballBlindTestState.WaitingForPlayers;
        startTimerScheduled = false;

        Debug.Log(
            $"[FOOTBALL BLIND TEST] Ready for match " +
            $"{CurrentScenarioNumber}/{TotalScenarioCount}. " +
            $"Scenario={scenarioId}"
        );
    }

    private void TickStartLogic()
    {
        if (NetworkManager.Singleton == null || bootstrap == null)
            return;

        MatchPhase phase = gameManager != null
            ? gameManager.Phase.Value
            : MatchPhase.Lobby;

        if (phase != MatchPhase.Lobby &&
            phase != MatchPhase.Finished)
        {
            startTimerScheduled = false;
            return;
        }

        int connectedClients =
            NetworkManager.Singleton.ConnectedClientsIds.Count;

        int minimumClients =
            Mathf.Max(1, serverConfig.minimum_clients_to_start);

        if (connectedClients < minimumClients)
        {
            state = FootballBlindTestState.WaitingForPlayers;
            startTimerScheduled = false;
            return;
        }

        state = FootballBlindTestState.WaitingToStartMatch;

        if (!startTimerScheduled)
        {
            startTimer =
                Mathf.Max(0f, serverConfig.auto_start_delay_seconds);

            startTimerScheduled = true;

            Debug.Log(
                $"[FOOTBALL BLIND TEST] Match auto-start scheduled in " +
                $"{startTimer:0.0}s. Connected={connectedClients}/" +
                $"{minimumClients}, Scenario={CurrentBlindScenarioId}"
            );

            return;
        }

        startTimer -= Time.deltaTime;

        if (startTimer > 0f)
            return;

        connectedClients = NetworkManager.Singleton.ConnectedClientsIds.Count;

        if (connectedClients < minimumClients)
        {
            startTimerScheduled = false;
            state = FootballBlindTestState.WaitingForPlayers;
            return;
        }

        startTimerScheduled = false;

        Debug.Log(
            $"[FOOTBALL BLIND TEST] Starting match " +
            $"{CurrentScenarioNumber}/{TotalScenarioCount}. " +
            $"Scenario={CurrentBlindScenarioId}"
        );

        bool started = bootstrap.StartConfiguredMatch(out string message);

        if (!started)
        {
            Debug.LogWarning(
                $"[FOOTBALL BLIND TEST] Start match failed: {message}"
            );

            state = FootballBlindTestState.WaitingToStartMatch;
            return;
        }

        state = FootballBlindTestState.MatchRunning;
    }

    private void OnBlindMatchFinished()
    {
        state = FootballBlindTestState.WaitingForFeedback;

        List<ulong> requiredClients = GetHumanParticipantClientIds();

        if (feedbackManager != null)
        {
            feedbackManager.BeginFeedbackCollectionForCurrentMatch(
                requiredClients
            );
        }

        Debug.Log(
            "[FOOTBALL BLIND TEST] Match finished. Waiting for feedback " +
            $"from {requiredClients.Count} client(s)."
        );

        if (requiredClients.Count == 0)
        {
            Debug.LogWarning(
                "[FOOTBALL BLIND TEST] No human participants found. Advancing."
            );

            AdvanceAfterFeedback();
        }
    }

    private List<ulong> GetHumanParticipantClientIds()
    {
        List<ulong> ids = new List<ulong>();

        NetworkFootballKartAuthority[] karts =
            FindObjectsByType<NetworkFootballKartAuthority>(
                FindObjectsSortMode.None
            );

        foreach (NetworkFootballKartAuthority kart in karts)
        {
            if (kart == null || !kart.isHumanControlledKart)
                continue;

            ulong ownerId = kart.OwnerClientId;

            if (!IsConnectedHumanClient(ownerId))
                continue;

            if (!ids.Contains(ownerId))
                ids.Add(ownerId);
        }

        return ids;
    }

    private bool IsConnectedHumanClient(ulong clientId)
    {
        if (NetworkManager.Singleton == null)
            return false;

        foreach (ulong connectedClientId in
                 NetworkManager.Singleton.ConnectedClientsIds)
        {
            if (connectedClientId == clientId)
                return true;
        }

        return false;
    }

    private List<ulong> GetConnectedClientIds()
    {
        List<ulong> ids = new List<ulong>();

        if (NetworkManager.Singleton == null)
            return ids;

        foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
            ids.Add(clientId);

        return ids;
    }

    private void AdvanceAfterFeedback()
    {
        feedbackManager?.CancelFeedbackCollection();
        AdvanceToNextScenario();
    }
}
