using System.Collections.Generic;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(KartController))]
[RequireComponent(typeof(KartInputRouter))]
[RequireComponent(typeof(Rigidbody))]
public class FootballAgent : Agent
{
    [Header("Arena")]
    public FootballTrainingArenaController arena;
    public FootballTeam team = FootballTeam.Blue;
    public int slot = 0;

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

    [Header("Rewards")]
    public float timePenaltyPerSecond = -0.01f;
    public float approachBallReward = 0.02f;
    public float ballProgressReward = 0.0f;
    public float ballVelocityToGoalReward = 0.0f;
    public float faceBallReward = 0.0005f;
    public float touchBallReward = 1.0f;
    public float wallHitPenalty = -0.10f;
    public float idlePenalty = -0.002f;
    public float velocityTowardBallReward = 0.0015f;

    [Header("Kick Quality Rewards")]
    public float kickVelocityReward = 0.15f;
    public float kickDirectionReward = 0.30f;
    public float strongKickSpeedThreshold = 6f;
    public float repeatedTouchPenalty = -0.08f;
    public float touchCooldownSeconds = 0.75f;

    private float lastBallTouchTime = -999f;

    [Header("Smoothness Rewards")]
    public float steeringChangePenalty = -0.002f;
    public float throttleChangePenalty = -0.001f;

    private float previousSteering;
    private float previousThrottle;

    [Header("Clean Play / Anti-Stuck Rewards")]
    public float kartCollisionPenalty = -0.03f;
    public float sustainedKartContactPenaltyPerSecond = -0.08f;
    public float cornerPinPenaltyPerSecond = -0.20f;
    public float contactGraceSeconds = 0.30f;
    public float stuckContactSpeedThreshold = 0.7f;

    private readonly Dictionary<KartController, float> kartContactStartTimes =
        new Dictionary<KartController, float>();

    private readonly HashSet<Collider> wallContacts =
        new HashSet<Collider>();

    [Header("Runtime")]
    public bool trainingMode = true;

    private KartController kart;
    private KartInputRouter router;
    private Rigidbody rb;

    private float previousDistanceToBall;
    private float previousBallDistanceToGoal;

    protected override void Awake()
    {
        base.Awake();

        kart = GetComponent<KartController>();
        router = GetComponent<KartInputRouter>();
        rb = GetComponent<Rigidbody>();

        if (arena == null)
            arena = GetComponentInParent<FootballTrainingArenaController>();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        if (router != null)
            router.EnableAI();
    }

    public override void OnEpisodeBegin()
    {
        if (!trainingMode)
            return;

        if (arena == null)
            arena = GetComponentInParent<FootballTrainingArenaController>();

        if (arena != null)
            arena.RequestResetFromAgent(this);

        if (router != null)
            router.EnableAI();

        ResetRewardState();

        var visual = GetComponent<TrainingKartVisual>();
        if (visual != null)
        {
            visual.ApplyCurrentTeamColor();
        }
    }

    public void ResetRewardState()
    {
        if (arena == null || arena.BallTransform == null)
            return;

        previousDistanceToBall = Vector3.Distance(transform.position, arena.BallTransform.position);
        previousBallDistanceToGoal = Vector3.Distance(
            arena.BallTransform.position,
            arena.GetTargetGoalPosition(team)
        );

        previousSteering = 0f;
        previousThrottle = 0f;
        lastBallTouchTime = -999f;
        kartContactStartTimes.Clear();
        wallContacts.Clear();
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        if (arena == null || arena.BallTransform == null)
        {
            AddEmptyObservations(sensor);
            return;
        }

        Transform ball = arena.BallTransform;
        Rigidbody ballRb = arena.BallRigidbody;

        Vector3 targetGoal = arena.GetTargetGoalPosition(team);
        Vector3 ownGoal = arena.GetOwnGoalPosition(team);

        Vector3 localBallPos = transform.InverseTransformPoint(ball.position);
        Vector3 localBallVel = transform.InverseTransformDirection(ballRb.linearVelocity);

        Vector3 localTargetGoal = transform.InverseTransformPoint(targetGoal);
        Vector3 localOwnGoal = transform.InverseTransformPoint(ownGoal);

        Vector3 localVelocity = transform.InverseTransformDirection(rb.linearVelocity);

        Vector3 toBall = (ball.position - transform.position).normalized;
        Vector3 ballToGoal = (targetGoal - ball.position).normalized;

        float facingBall = Vector3.Dot(transform.forward, toBall);
        float ballVelocityToGoal = Vector3.Dot(ballRb.linearVelocity.normalized, ballToGoal);

        float teamSign = team == FootballTeam.Blue ? 1f : -1f;

        // Base observations: 23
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

        sensor.AddObservation(Vector3.Distance(transform.position, ball.position) / positionNorm);
        sensor.AddObservation(Vector3.Distance(ball.position, targetGoal) / positionNorm);
        sensor.AddObservation(Vector3.Distance(ball.position, ownGoal) / positionNorm);

        sensor.AddObservation(currentLesson01());
        sensor.AddObservation(arena.currentLesson / 5f);

        // Wall rays: 5
        AddWallObservations(sensor);

        // Other players: maxObservedPlayers * 6
        AddOtherPlayerObservations(sensor);
    }

