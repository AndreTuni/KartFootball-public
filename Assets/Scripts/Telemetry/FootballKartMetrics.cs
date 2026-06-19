using Unity.Netcode;
using UnityEngine;

public enum FootballControlSource
{
    Human,
    Takeover,
    Agent
}

[RequireComponent(typeof(NetworkFootballKartAuthority))]
[RequireComponent(typeof(NetworkKartController))]
[RequireComponent(typeof(Rigidbody))]
public class FootballKartMetrics : MonoBehaviour
{
    [Header("Stuck Detection")]
    public float stuckSpeedThreshold = 1f;
    public float stuckSecondsThreshold = 2f;
    public float idleSpeedThreshold = 0.5f;

    public int ballTouches { get; private set; }
    public int meaningfulBallTouches { get; private set; }
    public float ballTouchImpulse { get; private set; }
    public float ballControlSeconds { get; private set; }
    public float distanceTravelledWithLastTouch { get; private set; }

    public int successfulPasses { get; private set; }
    public int passesReceived { get; private set; }
    public int interceptedPasses { get; private set; }
    public int possessionLosses { get; private set; }

    public int goalsScored { get; private set; }
    public int assists { get; private set; }
    public int ownGoals { get; private set; }
    public int goalsConcededWhileOnField { get; private set; }
    public int teamGoals { get; private set; }
    public int teamGoalsConceded { get; private set; }

    public int shotAttempts { get; private set; }
    public int shotsOnTarget { get; private set; }

    public int wallCollisions { get; private set; }
    public int opponentCollisions { get; private set; }
    public int teammateCollisions { get; private set; }
    public int ballCollisions { get; private set; }
    public int totalCollisions { get; private set; }
    public int collisionsWithDegradedKarts { get; private set; }
    public int collisionsWithTakeoverKarts { get; private set; }

    public float totalCollisionImpulse { get; private set; }
    public float wallCollisionImpulse { get; private set; }
    public float opponentCollisionImpulse { get; private set; }

    public float distanceTravelled { get; private set; }
    public float averageSpeed { get; private set; }
    public float maximumSpeed { get; private set; }
    public float idleSeconds { get; private set; }
    public int stuckEvents { get; private set; }

    public float distanceToBall { get; private set; } = -1f;
    public float distanceToOwnGoal { get; private set; } = -1f;
    public float distanceToOpponentGoal { get; private set; } = -1f;
    public float distanceToNearestTeammate { get; private set; } = -1f;
    public float distanceToNearestOpponent { get; private set; } = -1f;

    public int takeoverActivationCount { get; private set; }
    public float takeoverActiveSeconds { get; private set; }
    public int degradationEpisodeCount { get; private set; }
    public float degradationActiveSeconds { get; private set; }

    public int humanBallTouches { get; private set; }
    public int takeoverBallTouches { get; private set; }
    public int humanSuccessfulPasses { get; private set; }
    public int takeoverSuccessfulPasses { get; private set; }
    public int humanGoals { get; private set; }
    public int takeoverGoals { get; private set; }
    public int humanCollisions { get; private set; }
    public int takeoverCollisions { get; private set; }

    private NetworkFootballKartAuthority authority;
    private NetworkKartController kartController;
    private Rigidbody rb;
    private PlayerTeam teamComponent;
    private GameManager gameManager;

    private Vector3 previousPosition;
    private float trackedSeconds;
    private float lowSpeedTimer;
    private bool currentlyStuck;
    private bool previousTakeoverActive;
    private bool previousDegraded;

    public FootballTeam Team =>
        teamComponent != null ? teamComponent.Team : FootballTeam.Blue;

    private void Awake()
    {
        authority = GetComponent<NetworkFootballKartAuthority>();
        kartController = GetComponent<NetworkKartController>();
        rb = GetComponent<Rigidbody>();
        teamComponent = GetComponent<PlayerTeam>();
        gameManager = FindFirstObjectByType<GameManager>();
    }

    private void FixedUpdate()
    {
        if (!ShouldTrack())
            return;

        TrackMovement();
        TrackStuckAndIdle();
        TrackNetworkState();
        UpdateSpatialContext();
    }

