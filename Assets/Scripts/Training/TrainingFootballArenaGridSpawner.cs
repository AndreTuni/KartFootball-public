using UnityEngine;

public class TrainingFootballArenaGridSpawner : MonoBehaviour
{
    public GameObject trainingArenaPrefab;

    [Header("Grid")]
    public int arenaCount = 20;
    public int columns = 5;
    public float spacingX = 90f;
    public float spacingZ = 110f;

    [Header("Naming")]
    public string arenaPrefix = "Football";

    [Header("Build")]
    public bool buildOnAwake = true;

    private void Awake()
    {
        if (buildOnAwake)
            BuildGrid();
    }

    [ContextMenu("Build Grid")]
    public void BuildGrid()
    {
        ClearChildren();

        if (trainingArenaPrefab == null)
        {
            Debug.LogError($"{name}: Training Arena Prefab missing.");
            return;
        }

        for (int i = 0; i < arenaCount; i++)
        {
            int col = i % columns;
            int row = i / columns;

            Vector3 localPosition = new Vector3(
                col * spacingX,
                0f,
                row * spacingZ
            );

            GameObject arena = Instantiate(trainingArenaPrefab, transform);
            arena.transform.localPosition = localPosition;
            arena.transform.localRotation = Quaternion.identity;
            arena.transform.localScale = Vector3.one;
            arena.name = $"{arenaPrefix}_Arena_{i:00}";
        }
    }

    [ContextMenu("Clear Grid")]
    private void ClearChildren()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                DestroyImmediate(transform.GetChild(i).gameObject);
            else
                Destroy(transform.GetChild(i).gameObject);
#else
            Destroy(transform.GetChild(i).gameObject);
#endif
        }
    }
}