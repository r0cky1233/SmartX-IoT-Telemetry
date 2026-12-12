using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartX.Core.Graphs
{
    public class MeshEdge
    {
        public string Source { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        public double Weight { get; set; } // Signal Latency (ms) or Power Loss (mW)
        public bool IsActive { get; set; } = true;

        public MeshEdge(string source, string target, double weight, bool isActive = true)
        {
            Source = source;
            Target = target;
            Weight = weight;
            IsActive = isActive;
        }
    }

    public class MeshNode
    {
        public string MacAddress { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Status { get; set; } = "Online";
        public bool IsGateway { get; set; } = false;
        public double Latitude { get; set; }
        public double Longitude { get; set; }
    }

    public class RouteHopResult
    {
        public List<string> Path { get; set; } = new();
        public double TotalCost { get; set; }
        public bool GatewayReached { get; set; }
    }

    public class MstResult
    {
        public List<MeshEdge> MstEdges { get; set; } = new();
        public double TotalNetworkCost { get; set; }
    }

    /// <summary>
    /// Adjacency Graph modeling the physical IoT Mesh Network topology.
    /// Supports BFS Subnet Discovery, DFS Fault Traversal, and Prim's MST routing.
    /// </summary>
    public class MeshNetworkGraph
    {
        private readonly Dictionary<string, MeshNode> _nodes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<MeshEdge>> _adjacencyList = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new();

        public void AddNode(MeshNode node)
        {
            lock (_lock)
            {
                _nodes[node.MacAddress] = node;
                if (!_adjacencyList.ContainsKey(node.MacAddress))
                {
                    _adjacencyList[node.MacAddress] = new List<MeshEdge>();
                }
            }
        }

        public void AddEdge(string sourceMac, string targetMac, double weight, bool isActive = true)
        {
            lock (_lock)
            {
                if (!_adjacencyList.ContainsKey(sourceMac)) _adjacencyList[sourceMac] = new List<MeshEdge>();
                if (!_adjacencyList.ContainsKey(targetMac)) _adjacencyList[targetMac] = new List<MeshEdge>();

                _adjacencyList[sourceMac].Add(new MeshEdge(sourceMac, targetMac, weight, isActive));
                _adjacencyList[targetMac].Add(new MeshEdge(targetMac, sourceMac, weight, isActive));
            }
        }

        public List<MeshNode> GetAllNodes()
        {
            lock (_lock) { return _nodes.Values.ToList(); }
        }

        public List<MeshEdge> GetAllEdges()
        {
            lock (_lock)
            {
                var edges = new List<MeshEdge>();
                var visited = new HashSet<string>();
                foreach (var kvp in _adjacencyList)
                {
                    foreach (var edge in kvp.Value)
                    {
                        string edgeKey = string.Compare(edge.Source, edge.Target, StringComparison.Ordinal) < 0
                            ? $"{edge.Source}->{edge.Target}"
                            : $"{edge.Target}->{edge.Source}";

                        if (!visited.Contains(edgeKey))
                        {
                            visited.Add(edgeKey);
                            edges.Add(edge);
                        }
                    }
                }
                return edges;
            }
        }

        public List<MeshNode> BFS_SubnetDiscovery(string startMac)
        {
            lock (_lock)
            {
                var connectedNodes = new List<MeshNode>();
                if (!_nodes.ContainsKey(startMac)) return connectedNodes;

                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var queue = new Queue<string>();

                queue.Enqueue(startMac);
                visited.Add(startMac);

                while (queue.Count > 0)
                {
                    string currentMac = queue.Dequeue();
                    if (_nodes.TryGetValue(currentMac, out var node))
                    {
                        connectedNodes.Add(node);
                    }

                    if (_adjacencyList.TryGetValue(currentMac, out var neighbors))
                    {
                        foreach (var edge in neighbors)
                        {
                            if (edge.IsActive && !visited.Contains(edge.Target))
                            {
                                if (_nodes.TryGetValue(edge.Target, out var targetNode) && targetNode.Status != "Offline")
                                {
                                    visited.Add(edge.Target);
                                    queue.Enqueue(edge.Target);
                                }
                            }
                        }
                    }
                }

                return connectedNodes;
            }
        }

        public MstResult ComputeMinimumSpanningTree()
        {
            lock (_lock)
            {
                var mstEdges = new List<MeshEdge>();
                if (_nodes.Count == 0) return new MstResult();

                var inMst = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var minHeap = new PriorityQueue<MeshEdge, double>();

                string startNode = _nodes.Keys.First();
                inMst.Add(startNode);

                AddNodeEdgesToHeap(startNode, inMst, minHeap);

                double totalCost = 0;

                while (minHeap.Count > 0 && inMst.Count < _nodes.Count)
                {
                    var edge = minHeap.Dequeue();

                    if (inMst.Contains(edge.Source) && inMst.Contains(edge.Target))
                        continue;

                    string nextNode = inMst.Contains(edge.Source) ? edge.Target : edge.Source;
                    inMst.Add(nextNode);
                    mstEdges.Add(edge);
                    totalCost += edge.Weight;

                    AddNodeEdgesToHeap(nextNode, inMst, minHeap);
                }

                return new MstResult
                {
                    MstEdges = mstEdges,
                    TotalNetworkCost = Math.Round(totalCost, 2)
                };
            }
        }

        private void AddNodeEdgesToHeap(string nodeMac, HashSet<string> inMst, PriorityQueue<MeshEdge, double> heap)
        {
            if (_adjacencyList.TryGetValue(nodeMac, out var edges))
            {
                foreach (var edge in edges)
                {
                    if (edge.IsActive && (!inMst.Contains(edge.Source) || !inMst.Contains(edge.Target)))
                    {
                        heap.Enqueue(edge, edge.Weight);
                    }
                }
            }
        }
    }
}