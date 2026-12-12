using Microsoft.AspNetCore.Mvc;
using SmartX.Core;

namespace SmartX.Api.Controllers
{
    [ApiController]
    [Route("api/telemetry")]
    public class TelemetryController : ControllerBase
    {
        private readonly TelemetryEngine _engine;

        public TelemetryController(TelemetryEngine engine)
        {
            _engine = engine;
        }

        // <summary>Endpoint a device (or the simulator) hits with a single telemetry packet.</summary>
        [HttpPost]
        public IActionResult Ingest([FromBody] TelemetryReading reading)
        {
            var result = _engine.Ingest(reading);
            if (!result.Accepted)
            {
                return result.Reason != null && result.Reason.Contains("full")
                    ? StatusCode(StatusCodes.Status429TooManyRequests, result)
                    : BadRequest(result);
            }
            return Accepted(result);
        }

        // <summary>Same as above, for devices that buffer several readings before transmitting.</summary>
        [HttpPost("batch")]
        public IActionResult IngestBatch([FromBody] List<TelemetryReading> readings)
        {
            int accepted = 0, priority = 0, rejected = 0;
            foreach (var reading in readings ?? new List<TelemetryReading>())
            {
                var result = _engine.Ingest(reading);
                if (!result.Accepted) { rejected++; continue; }
                accepted++;
                if (result.Lane == "priority") priority++;
            }
            return Accepted(new { accepted, priority, rejected });
        }

        /// <summary>A gateway reports that a node dropped. Duplicate reports are suppressed by the HashSet in the engine.</summary>
        [HttpPost("disconnect")]
        public IActionResult Disconnect([FromBody] DisconnectRequest request)
        {
            bool ok = _engine.ReportDisconnect(request.MacAddress, out string message);
            return ok ? Ok(new { message }) : NotFound(new { message });
        }

        /// <summary>Everything the dashboard needs in one call. Filters are applied server-side.</summary>
        [HttpGet("snapshot")]
        public IActionResult Snapshot([FromQuery] string? search, [FromQuery] string? category, [FromQuery] string? status)
        {
            return Ok(_engine.GetSnapshot(search, category, status));
        }

        /// <summary>Time-ordered history (SortedDictionary) for timeline graphs.</summary>
        [HttpGet("history/{mac}")]
        public IActionResult History(string mac, [FromQuery] string metric, [FromQuery] int limit = 120)
        {
            if (string.IsNullOrWhiteSpace(metric)) return BadRequest(new { message = "metric is required" });
            return Ok(_engine.GetHistory(mac, metric, Math.Clamp(limit, 1, 300)));
        }
    }

    public class DisconnectRequest
    {
        public string MacAddress { get; set; } = string.Empty;
    }
}
