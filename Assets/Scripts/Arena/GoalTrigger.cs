using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
public class GoalTrigger : MonoBehaviour
{
    public FootballTeam scoringTeam;

    private void Reset()
    {
        BoxCollider box = GetComponent<BoxCollider>();
        box.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        Ball ball = other.GetComponentInParent<Ball>();
        if (ball == null)
            return;

        NetworkManager networkManager = NetworkManager.Singleton;

        // In multiplayer, only the server is allowed to register goals.
        if (networkManager != null && !networkManager.IsServer)
            return;

        if (GameManager.Instance != null)
            GameManager.Instance.ServerRegisterGoal(scoringTeam);
    }
}