using System.Collections.Generic;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkKartController))]
[RequireComponent(typeof(NetworkKartInputRouter))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(PlayerTeam))]
public class NetworkFootballAgent : Agent
{
    [Header("References")]
    public NetworkBall ball;

    [Header("Observations")]
    public float positionNorm = 60f;
    public float velocityNorm = 30f;
    public int maxObservedPlayers = 3;
    public float playerObservationRadius = 35f;
    public LayerMask playerMask;

    [Header("Wall Observations")]
    public bool observeWalls = true;
    public LayerMask wallMask;
    public float wallRayDistance = 12f;
    public float wallRayHeight = 0.7f;

    [Header("Network Inference")]
    public float lessonValueForInference = 4f;

    private NetworkKartController kart;
    private NetworkKartInputRouter router;
    private Rigidbody rb;
    private PlayerTeam teamComponent;

    protected override void Awake()
    {
        base.Awake();

        kart = GetComponent<NetworkKartController>();
        router = GetComponent<NetworkKartInputRouter>();
        rb = GetComponent<Rigidbody>();
        teamComponent = GetComponent<PlayerTeam>();
    }

    private void Start()
    {
        AutoFindBall();
    }

    private void AutoFindBall()
    {
        if (ball == null)
            ball = FindFirstObjectByType<NetworkBall>();
    }

    public override void OnEpisodeBegin()
    {
        // In multiplayer non gestiamo episodi ML-Agents.
        // Il match loop è controllato dal GameManager.
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        if (!IsServerRuntime())
        {
            AddEmptyObservations(sensor);
            return;
        }

        AutoFindBall();

        if (ball == null || ball.ServerRigidbody == null || teamComponent == null)
        {
            AddEmptyObservations(sensor);
            return;
        }

        Transform ballTransform = ball.transform;
        Rigidbody ballRb = ball.ServerRigidbody;

        FootballTeam team = teamComponent.Team;

        Vector3 targetGoal = GetTargetGoalPosition(team);
        Vector3 ownGoal = GetOwnGoalPosition(team);

        Vector3 localBallPos = transform.InverseTransformPoint(ballTransform.position);
        Vector3 localBallVel = transform.InverseTransformDirection(ballRb.linearVelocity);

        Vector3 localTargetGoal = transform.InverseTransformPoint(targetGoal);
        Vector3 localOwnGoal = transform.InverseTransformPoint(ownGoal);

        Vector3 localVelocity = transform.InverseTransformDirection(rb.linearVelocity);

        Vector3 toBall = (ballTransform.position - transform.position).normalized;
        Vector3 ballToGoal = (targetGoal - ballTransform.position).normalized;

        float facingBall = Vector3.Dot(transform.forward, toBall);

        float ballVelocityToGoal = 0f;

        if (ballRb.linearVelocity.sqrMagnitude > 0.01f)
            ballVelocityToGoal = Vector3.Dot(ballRb.linearVelocity.normalized, ballToGoal);

        float teamSign = team == FootballTeam.Blue ? 1f : -1f;

        sensor.AddObservation(teamSign);

        sensor.AddObservation(localBallPos.x / positionNorm);
        sensor.AddObservation(localBallPos.y / positionNorm);
        sensor.AddObservation(localBallPos.z / positionNorm);

        sensor.AddObservation(localBallVel.x / velocityNorm);
        sensor.AddObservation(localBallVel.y / velocityNorm);
        sensor.AddObservation(localBallVel.z / velocityNorm);

        sensor.AddObservation(localTargetGoal.x / positionNorm);
        sensor.AddObservation(localTargetGoal.z / positionNorm);

        sensor.AddObservation(localOwnGoal.x / positionNorm);
        sensor.AddObservation(localOwnGoal.z / positionNorm);

        sensor.AddObservation(localVelocity.x / velocityNorm);
        sensor.AddObservation(localVelocity.z / velocityNorm);

        sensor.AddObservation(rb.angularVelocity.y / 10f);
        sensor.AddObservation(kart.ForwardSpeed / Mathf.Max(kart.maxSpeed, 0.01f));

        sensor.AddObservation(kart.IsGrounded ? 1f : 0f);
        sensor.AddObservation(facingBall);
        sensor.AddObservation(ballVelocityToGoal);

        sensor.AddObservation(Vector3.Distance(transform.position, ballTransform.position) / positionNorm);
        sensor.AddObservation(Vector3.Distance(ballTransform.position, targetGoal) / positionNorm);
        sensor.AddObservation(Vector3.Distance(ballTransform.position, ownGoal) / positionNorm);

        sensor.AddObservation(Mathf.Clamp01(lessonValueForInference / 5f));
        sensor.AddObservation(lessonValueForInference / 5f);

        AddWallObservations(sensor);
        AddOtherPlayerObservations(sensor);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        if (!IsServerRuntime())
            return;

        float steering = Mathf.Clamp(actions.ContinuousActions[0], -1f, 1f);
        float throttle = Mathf.Clamp(actions.ContinuousActions[1], -1f, 1f);
        bool brake = actions.ContinuousActions[2] > 0.5f;

        KartInputData input = new KartInputData
        {
            steering = steering,
            throttle = throttle,
            brake = brake
        };

        router.SetAIInput(input);
    }

