using System.Collections;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
public class NetworkFootballGoalTrigger : GoalTrigger
{
    [Header("Debug")]
    public bool verboseLogs = true;

    private GameManager gameManager;
    private bool goalAlreadyConsumed;

    private void Awake()
    {
        BoxCollider triggerCollider = GetComponent<BoxCollider>();
        triggerCollider.isTrigger = true;

        Debug.Log(
            $"[NetworkFootballGoalTrigger] READY: {name}, " +
            $"scoringTeam={scoringTeam}, " +
            $"layer={LayerMask.LayerToName(gameObject.layer)}, " +
            $"size={triggerCollider.size}, " +
            $"position={transform.position}"
        );
    }

    private void Start()
    {
        gameManager =
            FindFirstObjectByType<GameManager>();

        if (gameManager == null)
        {
            Debug.LogError(
                $"[NetworkFootballGoalTrigger] GameManager not found for {name}."
            );
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        TryRegisterGoal(other, "OnTriggerEnter");
    }

    private void OnTriggerStay(Collider other)
    {
        // Fallback utile se la palla viene rilevata già all'interno
        // del volume o l'evento Enter viene perso.
        TryRegisterGoal(other, "OnTriggerStay");
    }

    private void TryRegisterGoal(Collider other, string source)
    {
        NetworkManager nm = NetworkManager.Singleton;

        if (nm == null || !nm.IsServer)
            return;

        NetworkBall ball =
            ResolveNetworkBall(other);

        if (ball == null)
            return;

        if (verboseLogs)
        {
            Debug.Log(
                $"[NetworkFootballGoalTrigger] BALL DETECTED by {name}. " +
                $"source={source}, ball={ball.name}, " +
                $"ballPosition={ball.transform.position}, " +
                $"scoringTeam={scoringTeam}"
            );
        }

        if (goalAlreadyConsumed)
            return;

        if (gameManager == null)
        {
            gameManager =
                FindFirstObjectByType<GameManager>();
        }

        if (gameManager == null)
        {
            Debug.LogError(
                "[NetworkFootballGoalTrigger] GameManager missing."
            );

            return;
        }

        if (gameManager.Phase.Value != MatchPhase.Playing)
        {
            if (verboseLogs)
            {
                Debug.Log(
                    $"[NetworkFootballGoalTrigger] Goal ignored because " +
                    $"phase={gameManager.Phase.Value}."
                );
            }

            return;
        }

        goalAlreadyConsumed = true;

        Debug.Log(
            $"[NetworkFootballGoalTrigger] GOAL CONFIRMED. " +
            $"Team={scoringTeam}, trigger={name}"
        );

        FootballBallEventTracker tracker =
            ball.GetComponent<FootballBallEventTracker>();

        if (tracker != null)
            tracker.RegisterGoal(scoringTeam);

        gameManager.ServerRegisterGoal(scoringTeam);

        StartCoroutine(ReleaseGoalLock());
    }

    private NetworkBall ResolveNetworkBall(Collider other)
    {
        if (other == null)
            return null;

        NetworkBall ball =
            other.GetComponent<NetworkBall>();

        if (ball != null)
            return ball;

        ball = other.GetComponentInParent<NetworkBall>();

        if (ball != null)
            return ball;

        Rigidbody attachedBody = other.attachedRigidbody;

        if (attachedBody != null)
        {
            ball = attachedBody.GetComponent<NetworkBall>();

            if (ball != null)
                return ball;

            ball = attachedBody.GetComponentInParent<NetworkBall>();
        }

        return ball;
    }

    private IEnumerator ReleaseGoalLock()
    {
        yield return new WaitForSecondsRealtime(1f);
        goalAlreadyConsumed = false;
    }
}
