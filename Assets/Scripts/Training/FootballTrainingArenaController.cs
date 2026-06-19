using System.Collections.Generic;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using UnityEngine;
using System.Collections;

public class FootballTrainingArenaController : MonoBehaviour
{
    [Header("References")]
    public Rigidbody ballRb;

    public FootballAgent[] blueAgents;
    public FootballAgent[] orangeAgents;
    public TrainingFootballDummyOpponent[] orangeDummies;

    [Header("Lesson Runtime")]
    public int currentLesson;
    public bool useDummyInLesson3 = true;

    [Header("Arena Dimensions")]
    public float arenaWidth = 32f;
    public float arenaLength = 48f;
    public float goalDepth = 4f;

    [Header("Episode")]
    public float maxEpisodeSeconds = 45f;
    public float outOfBoundsY = -5f;

    [Header("Ball Reset")]
    public float ballHeight = 1f;
    public float lesson0BallDistance = 8f;
    public float nearbyBallRadius = 5f;
    public float halfFieldBallRadius = 15f;
    public float lesson4InitialBallSpeed = 4f;
    public float lesson5InitialBallSpeed = 7f;

    [Header("Rewards")]
    public float scoreReward = 5f;
    public float concedePenalty = -5f;
    public float timeoutPenalty = -1f;

    [Header("Goal End Conditions")]
    public bool endEpisodeOnGoal = true;

    [Header("Demo / Behavioral Cloning Mode")]
    public bool demoEndEpisodeOnBallTouch = true;
    public float demoBallTouchReward = 1.0f;

    [Header("Demo Ball Spawn")]
    public bool useDemoBallSpawn = true;
    public float demoBallMinForwardDistance = 7f;
    public float demoBallMaxForwardDistance = 18f;
    public float demoBallLateralRange = 8f;
    public float demoBallHeight = 1f;
    public bool demoRandomizeKartRotationSlightly = false;
    public float demoKartYawNoiseDegrees = 15f;
    public LayerMask groundMask;
    public float ballSpawnHeightAboveGround = 1.0f;
    public float ballGroundRayStartHeight = 30f;
    public float ballGroundRayDistance = 80f;

    [Header("Moving Ball Training")]
    public bool demoBallStartsMoving = true;
    public float demoBallMinInitialSpeed = 2.0f;
    public float demoBallMaxInitialSpeed = 6.0f;
    public float demoBallGoalBias = 0.65f;
    public float demoBallRandomDirectionWeight = 0.35f;

    [Header("Self Play Ball Spawn")]
    public bool useCenterBallSpawn = true;
    public float centerBallSpawnRadius = 8f;
    public bool centerBallStartsMoving = true;
    public float centerBallMinSpeed = 1f;
    public float centerBallMaxSpeed = 4f;

    [Header("Kart Spawn Safety")]
    public float kartSpawnHeightAboveGround = 0.8f;
    public float kartGroundRayStartHeight = 30f;
    public float kartGroundRayDistance = 80f;

    [Header("2v2 Teamplay Rules")]
    public bool ignoreTeammatePhysicalCollisions = true;

    [Header("Teamplay Rewards")]
    public bool enableTeamplayRewards = true;
    public float passReceiverReward = 0.8f;
    public float passSenderReward = 0.5f;
    public float interceptedPassPenalty = -0.5f;
    public float interceptionReward = 0.8f;
    public float minPassDistance = 6f;
    public float minPassTime = 0.25f;
    public float maxPassTime = 5f;

    private FootballAgent lastBallTouchAgent;
    private FootballTeam lastBallTouchTeam;
    private Vector3 lastBallTouchPosition;
    private float lastBallTouchTime;

    [Header("Wall Play Rewards")]
    public float wallPlayReceiverReward = 0.4f;
    public float wallPlaySenderReward = 0.25f;

    private bool ballTouchedWallSinceLastAgentTouch;

    [Header("Defensive Rewards")]
    public float defensiveChallengeReward = 0.15f;
    public float offBallOpponentCollisionPenalty = -0.05f;
    public float opponentBallCarrierRadius = 5f;

