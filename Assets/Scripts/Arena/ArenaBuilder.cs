using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Debug;

[ExecuteAlways]
public class ArenaBuilder : MonoBehaviour
{

    [Header("Goal Trigger Mode")]
    public bool useNetworkGoalTriggers = false;
    [Header("Arena Size")]
    public float arenaWidth = 60f;
    public float arenaLength = 100f;
    public float wallHeight = 20f;
    public float wallThickness = 0.1f;

    [Header("Layers")]
    public string groundLayerName = "Ground";
    public string wallLayerName = "Wall";
    public string goalTriggerLayerName = "GoalTrigger";

    [Header("Goals")]
    public float goalWidth = 22f;
    public float goalHeight = 9f;
    public float goalDepth = 7f;

    [Header("Arena Closure")]
    public bool buildCeiling = true;
    public bool ceilingVisible = false;
    public float ceilingThickness = 0.1f;
    public Material ceilingMaterial;

    [Header("Goal Closure")]
    public bool closeGoalBack = true;
    public bool closeGoalSides = true;
    public bool closeGoalTop = true;
    public bool closeGoalFloor = true;
    public float goalWallThickness = 0.5f;
    public float goalFloorThickness = 0f;

    [Header("Floor")]
    public float floorThickness = 0.1f;
    public bool extendFloorIntoGoals = true;

    [Header("Spawn")]
    public float spawnZOffset = 12f;
    public float spawnXSpacing = 6f;
    public float spawnY = 2f;
    public float ballSpawnHeight = 1f;

    [Header("Physics Materials")]
    public PhysicsMaterial floorPhysicMaterial;
    public PhysicsMaterial wallPhysicMaterial;

    [Header("Visual Materials")]
    public Material floorMaterial;
    public Material wallMaterial;
    public Material blueGoalMaterial;   // <-- Aggiunto
    public Material orangeGoalMaterial; // <-- Aggiunto

    [Header("Build")]
    public bool rebuildOnPlay = true;

    private const string GeneratedRootName = "_GeneratedArena";

    private void Awake()
    {
        if (Application.isPlaying && rebuildOnPlay)
            RebuildArena();
    }

    [ContextMenu("Rebuild Arena")]
    public void RebuildArena()
    {
        // Log("RebuildArena called.");

        Transform root = GetOrCreateGeneratedRoot();
        ClearRoot(root);

        BuildFloor(root);
        BuildSideWalls(root);
        BuildBackWallsWithGoalOpenings(root);
        BuildGoalFrames(root);
        BuildGoalClosures(root);
        BuildGoalTriggers(root);
        BuildSpawnPoints(root);
        BuildBallSpawnPoint(root);

        if (buildCeiling)
            BuildCeiling(root);

        // Log($"Arena rebuilt. Generated children: {root.childCount}");
    }

    private Transform GetOrCreateGeneratedRoot()
    {
        Transform existing = transform.Find(GeneratedRootName);
        if (existing != null)
            return existing;

        GameObject root = new GameObject(GeneratedRootName);
        root.transform.SetParent(transform, false);
        return root.transform;
    }

    private void ClearRoot(Transform root)
    {
        for (int i = root.childCount - 1; i >= 0; i--)
        {
            GameObject child = root.GetChild(i).gameObject;

            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }
    }

    private void BuildFloor(Transform root)
    {
        float floorLength = arenaLength;

        if (extendFloorIntoGoals)
            floorLength += goalDepth * 2f;

        GameObject floor = CreateCube(
            root,
            "Floor",
            new Vector3(0f, -floorThickness * 0.5f, 0f),
            new Vector3(arenaWidth, floorThickness, floorLength),
            floorMaterial,
            floorPhysicMaterial,
            groundLayerName
        );

        // Log($"Floor created. Length={floorLength}, topY=0");
    }

