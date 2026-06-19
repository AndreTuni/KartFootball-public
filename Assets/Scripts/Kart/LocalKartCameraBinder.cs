using System.Collections;
using Unity.Netcode;
using UnityEngine;

public class LocalKartCameraBinder : NetworkBehaviour
{
    [Header("Optional")]
    public Transform cameraTarget;

    [Header("Debug")]
    public bool verboseLogs = true;

    public override void OnNetworkSpawn()
    {
        StartCoroutine(BindWhenReady());
    }

    private IEnumerator BindWhenReady()
    {
        yield return null;
        yield return null;

        NetworkManager nm = NetworkManager.Singleton;

        if (nm == null)
            yield break;

        if (!nm.IsClient)
            yield break;

        if (!IsOwner)
            yield break;

        NetworkObject localPlayerObject = GetLocalPlayerObject();

        if (localPlayerObject == null)
        {
            if (verboseLogs)
                Debug.LogWarning("[LocalKartCameraBinder] Local PlayerObject not found yet.");

            yield break;
        }

        // Questo è il controllo importante:
        // la camera segue solo il PlayerObject locale, non i bot server-owned.
        if (NetworkObject != localPlayerObject)
        {
            if (verboseLogs)
            {
                Debug.Log(
                    $"[LocalKartCameraBinder] Skipped {name}: " +
                    $"this NetworkObject is not the local PlayerObject. " +
                    $"LocalPlayerObject={localPlayerObject.name}"
                );
            }

            yield break;
        }

        Camera mainCamera = Camera.main;

        if (mainCamera == null)
        {
            Debug.LogWarning("[LocalKartCameraBinder] No Camera.main found.");
            yield break;
        }

        FollowCamera followCamera = mainCamera.GetComponent<FollowCamera>();

        if (followCamera == null)
            followCamera = mainCamera.gameObject.AddComponent<FollowCamera>();

        Transform target = cameraTarget != null ? cameraTarget : transform;

        followCamera.SetTarget(target, true);

        if (verboseLogs)
        {
            Debug.Log(
                $"[LocalKartCameraBinder] Camera bound to local PlayerObject: {name}, " +
                $"OwnerClientId={OwnerClientId}"
            );
        }
    }

    private NetworkObject GetLocalPlayerObject()
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (nm == null)
            return null;

        ulong localClientId = nm.LocalClientId;

        if (nm.ConnectedClients.TryGetValue(localClientId, out NetworkClient localClient))
        {
            return localClient.PlayerObject;
        }

        return null;
    }
}