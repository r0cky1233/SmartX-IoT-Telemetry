using SmartX.Core;

namespace SmartX.Api.Services
{
    /// <summary>
    /// Runs in the background and continuously drains the telemetry queues.
    /// Critical packets (priority queue) are always processed before standard FIFO packets.
    /// </summary>
    public class TelemetryProcessorWorker : BackgroundService
    {
        private readonly TelemetryEngine _engine;
        private readonly ILogger<TelemetryProcessorWorker> _logger;

        public TelemetryProcessorWorker(TelemetryEngine engine, ILogger<TelemetryProcessorWorker> logger)
        {
            _engine = engine;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));

            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    try
                    {
                        _engine.ProcessPending();
                    }
                    catch (Exception ex)
                    {
                        // A bad packet must never take the API down.
                        _logger.LogError(ex, "Telemetry processing failed; continuing.");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
        }
    }
}
