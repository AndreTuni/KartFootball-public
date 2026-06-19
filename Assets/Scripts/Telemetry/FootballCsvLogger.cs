using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Netcode;
using UnityEngine;

public class FootballCsvLogger : MonoBehaviour
{
    [Header("References")]
    public FootballServerBootstrap bootstrap;
    public GameManager gameManager;

    [Header("Logging")]
    public bool enableLogging = true;
    public string experimentName = "football_bad_network_with_takeover";
    public float sampleInterval = 0.25f;
    public string logFolderName = "FootballLogs";

    [Header("Output Path")]
    public bool useCustomLogFolder = true;
    public string customLogFolderPath = "../../results/ServerSideCSVs";

    private readonly CultureInfo invariant = CultureInfo.InvariantCulture;
    private readonly Dictionary<ulong, PreviousSampleState> previousSamples =
        new Dictionary<ulong, PreviousSampleState>();

    private StreamWriter writer;
    private string currentLogPath;
    private float sampleTimer;
    private int matchSessionIndex;
    private bool isLogging;
    private MatchPhase lastPhase = MatchPhase.Lobby;

    public string CurrentBlindTestId { get; private set; } = "";
    public string CurrentMatchId { get; private set; } = "";
    public int CurrentSampleIndex { get; private set; }
    public int CurrentMatchSessionIndex => matchSessionIndex;
    public string CurrentLogPath => currentLogPath;

    public string CurrentRunId { get; private set; } = "no_run_id";
    public string CurrentModelId { get; private set; } = "no_model";
    public string CurrentScenarioId { get; private set; } = "no_scenario";
    public string CurrentExperimentName { get; private set; } = "no_experiment";

    private struct PreviousSampleState
    {
        public int receivedInputs;
        public int droppedInputs;
        public Vector3 position;
        public bool initialized;
    }

    public void SetBlindTestId(string blindTestId)
    {
        CurrentBlindTestId = blindTestId ?? "";
    }

    private void Update()
    {
        if (!enableLogging)
            return;

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsListening ||
            !NetworkManager.Singleton.IsServer)
        {
            CloseLogIfOpen();
            return;
        }

        ResolveReferences();

        if (gameManager == null)
            return;

        MatchPhase phase = gameManager.Phase.Value;

        if (!isLogging &&
            (phase == MatchPhase.Countdown ||
             phase == MatchPhase.Playing))
        {
            StartNewLog();
        }

        if (isLogging)
        {
            sampleTimer += Time.deltaTime;

            if (sampleTimer >= sampleInterval)
            {
                sampleTimer = 0f;
                WriteSampleRows();
            }

            if (phase == MatchPhase.Finished &&
                lastPhase != MatchPhase.Finished)
            {
                WriteSampleRows();
                CloseLogIfOpen();
            }
        }

