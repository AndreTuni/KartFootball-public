using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkObject))]
public class PlayerTeam : NetworkBehaviour
{
    public NetworkVariable<int> TeamId = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> Slot = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public FootballTeam Team => (FootballTeam)TeamId.Value;

    public void ServerConfigure(FootballTeam team, int slot)
    {
        if (!IsServer)
            return;

        TeamId.Value = (int)team;
        Slot.Value = slot;
    }

    public void ServerTeleport(Transform spawn)
    {
        if (!IsServer || spawn == null)
            return;

        Rigidbody rb = GetComponent<Rigidbody>();

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.position = spawn.position;
            rb.rotation = spawn.rotation;
        }

        transform.SetPositionAndRotation(spawn.position, spawn.rotation);
    }
}