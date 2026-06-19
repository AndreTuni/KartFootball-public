using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(Rigidbody))]
public class NetworkBall : NetworkBehaviour
{
    [Header("Runtime")]
    public Vector3 defaultSpawnPosition = new Vector3(0f, 1f, 0f);

    [Header("Safety Limits")]
    public float maxLinearSpeed = 35f;
    public float maxAngularSpeed = 50f;
    public float fallResetY = -10f;

    private Rigidbody rb;
    private FootballBallEventTracker eventTracker;

    public Rigidbody ServerRigidbody => rb;


    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        eventTracker = GetComponent<FootballBallEventTracker>();

        if (eventTracker == null)
            eventTracker = gameObject.AddComponent<FootballBallEventTracker>();
    }

    public override void OnNetworkSpawn()
    {
        if (!IsServer || rb == null)
            return;

        rb.isKinematic = false;
        rb.collisionDetectionMode =
            CollisionDetectionMode.ContinuousDynamic;

        rb.interpolation = RigidbodyInterpolation.Interpolate;

        Debug.Log(
            $"[NetworkBall] Server physics initialized. " +
            $"Layer={LayerMask.LayerToName(gameObject.layer)}, " +
            $"CollisionMode={rb.collisionDetectionMode}"
        );
    }

    private void FixedUpdate()
    {
        if (!IsServer)
            return;

        ClampSpeed();

        if (transform.position.y < fallResetY)
            ServerReset(defaultSpawnPosition);
    }

    private void ClampSpeed()
    {
        if (rb.linearVelocity.sqrMagnitude > maxLinearSpeed * maxLinearSpeed)
        {
            rb.linearVelocity = rb.linearVelocity.normalized * maxLinearSpeed;
        }
    }

    public void ServerReset(Vector3 position)
    {
        if (!IsServer)
            return;

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        rb.position = position;
        rb.rotation = Quaternion.identity;

        transform.SetPositionAndRotation(position, Quaternion.identity);

        if (eventTracker != null)
            eventTracker.ResetTouchChain();
    }

    public void ServerAddImpulse(Vector3 impulse)
    {
        if (!IsServer)
            return;

        rb.AddForce(impulse, ForceMode.Impulse);
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!IsServer || eventTracker == null)
            return;

        eventTracker.RecordBallCollision(collision);
    }

    private void OnCollisionStay(Collision collision)
    {
        if (!IsServer || eventTracker == null)
            return;

        eventTracker.RecordBallCollision(collision);
    }
}
