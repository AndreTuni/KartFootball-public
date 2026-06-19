using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkBall))]
[RequireComponent(typeof(Rigidbody))]
public class FootballBallEventTracker : MonoBehaviour
{
    [Header("Touch Filtering")]
    public float sameTouchMergeSeconds = 0.20f;
    public float significantVelocityChange = 0.75f;

    [Header("Pass Definition")]
    public float minimumPassDistance = 2f;
    public float maximumPassSeconds = 5f;

    [Header("Assist Definition")]
    public float assistWindowSeconds = 8f;

    [Header("Shot Definition")]
    public float shotSpeedThreshold = 8f;
    public float shotMaxAngleDegrees = 30f;

    public int totalBallTouches { get; private set; }
    public int totalMeaningfulBallTouches { get; private set; }
    public int totalSuccessfulPasses { get; private set; }
    public int totalInterceptions { get; private set; }
    public int totalPossessionLosses { get; private set; }
    public int totalShots { get; private set; }
    public int totalGoals { get; private set; }
    public int totalAssists { get; private set; }
    public int totalOwnGoals { get; private set; }

    private struct TouchRecord
    {
        public float time;
        public float matchTime;
        public NetworkFootballKartAuthority authority;
        public FootballKartMetrics metrics;
        public PlayerTeam teamComponent;
        public FootballTeam team;
        public FootballControlSource controlSource;
        public Vector3 ballPosition;
        public Vector3 ballVelocityBefore;
        public Vector3 ballVelocityAfter;
        public float collisionImpulse;
    }

    private readonly List<TouchRecord> touchHistory =
        new List<TouchRecord>();

    private NetworkBall ball;
    private Rigidbody rb;
    private GameManager gameManager;

    private bool hasLastSignificantTouch;
    private TouchRecord lastSignificantTouch;
    private Vector3 lastFixedVelocity;
    private float lastControlUpdateTime;

    private void Awake()
    {
        ball = GetComponent<NetworkBall>();
        rb = GetComponent<Rigidbody>();
        gameManager = FindFirstObjectByType<GameManager>();
    }

    private void FixedUpdate()
    {
        if (!IsServerActive())
            return;

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        UpdateBallControlTime();
        lastFixedVelocity = rb.linearVelocity;
    }

    public void RecordBallCollision(Collision collision)
    {
        if (!IsServerActive() || collision == null)
            return;

        if (gameManager != null &&
            gameManager.Phase.Value != MatchPhase.Playing)
        {
            return;
        }

        NetworkFootballKartAuthority authority =
            collision.gameObject
                .GetComponentInParent<NetworkFootballKartAuthority>();

        if (authority == null)
            return;

        FootballKartMetrics metrics =
            authority.GetComponent<FootballKartMetrics>();

        if (metrics == null)
            metrics = authority.gameObject.AddComponent<FootballKartMetrics>();

        PlayerTeam teamComponent =
            authority.GetComponent<PlayerTeam>();

        if (teamComponent == null)
            return;

        totalBallTouches++;

        Vector3 velocityBefore = lastFixedVelocity;
        Vector3 velocityAfter = rb.linearVelocity;
        float impulse = collision.impulse.magnitude;

        bool meaningful = IsMeaningfulTouch(
            authority,
            velocityBefore,
            velocityAfter
        );

        FootballControlSource controlSource =
            metrics.GetCurrentControlSource();

        metrics.RegisterBallTouch(meaningful, impulse, controlSource);

        if (!meaningful)
            return;

        TouchRecord touch = new TouchRecord
        {
            time = Time.time,
            matchTime = GetMatchTime(),
            authority = authority,
            metrics = metrics,
            teamComponent = teamComponent,
            team = teamComponent.Team,
            controlSource = controlSource,
            ballPosition = transform.position,
            ballVelocityBefore = velocityBefore,
            ballVelocityAfter = velocityAfter,
            collisionImpulse = impulse
        };

        totalMeaningfulBallTouches++;

        ResolveTouchSequenceEvents(touch);
        ResolveShotAttempt(touch);

        touchHistory.Add(touch);

        if (touchHistory.Count > 24)
            touchHistory.RemoveAt(0);

        lastSignificantTouch = touch;
        hasLastSignificantTouch = true;
        lastControlUpdateTime = Time.time;
    }

    public void RegisterGoal(FootballTeam scoringTeam)
    {
        if (!IsServerActive())
            return;

        totalGoals++;

        foreach (FootballKartMetrics metrics in FindObjectsByType<FootballKartMetrics>(
            FindObjectsSortMode.None
        ))
        {
            if (metrics == null)
                continue;

            if (metrics.Team == scoringTeam)
                metrics.RegisterTeamGoal();
            else
                metrics.RegisterGoalConceded();
        }

        if (!hasLastSignificantTouch ||
            lastSignificantTouch.metrics == null)
        {
            ResetTouchChain();
            return;
        }

        TouchRecord scorerTouch = lastSignificantTouch;

        scorerTouch.metrics?.AddDistanceTravelledWithLastTouch(
            Vector3.Distance(scorerTouch.ballPosition, transform.position)
        );

        if (scorerTouch.team == scoringTeam)
        {
            scorerTouch.metrics.RegisterGoal(scorerTouch.controlSource);
            ResolveAssist(scoringTeam, scorerTouch);
        }
        else
        {
            totalOwnGoals++;
            scorerTouch.metrics.RegisterOwnGoal();
        }

        ResetTouchChain();
    }

