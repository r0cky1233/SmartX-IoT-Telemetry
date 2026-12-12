namespace SmartX.Core
{
    /// <summary>
    /// The real-time processing engine of the Smart-X backend. Singleton, thread-safe (single lock).
    ///
    /// Advanced collections used (PROG7312 Part 2):
    ///  - Queue&lt;T&gt;                       : standard FIFO ingestion of telemetry packets
    ///  - PriorityQueue&lt;T, double&gt;         : critical alerts jump ahead of the standard queue
    ///  - Stack&lt;T&gt;                       : history of manual override commands, used for "Undo"
    ///  - Dictionary&lt;TKey, TValue&gt;        : live registered devices keyed by MAC address (O(1) lookup)
    ///  - SortedDictionary&lt;TKey, TValue&gt;  : per-metric historical logs ordered by timestamp (for timeline graphs)
    ///  - HashSet&lt;T&gt;                     : currently active unique error states / disconnected nodes (de-duplication)
    /// </summary>
    public class TelemetryEngine
    {
        private const int MaxStandardQueue = 10_000;
        private const int MaxHistoryPerMetric = 300;
        private const int MaxAlerts = 60;
        private const int MaxProcessLog = 40;
        private const int SparkLength = 24;

        private readonly object _lock = new();

        // ---- Queues -------------------------------------------------------------------------------------------
        private readonly Queue<TelemetryReading> _standardQueue = new();
        private readonly PriorityQueue<TelemetryReading, double> _priorityQueue = new();

        // ---- Lookup structures --------------------------------------------------------------------------------
        private readonly Dictionary<string, DeviceState> _devices = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SortedDictionary<long, TelemetryReading>> _history = new(StringComparer.OrdinalIgnoreCase);

        // ---- Unique error tracking ----------------------------------------------------------------------------
        private readonly HashSet<string> _activeErrors = new(StringComparer.OrdinalIgnoreCase);

        // ---- Undo history -------------------------------------------------------------------------------------
        private readonly Stack<CommandRecord> _commandHistory = new();

        private readonly List<AlertEvent> _alerts = new();
        private readonly List<ProcessLogEntry> _processLog = new();
        private readonly PredictiveActionEngine _predictive = new();

        private long _received, _processed, _priorityProcessed, _rejected, _duplicatesSuppressed;
        private long _alertId, _commandId;

        private class MetricState
        {
            public double Value;
            public string Unit = string.Empty;
            public AlertSeverity Severity;
            public string Message = string.Empty;
        }

        private class DeviceState
        {
            public string Mac = string.Empty;
            public string Name = string.Empty;
            public string Category = "General";
            public string Zone = "-";
            public bool IsOnline = true;
            public bool IsOn = true;
            public DateTime LastSeen;
            public long PacketCount;
            public Dictionary<string, MetricState> Metrics = new(StringComparer.OrdinalIgnoreCase);

            public bool IsActuator => Category.Equals("Actuator", StringComparison.OrdinalIgnoreCase)
                                      || Category.Equals("Power", StringComparison.OrdinalIgnoreCase);

            public AlertSeverity Severity
            {
                get
                {
                    if (!IsOnline) return AlertSeverity.Critical;
                    var worst = AlertSeverity.Normal;
                    foreach (var m in Metrics.Values)
                    {
                        if (m.Severity > worst) worst = m.Severity;
                    }
                    return worst;
                }
            }
        }

        // =====================================================================================================
        //  INGESTION (called by the API controller)
        // =====================================================================================================

        public IngestResult Ingest(TelemetryReading reading)
        {
            if (string.IsNullOrWhiteSpace(reading.MacAddress) || string.IsNullOrWhiteSpace(reading.Metric))
            {
                return new IngestResult(false, "none", "Normal", "MacAddress and Metric are required.");
            }

            if (!double.IsFinite(reading.Value))
            {
                return new IngestResult(false, "none", "Normal", "Value must be a finite number.");
            }

            reading.MacAddress = reading.MacAddress.Trim();
            reading.Metric = reading.Metric.Trim().ToLowerInvariant();
            reading.Timestamp = reading.Timestamp == default ? DateTime.UtcNow : reading.Timestamp.ToUniversalTime();

            var severity = ThresholdRules.Evaluate(reading.Metric, reading.Value, out _, out double deviation);

            lock (_lock)
            {
                _received++;

                if (severity == AlertSeverity.Critical)
                {
                    // Critical packets bypass the standard FIFO queue. The larger the deviation, the sooner it is processed.
                    _priorityQueue.Enqueue(reading, -deviation);
                    return new IngestResult(true, "priority", severity.ToString(), null);
                }

                if (_standardQueue.Count >= MaxStandardQueue)
                {
                    _rejected++;
                    return new IngestResult(false, "none", severity.ToString(), "Standard queue is full - back off and retry.");
                }

                _standardQueue.Enqueue(reading);
                return new IngestResult(true, "standard", severity.ToString(), null);
            }
        }

        /// <summary>Drains pending packets: the priority queue is always served before the standard queue.</summary>
        public int ProcessPending(int maxItems = 500)
        {
            lock (_lock)
            {
                int count = 0;
                while (count < maxItems)
                {
                    TelemetryReading next;
                    string lane;

                    if (_priorityQueue.TryDequeue(out var urgent, out _))
                    {
                        next = urgent;
                        lane = "priority";
                        _priorityProcessed++;
                    }
                    else if (_standardQueue.TryDequeue(out var normal))
                    {
                        next = normal;
                        lane = "standard";
                    }
                    else
                    {
                        break;
                    }

                    Apply(next, lane);
                    count++;
                }

                CheckHeartbeats(DateTime.UtcNow);
                return count;
            }
        }

        // Must be called while holding _lock.
        private void Apply(TelemetryReading r, string lane)
        {
            _processed++;

            var severity = ThresholdRules.Evaluate(r.Metric, r.Value, out string message, out _);

            if (!_devices.TryGetValue(r.MacAddress, out var device))
            {
                device = new DeviceState
                {
                    Mac = r.MacAddress,
                    Name = string.IsNullOrWhiteSpace(r.DeviceName) ? r.MacAddress : r.DeviceName.Trim(),
                    Category = string.IsNullOrWhiteSpace(r.Category) ? "General" : r.Category.Trim(),
                    Zone = string.IsNullOrWhiteSpace(r.Zone) ? "-" : r.Zone.Trim(),
                    IsOn = !(r.Metric == "state" && r.Value < 0.5)
                };
                _devices[r.MacAddress] = device;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(r.DeviceName)) device.Name = r.DeviceName.Trim();
                if (!string.IsNullOrWhiteSpace(r.Category)) device.Category = r.Category.Trim();
                if (!string.IsNullOrWhiteSpace(r.Zone)) device.Zone = r.Zone.Trim();
            }

            device.PacketCount++;
            device.LastSeen = DateTime.UtcNow;

            // Device is talking again, so it is no longer a disconnected node.
            if (!device.IsOnline)
            {
                device.IsOnline = true;
                _activeErrors.Remove(OfflineKey(device));
                AddAlert(device, AlertSeverity.Normal, $"{device.Name} reconnected to the mesh");
            }

            if (!device.Metrics.TryGetValue(r.Metric, out var metric))
            {
                metric = new MetricState();
                device.Metrics[r.Metric] = metric;
            }

            metric.Value = r.Value;
            metric.Unit = r.Unit ?? metric.Unit;
            metric.Severity = severity;
            metric.Message = message;

            // Sorted history, keyed by timestamp ticks (bumped on collision so no sample is lost).
            string historyKey = HistoryKey(device.Mac, r.Metric);
            if (!_history.TryGetValue(historyKey, out var log))
            {
                log = new SortedDictionary<long, TelemetryReading>();
                _history[historyKey] = log;
            }

            long ticks = r.Timestamp.Ticks;
            while (log.ContainsKey(ticks)) ticks++;
            log[ticks] = r;
            while (log.Count > MaxHistoryPerMetric)
            {
                log.Remove(log.Keys.First());
            }

            // Unique error tracking with a HashSet: only the first occurrence raises an alert.
            string warnKey = ErrorKey(device, r.Metric, AlertSeverity.Warning);
            string critKey = ErrorKey(device, r.Metric, AlertSeverity.Critical);

            if (severity == AlertSeverity.Normal)
            {
                if (_activeErrors.Remove(warnKey) | _activeErrors.Remove(critKey))
                {
                    AddAlert(device, AlertSeverity.Normal, $"{device.Name}: {r.Metric} back to normal ({r.Value:0.#})");
                }
            }
            else
            {
                string thisKey = severity == AlertSeverity.Critical ? critKey : warnKey;
                string otherKey = severity == AlertSeverity.Critical ? warnKey : critKey;
                _activeErrors.Remove(otherKey);

                if (_activeErrors.Add(thisKey))
                {
                    AddAlert(device, severity, $"{device.Name}: {message}");
                }
                else
                {
                    _duplicatesSuppressed++;
                }
            }

            _processLog.Add(new ProcessLogEntry(DateTime.UtcNow, device.Name, r.Metric, r.Value, lane, severity));
            if (_processLog.Count > MaxProcessLog) _processLog.RemoveAt(0);
        }

        // =====================================================================================================
        //  HEARTBEAT / DISCONNECT HANDLING
        // =====================================================================================================

        // Must be called while holding _lock.
        private void CheckHeartbeats(DateTime now)
        {
            foreach (var device in _devices.Values)
            {
                if (device.IsOnline && (now - device.LastSeen).TotalSeconds > ThresholdRules.OfflineAfterSeconds)
                {
                    MarkOffline(device);
                }
            }
        }

        // Must be called while holding _lock.
        private void MarkOffline(DeviceState device)
        {
            device.IsOnline = false;
            RaiseDisconnect(device);
        }

        // Must be called while holding _lock. The HashSet prevents duplicate disconnect alerts for the same sensor.
        private void RaiseDisconnect(DeviceState device)
        {
            if (_activeErrors.Add(OfflineKey(device)))
            {
                AddAlert(device, AlertSeverity.Critical, $"{device.Name} is offline (heartbeat lost)");
            }
            else
            {
                _duplicatesSuppressed++;
            }
        }

        /// <summary>A gateway / the mesh reports that a node has dropped. Repeated reports are de-duplicated.</summary>
        public bool ReportDisconnect(string mac, out string message)
        {
            lock (_lock)
            {
                if (!_devices.TryGetValue(mac ?? string.Empty, out var device))
                {
                    message = "Unknown device.";
                    return false;
                }

                bool alreadyKnown = _activeErrors.Contains(OfflineKey(device));
                device.IsOnline = false;
                RaiseDisconnect(device);

                message = alreadyKnown
                    ? $"Duplicate disconnect report for {device.Name} suppressed (already in the active error set)."
                    : $"{device.Name} marked offline and a critical alert was raised.";
                return true;
            }
        }

        // =====================================================================================================
        //  MANUAL OVERRIDE COMMANDS + UNDO (Stack<T>)
        // =====================================================================================================

        public CommandResult ExecuteCommand(string mac, string action)
        {
            lock (_lock)
            {
                if (!_devices.TryGetValue(mac ?? string.Empty, out var device))
                {
                    return new CommandResult(false, "Unknown device.", null);
                }

                if (!device.IsOnline)
                {
                    return new CommandResult(false, $"{device.Name} is offline - command not sent.", null);
                }

                bool? target = ParseAction(action, device.IsOn);
                if (target == null)
                {
                    return new CommandResult(false, "Action must be 'on', 'off' or 'toggle'.", null);
                }

                if (target.Value == device.IsOn)
                {
                    return new CommandResult(false, $"{device.Name} is already {(device.IsOn ? "ON" : "OFF")}.", null);
                }

                var change = new DeviceChange(device.Mac, device.Name, device.IsOn, target.Value);
                device.IsOn = target.Value;

                var record = new CommandRecord(++_commandId, DateTime.UtcNow,
                    $"{device.Name} turned {(target.Value ? "ON" : "OFF")}", new[] { change });
                _commandHistory.Push(record);

                _predictive.Record(device.Name, ActiveTriggers());
                return new CommandResult(true, record.Description, record);
            }
        }

        /// <summary>Bulk override, e.g. "shut down all valves". Stored as ONE stack entry so one Undo reverts the lot.</summary>
        public CommandResult ExecuteBulkCommand(string? nameContains, string? category, string action)
        {
            lock (_lock)
            {
                var targets = _devices.Values
                    .Where(d => d.IsActuator && d.IsOnline)
                    .Where(d => string.IsNullOrWhiteSpace(category) || d.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                    .Where(d => string.IsNullOrWhiteSpace(nameContains) || d.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                string requested = (action ?? string.Empty).Trim().ToLowerInvariant();
                if (requested != "on" && requested != "off")
                {
                    return new CommandResult(false, "Bulk action must be 'on' or 'off'.", null);
                }
                bool desired = requested == "on";

                var changes = new List<DeviceChange>();
                foreach (var d in targets)
                {
                    if (d.IsOn != desired)
                    {
                        changes.Add(new DeviceChange(d.Mac, d.Name, d.IsOn, desired));
                        d.IsOn = desired;
                    }
                }

                if (changes.Count == 0)
                {
                    return new CommandResult(false, "No matching devices needed changing.", null);
                }

                string what = !string.IsNullOrWhiteSpace(nameContains) ? nameContains : (category ?? "actuators");
                var record = new CommandRecord(++_commandId, DateTime.UtcNow,
                    $"Bulk: all {what} turned {(desired ? "ON" : "OFF")} ({changes.Count} devices)", changes);
                _commandHistory.Push(record);
                return new CommandResult(true, record.Description, record);
            }
        }

        /// <summary>Pops the most recent command off the stack and reverts every device it touched.</summary>
        public CommandResult UndoLastCommand()
        {
            lock (_lock)
            {
                if (!_commandHistory.TryPop(out var record))
                {
                    return new CommandResult(false, "Nothing to undo - the command history is empty.", null);
                }

                foreach (var change in record.Changes)
                {
                    if (_devices.TryGetValue(change.MacAddress, out var device))
                    {
                        device.IsOn = change.Previous;
                    }
                }

                return new CommandResult(true, $"Undid: {record.Description}", record);
            }
        }

        private static bool? ParseAction(string? action, bool current)
        {
            return (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "on" => true,
                "off" => false,
                "toggle" => !current,
                _ => null
            };
        }

        // =====================================================================================================
        //  QUERIES (search / filter / history / snapshot)
        // =====================================================================================================

        public List<HistoryPoint> GetHistory(string mac, string metric, int limit = 120)
        {
            lock (_lock)
            {
                if (!_history.TryGetValue(HistoryKey(mac, metric), out var log))
                {
                    return new List<HistoryPoint>();
                }

                // SortedDictionary enumerates in key (timestamp) order already.
                return log.Values
                    .Skip(Math.Max(0, log.Count - Math.Max(1, limit)))
                    .Select(x => new HistoryPoint(x.Timestamp, x.Value))
                    .ToList();
            }
        }

        public StreamSnapshot GetSnapshot(string? search, string? category, string? status)
        {
            lock (_lock)
            {
                var all = _devices.Values.Select(ToView).ToList();

                IEnumerable<DeviceView> filtered = all;

                if (!string.IsNullOrWhiteSpace(search))
                {
                    string term = search.Trim();
                    filtered = filtered.Where(d =>
                        d.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || d.MacAddress.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || d.Zone.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || d.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || d.Metrics.Any(m => m.Metric.Contains(term, StringComparison.OrdinalIgnoreCase)));
                }

                if (!string.IsNullOrWhiteSpace(category) && !category.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    filtered = filtered.Where(d => d.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
                }

                filtered = (status ?? "all").ToLowerInvariant() switch
                {
                    "alert" => filtered.Where(d => d.Severity != AlertSeverity.Normal),
                    "critical" => filtered.Where(d => d.Severity == AlertSeverity.Critical),
                    "warning" => filtered.Where(d => d.Severity == AlertSeverity.Warning),
                    "offline" => filtered.Where(d => !d.IsOnline),
                    "normal" => filtered.Where(d => d.Severity == AlertSeverity.Normal),
                    _ => filtered
                };

                // Worst devices first, then alphabetically - keeps problems at the top of the dashboard.
                var devices = filtered
                    .OrderByDescending(d => d.Severity)
                    .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var queues = new QueueStats(_standardQueue.Count, _priorityQueue.Count, _received, _processed,
                    _priorityProcessed, _rejected, _duplicatesSuppressed);

                return new StreamSnapshot(
                    DateTime.UtcNow,
                    queues,
                    all.Count,
                    all.Count(d => d.IsOnline),
                    devices,
                    _alerts.AsEnumerable().Reverse().Take(25).ToList(),
                    _processLog.AsEnumerable().Reverse().Take(40).ToList(),
                    _commandHistory.Take(15).ToList(),   // Stack enumerates top-first (most recent command first)
                    _activeErrors.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList(),
                    BuildSuggestions(all));
            }
        }

        // =====================================================================================================
        //  PREDICTIVE ACTION ENGINE
        // =====================================================================================================

        /// <summary>Called when the user submits a search. Remembers it against whatever alerts are active right now.</summary>
        public void RecordSearch(string term)
        {
            if (string.IsNullOrWhiteSpace(term)) return;

            lock (_lock)
            {
                string trimmed = term.Trim();
                // If the search is exactly a device name, record the canonical name so patterns merge.
                var exact = _devices.Values.FirstOrDefault(d => d.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
                _predictive.Record(exact?.Name ?? trimmed, ActiveTriggers());
            }
        }

        public int TrackedPatterns
        {
            get { lock (_lock) { return _predictive.TrackedPatterns; } }
        }

        // Must be called while holding _lock.
        private List<(string TriggerKey, string TriggerDevice)> ActiveTriggers()
        {
            var list = new List<(string, string)>();
            foreach (var d in _devices.Values)
            {
                if (!d.IsOnline)
                {
                    list.Add((TriggerKey(d.Name, "offline"), d.Name));
                    continue;
                }

                foreach (var (metricName, m) in d.Metrics)
                {
                    if (m.Severity != AlertSeverity.Normal) list.Add((TriggerKey(d.Name, metricName), d.Name));
                }
            }
            return list;
        }

        private static string TriggerKey(string deviceName, string metric) => $"{deviceName}|{metric}";

        // Must be called while holding _lock.
        private List<Suggestion> BuildSuggestions(List<DeviceView> all)
        {
            var result = new List<Suggestion>();

            DeviceView? Resolve(string name) =>
                all.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

            // 1) Pattern analysis: past behaviour linked to the alerts that are active now.
            var triggers = new List<(string, string)>();
            foreach (var d in all)
            {
                if (!d.IsOnline)
                {
                    triggers.Add((TriggerKey(d.Name, "offline"), $"{d.Name} (offline)"));
                    continue;
                }

                foreach (var m in d.Metrics.Where(mv => mv.Severity != AlertSeverity.Normal))
                {
                    triggers.Add((TriggerKey(d.Name, m.Metric), $"{d.Name} ({m.Metric})"));
                }
            }
            result.AddRange(_predictive.SuggestForTriggers(triggers, Resolve));

            // 2) Trend projection: warn BEFORE a threshold is breached.
            foreach (var d in all.Where(x => x.IsOnline))
            {
                foreach (var m in d.Metrics.Where(mv => mv.Severity == AlertSeverity.Normal))
                {
                    double? steps = PredictiveActionEngine.ProjectBreach(m.Spark, m.Metric);
                    if (steps.HasValue)
                    {
                        result.Add(new Suggestion(
                            "Trend",
                            $"{d.Name}: {m.Metric} trending towards its limit",
                            $"At the current rate {m.Metric} will cross its warning threshold in about {Math.Max(1, Math.Round(steps.Value))} reading(s) (now {m.Value:0.#}{m.Unit}).",
                            AlertSeverity.Warning, d.Name, d.MacAddress, 50));
                    }
                }
            }

            // 3) Proactively highlight problem devices before the user searches for them.
            foreach (var d in all.Where(x => x.Severity != AlertSeverity.Normal).OrderByDescending(x => x.Severity).Take(3))
            {
                string reason = !d.IsOnline
                    ? "has stopped sending heartbeats"
                    : d.Metrics.FirstOrDefault(mv => mv.Severity == d.Severity)?.Message ?? "needs attention";
                result.Add(new Suggestion("Highlight", $"Needs attention: {d.Name}", $"{d.Name} {reason}.",
                    d.Severity, d.Name, d.MacAddress, d.Severity == AlertSeverity.Critical ? 90 : 40));
            }

            // 4) Quick access to the user's most frequent actions.
            result.AddRange(_predictive.QuickAccess(Resolve));

            return result;
        }

        // =====================================================================================================
        //  HELPERS
        // =====================================================================================================

        private static string HistoryKey(string mac, string metric) => $"{mac}|{metric.ToLowerInvariant()}";
        private static string OfflineKey(DeviceState d) => $"{d.Mac}|offline";
        private static string ErrorKey(DeviceState d, string metric, AlertSeverity sev) => $"{d.Mac}|{metric}|{sev}";

        // Must be called while holding _lock.
        private void AddAlert(DeviceState device, AlertSeverity severity, string message)
        {
            _alerts.Add(new AlertEvent(++_alertId, DateTime.UtcNow, device.Mac, device.Name, severity, message));
            if (_alerts.Count > MaxAlerts) _alerts.RemoveAt(0);
        }

        // Must be called while holding _lock.
        private DeviceView ToView(DeviceState d)
        {
            var metrics = new List<MetricView>();
            foreach (var (name, m) in d.Metrics)
            {
                double[] spark = Array.Empty<double>();
                if (_history.TryGetValue(HistoryKey(d.Mac, name), out var log))
                {
                    spark = log.Values.Skip(Math.Max(0, log.Count - SparkLength)).Select(x => x.Value).ToArray();
                }
                metrics.Add(new MetricView(name, m.Value, m.Unit, m.Severity, m.Message, spark));
            }

            return new DeviceView(d.Mac, d.Name, d.Category, d.Zone, d.IsOnline, d.IsOn, d.IsActuator,
                d.Severity, d.LastSeen, d.PacketCount, metrics);
        }
    }
}
