using Evidence.Application;

namespace Anchoring.Worker;

/// <summary>
/// Hosts the anchoring loop. Each pass runs in its own DI scope. When passes fail the sleep doubles (up to
/// <see cref="AnchoringOptions.MaxBackoff"/>); when they do work the loop continues almost immediately.
/// </summary>
internal sealed class AnchoringWorker(
    IServiceScopeFactory scopes,
    IAnchorRegistry registry,
    AnchoringOptions options,
    ILogger<AnchoringWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        var contractReady = false;

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = options.PollInterval;
            try
            {
                if (!contractReady)
                {
                    await registry.EnsureContractAsync(stoppingToken);
                    contractReady = true;
                }

                await using var scope = scopes.CreateAsyncScope();
                var run = await scope.ServiceProvider.GetRequiredService<AnchoringService>().RunOnceAsync(stoppingToken);

                if (run.Failures > 0)
                {
                    failures++;
                    delay = Backoff(failures);
                }
                else
                {
                    failures = 0;
                    delay = run.DidWork ? TimeSpan.FromMilliseconds(500) : options.PollInterval;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures++;
                delay = Backoff(failures);
                logger.LogError(ex, "Anchoring pass failed; retrying in {Delay}", delay);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private TimeSpan Backoff(int failures)
    {
        var seconds = options.PollInterval.TotalSeconds * Math.Pow(2, Math.Min(failures, 10));
        return TimeSpan.FromSeconds(Math.Min(seconds, options.MaxBackoff.TotalSeconds));
    }
}
