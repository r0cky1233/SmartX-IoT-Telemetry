# SmartXSystem

Smart-X is an IoT telemetry platform for a hybrid ESP32 mesh (hydroponics, smart grid, smart plugs).

* **Part 1** - ingestion API: sensor registration with secure uploads, generics, operator overloading, recursion, jagged-array batch processing.
* **Part 2** - real-time processing engine and operator dashboard: queues, priority queues, undo stack, dictionaries, sorted dictionaries, hash sets and a predictive action engine.

## Solution layout

| Project | Purpose |
|---|---|
| `SmartX.Core` | Domain models and the engine. Part 1 code is untouched; Part 2 lives in `Streaming/`. |
| `SmartX.Api` | ASP.NET Core Web API and the web frontend (`wwwroot/`, served from the same origin). |
| `SmartX.DeviceSimulator` | Console app that behaves like ESP32 devices and POSTs telemetry to the API over HTTP. |

## Core Capabilities

* **Sensor Ingestion & Batch Processing:** Handles sensor registration with secure uploads, generic telemetry pipelines, operator overloading, recursive topology verification, and jagged-array batch processing.
* **Real-Time Streaming & Priority Engine:** Processes incoming telemetry via FIFO queues while routing threshold breaches through a `PriorityQueue` lane ahead of standard traffic.
* **Operator Dashboard & Command Overrides:** Supports live search/filtering, manual single and bulk device overrides backed by an undo `Stack`, duplicate alert suppression via `HashSet`, and a predictive action engine.

## Prerequisites

* .NET 9 SDK (or Docker).

## How to run

```bash
dotnet build
dotnet run --project SmartX.Api              # terminal 1 -> http://localhost:5251
dotnet run --project SmartX.DeviceSimulator  # terminal 2 (optional, streams fake devices)
```

Open **http://localhost:5251** in a browser. Use the left menu to switch between modules.

With Docker: `docker compose up --build`, then open http://localhost:8080 (the simulator starts automatically).

## Part 2 - where each requirement lives

| Requirement | Collection | Code |
|---|---|---|
| FIFO telemetry processing | `Queue<TelemetryReading>` | `TelemetryEngine._standardQueue`, `Ingest`, `ProcessPending` |
| Critical alerts bypass the queue | `PriorityQueue<TelemetryReading, double>` | `TelemetryEngine._priorityQueue` (ranked by how far past the limit the value is) |
| Undo for manual overrides | `Stack<CommandRecord>` | `ExecuteCommand`, `ExecuteBulkCommand`, `UndoLastCommand` |
| O(1) live device lookup by MAC | `Dictionary<string, DeviceState>` | `TelemetryEngine._devices` |
| Historical logs ordered by timestamp | `SortedDictionary<long, TelemetryReading>` per device+metric | `TelemetryEngine._history`, `GetHistory` |
| Unique active errors / disconnects | `HashSet<string>` | `TelemetryEngine._activeErrors`, `RaiseDisconnect` |
| Predictive action engine | `Dictionary` association map + `PriorityQueue` ranking | `PredictiveActionEngine` |
| Search / filter | LINQ over the device dictionary, server-side | `TelemetryEngine.GetSnapshot` |
| Navigation without losing state | views stay in the DOM, only the live poll pauses | `SmartX.Api/wwwroot/app.js` |

### API endpoints

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/telemetry` | One telemetry packet (device endpoint) |
| POST | `/api/telemetry/batch` | Several packets |
| POST | `/api/telemetry/disconnect` | Gateway reports a dropped node |
| GET | `/api/telemetry/snapshot?search=&category=&status=` | Dashboard data (filters applied on the server) |
| GET | `/api/telemetry/history/{mac}?metric=` | Time-ordered history for graphs |
| POST | `/api/commands` | Manual override `{ macAddress, action: on/off/toggle }` |
| POST | `/api/commands/bulk` | e.g. `{ "nameContains": "Valve", "action": "off" }` |
| POST | `/api/commands/undo` | Pop the stack and revert the last command |
| POST | `/api/insights/record-search` | Feed a search into the predictive engine |

Thresholds (`ThresholdRules.cs`): moisture < 30 warn / < 20 critical; temperature > 38 / > 45; wattage > 1500 / > 2000; voltage outside 210-250 warn / 190-270 critical. A device with no packet for 15 s is marked offline.

## How to test the new queue and dictionary implementations

Open **Real-Time Command Stream** in the UI. The buttons under *Simulate a device* call the same public API a real ESP32 would.

1. **Standard queue vs priority queue (high-priority alert).** Click **Burst + critical spike**. It sends 30 normal packets followed by one 2400 W+ spike in a single batch. In the *Processing log* the critical packet is listed with the red `priority` lane and was processed *before* the 30 `standard` packets, even though it was sent last. The *Priority-lane processed* tile increments and a red alert appears in the alert feed.
   Or with curl:
   ```bash
   curl -X POST http://localhost:5251/api/telemetry -H "Content-Type: application/json" \
     -d '{"macAddress":"24:6F:28:A1:02:01","deviceName":"Smart Plug 1","category":"Power","metric":"wattage","value":2600,"unit":"W"}'
   ```
2. **Stack (undo).** Click **Toggle** on a pump/valve/plug, toggle a second one, then press **Undo last command**. They revert in reverse order (the *Command history* panel shows the stack, newest on top). **Shut down all valves** is stored as one stack entry, so a single Undo restores every valve.
3. **Dictionary (O(1) lookup) and sorted dictionary.** Every packet is resolved to its device through the MAC-keyed dictionary. Click any **timeline** button on a device card to see its history, which comes out of the `SortedDictionary` already ordered by timestamp.
4. **HashSet (duplicate suppression).** Click **Disconnect x3**. Three disconnect reports for the same sensor produce ONE critical alert; the *Duplicate alerts suppressed* tile goes up by 2 and the *Active error set* shows the single entry. The same applies to repeated critical readings from one sensor.
5. **Heartbeat monitor.** With the simulator running, *Smart Plug 2* goes silent for 20 s of every 2 minute cycle and flips to OFFLINE, then recovers.
6. **Predictive engine.**
   * Click **Teach a pattern**. It simulates the operator searching for *Pump A* each time *Moisture Sensor B* drops below 20 %. After three rounds, *Moisture Sensor B* is left low and **Suggested Actions** shows a *Pattern* card ("When Moisture Sensor B (moisture) is in alert you have gone to Pump A 3 times").
   * *Trend* cards warn before a threshold is breached (the simulator slowly dries out Moisture Sensor B).
   * *Highlight* cards surface faulty or offline devices before the operator searches for them.
   * Type a search and press **Enter** to record it yourself.
7. **Search / filter.** Use the search box, category and status filters; filtering is done by the API.

## Part 1 endpoints (unchanged)

`POST /api/sensor/register-sensor`, `GET /api/sensor/compute-delta`, `GET /api/sensor/verify-topology` - also available from the **Sensor Data & Telemetry** page in the UI.
