using System;
using System.Threading;
using System.Threading.Tasks;

namespace MilkiDeliveryAccess.Core.Updating
{
    /// <summary>
    /// Puts a time limit on one network step, such as waiting for the next block of a download.
    /// <c>HttpClient.Timeout</c> covers only the response headers when a download is streamed, so a connection
    /// that goes silent partway would otherwise be waited on forever.
    /// </summary>
    public static class IdleTimeout
    {
        /// <summary>
        /// Runs <paramref name="step"/> and throws <see cref="TimeoutException"/> when it takes longer than
        /// <paramref name="limit"/>. A cancellation of <paramref name="cancellationToken"/> itself stays an
        /// <see cref="OperationCanceledException"/>.
        /// </summary>
        public static async Task<T> RunAsync<T>(
            Func<CancellationToken, Task<T>> step,
            TimeSpan limit,
            CancellationToken cancellationToken = default)
        {
            if (step == null) throw new ArgumentNullException(nameof(step));

            using var limitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limitCts.CancelAfter(limit);
            try
            {
                return await step(limitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (limitCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"No response for {limit.TotalSeconds:0} seconds.");
            }
        }
    }
}
