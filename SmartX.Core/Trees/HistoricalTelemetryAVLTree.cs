using System;
using System.Collections.Generic;

namespace SmartX.Core.Trees
{
    public class TelemetryTreeNode
    {
        public DateTime Timestamp { get; set; }
        public TelemetryReading Reading { get; set; }
        public TelemetryTreeNode? Left { get; set; }
        public TelemetryTreeNode? Right { get; set; }
        public int Height { get; set; } = 1;

        public TelemetryTreeNode(TelemetryReading reading)
        {
            Reading = reading;
            Timestamp = reading.Timestamp;
        }
    }

    /// <summary>
    /// Self-balancing AVL Tree to index historical telemetry readings by Timestamp.
    /// Provides O(log N) insertions and O(log N + K) range queries.
    /// </summary>
    public class HistoricalTelemetryAVLTree
    {
        private TelemetryTreeNode? _root;
        private readonly object _lock = new();

        public int Count { get; private set; }

        private int GetHeight(TelemetryTreeNode? node) => node?.Height ?? 0;
        private int GetBalance(TelemetryTreeNode? node) => node == null ? 0 : GetHeight(node.Left) - GetHeight(node.Right);

        public void Insert(TelemetryReading reading)
        {
            lock (_lock)
            {
                _root = InsertRecursive(_root, reading);
                Count++;
            }
        }

        private TelemetryTreeNode InsertRecursive(TelemetryTreeNode? node, TelemetryReading reading)
        {
            if (node == null) return new TelemetryTreeNode(reading);

            if (reading.Timestamp < node.Timestamp)
                node.Left = InsertRecursive(node.Left, reading);
            else
                node.Right = InsertRecursive(node.Right, reading);

            node.Height = 1 + Math.Max(GetHeight(node.Left), GetHeight(node.Right));
            int balance = GetBalance(node);

            // Left Left Case
            if (balance > 1 && reading.Timestamp < node.Left!.Timestamp)
                return RotateRight(node);

            // Right Right Case
            if (balance < -1 && reading.Timestamp > node.Right!.Timestamp)
                return RotateLeft(node);

            // Left Right Case
            if (balance > 1 && reading.Timestamp > node.Left!.Timestamp)
            {
                node.Left = RotateLeft(node.Left);
                return RotateRight(node);
            }

            // Right Left Case
            if (balance < -1 && reading.Timestamp < node.Right!.Timestamp)
            {
                node.Right = RotateRight(node.Right);
                return RotateLeft(node);
            }

            return node;
        }

        private TelemetryTreeNode RotateRight(TelemetryTreeNode y)
        {
            TelemetryTreeNode x = y.Left!;
            TelemetryTreeNode T2 = x.Right!;

            x.Right = y;
            y.Left = T2;

            y.Height = Math.Max(GetHeight(y.Left), GetHeight(y.Right)) + 1;
            x.Height = Math.Max(GetHeight(x.Left), GetHeight(x.Right)) + 1;

            return x;
        }

        private TelemetryTreeNode RotateLeft(TelemetryTreeNode x)
        {
            TelemetryTreeNode y = x.Right!;
            TelemetryTreeNode T2 = y.Left!;

            y.Left = x;
            x.Right = T2;

            x.Height = Math.Max(GetHeight(x.Left), GetHeight(x.Right)) + 1;
            y.Height = Math.Max(GetHeight(y.Left), GetHeight(y.Right)) + 1;

            return y;
        }

        /// <summary>
        /// Efficiently retrieves all historical readings within [start, end] range using tree pruning.
        /// </summary>
        public List<TelemetryReading> RangeQuery(DateTime start, DateTime end, string? macAddress = null)
        {
            var results = new List<TelemetryReading>();
            lock (_lock)
            {
                RangeQueryRecursive(_root, start, end, macAddress, results);
            }
            return results;
        }

        private void RangeQueryRecursive(TelemetryTreeNode? node, DateTime start, DateTime end, string? macAddress, List<TelemetryReading> results)
        {
            if (node == null) return;

            if (start < node.Timestamp)
                RangeQueryRecursive(node.Left, start, end, macAddress, results);

            if (node.Timestamp >= start && node.Timestamp <= end)
            {
                if (string.IsNullOrEmpty(macAddress) || string.Equals(node.Reading.MacAddress, macAddress, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(node.Reading);
                }
            }

            if (end > node.Timestamp)
                RangeQueryRecursive(node.Right, start, end, macAddress, results);
        }
    }
}