    public void ResetTouchChain()
    {
        hasLastSignificantTouch = false;
        touchHistory.Clear();
        lastControlUpdateTime = Time.time;
    }

    private bool IsMeaningfulTouch(
        NetworkFootballKartAuthority authority,
        Vector3 velocityBefore,
        Vector3 velocityAfter
    )
    {
        if (!hasLastSignificantTouch)
            return true;

        if (lastSignificantTouch.authority != authority)
            return true;

        float elapsed = Time.time - lastSignificantTouch.time;

        if (elapsed >= sameTouchMergeSeconds)
            return true;

        float velocityDelta =
            (velocityAfter - lastSignificantTouch.ballVelocityAfter).magnitude;

        if (velocityDelta >= significantVelocityChange)
            return true;

        float prePostDelta =
            (velocityAfter - velocityBefore).magnitude;

        return prePostDelta >= significantVelocityChange;
    }

    private void ResolveTouchSequenceEvents(TouchRecord current)
    {
        if (!hasLastSignificantTouch ||
            lastSignificantTouch.authority == null ||
            lastSignificantTouch.authority == current.authority)
        {
            return;
        }

        TouchRecord previous = lastSignificantTouch;

        float elapsed = current.time - previous.time;
        float distance =
            Vector3.Distance(previous.ballPosition, current.ballPosition);

        previous.metrics?.AddDistanceTravelledWithLastTouch(distance);

        if (previous.team == current.team)
        {
            if (distance >= minimumPassDistance &&
                elapsed <= maximumPassSeconds)
            {
                previous.metrics?.RegisterSuccessfulPass(
                    previous.controlSource
                );

                current.metrics?.RegisterPassReceived();
                totalSuccessfulPasses++;
            }

            return;
        }

        previous.metrics?.RegisterPossessionLoss();
        current.metrics?.RegisterInterception();

        totalPossessionLosses++;
        totalInterceptions++;
    }

    private void ResolveShotAttempt(TouchRecord touch)
    {
        if (touch.ballVelocityAfter.magnitude < shotSpeedThreshold)
            return;

        Transform targetGoal = FindGoalForScoringTeam(touch.team);

        if (targetGoal == null)
            return;

        Vector3 toGoal = targetGoal.position - touch.ballPosition;
        toGoal.y = 0f;

        Vector3 ballDirection = touch.ballVelocityAfter;
        ballDirection.y = 0f;

        if (toGoal.sqrMagnitude <= 0.001f ||
            ballDirection.sqrMagnitude <= 0.001f)
        {
            return;
        }

        float angle = Vector3.Angle(
            ballDirection.normalized,
            toGoal.normalized
        );

        if (angle > shotMaxAngleDegrees)
            return;

        touch.metrics?.RegisterShot(true);
        totalShots++;
    }

    private void ResolveAssist(FootballTeam scoringTeam, TouchRecord scorerTouch)
    {
        for (int i = touchHistory.Count - 1; i >= 0; i--)
        {
            TouchRecord candidate = touchHistory[i];

            if (candidate.authority == null ||
                candidate.authority == scorerTouch.authority)
            {
                continue;
            }

            if (scorerTouch.time - candidate.time > assistWindowSeconds)
                return;

            if (candidate.team != scoringTeam)
                return;

            candidate.metrics?.RegisterAssist();
            totalAssists++;
            return;
        }
    }

    private void UpdateBallControlTime()
    {
        if (!hasLastSignificantTouch ||
            lastSignificantTouch.metrics == null)
        {
            return;
        }

        float now = Time.time;
        float delta = Mathf.Max(0f, now - lastControlUpdateTime);

        lastSignificantTouch.metrics.AddBallControlSeconds(delta);
        lastControlUpdateTime = now;
    }

    private Transform FindGoalForScoringTeam(FootballTeam scoringTeam)
    {
        NetworkFootballGoalTrigger[] goals =
            FindObjectsByType<NetworkFootballGoalTrigger>(
                FindObjectsSortMode.None
            );

        foreach (NetworkFootballGoalTrigger goal in goals)
        {
            if (goal != null && goal.scoringTeam == scoringTeam)
                return goal.transform;
        }

        return null;
    }

    private float GetMatchTime()
    {
        if (gameManager == null)
            return 0f;

        return Mathf.Max(
            0f,
            gameManager.matchDurationSeconds -
            gameManager.RemainingTime.Value
        );
    }

    private bool IsServerActive()
    {
        return NetworkManager.Singleton != null &&
               NetworkManager.Singleton.IsServer &&
               rb != null;
    }
}
