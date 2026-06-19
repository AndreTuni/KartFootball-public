using UnityEngine;

public class TrainingKartVisual : MonoBehaviour
{
    [SerializeField] private Renderer bodyRenderer;
    [SerializeField] private Material bodyTintMaterialTemplate;

    [Header("Tint settings")]
    [SerializeField, Range(0f, 1f)] private float minBrightness = 0.05f;
    [SerializeField, Range(0f, 1f)] private float saturationThreshold = 0.15f;
    [SerializeField, Range(0f, 1f)] private float tintStrength = 1.0f;

    [Header("Team Colors")]
    [SerializeField] private Color blueTeamColor = new Color(0.05f, 0.35f, 1f);
    [SerializeField] private Color orangeTeamColor = new Color(1f, 0.45f, 0.05f);

    private Material bodyMaterialInstance;

    private void Start()
    {
        ApplyCurrentTeamColor();
    }

    // Reso pubblico per permettere agli script di training di forzare l'aggiornamento
    public void ApplyCurrentTeamColor()
    {
        var agent = GetComponent<FootballAgent>();
        var dummy = GetComponent<TrainingFootballDummyOpponent>();

        FootballTeam team = (agent != null) ? agent.team : (dummy != null ? dummy.team : FootballTeam.Blue);
        ApplyTeamColor(team);
    }

    private void ApplyTeamColor(FootballTeam team)
    {
        if (bodyRenderer == null)
            FindBodyRenderer();

        if (bodyRenderer == null || bodyTintMaterialTemplate == null)
            return;

        if (bodyMaterialInstance == null)
        {
            bodyMaterialInstance = new Material(bodyTintMaterialTemplate);
            bodyRenderer.material = bodyMaterialInstance;
        }

        Color targetColor = (team == FootballTeam.Blue) ? blueTeamColor : orangeTeamColor;

        // 1. Proprietà corrette dello shader
        if (bodyMaterialInstance.HasProperty("_BodyColor"))
            bodyMaterialInstance.SetColor("_BodyColor", targetColor);
        else if (bodyMaterialInstance.HasProperty("_BaseColor"))
            bodyMaterialInstance.SetColor("_BaseColor", targetColor);
        else if (bodyMaterialInstance.HasProperty("_Color"))
            bodyMaterialInstance.SetColor("_Color", targetColor);

        // 2. Setup dei modificatori di Tint (fondamentali per sovrascrivere il rosso di base)
        if (bodyMaterialInstance.HasProperty("_MinBrightness"))
            bodyMaterialInstance.SetFloat("_MinBrightness", minBrightness);
        if (bodyMaterialInstance.HasProperty("_SaturationThreshold"))
            bodyMaterialInstance.SetFloat("_SaturationThreshold", saturationThreshold);
        if (bodyMaterialInstance.HasProperty("_TintStrength"))
            bodyMaterialInstance.SetFloat("_TintStrength", tintStrength);
    }

    private void FindBodyRenderer()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        foreach (Renderer r in renderers)
        {
            if (r.gameObject.name == "Body")
            {
                bodyRenderer = r;
                return;
            }
        }
    }
}