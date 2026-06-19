using UnityEngine;

[RequireComponent(typeof(KartController))]
[RequireComponent(typeof(KartInputRouter))]
public class TrainingFootballDummyOpponent : MonoBehaviour
{
    public FootballTrainingArenaController arena;
    public FootballTeam team = FootballTeam.Orange;

    [Header("Brain")]
    public float throttle = 0.8f;
    public float steeringSensitivity = 2.5f;
    public float ballKickDistance = 4f;

    private KartInputRouter router;

    private void Awake()
    {
        router = GetComponent<KartInputRouter>();
    }

    private void OnEnable()
    {
        if (router != null)
            router.EnableAI();
    }

    private void FixedUpdate()
    {
        if (arena == null || arena.BallTransform == null || router == null)
            return;

        Vector3 target = arena.BallTransform.position;

        float distanceToBall = Vector3.Distance(transform.position, arena.BallTransform.position);

        if (distanceToBall < ballKickDistance)
            target = arena.GetTargetGoalPosition(team);

        Vector3 localTarget = transform.InverseTransformPoint(target);

        float steering = Mathf.Clamp(
            localTarget.x / Mathf.Max(Mathf.Abs(localTarget.z), 1f) * steeringSensitivity,
            -1f,
            1f
        );

        KartInputData input = new KartInputData
        {
            throttle = throttle,
            steering = steering,
            brake = false
        };

        router.SetAIInput(input);
    }
}