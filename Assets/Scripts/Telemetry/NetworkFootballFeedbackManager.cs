using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

public class NetworkFootballFeedbackManager : MonoBehaviour
{
    private const string MessageName = "football_post_match_feedback_v1";
    private const string PromptMessageName = "football_feedback_prompt_v1";
    private const string CancelPromptMessageName = "football_feedback_cancel_v1";
    private const string QuestionnaireVersion = "football_post_match_blind_v1";
    private const int RatingMin = 1;
    private const int RatingMax = 7;

    [Header("References")]
    public FootballServerBootstrap bootstrap;
    public GameManager gameManager;
    public FootballCsvLogger footballCsvLogger;

    [Header("Output")]
    public string resultsFolderPath = "../../results/HumanFeedbackCSVs";
    public string feedbackFileName = "human_feedback_post_match_v1.csv";

    private readonly HashSet<string> submittedFeedbackKeys =
        new HashSet<string>();

    private readonly HashSet<ulong> requiredFeedbackClients =
        new HashSet<ulong>();

    private readonly HashSet<ulong> submittedFeedbackClients =
        new HashSet<ulong>();

    private string feedbackFilePath;
    private string feedbackCollectionMatchId = "";
    private int feedbackCollectionSessionIndex = -1;
    private bool feedbackCollectionActive;
    private bool messageHandlerRegistered;
    private bool clientFeedbackPromptActive;
    private string clientPromptMatchId = "";

    public bool IsFeedbackCollectionActive => feedbackCollectionActive;
    public bool IsClientFeedbackPromptActive => clientFeedbackPromptActive;
    public int RequiredFeedbackCount => requiredFeedbackClients.Count;
    public int SubmittedFeedbackCount => submittedFeedbackClients.Count;

    public bool AllRequiredFeedbackSubmitted
    {
        get
        {
            if (!feedbackCollectionActive)
                return true;

            if (requiredFeedbackClients.Count == 0)
                return true;

            return submittedFeedbackClients.Count >=
                   requiredFeedbackClients.Count;
        }
    }

    private void Awake()
    {
        FindReferences();
    }

    private void Update()
    {
        FindReferences();
        EnsureMessageHandlerRegistered();
    }

    private void FindReferences()
    {
        if (bootstrap == null)
            bootstrap = FindFirstObjectByType<FootballServerBootstrap>();

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (footballCsvLogger == null)
            footballCsvLogger = FindFirstObjectByType<FootballCsvLogger>();
    }

    private void EnsureMessageHandlerRegistered()
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (messageHandlerRegistered ||
            nm == null ||
            !nm.IsListening ||
            nm.CustomMessagingManager == null)
        {
            return;
        }

        if (nm.IsServer)
        {
            nm.CustomMessagingManager.RegisterNamedMessageHandler(
                MessageName,
                OnFeedbackMessageReceived
            );

            InitializeFile();
        }

        if (nm.IsClient)
        {
            nm.CustomMessagingManager.RegisterNamedMessageHandler(
                PromptMessageName,
                OnFeedbackPromptReceived
            );

            nm.CustomMessagingManager.RegisterNamedMessageHandler(
                CancelPromptMessageName,
                OnFeedbackPromptCancelled
            );
        }

