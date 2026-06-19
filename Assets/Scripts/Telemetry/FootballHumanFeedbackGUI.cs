using Unity.Netcode;
using UnityEngine;

public class FootballHumanFeedbackGUI : MonoBehaviour
{
    public GameManager gameManager;
    public NetworkFootballFeedbackManager feedbackManager;

    private const int RatingMin = 1;
    private const int RatingMax = 7;
    private const int RatingNeutral = 4;

    private int kartInputResponsiveness = RatingNeutral;
    private int perceivedControl = RatingNeutral;
    private int trajectoryCoherence = RatingNeutral;
    private int inputMismatch = RatingNeutral;
    private int motionSmoothness = RatingNeutral;
    private int unnaturalCorrections = RatingNeutral;
    private int frustration = RatingNeutral;
    private int performanceSatisfaction = RatingNeutral;

    private string comment = "";
    private bool submitted;
    private MatchPhase lastPhase = (MatchPhase)(-1);
    private Vector2 scrollPosition;

    private GUIStyle boxStyle;
    private GUIStyle titleStyle;
    private GUIStyle labelStyle;
    private GUIStyle smallLabelStyle;
    private GUIStyle buttonStyle;
    private GUIStyle textAreaStyle;
    private GUIStyle questionBoxStyle;
    private bool stylesInitialized;

    private void OnGUI()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsClient)
        {
            return;
        }

        if (NetworkManager.Singleton.IsServer &&
            !NetworkManager.Singleton.IsHost)
        {
            return;
        }

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        if (feedbackManager == null)
        {
            feedbackManager =
                FindFirstObjectByType<NetworkFootballFeedbackManager>();

            if (feedbackManager == null)
                feedbackManager = gameObject.AddComponent<NetworkFootballFeedbackManager>();
        }

        if (gameManager == null || feedbackManager == null)
            return;

        MatchPhase phase = gameManager.Phase.Value;

        if (phase != lastPhase)
        {
            if (phase == MatchPhase.Finished)
                ResetForm();
            else
                submitted = false;

            lastPhase = phase;
        }

        if (phase != MatchPhase.Finished ||
            !feedbackManager.IsClientFeedbackPromptActive)
        {
            return;
        }

        InitStyles();
        DrawFeedbackWindow();
    }

    private void ResetForm()
    {
        kartInputResponsiveness = RatingNeutral;
        perceivedControl = RatingNeutral;
        trajectoryCoherence = RatingNeutral;
        inputMismatch = RatingNeutral;
        motionSmoothness = RatingNeutral;
        unnaturalCorrections = RatingNeutral;
        frustration = RatingNeutral;
        performanceSatisfaction = RatingNeutral;

        comment = "";
        submitted = false;
        scrollPosition = Vector2.zero;
    }

    private void InitStyles()
    {
        if (stylesInitialized)
            return;

        boxStyle = new GUIStyle(GUI.skin.box);
        boxStyle.padding = new RectOffset(20, 20, 20, 20);

        questionBoxStyle = new GUIStyle(GUI.skin.box);
        questionBoxStyle.padding = new RectOffset(10, 10, 8, 8);

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 24,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = true
        };

        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 15,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = true
        };

        smallLabelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 13,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = true
        };

        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 16,
            fixedHeight = 32
        };

        textAreaStyle = new GUIStyle(GUI.skin.textArea)
        {
            fontSize = 15,
            wordWrap = true
        };

        stylesInitialized = true;
    }

    private void DrawFeedbackWindow()
    {
        float width = Mathf.Min(720f, Screen.width - 20f);
        float height = submitted ? 240f : Mathf.Min(760f, Screen.height - 40f);

        Rect rect = new Rect(
            10f,
            Screen.height * 0.5f - height * 0.5f,
            width,
            height
        );

        Color originalBg = GUI.backgroundColor;
        GUI.backgroundColor = new Color(0.3f, 0.8f, 0.4f, 1f);

        GUILayout.BeginArea(rect, boxStyle);

        GUI.backgroundColor = originalBg;

        GUILayout.Label("Post-Match Feedback", titleStyle);
        GUILayout.Space(8);

        if (submitted)
        {
            GUILayout.Space(20);
            GUILayout.Label("Feedback submitted. Thank you!", titleStyle);
            GUILayout.EndArea();
            return;
        }

        GUILayout.Label(
            "Please rate your experience in the match you just completed.",
            labelStyle
        );

        GUILayout.Label(
            "Scale: 1 = strongly disagree, 7 = strongly agree.",
            smallLabelStyle
        );

        GUILayout.Space(12);

        scrollPosition = GUILayout.BeginScrollView(scrollPosition);

        kartInputResponsiveness = DrawRating(
            "1. The kart responded quickly to my steering, acceleration, and braking inputs.",
            kartInputResponsiveness
        );

        perceivedControl = DrawRating(
            "2. I felt in control of the kart during this match.",
            perceivedControl
        );

        trajectoryCoherence = DrawRating(
            "3. The kart's trajectory matched what I intended to do.",
            trajectoryCoherence
        );

        inputMismatch = DrawRating(
            "4. At some moments, the kart did not fully follow my commands.",
            inputMismatch
        );

        motionSmoothness = DrawRating(
            "5. The kart movement felt smooth throughout the match.",
            motionSmoothness
        );

        unnaturalCorrections = DrawRating(
            "6. I noticed sudden corrections, jumps, or unnatural changes in position or direction.",
            unnaturalCorrections
        );

        frustration = DrawRating(
            "7. I felt frustrated, irritated, or stressed during this match.",
            frustration
        );

        performanceSatisfaction = DrawRating(
            "8. I am satisfied with my performance in this match.",
            performanceSatisfaction
        );

        GUILayout.Space(12);

        GUILayout.Label("Optional comment about the driving experience:", labelStyle);
        comment = GUILayout.TextArea(comment, textAreaStyle, GUILayout.Height(90));

        GUILayout.Space(14);

        if (GUILayout.Button("Submit", buttonStyle))
        {
            feedbackManager.SubmitFeedbackFromClient(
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

            submitted = true;
            feedbackManager.MarkClientFeedbackSubmitted();
        }

        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    private int DrawRating(string label, int value)
    {
        GUILayout.BeginVertical(questionBoxStyle);

        GUILayout.Label($"{label}\nCurrent value: {value}", labelStyle);

        GUILayout.BeginHorizontal();

        if (GUILayout.Button("-", buttonStyle, GUILayout.Width(45)))
            value--;

        GUILayout.Label($"{RatingMin}", smallLabelStyle, GUILayout.Width(20));

        float sliderValue = GUILayout.HorizontalSlider(
            value,
            RatingMin,
            RatingMax,
            GUILayout.Width(280)
        );

        value = Mathf.RoundToInt(sliderValue);

        GUILayout.Label($"{RatingMax}", smallLabelStyle, GUILayout.Width(20));

        if (GUILayout.Button("+", buttonStyle, GUILayout.Width(45)))
            value++;

        GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        return Mathf.Clamp(value, RatingMin, RatingMax);
    }
}