    private void BuildSideWalls(Transform root)
    {
        float halfWidth = arenaWidth * 0.5f;

        CreateCube(
            root,
            "LeftWall",
            new Vector3(-halfWidth - wallThickness * 0.5f, wallHeight * 0.5f, 0f),
            new Vector3(wallThickness, wallHeight, arenaLength + wallThickness * 2f),
            wallMaterial,
            wallPhysicMaterial,
            wallLayerName
        );

        CreateCube(
            root,
            "RightWall",
            new Vector3(halfWidth + wallThickness * 0.5f, wallHeight * 0.5f, 0f),
            new Vector3(wallThickness, wallHeight, arenaLength + wallThickness * 2f),
            wallMaterial,
            wallPhysicMaterial,
            wallLayerName
        );
    }

    private void BuildBackWallsWithGoalOpenings(Transform root)
    {
        float halfLength = arenaLength * 0.5f;
        float segmentWidth = (arenaWidth - goalWidth) * 0.5f;
        float leftX = -goalWidth * 0.5f - segmentWidth * 0.5f;
        float rightX = goalWidth * 0.5f + segmentWidth * 0.5f;

        BuildBackWallSegment(root, "BlueBackWall_Left", leftX, -halfLength, segmentWidth);
        BuildBackWallSegment(root, "BlueBackWall_Right", rightX, -halfLength, segmentWidth);

        BuildBackWallSegment(root, "OrangeBackWall_Left", leftX, halfLength, segmentWidth);
        BuildBackWallSegment(root, "OrangeBackWall_Right", rightX, halfLength, segmentWidth);

        BuildAboveGoalWallSegment(root, "BlueBackWall_AboveGoal", -halfLength);
        BuildAboveGoalWallSegment(root, "OrangeBackWall_AboveGoal", halfLength);
    }

    private void BuildBackWallSegment(Transform root, string name, float x, float z, float width)
    {
        CreateCube(
            root,
            name,
            new Vector3(x, wallHeight * 0.5f, z),
            new Vector3(width, wallHeight, wallThickness),
            wallMaterial,
            wallPhysicMaterial,
            wallLayerName
        );
    }

    // <-- Metodo aggiornato: ora accetta un 'Material teamMaterial'
    private void BuildGoalFrame(Transform root, string prefix, float goalZ, float direction, Material teamMaterial)
    {
        float postThickness = 0.5f;
        float yCenter = goalHeight * 0.5f;

        CreateCube(
            root,
            prefix + "_LeftPost",
            new Vector3(-goalWidth * 0.5f, yCenter, goalZ + direction * goalDepth * 0.5f),
            new Vector3(postThickness, goalHeight, goalDepth),
            teamMaterial,
            wallPhysicMaterial
        );

        CreateCube(
            root,
            prefix + "_RightPost",
            new Vector3(goalWidth * 0.5f, yCenter, goalZ + direction * goalDepth * 0.5f),
            new Vector3(postThickness, goalHeight, goalDepth),
            teamMaterial,
            wallPhysicMaterial
        );

        CreateCube(
            root,
            prefix + "_Crossbar",
            new Vector3(0f, goalHeight, goalZ + direction * goalDepth * 0.5f),
            new Vector3(goalWidth, postThickness, goalDepth),
            teamMaterial,
            wallPhysicMaterial
        );
    }

    private void BuildGoalFrames(Transform root)
    {
        float halfLength = arenaLength * 0.5f;

        BuildGoalFrame(root, "BlueGoalFrame", -halfLength, -1f, blueGoalMaterial);
        BuildGoalFrame(root, "OrangeGoalFrame", halfLength, 1f, orangeGoalMaterial);
    }

    private void BuildGoalTriggers(Transform root)
    {
        float halfLength = arenaLength * 0.5f;
        float triggerDepth = Mathf.Max(0.5f, goalDepth * 0.7f);
        float triggerCenterOffset = goalDepth * 0.45f;

        CreateGoalTrigger(
            root,
            "OrangeGoalTrigger_BlueScores",
            FootballTeam.Blue,
            new Vector3(0f, goalHeight * 0.5f, halfLength + triggerCenterOffset),
            new Vector3(goalWidth - goalWallThickness, goalHeight, triggerDepth)
        );

        CreateGoalTrigger(
            root,
            "BlueGoalTrigger_OrangeScores",
            FootballTeam.Orange,
            new Vector3(0f, goalHeight * 0.5f, -halfLength - triggerCenterOffset),
            new Vector3(goalWidth - goalWallThickness, goalHeight, triggerDepth)
        );
    }

