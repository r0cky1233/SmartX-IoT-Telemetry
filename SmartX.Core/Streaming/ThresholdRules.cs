namespace SmartX.Core
{
    /// <summary>
    /// Threshold evaluation for each metric type. Decides whether a packet is Normal, Warning or Critical.
    /// Critical packets are routed to the priority queue by the engine.
    /// </summary>
    public static class ThresholdRules
    {
        public const double OfflineAfterSeconds = 15.0;

        // (lowWarn, lowCritical, highWarn, highCritical) - null means "no bound on that side"
        private static readonly Dictionary<string, (double? LowWarn, double? LowCrit, double? HighWarn, double? HighCrit)> Bounds =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["moisture"] = (30, 20, null, null),
                ["temperature"] = (null, null, 38, 45),
                ["wattage"] = (null, null, 1500, 2000),
                ["voltage"] = (210, 190, 250, 270)
            };

        public static (double? Low, double? High) WarnBounds(string metric)
        {
            return Bounds.TryGetValue(metric, out var b) ? (b.LowWarn, b.HighWarn) : (null, null);
        }

        /// <summary>Evaluates a reading. Deviation is how far past the threshold the value is (used to rank the priority queue).</summary>
        public static AlertSeverity Evaluate(string metric, double value, out string message, out double deviation)
        {
            message = "Within normal range";
            deviation = 0;

            if (!Bounds.TryGetValue(metric, out var b))
            {
                return AlertSeverity.Normal;
            }

            if (b.LowCrit.HasValue && value < b.LowCrit.Value)
            {
                deviation = (b.LowCrit.Value - value) / Math.Max(Math.Abs(b.LowCrit.Value), 1.0);
                message = $"Critical: {metric} dropped to {value:0.#} (limit {b.LowCrit.Value:0.#})";
                return AlertSeverity.Critical;
            }

            if (b.HighCrit.HasValue && value > b.HighCrit.Value)
            {
                deviation = (value - b.HighCrit.Value) / Math.Max(Math.Abs(b.HighCrit.Value), 1.0);
                message = $"Critical: {metric} spiked to {value:0.#} (limit {b.HighCrit.Value:0.#})";
                return AlertSeverity.Critical;
            }

            if (b.LowWarn.HasValue && value < b.LowWarn.Value)
            {
                deviation = (b.LowWarn.Value - value) / Math.Max(Math.Abs(b.LowWarn.Value), 1.0);
                message = $"Warning: {metric} low at {value:0.#} (limit {b.LowWarn.Value:0.#})";
                return AlertSeverity.Warning;
            }

            if (b.HighWarn.HasValue && value > b.HighWarn.Value)
            {
                deviation = (value - b.HighWarn.Value) / Math.Max(Math.Abs(b.HighWarn.Value), 1.0);
                message = $"Warning: {metric} high at {value:0.#} (limit {b.HighWarn.Value:0.#})";
                return AlertSeverity.Warning;
            }

            return AlertSeverity.Normal;
        }
    }
}
