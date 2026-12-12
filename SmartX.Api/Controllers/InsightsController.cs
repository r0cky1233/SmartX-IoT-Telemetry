using Microsoft.AspNetCore.Mvc;
using SmartX.Core;

namespace SmartX.Api.Controllers
{
    [ApiController]
    [Route("api/insights")]
    public class InsightsController : ControllerBase
    {
        private readonly TelemetryEngine _engine;

        public InsightsController(TelemetryEngine engine)
        {
            _engine = engine;
        }

        /// <summary>The dashboard calls this when the user submits a search so the predictive engine can learn from it.</summary>
        [HttpPost("record-search")]
        public IActionResult RecordSearch([FromBody] RecordSearchRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Term)) return BadRequest(new { message = "term is required" });
            _engine.RecordSearch(request.Term);
            return Ok(new { recorded = request.Term.Trim(), trackedPatterns = _engine.TrackedPatterns });
        }
    }

    public class RecordSearchRequest
    {
        public string Term { get; set; } = string.Empty;
    }
}
