using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class TrainingBallEventRelay : MonoBehaviour
{
    public FootballTrainingArenaController arena;
    public LayerMask wallMask;

    private void Awake()
    {
        if (arena == null)
            arena = GetComponentInParent<FootballTrainingArenaController>();
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (arena == null)
            return;

        if (((1 << collision.gameObject.layer) & wallMask.value) != 0)
        {
            arena.RegisterBallWallTouch();
        }
    }
}