using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class Ball : MonoBehaviour
{
    [Header("Runtime")]
    public Vector3 defaultSpawnPosition = new Vector3(0f, 1f, 0f);

    [Header("Safety Limits")]
    public float maxLinearSpeed = 35f;
    public float maxAngularSpeed = 50f;
    public float fallResetY = -10f;

    [Header("Rigidbody Setup")]
    public bool configureRigidbodyOnAwake = true;
    public float mass = 1f;
    public float linearDamping = 0.02f;
    public float angularDamping = 0.05f;
    public bool useGravity = true;

    [Header("Debug")]
    public bool verboseLogs = false;

    private Rigidbody rb;

    public Rigidbody BallRigidbody => rb;
    public Vector3 Velocity => rb != null ? rb.linearVelocity : Vector3.zero;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();

        if (configureRigidbodyOnAwake)
            ConfigureRigidbody();

        rb.maxAngularVelocity = maxAngularSpeed;
    }

    private void FixedUpdate()
    {
        ClampSpeed();

        if (transform.position.y < fallResetY)
            ResetBall(defaultSpawnPosition);
    }

    private void ConfigureRigidbody()
    {
        rb.mass = mass;
        rb.linearDamping = linearDamping;
        rb.angularDamping = angularDamping;

        rb.useGravity = useGravity;
        rb.isKinematic = false;

        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
    }

    private void ClampSpeed()
    {
        if (rb.linearVelocity.sqrMagnitude > maxLinearSpeed * maxLinearSpeed)
        {
            rb.linearVelocity = rb.linearVelocity.normalized * maxLinearSpeed;
        }
    }

    public void ResetBall(Vector3 position)
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        rb.position = position;
        rb.rotation = Quaternion.identity;

        transform.SetPositionAndRotation(position, Quaternion.identity);

        if (verboseLogs)
            Debug.Log($"[Ball] ResetBall {name} to {position}");
    }

    public void ResetBall(Vector3 position, Vector3 initialVelocity)
    {
        ResetBall(position);
        rb.linearVelocity = initialVelocity;

        if (verboseLogs)
            Debug.Log($"[Ball] ResetBall {name} to {position} with velocity {initialVelocity}");
    }

    public void AddImpulse(Vector3 impulse)
    {
        rb.AddForce(impulse, ForceMode.Impulse);
    }

    public void StopImmediately()
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }
}