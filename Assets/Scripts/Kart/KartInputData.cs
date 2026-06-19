using Unity.Netcode;

public struct KartInputData : INetworkSerializable
{
    public float throttle; // -1 reverse, +1 forward
    public float steering; // -1 left, +1 right
    public bool brake;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref throttle);
        serializer.SerializeValue(ref steering);
        serializer.SerializeValue(ref brake);
    }
}