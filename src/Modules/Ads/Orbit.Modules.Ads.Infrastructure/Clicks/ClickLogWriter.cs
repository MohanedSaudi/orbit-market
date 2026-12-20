using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Clicks;

internal sealed class ClickLogWriter(AdsDbContext dbContext) : IClickLogWriter
{
    public async Task AddAsync(AdClick click, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(click);
        await dbContext.AdClicks.AddAsync(click, cancellationToken).ConfigureAwait(false);
    }
}
