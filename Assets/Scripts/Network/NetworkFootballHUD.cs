using Unity.Netcode;
using UnityEngine;

public class NetworkFootballHUD : MonoBehaviour
{
    public GameManager gameManager;

    private GUIStyle bigCenterStyle;
    private GUIStyle panelStyle;
    private GUIStyle hudBoxStyle;
    private Texture2D hudBackgroundTexture;

    [Header("Blind Test")]
    public bool showNetworkDiagnostics = false;
    public bool showScenarioInfo = false;

    [Header("GO Presentation")]
    public float goDisplaySeconds = 3f;

    private float goVisibleUntil = -1f;
    private MatchPhase previousObservedPhase;
    private bool phaseObservationInitialized;

    private void Awake()
    {
        if (GetComponent<FootballHumanFeedbackGUI>() == null)
            gameObject.AddComponent<FootballHumanFeedbackGUI>();

        bigCenterStyle = new GUIStyle
        {
            fontSize = 72,
            alignment = TextAnchor.MiddleCenter
        };
        bigCenterStyle.normal.textColor = Color.white;

        panelStyle = new GUIStyle
        {
            fontSize = 20,
            wordWrap = false
        };
        panelStyle.normal.textColor = Color.white;

        hudBackgroundTexture = MakeTexture(
            1,
            1,
            new Color(0f, 0f, 0f, 0.45f)
        );

        hudBoxStyle = new GUIStyle();
        hudBoxStyle.normal.background = hudBackgroundTexture;
        hudBoxStyle.padding = new RectOffset(16, 16, 14, 14);
    }

    private Texture2D MakeTexture(int width, int height, Color color)
    {
        Color[] pixels = new Color[width * height];

        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = color;

        Texture2D texture = new Texture2D(width, height);
        texture.SetPixels(pixels);
        texture.Apply();

        return texture;
    }

    private void OnGUI()
    {
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (gameManager == null)
            return;

        MatchPhase phase = gameManager.Phase.Value;

        DrawMatchInfo(phase);

        if (phase == MatchPhase.GoalPause && gameManager.GoalBannerVisible.Value)
        {
            DrawGoalBanner((FootballTeam)gameManager.GoalBannerTeam.Value);
        }
        else if (phase == MatchPhase.Countdown)
        {
            DrawCountdown();
        }
        else if (phase == MatchPhase.Playing && Time.unscaledTime < goVisibleUntil)
        {
            DrawGo();
        }
        else if (phase == MatchPhase.Finished)
        {
            DrawFinished();
        }
    }

    private void DrawMatchInfo(MatchPhase phase)
    {
        NetworkFootballKartAuthority localKart = FindLocalHumanKart();

        Rect hudRect = new Rect(Screen.width - 430, 10, 410, 310);

        GUILayout.BeginArea(hudRect, hudBoxStyle);

        GUILayout.Label($"Match State: {phase}", panelStyle);
        GUILayout.Label($"Time Remaining: {gameManager.RemainingTime.Value:0.0}s", panelStyle);

        GUILayout.Space(8);

        GUILayout.Label($"BLUE   {gameManager.BlueScore.Value}", panelStyle);
        GUILayout.Label($"ORANGE {gameManager.OrangeScore.Value}", panelStyle);

        GUILayout.Space(8);

        if (localKart != null)
        {
            PlayerTeam team = localKart.GetComponent<PlayerTeam>();

            GUILayout.Label($"Your Kart: {localKart.displayName.Value}", panelStyle);

            if (team != null)
                GUILayout.Label($"Team: {team.Team}", panelStyle);

            if (showNetworkDiagnostics)
            {
                GUILayout.Space(8);

                GUILayout.Label(
                    $"Latency: {localKart.inputLatencyMs.Value:0} ms",
                    panelStyle
                );

                GUILayout.Label(
                    $"Input Age: {localKart.inputAgeSeconds.Value:0.00}s",
                    panelStyle
                );

                GUILayout.Label(
                    $"Loss: {localKart.configuredPacketLossPercent.Value:0}%",
                    panelStyle
                );

                GUILayout.Label(
                    $"Received: {localKart.simulatedPacketsReceived.Value}",
                    panelStyle
                );

                GUILayout.Label(
                    $"Dropped: {localKart.simulatedPacketsDropped.Value}",
                    panelStyle
                );

                GUILayout.Label(
                    $"AI Takeover: {localKart.takeoverActive.Value}",
                    panelStyle
                );
            }
        }
        else
        {
            if (NetworkManager.Singleton != null &&
                NetworkManager.Singleton.IsServer &&
                !NetworkManager.Singleton.IsClient)
            {
                GUILayout.Label("Server view", panelStyle);
            }
            else
            {
                GUILayout.Label("No local human kart found", panelStyle);
            }
        }

        GUILayout.EndArea();
    }