    [Header("Episode Safety")]
    public float episodeStartGraceSeconds = 0.5f;

    private bool episodeEnding;

    [Header("Arena Root")]
    public Transform arenaRoot;

    private Transform Root
    {
        get
        {
            if (arenaRoot != null)
                return arenaRoot;

            return transform;
        }
    }

    [Header("Debug")]
    public bool verboseLogs = false;

    private SpawnPoint[] spawnPoints;
    private TrainingFootballGoalTrigger[] trainingGoals;

    private float episodeStartTime;
    private int lastResetFrame = -1;

    public Rigidbody BallRigidbody => ballRb;
    public Transform BallTransform => ballRb != null ? ballRb.transform : null;

    private void Awake()
    {
        // AutoFindReferences();
        // AttachTrainingGoalTriggers();
        // ConfigureAgents();
    }

    private void Start()
    {
        // ResetArena();
        StartCoroutine(DelayedSetup());
    }

    private IEnumerator DelayedSetup()
    {
        yield return null;
        yield return new WaitForFixedUpdate();

        AutoFindReferences();
        AttachTrainingGoalTriggers();
        ConfigureAgents();

        ResetArena();
    }

    private void FixedUpdate()
    {
        if (ballRb == null)
            return;

        if (resetInProgress)
            return;

        if (Time.time - episodeStartTime < episodeStartGraceSeconds)
            return;

        if (Time.time - episodeStartTime > maxEpisodeSeconds)
        {
            EndArenaEpisode(timeoutPenalty, timeoutPenalty);
            return;
        }

        if (ballRb.position.y < outOfBoundsY)
        {
            Debug.LogWarning(
                $"[TrainingArenaController] Ball fell out of bounds. " +
                $"ballY={ballRb.position.y:F2}, outOfBoundsY={outOfBoundsY:F2}"
            );

            EndArenaEpisode(timeoutPenalty, timeoutPenalty);
        }
    }

    private void AutoFindReferences()
    {
        Transform root = Root;

        Ball localBall = root.GetComponentInChildren<Ball>(true);

        if (localBall != null)
        {
            ballRb = localBall.BallRigidbody;
        }
        else
        {
            Transform ballTransform = root.Find("TrainingBall");

            if (ballTransform != null)
                ballRb = ballTransform.GetComponent<Rigidbody>();
        }

        spawnPoints = root.GetComponentsInChildren<SpawnPoint>(true);

        FootballAgent[] foundAgents =
            root.GetComponentsInChildren<FootballAgent>(true);

        List<FootballAgent> blue = new List<FootballAgent>();
        List<FootballAgent> orange = new List<FootballAgent>();

        foreach (FootballAgent agent in foundAgents)
        {
            if (agent == null)
                continue;

            if (agent.team == FootballTeam.Blue)
                blue.Add(agent);
            else if (agent.team == FootballTeam.Orange)
                orange.Add(agent);
        }

        blue.Sort((a, b) => a.slot.CompareTo(b.slot));
        orange.Sort((a, b) => a.slot.CompareTo(b.slot));

        blueAgents = blue.ToArray();
        orangeAgents = orange.ToArray();

        Debug.Log(
            $"[TrainingArenaController] AutoFindReferences root={root.name} | " +
            $"blue={blueAgents.Length}, orange={orangeAgents.Length}, spawns={spawnPoints.Length}"
        );

        foreach (SpawnPoint sp in spawnPoints)
        {
            Debug.Log(
                $"[TrainingArenaController] Spawn found: {sp.name}, team={sp.team}, slot={sp.slot}, pos={sp.transform.position}"
            );
        }

        foreach (FootballAgent agent in blueAgents)
        {
            Debug.Log(
                $"[TrainingArenaController] Blue agent found: {agent.name}, team={agent.team}, slot={agent.slot}"
            );
        }

        foreach (FootballAgent agent in orangeAgents)
        {
            Debug.Log(
                $"[TrainingArenaController] Orange agent found: {agent.name}, team={agent.team}, slot={agent.slot}"
            );
        }
    }

