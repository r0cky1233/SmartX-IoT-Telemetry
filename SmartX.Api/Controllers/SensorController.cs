using Microsoft.AspNetCore.Mvc;
using SmartX.Core;

namespace SmartX.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SensorController : ControllerBase
    {
        private static readonly SecureSensorCollection<SensorRegistrationDto> _registry = new();

        [HttpPost("register-sensor")]
        public async Task<IActionResult> RegisterSensor([FromForm] SensorRegistrationDto model, IFormFile? configFile)
        {
            if (string.IsNullOrWhiteSpace(model.MacAddress) || string.IsNullOrWhiteSpace(model.Location))
            {
                return BadRequest(new { Error = "Device MAC Address and Location are mandatory." });
            }

            if (configFile != null && configFile.Length > 0)
            {
                var uploadDir = Path.Combine(Directory.GetCurrentDirectory(), "SecureUploads");
                if (!Directory.Exists(uploadDir)) Directory.CreateDirectory(uploadDir);

                var secureFileName = $"{Guid.NewGuid()}_{Path.GetFileName(configFile.FileName)}";
                var filePath = Path.Combine(uploadDir, secureFileName);

                using var stream = new FileStream(filePath, FileMode.Create);
                await configFile.CopyToAsync(stream);
                model.AttachedFileUrl = filePath;
            }

            _registry.AddRecord(model);
            return Ok(new { Status = "Success", Message = $"Sensor {model.MacAddress} registered successfully.", TotalRegistered = _registry.Count });
        }

        [HttpGet("compute-delta")]
        public IActionResult ComputePowerDelta()
        {
            PowerMeterReading baseLoad = new(300.0, 230.0);
            PowerMeterReading currentLoad = new(450.5, 225.0);
            PowerMeterReading delta = currentLoad - baseLoad;
            PowerMeterReading aggregate = baseLoad + currentLoad;

            return Ok(new { Base = baseLoad.ToString(), Current = currentLoad.ToString(), Delta = delta.ToString(), Aggregate = aggregate.ToString() });
        }

        [HttpGet("verify-topology")]
        public IActionResult VerifyTopology()
        {
            var facility = new DeploymentNode
            {
                NodeName = "Smart-X Main Facility",
                IsActive = true,
                SubNodes = new List<DeploymentNode>
                {
                    new DeploymentNode { NodeName = "Zone A Hydroponics", IsActive = true, SubNodes = new List<DeploymentNode>
                        {
                            new DeploymentNode { NodeName = "Sub-Node Sensor 01", IsActive = true }
                        }
                    }
                }
            };

            var validator = new TreeValidator();
            bool isValid = validator.ValidateDeploymentTree(facility);

            return Ok(new { Facility = facility.NodeName, HierarchyStatus = isValid ? "Operational" : "Fault Detected" });
        }
    }

    public class SensorRegistrationDto
    {
        public string MacAddress { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string? AttachedFileUrl { get; set; }
    }
}