    private void AddWallObservations(VectorSensor sensor)
    {
        if (!observeWalls)
        {
            for (int i = 0; i < 5; i++)
                sensor.AddObservation(1f);

            return;
        }

        AddWallRay(sensor, -transform.right);
        AddWallRay(sensor, transform.right);
        AddWallRay(sensor, (transform.forward - transform.right * 0.7f).normalized);
        AddWallRay(sensor, transform.forward);
        AddWallRay(sensor, (transform.forward + transform.right * 0.7f).normalized);
    }

    private void AddWallRay(VectorSensor sensor, Vector3 direction)
    {
        Vector3 origin = transform.position + Vector3.up * wallRayHeight;

        if (Physics.Raycast(
                origin,
                direction,
                out RaycastHit hit,
                wallRayDistance,
                wallMask,
                QueryTriggerInteraction.Ignore))
        {
            sensor.AddObservation(Mathf.Clamp01(hit.distance / wallRayDistance));
            return;
        }

        sensor.AddObservation(1f);
    }

    private void AddOtherPlayerObservations(VectorSensor sensor)
    {
        NetworkKartController[] karts =
            FindObjectsByType<NetworkKartController>(FindObjectsSortMode.None);

        List<Transform> players = new List<Transform>();

        foreach (NetworkKartController otherKart in karts)
        {
            if (otherKart == null)
                continue;

            if (otherKart == kart)
                continue;

            float distance = Vector3.Distance(transform.position, otherKart.transform.position);

            if (distance > playerObservationRadius)
                continue;

            players.Add(otherKart.transform);
        }

        players.Sort((a, b) =>
            Vector3.Distance(transform.position, a.position)
                .CompareTo(Vector3.Distance(transform.position, b.position))
        );

        for (int i = 0; i < maxObservedPlayers; i++)
        {
            if (i < players.Count)
            {
                Transform other = players[i];
                Rigidbody otherRb = other.GetComponent<Rigidbody>();

                Vector3 localPos = transform.InverseTransformPoint(other.position);

                sensor.AddObservation(1f);
                sensor.AddObservation(localPos.x / playerObservationRadius);
                sensor.AddObservation(localPos.z / playerObservationRadius);

                if (otherRb != null)
                {
                    Vector3 localVel = transform.InverseTransformDirection(otherRb.linearVelocity);
                    sensor.AddObservation(localVel.x / velocityNorm);
                    sensor.AddObservation(localVel.z / velocityNorm);
                }
                else
                {
                    sensor.AddObservation(0f);
                    sensor.AddObservation(0f);
                }

                sensor.AddObservation(Vector3.Dot(transform.forward, other.forward));
            }
            else
            {
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
            }
        }
    }

    private Vector3 GetTargetGoalPosition(FootballTeam team)
    {
        GoalTrigger[] goals =
            FindObjectsByType<GoalTrigger>(FindObjectsSortMode.None);

        foreach (GoalTrigger goal in goals)
        {
            if (goal != null && goal.scoringTeam == team)
                return goal.transform.position;
        }

        return transform.position + transform.forward * 20f;
    }

    private Vector3 GetOwnGoalPosition(FootballTeam team)
    {
        FootballTeam opponent = team == FootballTeam.Blue
            ? FootballTeam.Orange
            : FootballTeam.Blue;

        GoalTrigger[] goals =
            FindObjectsByType<GoalTrigger>(FindObjectsSortMode.None);

        foreach (GoalTrigger goal in goals)
        {
            if (goal != null && goal.scoringTeam == opponent)
                return goal.transform.position;
        }

        return transform.position - transform.forward * 20f;
    }

    private void AddEmptyObservations(VectorSensor sensor)
    {
        for (int i = 0; i < 46; i++)
            sensor.AddObservation(0f);
    }

    private bool IsServerRuntime()
    {
        if (NetworkManager.Singleton == null)
            return true;

        if (!NetworkManager.Singleton.IsListening)
            return true;

        return NetworkManager.Singleton.IsServer;
    }
}