    private void CreateGoalTrigger(
    Transform root,
    string name,
    FootballTeam scoringTeam,
    Vector3 localPosition,
    Vector3 size
)
    {
        GameObject goal = new GameObject(name);
        goal.transform.SetParent(root, false);
        goal.transform.localPosition = localPosition;

        SetLayerByName(goal, goalTriggerLayerName);

        BoxCollider collider = goal.AddComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.size = size;

        if (useNetworkGoalTriggers)
        {
            NetworkFootballGoalTrigger trigger = goal.AddComponent<NetworkFootballGoalTrigger>();
            trigger.scoringTeam = scoringTeam;
        }
        else
        {
            GoalTrigger trigger = goal.AddComponent<GoalTrigger>();
            trigger.scoringTeam = scoringTeam;
        }
    }
    private void BuildSpawnPoints(Transform root)
    {
        CreateSpawnPoint(
            root,
            FootballTeam.Blue,
            0,
            new Vector3(-spawnXSpacing * 0.5f, spawnY, -spawnZOffset),
            Quaternion.LookRotation(Vector3.forward)
        );
        CreateSpawnPoint(
            root,
            FootballTeam.Blue,
            1,
            new Vector3(spawnXSpacing * 0.5f, spawnY, -spawnZOffset),
            Quaternion.LookRotation(Vector3.forward)
        );

        CreateSpawnPoint(
            root,
            FootballTeam.Orange,
            0,
            new Vector3(-spawnXSpacing * 0.5f, spawnY, spawnZOffset),
            Quaternion.LookRotation(Vector3.back)
        );
        CreateSpawnPoint(
            root,
            FootballTeam.Orange,
            1,
            new Vector3(spawnXSpacing * 0.5f, spawnY, spawnZOffset),
            Quaternion.LookRotation(Vector3.back)
        );
    }

    private void CreateSpawnPoint(
        Transform root,
        FootballTeam team,
        int slot,
        Vector3 localPosition,
        Quaternion localRotation
    )
    {
        GameObject spawn = new GameObject($"{team}_Spawn_{slot}");
        spawn.transform.SetParent(root, false);
        spawn.transform.localPosition = localPosition;
        spawn.transform.localRotation = localRotation;

        SpawnPoint spawnPoint = spawn.AddComponent<SpawnPoint>();
        spawnPoint.team = team;
        spawnPoint.slot = slot;
    }

    private GameObject CreateCube(
    Transform root,
    string name,
    Vector3 localPosition,
    Vector3 localScale,
    Material visualMaterial,
    PhysicsMaterial physicMaterial,
    string layerName = null)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.SetParent(root, false);
        cube.transform.localPosition = localPosition;
        cube.transform.localScale = localScale;

        Collider collider = cube.GetComponent<Collider>();
        collider.sharedMaterial = physicMaterial;

        Renderer renderer = cube.GetComponent<Renderer>();
        if (visualMaterial != null)
            renderer.sharedMaterial = visualMaterial;

        if (!string.IsNullOrEmpty(layerName))
            SetLayerByName(cube, layerName);

