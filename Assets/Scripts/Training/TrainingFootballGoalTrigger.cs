using UnityEngine;

[RequireComponent(typeof(Collider))]
public class TrainingFootballGoalTrigger : MonoBehaviour
{
    public FootballTeam scoringTeam;

    private FootballTrainingArenaController arena;

    public void Initialize(FootballTrainingArenaController owner, FootballTeam team)
    {
        arena = owner;
        scoringTeam = team;

        Collider col = GetComponent<Collider>();
        col.isTrigger = true;

        Debug.Log(
            $"[TrainingFootballGoalTrigger] Initialized {name}. " +
            $"scoringTeam={scoringTeam}, arena={(arena != null ? arena.name : "NULL")}"
        );
    }

    private void OnTriggerEnter(Collider other)
    {
        if (arena == null)
        {
            Debug.LogWarning($"[TrainingFootballGoalTrigger] {name}: arena is NULL.");
            return;
        }

        Rigidbody hitRb = other.attachedRigidbody;

        if (hitRb == null)
            return;

        if (hitRb == arena.BallRigidbody)
        {
            Debug.Log(
                $"[TrainingFootballGoalTrigger] Ball entered {name}. " +
                $"Scoring team: {scoringTeam}"
            );

            arena.OnGoalScored(scoringTeam);
        }
    }
}