    private void AttachTrainingGoalTriggers()
    {
        Transform root = Root;

        GoalTrigger[] existingGoalTriggers =
            root.GetComponentsInChildren<GoalTrigger>(true);

        List<TrainingFootballGoalTrigger> result = new List<TrainingFootballGoalTrigger>();

        foreach (GoalTrigger Goal in existingGoalTriggers)
        {
            TrainingFootballGoalTrigger trainingGoal =
                Goal.GetComponent<TrainingFootballGoalTrigger>();

            if (trainingGoal == null)
                trainingGoal = Goal.gameObject.AddComponent<TrainingFootballGoalTrigger>();

            trainingGoal.Initialize(this, Goal.scoringTeam);
            result.Add(trainingGoal);

            Debug.Log(
                $"[TrainingArenaController] Attached training goal trigger: " +
                $"{Goal.name}, scoringTeam={Goal.scoringTeam}, root={root.name}"
            );
        }

        trainingGoals = result.ToArray();

        if (trainingGoals.Length == 0)
        {
            Debug.LogError(
                $"[TrainingArenaController] No GoalTrigger found under root '{root.name}'. " +
                "Goal episodes will not reset."
            );
        }
        else
        {
            Debug.Log(
                $"[TrainingArenaController] Training goals attached: {trainingGoals.Length}"
            );
        }
    }

    private void ConfigureAgents()
    {
        ConfigureAgentArray(blueAgents, FootballTeam.Blue);
        ConfigureAgentArray(orangeAgents, FootballTeam.Orange);

        if (orangeDummies != null)
        {
            foreach (TrainingFootballDummyOpponent dummy in orangeDummies)
            {
                if (dummy == null)
                    continue;

                dummy.arena = this;
                dummy.team = FootballTeam.Orange;
            }
        }
    }

    private void ConfigureAgentArray(FootballAgent[] agents, FootballTeam fallbackTeam)
    {
        if (agents == null)
            return;

        foreach (FootballAgent agent in agents)
        {
            if (agent == null)
                continue;

            agent.arena = this;

            BehaviorParameters bp = agent.GetComponent<BehaviorParameters>();

            if (bp != null)
                bp.TeamId = (int)agent.team;
        }
    }

    public void RequestResetFromAgent(FootballAgent requester)
    {
        if (Time.frameCount == lastResetFrame)
            return;

        ResetArena();
    }
    private bool resetInProgress;
    public void ResetArena()
    {
        if (resetInProgress)
            return;

        resetInProgress = true;

        try
        {
            episodeEnding = false;
            lastResetFrame = Time.frameCount;

            AutoFindReferences();
            AttachTrainingGoalTriggers();
            ConfigureAgents();
            ConfigureTeamCollisionRules();
            if (spawnPoints == null || spawnPoints.Length == 0)
            {
                Debug.LogError(
                    $"[TrainingArenaController] ResetArena aborted on {name}: spawnPoints=0"
                );
                return;
            }

            if (ballRb == null)
            {
                Debug.LogError(
                    $"[TrainingArenaController] ResetArena aborted on {name}: ballRb is null"
                );
                return;
            }

            currentLesson = Mathf.RoundToInt(
                Academy.Instance.EnvironmentParameters.GetWithDefault("lesson_stage", 0f)
            );

            episodeStartTime = Time.time;
            ResetTeamplayState();
            ResetPlayersForLesson();
            ResetBallForLesson();

            ResetAgentRewardState(blueAgents);
            ResetAgentRewardState(orangeAgents);
        }
        finally
        {
            resetInProgress = false;
        }
    }

    private void ResetTeamplayState()
    {
        lastBallTouchAgent = null;
        lastBallTouchTeam = FootballTeam.Blue;
        lastBallTouchPosition = Vector3.zero;
        lastBallTouchTime = -999f;
        ballTouchedWallSinceLastAgentTouch = false;
    }