    private float currentLesson01()
    {
        if (arena == null)
            return 0f;

        return Mathf.Clamp01(arena.currentLesson / 5f);
    }

    private void AddEmptyObservations(VectorSensor sensor)
    {
        // 23 base + 5 wall rays + 18 players = 46
        for (int i = 0; i < 46; i++)
            sensor.AddObservation(0f);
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
        Collider[] hits = Physics.OverlapSphere(
            transform.position,
            playerObservationRadius,
            playerMask,
            QueryTriggerInteraction.Ignore
        );

        List<Transform> players = new List<Transform>();

        foreach (Collider hit in hits)
        {
            if (hit.attachedRigidbody == rb)
                continue;

            KartController otherKart = hit.GetComponentInParent<KartController>();

            if (otherKart == null)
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

    public override void OnActionReceived(ActionBuffers actions)
    {
        float steering = Mathf.Clamp(actions.ContinuousActions[0], -1f, 1f);
        float throttle = Mathf.Clamp(actions.ContinuousActions[1], -1f, 1f);
        bool brake = actions.ContinuousActions[2] > 0.5f;

        float steeringDelta = Mathf.Abs(steering - previousSteering);
        float throttleDelta = Mathf.Abs(throttle - previousThrottle);

        AddReward(steeringDelta * steeringChangePenalty);
        AddReward(throttleDelta * throttleChangePenalty);

        previousSteering = steering;
        previousThrottle = throttle;

        KartInputData input = new KartInputData
        {
            steering = steering,
            throttle = throttle,
            brake = brake
        };

        if (router != null)
        {
            router.SetAIInput(input);
        }
        else
        {
            kart.SetInput(input);
        }

        if (trainingMode)
            GiveShapedRewards();
    }
    private void GiveShapedRewards()
    {
        if (arena == null || arena.BallTransform == null)
            return;

        float dt = Time.fixedDeltaTime;

        Transform ball = arena.BallTransform;
        Rigidbody ballRb = arena.BallRigidbody;

        Vector3 targetGoal = arena.GetTargetGoalPosition(team);

        AddReward(timePenaltyPerSecond * dt);

        float distanceToBall = Vector3.Distance(transform.position, ball.position);
        float ballDistanceToGoal = Vector3.Distance(ball.position, targetGoal);

        float approachDelta = previousDistanceToBall - distanceToBall;

        if (approachDelta > 0f)
            AddReward(approachDelta * approachBallReward);
        else
            AddReward(approachDelta * approachBallReward * 0.25f);

        float ballProgressDelta = previousBallDistanceToGoal - ballDistanceToGoal;

        if (ballProgressDelta > 0f)
            AddReward(ballProgressDelta * ballProgressReward);
        else
            AddReward(ballProgressDelta * ballProgressReward * 0.25f);

        previousDistanceToBall = distanceToBall;
        previousBallDistanceToGoal = ballDistanceToGoal;

        Vector3 toBall = (ball.position - transform.position).normalized;
        float facingBall = Vector3.Dot(transform.forward, toBall);
        float velocityTowardBall = Vector3.Dot(rb.linearVelocity, toBall);

        if (facingBall > 0f)
            AddReward(facingBall * faceBallReward);

        if (Mathf.Abs(kart.ForwardSpeed) < 0.2f)
            AddReward(idlePenalty * dt);

        if (velocityTowardBall > 0f)
        {
            AddReward(velocityTowardBall * velocityTowardBallReward * dt);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!trainingMode)
            return;

        // Ball collision.
        if (arena != null && arena.BallRigidbody != null)
        {
            Rigidbody hitRb = collision.rigidbody;

            if (hitRb == null)
                hitRb = collision.collider.attachedRigidbody;

            if (hitRb == arena.BallRigidbody)
            {
                HandleBallTouch();
                arena.OnAgentTouchedBall(this);
                return;
            }
        }

        // Kart-kart collision.
        FootballAgent otherAgent = collision.collider.GetComponentInParent<FootballAgent>();

        if (otherAgent != null && otherAgent != this)
        {
            arena.RegisterOpponentCollision(this, otherAgent);
        }

        // Wall collision.
        if (((1 << collision.gameObject.layer) & wallMask.value) != 0)
        {
            wallContacts.Add(collision.collider);
            AddReward(wallHitPenalty);
        }
    }

    private void OnCollisionStay(Collision collision)
    {
        if (!trainingMode)
            return;

        KartController otherKart = collision.collider.GetComponentInParent<KartController>();

        if (otherKart == null || otherKart == kart)
            return;

        if (!kartContactStartTimes.TryGetValue(otherKart, out float contactStartTime))
        {
            kartContactStartTimes[otherKart] = Time.time;
            return;
        }

        float contactDuration = Time.time - contactStartTime;

        if (contactDuration < contactGraceSeconds)
            return;

        // Penalità per contatto prolungato tra kart.
        AddReward(sustainedKartContactPenaltyPerSecond * Time.fixedDeltaTime);

        bool almostStopped = rb.linearVelocity.magnitude < stuckContactSpeedThreshold;
        bool touchingWall = wallContacts.Count > 0;

        // Caso peggiore: kart contro kart + muro + bassa velocità.
        // Questo è il tipico incastro in angolo.
        if (almostStopped && touchingWall)
        {
            AddReward(cornerPinPenaltyPerSecond * Time.fixedDeltaTime);
        }
    }

    private void OnCollisionExit(Collision collision)
    {
        FootballAgent otherAgent = collision.collider.GetComponentInParent<FootballAgent>();

        if (otherAgent != null && otherAgent != this)
        {
            arena.RegisterOpponentCollision(this, otherAgent);
        }

        if (((1 << collision.gameObject.layer) & wallMask.value) != 0)
        {
            wallContacts.Remove(collision.collider);
        }
    }

    private void HandleBallTouch()
    {
        arena.RegisterBallTouch(this);

        Rigidbody ballRb = arena.BallRigidbody;
        Vector3 targetGoal = arena.GetTargetGoalPosition(team);

        float secondsSinceLastTouch = Time.time - lastBallTouchTime;

        if (secondsSinceLastTouch < touchCooldownSeconds)
        {
            AddReward(repeatedTouchPenalty);
        }

        lastBallTouchTime = Time.time;

        Vector3 ballToGoal = (targetGoal - ballRb.position).normalized;

        float ballSpeed = ballRb.linearVelocity.magnitude;
        float velocityTowardGoal = Vector3.Dot(ballRb.linearVelocity, ballToGoal);

        AddReward(touchBallReward);

        if (velocityTowardGoal > 0f)
        {
            AddReward(velocityTowardGoal * kickVelocityReward);
        }

        if (ballSpeed > strongKickSpeedThreshold && velocityTowardGoal > 0f)
        {
            float directionQuality = Mathf.Clamp01(velocityTowardGoal / Mathf.Max(ballSpeed, 0.01f));
            AddReward(directionQuality * kickDirectionReward);
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {


        ActionSegment<float> continuous = actionsOut.ContinuousActions;

        float steering = 0f;
        float throttle = 0f;
        float brake = 0f;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            Debug.LogWarning("ATTENZIONE: Keyboard.current è NULL! Il nuovo Input System non è attivo.");
            return;
        }

        if (keyboard != null)
        {
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
                steering -= 1f;

            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
                steering += 1f;

            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
                throttle += 1f;

            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
                throttle -= 1f;

            if (keyboard.spaceKey.isPressed)
                brake = 1f;
        }

        continuous[0] = steering;
        continuous[1] = throttle;
        continuous[2] = brake;

        // Debug.Log($"Heuristic letta: Steer={continuous[0]}, Throttle={continuous[1]}, Brake={continuous[2]}");
    }
}