        lastPhase = phase;
    }

    private void ResolveReferences()
    {
        if (bootstrap == null)
            bootstrap = FindFirstObjectByType<FootballServerBootstrap>();

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();
    }

    private void StartNewLog()
    {
        matchSessionIndex++;
        sampleTimer = 0f;
        CurrentSampleIndex = 0;
        previousSamples.Clear();

        CurrentMatchId =
            $"match_{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}_{Guid.NewGuid():N}";

        ResolveReferences();

        FootballRuntimeSnapshot snapshot =
            bootstrap != null ? bootstrap.GetRuntimeSnapshot() : null;

        CurrentRunId =
            bootstrap != null && bootstrap.ActiveConfig != null
                ? bootstrap.ActiveConfig.run_id
                : "no_run_id";

        CurrentModelId =
            snapshot != null ? snapshot.selectedModelId : "no_model";

        CurrentScenarioId =
            snapshot != null ? snapshot.effectiveScenarioId : "no_scenario";

        CurrentExperimentName =
            bootstrap != null && bootstrap.ActiveConfig != null
                ? bootstrap.ActiveConfig.experiment_name
                : experimentName;

        ResetKartMetricsForNewMatch();

        string folderPath = GetLogFolderPath();

        if (!Directory.Exists(folderPath))
            Directory.CreateDirectory(folderPath);

        string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", invariant);
        string fileName =
            $"{timestamp}_{CurrentMatchId}_{CurrentRunId}_" +
            $"{CurrentModelId}_{CurrentScenarioId}_match_" +
            $"{matchSessionIndex}.csv";

        currentLogPath = Path.Combine(folderPath, SanitizeFileName(fileName));

        writer = new StreamWriter(currentLogPath, false, Encoding.UTF8);
        writer.WriteLine(GetCsvHeader());
        writer.Flush();

        isLogging = true;

        Debug.Log(
            $"[FOOTBALL CSV] Logging started: {currentLogPath} | " +
            $"Session={matchSessionIndex}, Scenario={CurrentScenarioId}"
        );
    }

    private void ResetKartMetricsForNewMatch()
    {
        FootballKartMetrics[] metrics =
            FindObjectsByType<FootballKartMetrics>(FindObjectsSortMode.None);

        foreach (FootballKartMetrics metric in metrics)
        {
            if (metric != null)
                metric.ResetMetrics();
        }

        FootballBallEventTracker tracker =
            FindFirstObjectByType<FootballBallEventTracker>();

        if (tracker != null)
            tracker.ResetTouchChain();
    }

    private string GetLogFolderPath()
    {
        if (useCustomLogFolder &&
            !string.IsNullOrWhiteSpace(customLogFolderPath))
        {
            string expandedPath =
                Environment.ExpandEnvironmentVariables(customLogFolderPath);

            if (Path.IsPathRooted(expandedPath))
                return Path.GetFullPath(expandedPath);

            string buildRoot =
                Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

            return Path.GetFullPath(Path.Combine(buildRoot, expandedPath));
        }

        return Path.Combine(Application.persistentDataPath, logFolderName);
    }

    private void CloseLogIfOpen()
    {
        if (!isLogging)
            return;

        writer?.Flush();
        writer?.Close();
        writer = null;
        isLogging = false;

        Debug.Log(
            $"[FOOTBALL CSV] Logging finished: {currentLogPath} | " +
            $"Session={matchSessionIndex}, Scenario={CurrentScenarioId}"
        );
    }

    private string GetCsvHeader()
    {
        return string.Join(",",
            "blind_test_id",
            "match_id",
            "sample_index",
            "run_id",
            "model_id",
            "scenario_id",
            "experiment",
            "session_index",
            "unity_time",
            "match_time",
            "match_phase",
            "blue_score",
            "orange_score",

            "kart_name",
            "network_object_id",
            "owner_client_id",
            "display_name",
            "team",
            "slot",
            "is_human",
            "control_source",

            "is_degraded",
            "takeover_active",
            "latency_ms",
            "configured_packet_loss_percent",
            "received_inputs",
            "dropped_inputs",
            "sample_received_inputs",
            "sample_dropped_inputs",
            "sample_drop_ratio",

            "position_x",
            "position_y",
            "position_z",
            "forward_speed",
            "world_speed",
            "sample_displacement",

            "ball_touches",
            "meaningful_ball_touches",
            "ball_touch_impulse",
            "ball_control_seconds",
            "distance_travelled_with_last_touch",

            "successful_passes",
            "passes_received",
            "intercepted_passes",
            "possession_losses",

            "goals_scored",
            "assists",
            "own_goals",
            "goals_conceded_while_on_field",
            "team_goals",
            "team_goals_conceded",

            "shot_attempts",
            "shots_on_target",

            "wall_collisions",
            "opponent_collisions",
            "teammate_collisions",
            "ball_collisions",
            "total_collisions",
            "collisions_with_degraded_karts",
            "collisions_with_takeover_karts",
            "total_collision_impulse",
            "wall_collision_impulse",
            "opponent_collision_impulse",

            "distance_travelled",
            "average_speed",
            "maximum_speed",
            "idle_seconds",
            "stuck_events",
            "distance_to_ball",
            "distance_to_own_goal",
            "distance_to_opponent_goal",
            "distance_to_nearest_teammate",
            "distance_to_nearest_opponent",

            "takeover_activation_count",
            "takeover_active_seconds",
            "degradation_episode_count",
            "degradation_active_seconds",

            "human_ball_touches",
            "takeover_ball_touches",
            "human_successful_passes",
            "takeover_successful_passes",
            "human_goals",
            "takeover_goals",
            "human_collisions",
            "takeover_collisions"
        );
    }

    private void WriteSampleRows()
    {
        if (writer == null || gameManager == null)
            return;

        CurrentSampleIndex++;

        NetworkFootballKartAuthority[] karts =
            FindObjectsByType<NetworkFootballKartAuthority>(
                FindObjectsSortMode.None
            );

        foreach (NetworkFootballKartAuthority kart in karts)
        {
            if (kart == null || !kart.IsSpawned)
                continue;

            FootballKartMetrics metrics =
                kart.GetComponent<FootballKartMetrics>();

            PlayerTeam team =
                kart.GetComponent<PlayerTeam>();

            NetworkKartController controller =
                kart.GetComponent<NetworkKartController>();

            Rigidbody rb = kart.GetComponent<Rigidbody>();

            Vector3 position = kart.transform.position;
            ulong networkObjectId = kart.NetworkObjectId;

            int totalReceivedInputs = kart.simulatedPacketsReceived.Value;
            int totalDroppedInputs = kart.simulatedPacketsDropped.Value;

            PreviousSampleState previous = default;
            bool hasPrevious =
                previousSamples.TryGetValue(networkObjectId, out previous) &&
                previous.initialized;

            int sampleReceivedInputs = totalReceivedInputs;
            int sampleDroppedInputs = totalDroppedInputs;
            float sampleDisplacement = 0f;

            if (hasPrevious)
            {
                sampleReceivedInputs =
                    Mathf.Max(0, totalReceivedInputs - previous.receivedInputs);

                sampleDroppedInputs =
                    Mathf.Max(0, totalDroppedInputs - previous.droppedInputs);

                sampleDisplacement =
                    Vector3.Distance(position, previous.position);
            }

            int sampleTotalInputs =
                sampleReceivedInputs + sampleDroppedInputs;

            float sampleDropRatio = sampleTotalInputs > 0
                ? (float)sampleDroppedInputs / sampleTotalInputs
                : 0f;

            previousSamples[networkObjectId] = new PreviousSampleState
            {
                receivedInputs = totalReceivedInputs,
                droppedInputs = totalDroppedInputs,
                position = position,
                initialized = true
            };

            FootballControlSource controlSource = metrics != null
                ? metrics.GetCurrentControlSource()
                : FootballControlSource.Agent;

            string line = string.Join(",",
                Csv(CurrentBlindTestId),
                Csv(CurrentMatchId),
                CurrentSampleIndex.ToString(invariant),
                Csv(CurrentRunId),
                Csv(CurrentModelId),
                Csv(CurrentScenarioId),
                Csv(CurrentExperimentName),
                matchSessionIndex.ToString(invariant),
                Time.time.ToString("0.000", invariant),
                GetMatchTime().ToString("0.000", invariant),
                Csv(gameManager.Phase.Value.ToString()),
                gameManager.BlueScore.Value.ToString(invariant),
                gameManager.OrangeScore.Value.ToString(invariant),

                Csv(kart.name),
                networkObjectId.ToString(invariant),
                kart.OwnerClientId.ToString(invariant),
                Csv(kart.displayName.Value.ToString()),
                Csv(team != null ? team.Team.ToString() : "Unknown"),
                team != null ? team.Slot.Value.ToString(invariant) : "-1",
                Bool(kart.isHumanControlledKart),
                Csv(controlSource.ToString().ToLowerInvariant()),

                Bool(kart.IsConnectionCurrentlyDegraded),
                Bool(kart.takeoverActive.Value),
                kart.inputLatencyMs.Value.ToString("0.0", invariant),
                kart.configuredPacketLossPercent.Value.ToString("0.0", invariant),
                totalReceivedInputs.ToString(invariant),
                totalDroppedInputs.ToString(invariant),
                sampleReceivedInputs.ToString(invariant),
                sampleDroppedInputs.ToString(invariant),
                sampleDropRatio.ToString("0.0000", invariant),

                position.x.ToString("0.000", invariant),
                position.y.ToString("0.000", invariant),
                position.z.ToString("0.000", invariant),
                controller != null
                    ? controller.ForwardSpeed.ToString("0.000", invariant)
                    : "0",
                rb != null
                    ? rb.linearVelocity.magnitude.ToString("0.000", invariant)
                    : "0",
                sampleDisplacement.ToString("0.000", invariant),

                Int(metrics?.ballTouches),
                Int(metrics?.meaningfulBallTouches),
                Float(metrics?.ballTouchImpulse),
                Float(metrics?.ballControlSeconds),
                Float(metrics?.distanceTravelledWithLastTouch),

                Int(metrics?.successfulPasses),
                Int(metrics?.passesReceived),
                Int(metrics?.interceptedPasses),
                Int(metrics?.possessionLosses),

                Int(metrics?.goalsScored),
                Int(metrics?.assists),
                Int(metrics?.ownGoals),
                Int(metrics?.goalsConcededWhileOnField),
                Int(metrics?.teamGoals),
                Int(metrics?.teamGoalsConceded),

                Int(metrics?.shotAttempts),
                Int(metrics?.shotsOnTarget),

                Int(metrics?.wallCollisions),
                Int(metrics?.opponentCollisions),
                Int(metrics?.teammateCollisions),
                Int(metrics?.ballCollisions),
                Int(metrics?.totalCollisions),
                Int(metrics?.collisionsWithDegradedKarts),
                Int(metrics?.collisionsWithTakeoverKarts),
                Float(metrics?.totalCollisionImpulse),
                Float(metrics?.wallCollisionImpulse),
                Float(metrics?.opponentCollisionImpulse),

                Float(metrics?.distanceTravelled),
                Float(metrics?.averageSpeed),
                Float(metrics?.maximumSpeed),
                Float(metrics?.idleSeconds),
                Int(metrics?.stuckEvents),
                Float(metrics?.distanceToBall),
                Float(metrics?.distanceToOwnGoal),
                Float(metrics?.distanceToOpponentGoal),
                Float(metrics?.distanceToNearestTeammate),
                Float(metrics?.distanceToNearestOpponent),

                Int(metrics?.takeoverActivationCount),
                Float(metrics?.takeoverActiveSeconds),
                Int(metrics?.degradationEpisodeCount),
                Float(metrics?.degradationActiveSeconds),

                Int(metrics?.humanBallTouches),
                Int(metrics?.takeoverBallTouches),
                Int(metrics?.humanSuccessfulPasses),
                Int(metrics?.takeoverSuccessfulPasses),
                Int(metrics?.humanGoals),
                Int(metrics?.takeoverGoals),
                Int(metrics?.humanCollisions),
                Int(metrics?.takeoverCollisions)
            );

            writer.WriteLine(line);
        }

        writer.Flush();
    }

    private float GetMatchTime()
    {
        return gameManager != null
            ? Mathf.Max(
                0f,
                gameManager.matchDurationSeconds -
                gameManager.RemainingTime.Value
            )
            : 0f;
    }

    private string Bool(bool value)
    {
        return value ? "1" : "0";
    }

    private string Int(int? value)
    {
        return (value ?? 0).ToString(invariant);
    }

    private string Float(float? value)
    {
        return (value ?? 0f).ToString("0.000", invariant);
    }

    private string Csv(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        bool mustQuote =
            value.Contains(",") ||
            value.Contains("\"") ||
            value.Contains("\n") ||
            value.Contains("\r");

        if (!mustQuote)
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private string SanitizeFileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "unknown";

        foreach (char c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');

        return value;
    }

    private void OnApplicationQuit()
    {
        CloseLogIfOpen();
    }

    private void OnDisable()
    {
        CloseLogIfOpen();
    }
}
