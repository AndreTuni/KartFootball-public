using UnityEngine;

public class DemoCameraBinder : MonoBehaviour
{
    [Header("Target")]
    public Transform targetOverride;

    [Header("Camera")]
    public Camera cameraOverride;

    [Header("Follow Settings")]
    public Vector3 offset = new Vector3(0f, 7f, -9f);
    public bool snapImmediately = true;

    private void Start()
    {
        Camera cam = cameraOverride != null ? cameraOverride : Camera.main;

        if (cam == null)
        {
            Debug.LogError("[DemoCameraBinder] ERRORE: Nessuna telecamera trovata nella scena!");
            return;
        }

        FollowCamera followCamera = cam.GetComponent<FollowCamera>();

        if (followCamera == null)
        {
            // Debug.Log("[DemoCameraBinder] Aggiungo il componente FollowCamera alla camera.");
            followCamera = cam.gameObject.AddComponent<FollowCamera>();
        }

        Transform target = targetOverride != null ? targetOverride : transform;

        followCamera.offset = offset;
        followCamera.SetTarget(target, snapImmediately);

        // Debug.Log($"[DemoCameraBinder] Camera agganciata a '{target.name}'. Offset applicato: {offset}. Posizione iniziale target: {target.position}");
    }
}