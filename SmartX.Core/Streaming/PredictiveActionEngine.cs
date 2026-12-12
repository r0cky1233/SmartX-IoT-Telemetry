namespace SmartX.Core
{
    /// <summary>
    /// Learns which actions (searches / manual commands) a user performs while a given alert is active,
    /// then proactively suggests those actions the next time the same alert appears.
    ///
    /// Data structures:
    ///  - Dictionary&lt;trigger, Dictionary&lt;action, count&gt;&gt;  : association (co-occurrence) map, O(1) update and lookup
    ///  - Dictionary&lt;action, count&gt;                          : overall action frequency for "quick access"
    ///  - PriorityQueue&lt;Suggestion, int&gt;                     : ranks the candidate suggestions (highest score first)
    ///
    /// NOT thread-safe on its own: the owning <see cref="TelemetryEngine"/> serialises access with its lock.
    /// </summary>
    public class PredictiveActionEngine
    {
        private const int MinimumOccurrences = 2;

        private readonly Dictionary<string, Dictionary<string, int>> _associations = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _actionFrequency = new(StringComparer.OrdinalIgnoreCase);

        public int TrackedPatterns => _associations.Count;

        /// <summary>Record that the user performed <paramref name="actionKey"/> while the given alert triggers were active.</summary>
        public void Record(string actionKey, IEnumerable<(string TriggerKey, string TriggerDevice)> activeTriggers)
        {
            if (string.IsNullOrWhiteSpace(actionKey)) return;
            actionKey = actionKey.Trim();

            _actionFrequency[actionKey] = _actionFrequency.GetValueOrDefault(actionKey) + 1;

            foreach (var (triggerKey, triggerDevice) in activeTriggers)
            {
                // Searching for the broken device itself is not an interesting pattern.
                if (string.Equals(triggerDevice, actionKey, StringComparison.OrdinalIgnoreCase)) continue;

                if (!_associations.TryGetValue(triggerKey, out var actions))
                {
                    actions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    _associations[triggerKey] = actions;
                }

                actions[actionKey] = actions.GetValueOrDefault(actionKey) + 1;
            }
        }

        /// <summary>Pattern-based suggestions for the alerts that are active right now.</summary>
        public List<Suggestion> SuggestForTriggers(
            IEnumerable<(string TriggerKey, string TriggerLabel)> activeTriggers,
            Func<string, DeviceView?> resolveDevice,
            int maxResults = 4)
        {
            // Max-priority queue: PriorityQueue is a min-heap, so we negate the score.
            var ranked = new PriorityQueue<Suggestion, int>();

            foreach (var (triggerKey, triggerLabel) in activeTriggers)
            {
                if (!_associations.TryGetValue(triggerKey, out var actions)) continue;

                int total = actions.Values.Sum();
                foreach (var (action, count) in actions)
                {
                    if (count < MinimumOccurrences) continue;

                    var target = resolveDevice(action);
                    int confidence = (int)Math.Round(100.0 * count / total);
                    string detail = $"When {triggerLabel} is in alert you have gone to \"{action}\" {count} time(s) ({confidence}% of the time).";

                    var s = new Suggestion(
                        "Pattern",
                        $"Check {action}",
                        detail,
                        AlertSeverity.Warning,
                        target?.Name ?? action,
                        target?.MacAddress,
                        count * 100 + confidence);

                    ranked.Enqueue(s, -s.Score);
                }
            }

            var results = new List<Suggestion>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (ranked.TryDequeue(out var next, out _) && results.Count < maxResults)
            {
                if (seen.Add(next.TargetName ?? next.Title)) results.Add(next);
            }

            return results;
        }

        /// <summary>The user's most frequent actions, offered as quick-access shortcuts.</summary>
        public List<Suggestion> QuickAccess(Func<string, DeviceView?> resolveDevice, int maxResults = 2)
        {
            return _actionFrequency
                .Where(kv => kv.Value >= 3)
                .OrderByDescending(kv => kv.Value)
                .Take(maxResults)
                .Select(kv =>
                {
                    var target = resolveDevice(kv.Key);
                    return new Suggestion(
                        "Quick",
                        $"Quick access: {kv.Key}",
                        $"You open this {kv.Value} times - pinned for convenience.",
                        AlertSeverity.Normal,
                        target?.Name ?? kv.Key,
                        target?.MacAddress,
                        kv.Value);
                })
                .ToList();
        }

        /// <summary>
        /// Simple linear-trend projection over the most recent readings. Returns the number of readings until
        /// the warning threshold is expected to be breached, or null if the series is stable / improving.
        /// </summary>
        public static double? ProjectBreach(double[] recent, string metric)
        {
            if (recent.Length < 4) return null;

            var window = recent.Skip(Math.Max(0, recent.Length - 6)).ToArray();
            double slope = (window[^1] - window[0]) / (window.Length - 1);
            double last = window[^1];
            var (low, high) = ThresholdRules.WarnBounds(metric);

            if (slope < -0.01 && low.HasValue && last >= low.Value)
            {
                double steps = (last - low.Value) / -slope;
                return steps <= 10 ? steps : null;
            }

            if (slope > 0.01 && high.HasValue && last <= high.Value)
            {
                double steps = (high.Value - last) / slope;
                return steps <= 10 ? steps : null;
            }

            return null;
        }
    }
}
