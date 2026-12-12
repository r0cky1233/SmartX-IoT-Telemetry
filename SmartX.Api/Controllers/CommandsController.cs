using Microsoft.AspNetCore.Mvc;
using SmartX.Core;

namespace SmartX.Api.Controllers
{
    [ApiController]
    [Route("api/commands")]
    public class CommandsController : ControllerBase
    {
        private readonly TelemetryEngine _engine;

        public CommandsController(TelemetryEngine engine)
        {
            _engine = engine;
        }

        /// <summary>Manual override of one device, e.g. { "macAddress": "...", "action": "toggle" }.</summary>
        [HttpPost]
        public IActionResult Execute([FromBody] CommandRequest request)
        {
            var result = _engine.ExecuteCommand(request.MacAddress, request.Action);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        /// <summary>Bulk override, e.g. { "nameContains": "Valve", "action": "off" } = "shut down all valves".</summary>
        [HttpPost("bulk")]
        public IActionResult Bulk([FromBody] BulkCommandRequest request)
        {
            var result = _engine.ExecuteBulkCommand(request.NameContains, request.Category, request.Action);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        /// <summary>Pops the command stack and reverts the last command.</summary>
        [HttpPost("undo")]
        public IActionResult Undo()
        {
            var result = _engine.UndoLastCommand();
            return result.Success ? Ok(result) : BadRequest(result);
        }
    }

    public class CommandRequest
    {
        public string MacAddress { get; set; } = string.Empty;
        public string Action { get; set; } = "toggle";
    }

    public class BulkCommandRequest
    {
        public string? NameContains { get; set; }
        public string? Category { get; set; }
        public string Action { get; set; } = "off";
    }
}
