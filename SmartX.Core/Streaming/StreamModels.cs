namespace SmartX.Core
{
    public enum AlertSeverity
    {
        Normal = 0,
        Warning = 1,
        Critical = 2
    }

    /// <summary>A single telemetry packet as sent by an ESP32 node (or the simulator) to the API.</summary>
    public class TelemetryReading
    {
        public string MacAddress { get; set; } = string.Empty;
        public string? DeviceName { get; set; }
        public string? Category { get; set; }   // Hydroponics, Climate, Power, Actuator
        public string? Zone { get; set; }
        public string Metric { get; set; } = string.Empty;  // moisture, temperature, wattage, voltage, state
        public double Value { get; set; }
        public string? Unit { get; set; }
        public DateTime Timestamp { get; set; }
    }

    public record IngestResult(bool Accepted, string Lane, string Severity, string? Reason);

    public record MetricView(string Metric, double Value, string Unit, AlertSeverity Severity, string Message, double[] Spark);

    public record DeviceView(
        string MacAddress,
        string Name,
        string Category,
        string Zone,
        bool IsOnline,
        bool IsOn,
        bool IsActuator,
        AlertSeverity Severity,
        DateTime LastSeen,
        long PacketCount,
        List<MetricView> Metrics);

    public record AlertEvent(long Id, DateTime Time, string MacAddress, string DeviceName, AlertSeverity Severity, string Message);

    public record ProcessLogEntry(DateTime Time, string DeviceName, string Metric, double Value, string Lane, AlertSeverity Severity);

    public record DeviceChange(string MacAddress, string Name, bool Previous, bool Current);

    public record CommandRecord(long Id, DateTime Time, string Description, IReadOnlyList<DeviceChange> Changes);

    public record CommandResult(bool Success, string Message, CommandRecord? Record);

    public record HistoryPoint(DateTime Timestamp, double Value);

    public record Suggestion(
        string Kind,            // Pattern | Highlight | Trend | Quick
        string Title,
        string Detail,
        AlertSeverity Severity,
        string? TargetName,
        string? TargetMac,
        int Score);

    public record QueueStats(
        int StandardDepth,
        int PriorityDepth,
        long TotalReceived,
        long TotalProcessed,
        long PriorityProcessed,
        long Rejected,
        long DuplicatesSuppressed);

    public record StreamSnapshot(
        DateTime ServerTime,
        QueueStats Queues,
        int DevicesTotal,
        int DevicesOnline,
        List<DeviceView> Devices,
        List<AlertEvent> Alerts,
        List<ProcessLogEntry> ProcessLog,
        List<CommandRecord> CommandHistory,
        List<string> ActiveErrors,
        List<Suggestion> Suggestions);
}
