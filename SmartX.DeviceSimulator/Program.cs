using System.Net.Http.Json;

// Smart-X ESP32 device simulator.
// It behaves like real hardware: every reading is an HTTP POST to the public telemetry API.
//
// Usage: dotnet run --project SmartX.DeviceSimulator -- [baseUrl] [intervalMs]
// Default: http://localhost:5251  every 2000 ms

string baseUrl = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("SMARTX_API_URL") ?? "http://localhost:5251";
int intervalMs = args.Length > 1 && int.TryParse(args[1], out int parsed) ? Math.Max(200, parsed) : 2000;

using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(5) };
var rng = new Random();

var devices = new List<SimDevice>
{
    new("24:6F:28:A1:00:01", "Moisture Sensor A", "Hydroponics", "Zone A", "moisture", "%"),
    new("24:6F:28:A1:00:02", "Moisture Sensor B", "Hydroponics", "Zone B", "moisture", "%"),
    new("24:6F:28:A1:00:03", "Moisture Sensor C", "Hydroponics", "Zone C", "moisture", "%"),
    new("24:6F:28:A1:01:01", "Temp Sensor 01", "Climate", "Zone A", "temperature", "C"),
    new("24:6F:28:A1:01:02", "Temp Sensor 02", "Climate", "Zone B", "temperature", "C"),
    new("24:6F:28:A1:02:01", "Smart Plug 1", "Power", "Grid Room", "wattage", "W"),
    new("24:6F:28:A1:02:02", "Smart Plug 2", "Power", "Grid Room", "wattage", "W"),
    new("24:6F:28:A1:10:01", "Pump A", "Actuator", "Zone A", "state", ""),
    new("24:6F:28:A1:10:02", "Pump B", "Actuator", "Zone B", "state", ""),
    new("24:6F:28:A1:11:01", "Valve 1", "Actuator", "Zone A", "state", ""),
    new("24:6F:28:A1:11:02", "Valve 2", "Actuator", "Zone B", "state", ""),
    new("24:6F:28:A1:11:03", "Valve 3", "Actuator", "Zone C", "state", "")
};

Console.WriteLine($"Smart-X device simulator -> {baseUrl} (every {intervalMs} ms). Ctrl+C to stop.");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

int tick = 0;
while (!cts.IsCancellationRequested)
{
    // 60-tick scenario cycle so every feature gets exercised:
    //   20-29  Moisture Sensor B slowly dries out (trend prediction fires), 30-37 critically low, 38+ recovers
    //   45-47  Smart Plug 1 power spike (priority queue)
    //   50-59  Smart Plug 2 goes silent (heartbeat timeout -> offline), then reconnects
    int phase = tick % 60;
    var batch = new List<object>();

    foreach (var d in devices)
    {
        if (d.Name == "Smart Plug 2" && phase >= 50) continue;

        double value = d.Metric switch
        {
            "moisture" => 55 + Noise(3),
            "temperature" => 26 + Noise(1.5),
            "wattage" => 600 + Noise(60),
            _ => 1
        };

        if (d.Name == "Moisture Sensor B")
        {
            if (phase is >= 20 and <= 29) value = 55 - 4 * (phase - 19) + Noise(1);
            else if (phase is >= 30 and <= 37) value = 12 + Noise(3);
        }
        if (d.Name == "Smart Plug 1" && phase is >= 45 and <= 47) value = 2400 + Noise(150);

        batch.Add(new
        {
            macAddress = d.Mac,
            deviceName = d.Name,
            category = d.Category,
            zone = d.Zone,
            metric = d.Metric,
            value = Math.Round(value, 1),
            unit = d.Unit,
            timestamp = DateTime.UtcNow
        });
    }

    try
    {
        var response = await http.PostAsJsonAsync("/api/telemetry/batch", batch, cts.Token);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] tick {tick,3} phase {phase,2}: sent {batch.Count} packets -> {(int)response.StatusCode}");
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested)
    {
        break;
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] API not reachable ({ex.Message}). Retrying...");
    }
    catch (TaskCanceledException)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] API timed out. Retrying...");
    }

    tick++;
    try { await Task.Delay(intervalMs, cts.Token); } catch (OperationCanceledException) { break; }
}

Console.WriteLine("Simulator stopped.");

double Noise(double amplitude) => (rng.NextDouble() * 2 - 1) * amplitude;

record SimDevice(string Mac, string Name, string Category, string Zone, string Metric, string Unit);