    private void ConfigureActivePlayersForLesson()
    {
        SetAgentsActive(blueAgents, false);
        SetAgentsActive(orangeAgents, false);
        SetDummiesActive(orangeDummies, false);

        if (currentLesson <= 2)
        {
            SetAgentActive(blueAgents, 0, true);
            return;
        }

        if (currentLesson == 3)
        {
            SetAgentActive(blueAgents, 0, true);

            if (useDummyInLesson3)
                SetDummyActive(orangeDummies, 0, true);
            else
                SetAgentActive(orangeAgents, 0, true);

            return;
        }

        SetAgentActive(blueAgents, 0, true);
        SetAgentActive(blueAgents, 1, true);
        SetAgentActive(orangeAgents, 0, true);
        SetAgentActive(orangeAgents, 1, true);
    }

    private void SetAgentsActive(FootballAgent[] agents, bool active)
    {
        if (agents == null)
            return;

        foreach (FootballAgent agent in agents)
        {
            if (agent != null)
                agent.gameObject.SetActive(active);
        }
    }

    private void SetDummiesActive(TrainingFootballDummyOpponent[] dummies, bool active)
    {
        if (dummies == null)
            return;

        foreach (TrainingFootballDummyOpponent dummy in dummies)
        {
            if (dummy != null)
                dummy.gameObject.SetActive(active);
        }
    }

    private void SetAgentActive(FootballAgent[] agents, int index, bool active)
    {
        if (agents == null || index < 0 || index >= agents.Length)
            return;

        if (agents[index] != null)
            agents[index].gameObject.SetActive(active);
    }

    private void SetDummyActive(TrainingFootballDummyOpponent[] dummies, int index, bool active)
    {
        if (dummies == null || index < 0 || index >= dummies.Length)
            return;

        if (dummies[index] != null)
            dummies[index].gameObject.SetActive(active);
    }

    private void ResetPlayersForLesson()
    {
        ResetAgentArray(blueAgents, FootballTeam.Blue);
        ResetAgentArray(orangeAgents, FootballTeam.Orange);
        ResetDummyArray(orangeDummies, FootballTeam.Orange);

        if (currentLesson == 5)
        {
            ApplyNoisyInitialVelocities(blueAgents);
            ApplyNoisyInitialVelocities(orangeAgents);
            ApplyNoisyInitialVelocities(orangeDummies);
        }
    }

    private void ResetAgentArray(FootballAgent[] agents, FootballTeam fallbackTeam)
    {
        if (agents == null)
            return;

        for (int i = 0; i < agents.Length; i++)
        {
            FootballAgent agent = agents[i];

            if (agent == null)
                continue;

            FootballTeam team = agent.team;
            int slot = agent.slot;

            Transform spawn = FindSpawn(team, slot);

            if (spawn == null)
            {
                Debug.LogError(
                    $"[TrainingArenaController] No spawn found for agent={agent.name}, " +
                    $"team={team}, slot={slot}. " +
                    $"spawnPoints={(spawnPoints != null ? spawnPoints.Length : 0)}"
                );
                continue;
            }

            KartController kart = agent.GetComponent<KartController>();
            KartInputRouter router = agent.GetComponent<KartInputRouter>();

            if (kart != null)
            {
                Vector3 safePosition = GetSafeKartSpawnPosition(spawn);

                Debug.Log(
                    $"[TrainingArenaController] Resetting {agent.name} " +
                    $"team={team}, slot={slot}, spawn={spawn.name}, pos={safePosition}"
                );

                kart.ResetKart(safePosition, spawn.rotation);
            }
            else
            {
                Debug.LogError($"[TrainingArenaController] {agent.name} has no KartController.");
            }

            if (router != null)
                router.EnableAI();
        }
    }