    private bool ShouldTrack()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer)
        {
            return false;
        }

        if (authority == null)
            authority = GetComponent<NetworkFootballKartAuthority>();

        if (kartController == null)
            kartController = GetComponent<NetworkKartController>();

        if (rb == null)
            rb = GetComponent<Rigidbody>();

        if (teamComponent == null)
            teamComponent = GetComponent<PlayerTeam>();

        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();

        return authority != null &&
               kartController != null &&
               rb != null &&
               gameManager != null &&
               gameManager.Phase.Value == MatchPhase.Playing;
    }

    private void TrackMovement()
    {
        Vector3 position = transform.position;

        if (trackedSeconds <= 0f)
            previousPosition = position;

        float delta = Vector3.Distance(position, previousPosition);
        distanceTravelled += delta;
        previousPosition = position;

        float speed = rb.linearVelocity.magnitude;
        maximumSpeed = Mathf.Max(maximumSpeed, speed);

        trackedSeconds += Time.fixedDeltaTime;
        averageSpeed = trackedSeconds > 0f
            ? distanceTravelled / trackedSeconds
            : 0f;
    }

    private void TrackStuckAndIdle()
    {
        float speed = rb.linearVelocity.magnitude;

        if (speed <= idleSpeedThreshold)
            idleSeconds += Time.fixedDeltaTime;

        if (speed < stuckSpeedThreshold)
        {
            lowSpeedTimer += Time.fixedDeltaTime;

            if (!currentlyStuck && lowSpeedTimer >= stuckSecondsThreshold)
            {
                currentlyStuck = true;
                stuckEvents++;
            }
        }
        else
        {
            lowSpeedTimer = 0f;
            currentlyStuck = false;
        }
    }

    private void TrackNetworkState()
    {
        bool takeoverActive = authority.takeoverActive.Value;
        bool degraded = authority.IsConnectionCurrentlyDegraded;

        if (takeoverActive)
            takeoverActiveSeconds += Time.fixedDeltaTime;

        if (degraded)
            degradationActiveSeconds += Time.fixedDeltaTime;

        if (takeoverActive && !previousTakeoverActive)
            takeoverActivationCount++;

        if (degraded && !previousDegraded)
            degradationEpisodeCount++;

        previousTakeoverActive = takeoverActive;
        previousDegraded = degraded;
    }

    private void UpdateSpatialContext()
    {
        NetworkBall ball = gameManager.RegisteredBall;

        distanceToBall = ball != null
            ? Vector3.Distance(transform.position, ball.transform.position)
            : -1f;

        ResolveGoalDistances();
        ResolveNearestKartDistances();
    }

    private void ResolveGoalDistances()
    {
        distanceToOwnGoal = -1f;
        distanceToOpponentGoal = -1f;

        NetworkFootballGoalTrigger[] goals =
            FindObjectsByType<NetworkFootballGoalTrigger>(
                FindObjectsSortMode.None
            );

        foreach (NetworkFootballGoalTrigger goal in goals)
        {
            if (goal == null)
                continue;

            float distance =
                Vector3.Distance(transform.position, goal.transform.position);

            if (goal.scoringTeam == Team)
                distanceToOpponentGoal = distance;
            else
                distanceToOwnGoal = distance;
        }
    }

    private void ResolveNearestKartDistances()
    {
        distanceToNearestTeammate = -1f;
        distanceToNearestOpponent = -1f;

        FootballKartMetrics[] metrics =
            FindObjectsByType<FootballKartMetrics>(FindObjectsSortMode.None);

        foreach (FootballKartMetrics other in metrics)
        {
            if (other == null || other == this)
                continue;

            float distance =
                Vector3.Distance(transform.position, other.transform.position);

            if (other.Team == Team)
            {
                if (distanceToNearestTeammate < 0f ||
                    distance < distanceToNearestTeammate)
                {
                    distanceToNearestTeammate = distance;
                }
            }
            else
            {
                if (distanceToNearestOpponent < 0f ||
                    distance < distanceToNearestOpponent)
                {
                    distanceToNearestOpponent = distance;
                }
            }
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!ShouldTrack())
            return;

        float impulse = collision.impulse.magnitude;

        totalCollisions++;
        totalCollisionImpulse += impulse;

        FootballControlSource source = GetCurrentControlSource();
        CountCollisionByControlSource(source);

        NetworkBall ball =
            collision.gameObject.GetComponentInParent<NetworkBall>();

        if (ball != null)
        {
            ballCollisions++;
            return;
        }

        NetworkFootballKartAuthority otherAuthority =
            collision.gameObject
                .GetComponentInParent<NetworkFootballKartAuthority>();

        if (otherAuthority != null && otherAuthority != authority)
        {
            PlayerTeam otherTeam =
                otherAuthority.GetComponent<PlayerTeam>();

            if (otherTeam != null && otherTeam.Team == Team)
                teammateCollisions++;
            else
                opponentCollisions++;

            if (otherAuthority.IsConnectionCurrentlyDegraded)
                collisionsWithDegradedKarts++;

            if (otherAuthority.takeoverActive.Value)
                collisionsWithTakeoverKarts++;

            opponentCollisionImpulse += impulse;
            return;
        }

        if (IsWallCollision(collision))
        {
            wallCollisions++;
            wallCollisionImpulse += impulse;
        }
    }

    private bool IsWallCollision(Collision collision)
    {
        Transform t = collision.gameObject != null
            ? collision.gameObject.transform
            : null;

        while (t != null)
        {
            string lower = t.name.ToLowerInvariant();

            if (lower.Contains("wall") ||
                lower.Contains("barrier") ||
                lower.Contains("bound"))
            {
                return true;
            }

            t = t.parent;
        }

        return false;
    }

    public FootballControlSource GetCurrentControlSource()
    {
        if (authority == null)
            authority = GetComponent<NetworkFootballKartAuthority>();

        if (authority == null || !authority.isHumanControlledKart)
            return FootballControlSource.Agent;

        return authority.takeoverActive.Value
            ? FootballControlSource.Takeover
            : FootballControlSource.Human;
    }

    public void RegisterBallTouch(
        bool meaningful,
        float impulse,
        FootballControlSource source
    )
    {
        ballTouches++;

        if (meaningful)
        {
            meaningfulBallTouches++;
            ballTouchImpulse += impulse;
        }

        if (source == FootballControlSource.Human)
            humanBallTouches++;
        else if (source == FootballControlSource.Takeover)
            takeoverBallTouches++;
    }

    public void AddBallControlSeconds(float seconds)
    {
        ballControlSeconds += Mathf.Max(0f, seconds);
    }

    public void AddDistanceTravelledWithLastTouch(float distance)
    {
        distanceTravelledWithLastTouch += Mathf.Max(0f, distance);
    }

    public void RegisterSuccessfulPass(FootballControlSource source)
    {
        successfulPasses++;

        if (source == FootballControlSource.Human)
            humanSuccessfulPasses++;
        else if (source == FootballControlSource.Takeover)
            takeoverSuccessfulPasses++;
    }

    public void RegisterPassReceived()
    {
        passesReceived++;
    }

    public void RegisterInterception()
    {
        interceptedPasses++;
    }

    public void RegisterPossessionLoss()
    {
        possessionLosses++;
    }

    public void RegisterGoal(FootballControlSource source)
    {
        goalsScored++;

        if (source == FootballControlSource.Human)
            humanGoals++;
        else if (source == FootballControlSource.Takeover)
            takeoverGoals++;
    }

    public void RegisterAssist()
    {
        assists++;
    }

    public void RegisterOwnGoal()
    {
        ownGoals++;
    }

    public void RegisterTeamGoal()
    {
        teamGoals++;
    }

    public void RegisterGoalConceded()
    {
        teamGoalsConceded++;
        goalsConcededWhileOnField++;
    }

    public void RegisterShot(bool onTarget)
    {
        shotAttempts++;

        if (onTarget)
            shotsOnTarget++;
    }

    private void CountCollisionByControlSource(FootballControlSource source)
    {
        if (source == FootballControlSource.Human)
            humanCollisions++;
        else if (source == FootballControlSource.Takeover)
            takeoverCollisions++;
    }

    public void ResetMetrics()
    {
        ballTouches = 0;
        meaningfulBallTouches = 0;
        ballTouchImpulse = 0f;
        ballControlSeconds = 0f;
        distanceTravelledWithLastTouch = 0f;

        successfulPasses = 0;
        passesReceived = 0;
        interceptedPasses = 0;
        possessionLosses = 0;

        goalsScored = 0;
        assists = 0;
        ownGoals = 0;
        goalsConcededWhileOnField = 0;
        teamGoals = 0;
        teamGoalsConceded = 0;

        shotAttempts = 0;
        shotsOnTarget = 0;

        wallCollisions = 0;
        opponentCollisions = 0;
        teammateCollisions = 0;
        ballCollisions = 0;
        totalCollisions = 0;
        collisionsWithDegradedKarts = 0;
        collisionsWithTakeoverKarts = 0;

        totalCollisionImpulse = 0f;
        wallCollisionImpulse = 0f;
        opponentCollisionImpulse = 0f;

        distanceTravelled = 0f;
        averageSpeed = 0f;
        maximumSpeed = 0f;
        idleSeconds = 0f;
        stuckEvents = 0;

        distanceToBall = -1f;
        distanceToOwnGoal = -1f;
        distanceToOpponentGoal = -1f;
        distanceToNearestTeammate = -1f;
        distanceToNearestOpponent = -1f;

        takeoverActivationCount = 0;
        takeoverActiveSeconds = 0f;
        degradationEpisodeCount = 0;
        degradationActiveSeconds = 0f;

        humanBallTouches = 0;
        takeoverBallTouches = 0;
        humanSuccessfulPasses = 0;
        takeoverSuccessfulPasses = 0;
        humanGoals = 0;
        takeoverGoals = 0;
        humanCollisions = 0;
        takeoverCollisions = 0;

        trackedSeconds = 0f;
        lowSpeedTimer = 0f;
        currentlyStuck = false;
        previousPosition = transform.position;

        previousTakeoverActive =
            authority != null && authority.takeoverActive.Value;

        previousDegraded =
            authority != null && authority.IsConnectionCurrentlyDegraded;
    }
}