        return cube;
    }

    private void BuildCeiling(Transform root)
    {
        float roofY = wallHeight + ceilingThickness * 0.5f;

        float ceilingLength = arenaLength;

        if (extendFloorIntoGoals)
            ceilingLength += goalDepth * 2f;

        GameObject ceiling = CreateCube(
            root,
            "ArenaCeiling",
            new Vector3(0f, roofY, 0f),
            new Vector3(arenaWidth, ceilingThickness, ceilingLength),
            ceilingMaterial,
            wallPhysicMaterial,
            wallLayerName
        );

        Renderer renderer = ceiling.GetComponent<Renderer>();

        if (renderer != null)
        {
            renderer.enabled = ceilingVisible;

            if (ceilingVisible)
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        // Log($"Ceiling created. Length={ceilingLength}, visible={ceilingVisible}");
    }

    private void BuildAboveGoalWallSegment(Transform root, string name, float z)
    {
        float height = wallHeight - goalHeight;

        if (height <= 0f)
            return;

        CreateCube(
            root,
            name,
            new Vector3(0f, goalHeight + height * 0.5f, z),
            new Vector3(goalWidth, height, wallThickness),
            wallMaterial,
            wallPhysicMaterial,
            wallLayerName
        );
    }

    // <-- Metodo aggiornato: ora accetta un 'Material teamMaterial'
    private void BuildGoalClosure(Transform root, string prefix, float goalLineZ, float direction, Material teamMaterial)
    {
        float centerZ = goalLineZ + direction * (goalDepth * 0.5f);
        float backZ = goalLineZ + direction * goalDepth;

        // Lato sinistro
        if (closeGoalSides)
        {
            CreateCube(
                root,
                prefix + "_LeftSide",
                new Vector3(-goalWidth * 0.5f, goalHeight * 0.5f, centerZ),
                new Vector3(goalWallThickness, goalHeight, goalDepth),
                teamMaterial,
                wallPhysicMaterial,
                wallLayerName
            );

            CreateCube(
                root,
                prefix + "_RightSide",
                new Vector3(goalWidth * 0.5f, goalHeight * 0.5f, centerZ),
                new Vector3(goalWallThickness, goalHeight, goalDepth),
                teamMaterial,
                wallPhysicMaterial,
                wallLayerName
            );
        }

        // Retro porta
        if (closeGoalBack)
        {
            CreateCube(
                root,
                prefix + "_BackWall",
                new Vector3(0f, goalHeight * 0.5f, backZ),
                new Vector3(goalWidth, goalHeight, goalWallThickness),
                teamMaterial,
                wallPhysicMaterial,
                wallLayerName
            );
        }

        // Tetto porta
        if (closeGoalTop)
        {
            CreateCube(
                root,
                prefix + "_Top",
                new Vector3(0f, goalHeight, centerZ),
                new Vector3(goalWidth, goalWallThickness, goalDepth),
                teamMaterial,
                wallPhysicMaterial,
                wallLayerName
            );
        }

        // Log($"{prefix} built. goalLineZ={goalLineZ}, direction={direction}");
    }

    private void BuildGoalClosures(Transform root)
    {
        float halfLength = arenaLength * 0.5f;

        BuildGoalClosure(root, "BlueGoalClosure", -halfLength, -1f, blueGoalMaterial);
        BuildGoalClosure(root, "OrangeGoalClosure", halfLength, 1f, orangeGoalMaterial);
    }

    private void SetLayerByName(GameObject obj, string layerName)
    {
        int layer = LayerMask.NameToLayer(layerName);

        if (layer < 0)
        {
            Debug.LogWarning(
                $"[ArenaBuilder] Layer '{layerName}' does not exist. "
                    + $"Create it in Project Settings > Tags and Layers."
            );
            return;
        }

        obj.layer = layer;
    }

    private void BuildBallSpawnPoint(Transform root)
    {
        GameObject ballSpawn = new GameObject("BallSpawnPoint");
        ballSpawn.transform.SetParent(root, false);
        ballSpawn.transform.localPosition = new Vector3(0f, ballSpawnHeight, 0f);
        ballSpawn.transform.localRotation = Quaternion.identity;

        ballSpawn.AddComponent<BallSpawnPoint>();

#if UNITY_EDITOR
        UnityEditor.EditorGUIUtility.SetIconForObject(
            ballSpawn,
            UnityEditor.EditorGUIUtility.IconContent("sv_label_1").image as Texture2D
        );
#endif
    }
}