    private Vector3 GetSafeKartSpawnPosition(Transform spawn)
    {
        Vector3 rayOrigin = spawn.position + Vector3.up * kartGroundRayStartHeight;

        if (Physics.Raycast(
                rayOrigin,
                Vector3.down,
                out RaycastHit hit,
                kartGroundRayDistance,
                groundMask,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * kartSpawnHeightAboveGround;
        }

        Debug.LogWarning(
            $"[TrainingArenaController] No Ground found under spawn {spawn.name}. " +
            $"spawnPos={spawn.position}. Using fallback."
        );

        Vector3 fallback = spawn.position;
        fallback.y = Root.position.y + kartSpawnHeightAboveGround;
        return fallback;
    }

    private void ResetDummyArray(TrainingFootballDummyOpponent[] dummies, FootballTeam team)
    {
        if (dummies == null)
            return;

        for (int i = 0; i < dummies.Length; i++)
        {
            TrainingFootballDummyOpponent dummy = dummies[i];

            if (dummy == null || !dummy.gameObject.activeInHierarchy)
                continue;

            Transform spawn = FindSpawn(team, i);

            if (spawn == null)
                continue;

            KartController kart = dummy.GetComponent<KartController>();
            KartInputRouter router = dummy.GetComponent<KartInputRouter>();

            if (kart != null)
                kart.ResetKart(spawn.position, spawn.rotation);

            if (router != null)
                router.EnableAI();
        }
    }

    private Transform FindSpawn(FootballTeam team, int slot)
    {
        if (spawnPoints == null)
            return null;

        foreach (SpawnPoint spawn in spawnPoints)
        {
            if (spawn.team == team && spawn.slot == slot)
                return spawn.transform;
        }

        return null;
    }

    private void ResetBallForLesson()
    {

        if (ballRb == null)
            return;

        Vector3 position;
        Vector3 velocity = Vector3.zero;

        FootballAgent blueMain =
            blueAgents != null && blueAgents.Length > 0 ? blueAgents[0] : null;

        if (useCenterBallSpawn)
        {
            position = RandomPointNearCenter(centerBallSpawnRadius);
            position = ProjectBallPositionOnGround(position);

            velocity = centerBallStartsMoving
                ? RandomXZDirection() * Random.Range(centerBallMinSpeed, centerBallMaxSpeed)
                : Vector3.zero;

            ResetBall(position, velocity);
            return;
        }

        if (useDemoBallSpawn && blueMain != null)
        {
            position = GetRandomDemoBallPositionInFrontOfAgent(blueMain);
            velocity = GetDemoBallInitialVelocity(position, blueMain);

            ResetBall(position, velocity);
            return;
        }
        Vector3 blueForward = Vector3.forward;

        if (blueMain != null)
            blueForward = blueMain.transform.forward;

        if (currentLesson == 0 && blueMain != null)
        {
            position =
                blueMain.transform.position +
                blueForward * lesson0BallDistance +
                Vector3.up * ballHeight;
        }
        else if (currentLesson == 1 && blueMain != null)
        {
            Vector2 random = Random.insideUnitCircle * nearbyBallRadius;

            position =
                blueMain.transform.position +
                blueForward * 7f +
                blueMain.transform.right * random.x +
                blueForward * random.y +
                Vector3.up * ballHeight;
        }
        else if (currentLesson == 2)
        {
            position = RandomPointInBlueHalf() + Vector3.up * ballHeight;
        }
        else if (currentLesson == 3)
        {
            position = RandomPointNearCenter(halfFieldBallRadius) + Vector3.up * ballHeight;
        }
        else if (currentLesson == 4)
        {
            position = RandomPointNearCenter(halfFieldBallRadius) + Vector3.up * ballHeight;
            velocity = RandomXZDirection() * lesson4InitialBallSpeed;
        }
        else
        {
            position = RandomPointNearCenter(halfFieldBallRadius) + Vector3.up * ballHeight;
            velocity = RandomXZDirection() * lesson5InitialBallSpeed;
        }

        ballRb.linearVelocity = Vector3.zero;
        ballRb.angularVelocity = Vector3.zero;
        ballRb.position = position;
        ballRb.rotation = Quaternion.identity;

        ballRb.linearVelocity = velocity;
    }

    private void ResetBall(Vector3 position, Vector3 velocity)
    {
        if (ballRb == null)
            return;

        Ball ball = ballRb.GetComponent<Ball>();

        if (ball != null)
        {
            ball.ResetBall(position, velocity);
        }
        else
        {
            ballRb.linearVelocity = Vector3.zero;
            ballRb.angularVelocity = Vector3.zero;

            ballRb.position = position;
            ballRb.rotation = Quaternion.identity;

            ballRb.transform.SetPositionAndRotation(position, Quaternion.identity);

            ballRb.linearVelocity = velocity;
        }

        Physics.SyncTransforms();

        Debug.Log(
            $"[TrainingArenaController] Ball reset to {position}, velocity={velocity}"
        );
    }

    private Vector3 GetRandomDemoBallPositionInFrontOfAgent(FootballAgent agent)
    {
        float forwardDistance = Random.Range(
            demoBallMinForwardDistance,
            demoBallMaxForwardDistance
        );

        float lateralOffset = Random.Range(
            -demoBallLateralRange,
            demoBallLateralRange
        );

        Vector3 desiredWorldPosition =
            agent.transform.position +
            agent.transform.forward * forwardDistance +
            agent.transform.right * lateralOffset;

        desiredWorldPosition = ClampXZInsideArena(desiredWorldPosition);
        desiredWorldPosition = ProjectBallPositionOnGround(desiredWorldPosition);

        return desiredWorldPosition;
    }
    private Vector3 ProjectBallPositionOnGround(Vector3 desiredWorldPosition)
    {
        Vector3 rayOrigin =
            desiredWorldPosition +
            Vector3.up * ballGroundRayStartHeight;

        if (Physics.Raycast(
                rayOrigin,
                Vector3.down,
                out RaycastHit hit,
                ballGroundRayDistance,
                groundMask,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * ballSpawnHeightAboveGround;
        }

        Debug.LogWarning(
            $"[TrainingArenaController] No Ground found under desired ball position {desiredWorldPosition}. " +
            "Using fallback based on arena root."
        );

        Vector3 fallback = desiredWorldPosition;
        fallback.y = Root.position.y + ballSpawnHeightAboveGround;
        return fallback;
    }

    private Vector3 ClampXZInsideArena(Vector3 worldPosition)
    {
        Transform root = Root;

        Vector3 local = root.InverseTransformPoint(worldPosition);

        float halfWidth = arenaWidth * 0.5f - 2f;
        float halfLength = arenaLength * 0.5f - 2f;

        local.x = Mathf.Clamp(local.x, -halfWidth, halfWidth);
        local.z = Mathf.Clamp(local.z, -halfLength, halfLength);

        return root.TransformPoint(local);
    }

    public void OnAgentTouchedBall(FootballAgent agent)
    {
        if (!demoEndEpisodeOnBallTouch)
            return;

        if (episodeEnding)
            return;

        episodeEnding = true;

        EndArenaEpisode(0f, 0f);
    }


    private Vector3 RandomPointInBlueHalf()
    {
        float x = Random.Range(-arenaWidth * 0.35f, arenaWidth * 0.35f);
        float z = Random.Range(-arenaLength * 0.35f, 0f);

        return transform.TransformPoint(new Vector3(x, 0f, z));
    }

    private Vector3 RandomPointNearCenter(float radius)
    {
        Vector2 random = Random.insideUnitCircle * radius;
        return transform.TransformPoint(new Vector3(random.x, 0f, random.y));
    }

    private Vector3 RandomXZDirection()
    {
        Vector2 random = Random.insideUnitCircle.normalized;

        if (random.sqrMagnitude < 0.01f)
            random = Vector2.up;

        return new Vector3(random.x, 0f, random.y);
    }

    private void ApplyNoisyInitialVelocities(FootballAgent[] agents)
    {
        if (agents == null)
            return;

        foreach (FootballAgent agent in agents)
        {
            if (agent == null || !agent.gameObject.activeInHierarchy)
                continue;

            Rigidbody rb = agent.GetComponent<Rigidbody>();

            if (rb == null)
                continue;

            rb.linearVelocity = RandomXZDirection() * Random.Range(2f, 8f);
            rb.angularVelocity = Vector3.up * Random.Range(-2f, 2f);
        }
    }

    private void ApplyNoisyInitialVelocities(TrainingFootballDummyOpponent[] dummies)
    {
        if (dummies == null)
            return;

        foreach (TrainingFootballDummyOpponent dummy in dummies)
        {
            if (dummy == null || !dummy.gameObject.activeInHierarchy)
                continue;

            Rigidbody rb = dummy.GetComponent<Rigidbody>();

            if (rb == null)
                continue;

            rb.linearVelocity = RandomXZDirection() * Random.Range(2f, 8f);
            rb.angularVelocity = Vector3.up * Random.Range(-2f, 2f);
        }
    }

    private void ResetAgentRewardState(FootballAgent[] agents)
    {
        if (agents == null)
            return;

        foreach (FootballAgent agent in agents)
        {
            if (agent != null && agent.gameObject.activeInHierarchy)
                agent.ResetRewardState();
        }
    }

    public Vector3 GetTargetGoalPosition(FootballTeam team)
    {
        FootballTeam scoringTeam = team;

        foreach (TrainingFootballGoalTrigger goal in trainingGoals)
        {
            if (goal != null && goal.scoringTeam == scoringTeam)
                return goal.transform.position;
        }

        return transform.position;
    }

    public Vector3 GetOwnGoalPosition(FootballTeam team)
    {
        FootballTeam opponent = team == FootballTeam.Blue
            ? FootballTeam.Orange
            : FootballTeam.Blue;

        foreach (TrainingFootballGoalTrigger goal in trainingGoals)
        {
            if (goal != null && goal.scoringTeam == opponent)
                return goal.transform.position;
        }

        return transform.position;
    }

    public void OnGoalScored(FootballTeam scoringTeam)
    {
        Debug.Log(
            $"[TrainingArenaController] OnGoalScored called. " +
            $"scoringTeam={scoringTeam}, endEpisodeOnGoal={endEpisodeOnGoal}, episodeEnding={episodeEnding}"
        );

        if (!endEpisodeOnGoal)
            return;

        if (episodeEnding)
            return;

        episodeEnding = true;

        float blueReward = scoringTeam == FootballTeam.Blue
            ? scoreReward
            : concedePenalty;

        float orangeReward = scoringTeam == FootballTeam.Orange
            ? scoreReward
            : concedePenalty;

        EndArenaEpisode(blueReward, orangeReward);
    }

    public void EndArenaEpisode(float blueReward, float orangeReward)
    {
        AddTeamReward(blueAgents, blueReward);
        AddTeamReward(orangeAgents, orangeReward);

        EndAgents(blueAgents);
        EndAgents(orangeAgents);
    }

    private void AddTeamReward(FootballAgent[] agents, float reward)
    {
        if (agents == null)
            return;

        foreach (FootballAgent agent in agents)
        {
            if (agent != null && agent.gameObject.activeInHierarchy)
                agent.AddReward(reward);
        }
    }

    private void EndAgents(FootballAgent[] agents)
    {
        if (agents == null)
            return;

        foreach (FootballAgent agent in agents)
        {
            if (agent != null && agent.gameObject.activeInHierarchy)
                agent.EndEpisode();
        }
    }

    private Vector3 GetDemoBallInitialVelocity(Vector3 ballPosition, FootballAgent agent)
    {
        if (!demoBallStartsMoving)
            return Vector3.zero;

        Vector3 targetGoal = GetTargetGoalPosition(agent.team);

        Vector3 toGoal = targetGoal - ballPosition;
        toGoal.y = 0f;
        toGoal.Normalize();

        Vector3 randomDir = RandomXZDirection();
        randomDir.y = 0f;
        randomDir.Normalize();

        Vector3 mixedDirection =
            (toGoal * demoBallGoalBias) +
            (randomDir * demoBallRandomDirectionWeight);

        if (mixedDirection.sqrMagnitude < 0.01f)
            mixedDirection = toGoal;

        mixedDirection.Normalize();

        float speed = Random.Range(
            demoBallMinInitialSpeed,
            demoBallMaxInitialSpeed
        );

        return mixedDirection * speed;
    }

    private void ConfigureTeamCollisionRules()
    {
        if (!ignoreTeammatePhysicalCollisions)
            return;

        IgnoreCollisionsInsideTeam(blueAgents);
        IgnoreCollisionsInsideTeam(orangeAgents);
    }

    private void IgnoreCollisionsInsideTeam(FootballAgent[] agents)
    {
        if (agents == null)
            return;

        for (int i = 0; i < agents.Length; i++)
        {
            for (int j = i + 1; j < agents.Length; j++)
            {
                if (agents[i] == null || agents[j] == null)
                    continue;

                Collider[] aColliders = agents[i].GetComponentsInChildren<Collider>(true);
                Collider[] bColliders = agents[j].GetComponentsInChildren<Collider>(true);

                foreach (Collider a in aColliders)
                {
                    foreach (Collider b in bColliders)
                    {
                        if (a != null && b != null)
                            Physics.IgnoreCollision(a, b, true);
                    }
                }
            }
        }
    }

    public void RegisterBallTouch(FootballAgent agent)
    {
        if (!enableTeamplayRewards || agent == null)
            return;

        if (lastBallTouchAgent != null && lastBallTouchAgent != agent)
        {
            float dt = Time.time - lastBallTouchTime;
            float distance = Vector3.Distance(lastBallTouchPosition, ballRb.position);

            bool validPassWindow =
                dt >= minPassTime &&
                dt <= maxPassTime &&
                distance >= minPassDistance;

            if (agent.team == lastBallTouchTeam)
            {
                if (validPassWindow)
                {
                    agent.AddReward(passReceiverReward);
                    lastBallTouchAgent.AddReward(passSenderReward);

                    if (verboseLogs)
                    {
                        Debug.Log(
                            $"[Teamplay] Pass completed: " +
                            $"{lastBallTouchAgent.name} -> {agent.name}, " +
                            $"team={agent.team}, dist={distance:F1}, time={dt:F1}"
                        );
                    }
                    if (ballTouchedWallSinceLastAgentTouch)
                    {
                        agent.AddReward(wallPlayReceiverReward);
                        lastBallTouchAgent.AddReward(wallPlaySenderReward);

                        if (verboseLogs)
                            Debug.Log("[Teamplay] Wall pass / sponda rewarded.");
                    }
                }
            }
            else
            {
                if (validPassWindow)
                {
                    agent.AddReward(interceptionReward);
                    lastBallTouchAgent.AddReward(interceptedPassPenalty);

                    if (verboseLogs)
                    {
                        Debug.Log(
                            $"[Teamplay] Pass intercepted by {agent.name}, " +
                            $"previous={lastBallTouchAgent.name}"
                        );
                    }
                }
            }
        }

        lastBallTouchAgent = agent;
        lastBallTouchTeam = agent.team;
        lastBallTouchPosition = ballRb.position;
        lastBallTouchTime = Time.time;
        ballTouchedWallSinceLastAgentTouch = false;
    }

    public void RegisterBallWallTouch()
    {
        if (lastBallTouchAgent == null)
            return;

        ballTouchedWallSinceLastAgentTouch = true;
    }

    public void RegisterOpponentCollision(FootballAgent self, FootballAgent other)
    {
        if (self == null || other == null)
            return;

        if (self.team == other.team)
            return;

        bool otherIsLastToucher = other == lastBallTouchAgent;

        bool otherNearBall =
            ballRb != null &&
            Vector3.Distance(other.transform.position, ballRb.position) < opponentBallCarrierRadius;

        if (otherIsLastToucher || otherNearBall)
        {
            self.AddReward(defensiveChallengeReward);
        }
        else
        {
            self.AddReward(offBallOpponentCollisionPenalty);
        }
    }
}