using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(PlayerTeam))]
public class NetworkFootballKartVisual : NetworkBehaviour
{
    [Header("Assign VisualRoot / Car_4 / Body renderer")]
    [SerializeField] private Renderer bodyRenderer;

    [Header("Preferred: material using Custom/KartBodyTint")]
    [SerializeField] private Material bodyTintMaterialTemplate;

    [Header("Optional texture override")]
    [SerializeField] private Texture bodyTextureOverride;

    [Header("Tint settings")]
    [SerializeField, Range(0f, 1f)] private float minBrightness = 0.05f;
    [SerializeField, Range(0f, 1f)] private float saturationThreshold = 0.15f;
    [SerializeField, Range(0f, 1f)] private float tintStrength = 1.0f;

    [Header("Team Colors")]
    [SerializeField] private Color blueTeamColor = new Color(0.05f, 0.35f, 1f);
    [SerializeField] private Color orangeTeamColor = new Color(1f, 0.45f, 0.05f);

    [Header("Debug")]
    // [SerializeField] private bool verboseLogs = true;

    private Material bodyMaterialInstance;
    private PlayerTeam teamComponent;

    private void Awake()
    {
        teamComponent = GetComponent<PlayerTeam>();

        if (bodyRenderer == null)
            FindBodyRenderer();

        CreateBodyMaterialInstance();
    }

    public override void OnNetworkSpawn()
    {
        if (teamComponent == null)
            teamComponent = GetComponent<PlayerTeam>();

        if (teamComponent != null)
        {
            teamComponent.TeamId.OnValueChanged += OnTeamChanged;
            ApplyTeam((FootballTeam)teamComponent.TeamId.Value);
        }
        else
        {
            Debug.LogWarning($"[{nameof(NetworkFootballKartVisual)}] PlayerTeam not found on {name}.");
            ApplyTeam(FootballTeam.Blue);
        }
    }

    public override void OnNetworkDespawn()
    {
        if (teamComponent != null)
            teamComponent.TeamId.OnValueChanged -= OnTeamChanged;
    }

    private void OnTeamChanged(int oldValue, int newValue)
    {
        ApplyTeam((FootballTeam)newValue);
    }

    private void ApplyTeam(FootballTeam team)
    {
        Color selectedColor = team == FootballTeam.Blue
            ? blueTeamColor
            : orangeTeamColor;

        // if (verboseLogs)
        //     Debug.Log($"[NetworkFootballKartVisual] Applying team color {team} to {name}");

        ApplyColor(selectedColor);
    }

    private void FindBodyRenderer()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);

        foreach (Renderer renderer in renderers)
        {
            if (renderer.gameObject.name == "Body")
            {
                bodyRenderer = renderer;
                return;
            }
        }

        if (renderers.Length > 0)
        {
            bodyRenderer = renderers[0];

            Debug.LogWarning(
                $"[NetworkFootballKartVisual] Body renderer not found by name on {name}. " +
                $"Using first renderer: {bodyRenderer.name}"
            );
        }
        else
        {
            Debug.LogError($"[NetworkFootballKartVisual] No renderer found on {name}.");
        }
    }

    private void CreateBodyMaterialInstance()
    {
        if (bodyRenderer == null)
        {
            Debug.LogWarning($"[NetworkFootballKartVisual] Cannot create material, bodyRenderer is null.");
            return;
        }

        Material originalMaterial = bodyRenderer.sharedMaterial;
        Texture originalTexture = bodyTextureOverride;

        if (originalTexture == null && originalMaterial != null)
        {
            if (originalMaterial.HasProperty("_BaseMap"))
                originalTexture = originalMaterial.GetTexture("_BaseMap");

            if (originalTexture == null && originalMaterial.HasProperty("_MainTex"))
                originalTexture = originalMaterial.GetTexture("_MainTex");
        }

        if (bodyTintMaterialTemplate != null)
        {
            bodyMaterialInstance = new Material(bodyTintMaterialTemplate);

            if (originalTexture != null && bodyMaterialInstance.HasProperty("_BaseMap"))
                bodyMaterialInstance.SetTexture("_BaseMap", originalTexture);

            bodyRenderer.material = bodyMaterialInstance;

            UpdateMaterialSettings();

            // if (verboseLogs)
            //     Debug.Log($"[NetworkFootballKartVisual] Created tint material instance for {name}.");
        }
        else
        {
            Debug.LogWarning(
                $"[NetworkFootballKartVisual] bodyTintMaterialTemplate is not assigned on {name}. " +
                "Falling back to existing material color properties."
            );

            if (originalMaterial != null)
            {
                bodyMaterialInstance = new Material(originalMaterial);
                bodyRenderer.material = bodyMaterialInstance;
            }
        }
    }

    private void ApplyColor(Color color)
    {
        if (bodyRenderer == null)
            FindBodyRenderer();

        if (bodyRenderer == null)
            return;

        if (bodyMaterialInstance == null)
            CreateBodyMaterialInstance();

        if (bodyMaterialInstance == null)
            return;

        bool applied = false;

        if (bodyMaterialInstance.HasProperty("_BodyColor"))
        {
            bodyMaterialInstance.SetColor("_BodyColor", color);
            applied = true;
        }

        if (bodyMaterialInstance.HasProperty("_BaseColor"))
        {
            bodyMaterialInstance.SetColor("_BaseColor", color);
            applied = true;
        }

        if (bodyMaterialInstance.HasProperty("_Color"))
        {
            bodyMaterialInstance.SetColor("_Color", color);
            applied = true;
        }

        UpdateMaterialSettings();

        if (!applied)
        {
            Debug.LogWarning(
                $"[NetworkFootballKartVisual] Material on {name} has no _BodyColor, _BaseColor or _Color property."
            );
        }
    }

    private void UpdateMaterialSettings()
    {
        if (bodyMaterialInstance == null)
            return;

        if (bodyMaterialInstance.HasProperty("_MinBrightness"))
            bodyMaterialInstance.SetFloat("_MinBrightness", minBrightness);

        if (bodyMaterialInstance.HasProperty("_SaturationThreshold"))
            bodyMaterialInstance.SetFloat("_SaturationThreshold", saturationThreshold);

        if (bodyMaterialInstance.HasProperty("_TintStrength"))
            bodyMaterialInstance.SetFloat("_TintStrength", tintStrength);
    }
}