    private void DrawCountdown()
    {
        int seconds = Mathf.CeilToInt(gameManager.CountdownRemaining.Value);
        string text = seconds > 0 ? seconds.ToString() : "GO!";

        GUI.Label(
            new Rect(0, Screen.height * 0.35f, Screen.width, 120),
            text,
            bigCenterStyle
        );
    }

    private void DrawGo()
    {
        GUI.Label(
            new Rect(0, Screen.height * 0.35f, Screen.width, 120),
            "GO!",
            bigCenterStyle
        );
    }

    private void DrawFinished()
    {
        string winner;

        if (gameManager.BlueScore.Value > gameManager.OrangeScore.Value)
            winner = "BLUE WINS";
        else if (gameManager.OrangeScore.Value > gameManager.BlueScore.Value)
            winner = "ORANGE WINS";
        else
            winner = "DRAW";

        string text =
            "MATCH FINISHED\n\n" +
            $"{winner}\n\n" +
            $"Blue {gameManager.BlueScore.Value} - {gameManager.OrangeScore.Value} Orange";

        GUI.Label(
            new Rect(0, Screen.height * 0.25f, Screen.width, 260),
            text,
            bigCenterStyle
        );
    }

    private void DrawGoalBanner(FootballTeam team)
    {
        string text = team == FootballTeam.Blue ? "Team BLUE Scored!" : "Team ORANGE Scored!";
        Color color = team == FootballTeam.Blue
            ? new Color(0.15f, 0.45f, 1f)
            : new Color(1f, 0.45f, 0.05f);

        Color previousColor = bigCenterStyle.normal.textColor;
        bigCenterStyle.normal.textColor = color;

        GUI.Label(
            new Rect(0, Screen.height * 0.30f, Screen.width, 140),
            text,
            bigCenterStyle
        );

        bigCenterStyle.normal.textColor = previousColor;
    }

    private NetworkFootballKartAuthority FindLocalHumanKart()
    {
        NetworkFootballKartAuthority[] karts =
            FindObjectsByType<NetworkFootballKartAuthority>(FindObjectsSortMode.None);

        foreach (NetworkFootballKartAuthority kart in karts)
        {
            if (kart == null)
                continue;

            if (kart.IsOwner && kart.isHumanControlledKart)
                return kart;
        }

        return null;
    }

    private void Update()
    {
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (gameManager == null)
            return;

        MatchPhase currentPhase = gameManager.Phase.Value;

        if (!phaseObservationInitialized)
        {
            previousObservedPhase = currentPhase;
            phaseObservationInitialized = true;
            return;
        }

        if (currentPhase == previousObservedPhase)
            return;

        // Mostra GO soltanto quando il server passa
        // dal countdown alla fase Playing.
        if (currentPhase == MatchPhase.Playing &&
            previousObservedPhase == MatchPhase.Countdown)
        {
            goVisibleUntil =
                Time.unscaledTime + goDisplaySeconds;
        }
        else if (currentPhase != MatchPhase.Playing)
        {
            goVisibleUntil = -1f;
        }

        previousObservedPhase = currentPhase;
    }
}