        messageHandlerRegistered = true;
    }

    public void BeginFeedbackCollectionForCurrentMatch(
        IEnumerable<ulong> requiredClientIds
    )
    {
        if (!IsServer())
            return;

        FindReferences();

        requiredFeedbackClients.Clear();
        submittedFeedbackClients.Clear();

        feedbackCollectionMatchId =
            footballCsvLogger != null ? footballCsvLogger.CurrentMatchId : "";

        feedbackCollectionSessionIndex =
            footballCsvLogger != null
                ? footballCsvLogger.CurrentMatchSessionIndex
                : -1;

        feedbackCollectionActive = true;

        if (requiredClientIds != null)
        {
            foreach (ulong clientId in requiredClientIds)
                requiredFeedbackClients.Add(clientId);
        }

        Debug.Log(
            $"[FOOTBALL FEEDBACK] Collection started. " +
            $"MatchId={feedbackCollectionMatchId}, " +
            $"Session={feedbackCollectionSessionIndex}, " +
            $"RequiredClients={requiredFeedbackClients.Count}"
        );

        if (requiredFeedbackClients.Count == 0)
        {
            feedbackCollectionActive = false;
        }
        else
        {
            SendFeedbackPromptToRequiredClients();
        }
    }

    public void CancelFeedbackCollection()
    {
        SendFeedbackPromptCancelToRequiredClients();

        requiredFeedbackClients.Clear();
        submittedFeedbackClients.Clear();
        feedbackCollectionMatchId = "";
        feedbackCollectionSessionIndex = -1;
        feedbackCollectionActive = false;
    }

    public void PruneDisconnectedRequiredClients(
        IEnumerable<ulong> connectedClientIds
    )
    {
        if (!IsServer() || !feedbackCollectionActive)
            return;

        HashSet<ulong> connected = new HashSet<ulong>();

        if (connectedClientIds != null)
        {
            foreach (ulong clientId in connectedClientIds)
                connected.Add(clientId);
        }

        List<ulong> toRemove = new List<ulong>();

        foreach (ulong requiredClientId in requiredFeedbackClients)
        {
            if (!connected.Contains(requiredClientId))
                toRemove.Add(requiredClientId);
        }

        foreach (ulong disconnectedClientId in toRemove)
        {
            requiredFeedbackClients.Remove(disconnectedClientId);
            submittedFeedbackClients.Remove(disconnectedClientId);

            Debug.LogWarning(
                "[FOOTBALL FEEDBACK] Removed disconnected client from " +
                $"feedback wait list: {disconnectedClientId}"
            );
        }

        if (requiredFeedbackClients.Count == 0)
        {
            feedbackCollectionActive = false;
            Debug.LogWarning(
                "[FOOTBALL FEEDBACK] No required feedback clients remain."
            );
        }
    }

    public void SubmitFeedbackFromClient(
        int kartInputResponsiveness,
        int perceivedControl,
        int trajectoryCoherence,
        int inputMismatch,
        int motionSmoothness,
        int unnaturalCorrections,
        int frustration,
        int performanceSatisfaction,
        string comment
    )
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (nm == null ||
            !nm.IsClient ||
            !nm.IsListening ||
            nm.CustomMessagingManager == null)
        {
            return;
        }

        comment ??= "";

        if (comment.Length > 2000)
            comment = comment.Substring(0, 2000);

        using FastBufferWriter writer =
            new FastBufferWriter(8192, Allocator.Temp);

        writer.WriteValueSafe(ClampRating(kartInputResponsiveness));
        writer.WriteValueSafe(ClampRating(perceivedControl));
        writer.WriteValueSafe(ClampRating(trajectoryCoherence));
        writer.WriteValueSafe(ClampRating(inputMismatch));
        writer.WriteValueSafe(ClampRating(motionSmoothness));
        writer.WriteValueSafe(ClampRating(unnaturalCorrections));
        writer.WriteValueSafe(ClampRating(frustration));
        writer.WriteValueSafe(ClampRating(performanceSatisfaction));
        writer.WriteValueSafe(comment);

        nm.CustomMessagingManager.SendNamedMessage(
            MessageName,
            NetworkManager.ServerClientId,
            writer,
            NetworkDelivery.ReliableSequenced
        );
    }

    private void OnFeedbackMessageReceived(
        ulong senderClientId,
        FastBufferReader reader
    )
    {
        if (!IsServer())
            return;

        reader.ReadValueSafe(out int kartInputResponsiveness);
        reader.ReadValueSafe(out int perceivedControl);
        reader.ReadValueSafe(out int trajectoryCoherence);
        reader.ReadValueSafe(out int inputMismatch);
        reader.ReadValueSafe(out int motionSmoothness);
        reader.ReadValueSafe(out int unnaturalCorrections);
        reader.ReadValueSafe(out int frustration);
        reader.ReadValueSafe(out int performanceSatisfaction);
        reader.ReadValueSafe(out string comment);

        WriteFeedback(
            senderClientId,
            kartInputResponsiveness,
            perceivedControl,
            trajectoryCoherence,
            inputMismatch,
            motionSmoothness,
            unnaturalCorrections,
            frustration,
            performanceSatisfaction,
            comment
        );
    }

    private void InitializeFile()
    {
        if (!IsServer())
            return;

        string folder;

        if (Path.IsPathRooted(resultsFolderPath))
        {
            folder = Path.GetFullPath(resultsFolderPath);
        }
        else
        {
            string buildRoot =
                Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

            folder = Path.GetFullPath(
                Path.Combine(buildRoot, resultsFolderPath)
            );
        }

        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        feedbackFilePath = Path.Combine(folder, feedbackFileName);

        if (!File.Exists(feedbackFilePath))
        {
            string header =
                "timestamp_utc," +
                "questionnaire_version," +
                "blind_test_id," +
                "match_id," +
                "run_id," +
                "model_id," +
                "scenario_id," +
                "session_index," +
                "match_phase," +
                "client_id," +
                "kart_input_responsiveness," +
                "perceived_control," +
                "trajectory_coherence," +
                "input_mismatch," +
                "motion_smoothness," +
                "unnatural_corrections," +
                "frustration," +
                "performance_satisfaction," +
                "comment";

            File.WriteAllText(
                feedbackFilePath,
                header + Environment.NewLine,
                Encoding.UTF8
            );
        }

        Debug.Log(
            $"[FOOTBALL FEEDBACK] Feedback CSV initialized: " +
            $"{feedbackFilePath}"
        );
    }

    private void WriteFeedback(
        ulong clientId,
        int kartInputResponsiveness,
        int perceivedControl,
        int trajectoryCoherence,
        int inputMismatch,
        int motionSmoothness,
        int unnaturalCorrections,
        int frustration,
        int performanceSatisfaction,
        string comment
    )
    {
        FindReferences();

        if (string.IsNullOrEmpty(feedbackFilePath))
            InitializeFile();

        string blindTestId = footballCsvLogger != null
            ? footballCsvLogger.CurrentBlindTestId
            : "unknown_blind_test";

        string matchId = footballCsvLogger != null
            ? footballCsvLogger.CurrentMatchId
            : "unknown_match";

        string runId = footballCsvLogger != null
            ? footballCsvLogger.CurrentRunId
            : "unknown_run";

        string modelId = footballCsvLogger != null
            ? footballCsvLogger.CurrentModelId
            : "unknown_model";

        string scenarioId = footballCsvLogger != null
            ? footballCsvLogger.CurrentScenarioId
            : "unknown_scenario";

        int sessionIndex = footballCsvLogger != null
            ? footballCsvLogger.CurrentMatchSessionIndex
            : -1;

        string phase = gameManager != null
            ? gameManager.Phase.Value.ToString()
            : "Unknown";

        string feedbackKey = $"{matchId}_{clientId}";

        if (submittedFeedbackKeys.Contains(feedbackKey))
        {
            Debug.LogWarning(
                $"[FOOTBALL FEEDBACK] Duplicate feedback ignored. " +
                $"MatchId={matchId}, Client={clientId}"
            );

            RegisterFeedbackSubmission(clientId, matchId, sessionIndex);
            return;
        }

        submittedFeedbackKeys.Add(feedbackKey);

        comment ??= "";

        if (comment.Length > 2000)
            comment = comment.Substring(0, 2000);

        string line =
            Csv(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)) + "," +
            Csv(QuestionnaireVersion) + "," +
            Csv(blindTestId) + "," +
            Csv(matchId) + "," +
            Csv(runId) + "," +
            Csv(modelId) + "," +
            Csv(scenarioId) + "," +
            sessionIndex.ToString(CultureInfo.InvariantCulture) + "," +
            Csv(phase) + "," +
            clientId.ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(kartInputResponsiveness).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(perceivedControl).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(trajectoryCoherence).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(inputMismatch).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(motionSmoothness).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(unnaturalCorrections).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(frustration).ToString(CultureInfo.InvariantCulture) + "," +
            ClampRating(performanceSatisfaction).ToString(CultureInfo.InvariantCulture) + "," +
            Csv(comment);

        File.AppendAllText(
            feedbackFilePath,
            line + Environment.NewLine,
            Encoding.UTF8
        );

        RegisterFeedbackSubmission(clientId, matchId, sessionIndex);

        Debug.Log(
            $"[FOOTBALL FEEDBACK] Received post-match feedback. " +
            $"BlindTestId={blindTestId}, MatchId={matchId}, " +
            $"Client={clientId}, Run={runId}, Scenario={scenarioId}, " +
            $"Model={modelId}, Session={sessionIndex}"
        );
    }

    private void RegisterFeedbackSubmission(
        ulong clientId,
        string matchId,
        int sessionIndex
    )
    {
        if (!feedbackCollectionActive)
            return;

        if (matchId != feedbackCollectionMatchId)
        {
            Debug.LogWarning(
                $"[FOOTBALL FEEDBACK] Feedback match mismatch. " +
                $"ReceivedMatchId={matchId}, " +
                $"ExpectedMatchId={feedbackCollectionMatchId}, " +
                $"Client={clientId}"
            );

            return;
        }

        if (sessionIndex != feedbackCollectionSessionIndex)
        {
            Debug.LogWarning(
                $"[FOOTBALL FEEDBACK] Feedback session mismatch. " +
                $"ReceivedSession={sessionIndex}, " +
                $"ExpectedSession={feedbackCollectionSessionIndex}, " +
                $"Client={clientId}"
            );

            return;
        }

        if (!requiredFeedbackClients.Contains(clientId))
            return;

        submittedFeedbackClients.Add(clientId);

        Debug.Log(
            $"[FOOTBALL FEEDBACK] Client {clientId} submitted feedback. " +
            $"MatchId={matchId}, " +
            $"Progress={submittedFeedbackClients.Count}/" +
            $"{requiredFeedbackClients.Count}"
        );

        if (AllRequiredFeedbackSubmitted)
        {
            feedbackCollectionActive = false;
            SendFeedbackPromptCancelToRequiredClients();
            Debug.Log("[FOOTBALL FEEDBACK] All required feedback submitted.");
        }
    }

    private void SendFeedbackPromptToRequiredClients()
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (nm == null ||
            !nm.IsServer ||
            nm.CustomMessagingManager == null)
        {
            return;
        }

        foreach (ulong clientId in requiredFeedbackClients)
        {
            if (!IsClientConnected(nm, clientId))
                continue;

            using FastBufferWriter writer =
                new FastBufferWriter(512, Allocator.Temp);

            writer.WriteValueSafe(feedbackCollectionMatchId);
            writer.WriteValueSafe(feedbackCollectionSessionIndex);

            nm.CustomMessagingManager.SendNamedMessage(
                PromptMessageName,
                clientId,
                writer,
                NetworkDelivery.ReliableSequenced
            );
        }
    }

    private void SendFeedbackPromptCancelToRequiredClients()
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (nm == null ||
            !nm.IsServer ||
            nm.CustomMessagingManager == null)
        {
            return;
        }

        foreach (ulong clientId in requiredFeedbackClients)
        {
            if (!IsClientConnected(nm, clientId))
                continue;

            using FastBufferWriter writer =
                new FastBufferWriter(128, Allocator.Temp);

            writer.WriteValueSafe(feedbackCollectionMatchId);

            nm.CustomMessagingManager.SendNamedMessage(
                CancelPromptMessageName,
                clientId,
                writer,
                NetworkDelivery.ReliableSequenced
            );
        }
    }

    private void OnFeedbackPromptReceived(
        ulong senderClientId,
        FastBufferReader reader
    )
    {
        reader.ReadValueSafe(out string matchId);
        reader.ReadValueSafe(out int _);

        clientPromptMatchId = matchId ?? "";
        clientFeedbackPromptActive = true;
    }

    private void OnFeedbackPromptCancelled(
        ulong senderClientId,
        FastBufferReader reader
    )
    {
        reader.ReadValueSafe(out string matchId);

        if (string.IsNullOrEmpty(matchId) ||
            string.IsNullOrEmpty(clientPromptMatchId) ||
            matchId == clientPromptMatchId)
        {
            clientPromptMatchId = "";
            clientFeedbackPromptActive = false;
        }
    }

    public void MarkClientFeedbackSubmitted()
    {
        clientFeedbackPromptActive = false;
    }

    private bool IsClientConnected(NetworkManager nm, ulong clientId)
    {
        if (nm == null)
            return false;

        foreach (ulong connectedClientId in nm.ConnectedClientsIds)
        {
            if (connectedClientId == clientId)
                return true;
        }

        return false;
    }

    private bool IsServer()
    {
        return NetworkManager.Singleton != null &&
               NetworkManager.Singleton.IsServer;
    }

    private int ClampRating(int value)
    {
        return Mathf.Clamp(value, RatingMin, RatingMax);
    }

    private string Csv(string value)
    {
        value ??= "";
        value = value.Replace("\"", "\"\"");
        return $"\"{value}\"";
    }

    private void OnDisable()
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (messageHandlerRegistered &&
            nm != null &&
            nm.CustomMessagingManager != null)
        {
            if (nm.IsServer)
            {
                nm.CustomMessagingManager.UnregisterNamedMessageHandler(
                    MessageName
                );
            }

            if (nm.IsClient)
            {
                nm.CustomMessagingManager.UnregisterNamedMessageHandler(
                    PromptMessageName
                );

                nm.CustomMessagingManager.UnregisterNamedMessageHandler(
                    CancelPromptMessageName
                );
            }
        }

        messageHandlerRegistered = false;
    }
}
