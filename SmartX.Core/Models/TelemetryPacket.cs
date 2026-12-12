using System.Collections;

namespace SmartX.Core
{
    // Generic wrapper with struct constraint to eliminate boxing/unboxing overhead
    public class TelemetryPacket<T> where T : struct
    {
        public string DeviceMacAddress { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public T SensorValue { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

    // Custom data structure implementing IEnumerable
    public class SecureSensorCollection<T> : IEnumerable<T> where T : class
    {
        private readonly List<T> _internalStorage = new();
        public int Count => _internalStorage.Count;

        public void AddRecord(T record)
        {
            if (record != null)
            {
                _internalStorage.Add(record);
            }
        }

        public IEnumerator<T> GetEnumerator() => _internalStorage.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}