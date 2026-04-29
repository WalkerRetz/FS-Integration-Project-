using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace MyBlazorApp.Services
{
    public sealed class PriorityTaskScheduler
    {
        private sealed record ScheduledWorkItem(string Name, Func<CancellationToken, Task> Work);

        private readonly PriorityQueue<ScheduledWorkItem, (int Priority, long Sequence)> _queue = new();
        private readonly ILogger<PriorityTaskScheduler> _logger;
        private long _sequence;

        public PriorityTaskScheduler(ILogger<PriorityTaskScheduler> logger)
        {
            _logger = logger;
        }

        public int Count => _queue.Count;

        public void Enqueue(string name, int priority, Func<CancellationToken, Task> work)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(work);

            var sequence = Interlocked.Increment(ref _sequence);
            _queue.Enqueue(new ScheduledWorkItem(name, work), (priority, sequence));
            _logger.LogDebug("Enqueued task '{TaskName}' with priority {Priority}.", name, priority);
        }

        public async Task<bool> ExecuteNextAsync(CancellationToken cancellationToken = default)
        {
            if (!_queue.TryDequeue(out var item, out var metadata))
            {
                _logger.LogDebug("No scheduled tasks to execute.");
                return false;
            }

            try
            {
                _logger.LogDebug("Executing task '{TaskName}' with priority {Priority}.", item.Name, metadata.Priority);
                await item.Work(cancellationToken);
                _logger.LogDebug("Task '{TaskName}' completed.", item.Name);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Task '{TaskName}' failed during execution.", item.Name);
                return false;
            }
        }

        public async Task ExecuteAllAsync(CancellationToken cancellationToken = default)
        {
            while (_queue.Count > 0)
            {
                await ExecuteNextAsync(cancellationToken);
            }
        }
    }
}
