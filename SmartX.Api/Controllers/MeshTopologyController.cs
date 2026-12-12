using Microsoft.AspNetCore.Mvc;
using SmartX.Core.Graphs;
using SmartX.Core.Trees;
using SmartX.Core;
using System;

namespace SmartX.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MeshTopologyController : ControllerBase
    {
        private static readonly MeshNetworkGraph _meshGraph = new();
        private static readonly HistoricalTelemetryAVLTree _avlTree = new();

        static MeshTopologyController()
        {
            // Seed Mesh Network Nodes & Edges
            _meshGraph.AddNode(new MeshNode { MacAddress = "GW-01", DeviceName = "Gateway Hub", IsGateway = true, Status = "Online" });
            _meshGraph.AddNode(new MeshNode { MacAddress = "NODE-A", DeviceName = "Sensor Node A", Status = "Online" });
            _meshGraph.AddNode(new MeshNode { MacAddress = "NODE-B", DeviceName = "Sensor Node B", Status = "Online" });
            _meshGraph.AddNode(new MeshNode { MacAddress = "NODE-C", DeviceName = "Sensor Node C", Status = "Online" });

            _meshGraph.AddEdge("GW-01", "NODE-A", 12.5);
            _meshGraph.AddEdge("GW-01", "NODE-B", 18.0);
            _meshGraph.AddEdge("NODE-A", "NODE-C", 5.2);
            _meshGraph.AddEdge("NODE-B", "NODE-C", 7.8);

            // Seed AVL Tree historical data
            var now = DateTime.UtcNow;
            _avlTree.Insert(new TelemetryReading { MacAddress = "NODE-A", DeviceName = "Sensor Node A", Metric = "moisture", Value = 24.5, Timestamp = now.AddMinutes(-30) });
            _avlTree.Insert(new TelemetryReading { MacAddress = "NODE-A", DeviceName = "Sensor Node A", Metric = "moisture", Value = 22.1, Timestamp = now.AddMinutes(-15) });
            _avlTree.Insert(new TelemetryReading { MacAddress = "NODE-A", DeviceName = "Sensor Node A", Metric = "moisture", Value = 19.8, Timestamp = now });
        }

        [HttpGet("topology")]
        public IActionResult GetTopology()
        {
            return Ok(new
            {
                Nodes = _meshGraph.GetAllNodes(),
                Edges = _meshGraph.GetAllEdges()
            });
        }

        [HttpGet("mst")]
        public IActionResult GetMst()
        {
            var result = _meshGraph.ComputeMinimumSpanningTree();
            return Ok(result);
        }

        [HttpGet("history-range")]
        public IActionResult GetHistoryRange([FromQuery] DateTime start, [FromQuery] DateTime end, [FromQuery] string? mac = null)
        {
            var results = _avlTree.RangeQuery(start, end, mac);
            return Ok(results);
        }
    }
}