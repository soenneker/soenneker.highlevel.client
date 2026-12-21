using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.HighLevel.Client.Tests;

public sealed class ClientIsolationTests
{
    [Test]
    public async Task Clients_are_reused_only_within_the_same_provider(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();

        await using var first = new HighLevelHttpClient(cache, config);
        await using var second = new HighLevelHttpClient(cache, config);
        var client = await first.Get(cancellationToken: cancellationToken);
        if (client != await first.Get(cancellationToken: cancellationToken) || client == await second.Get(cancellationToken: cancellationToken))
            throw new InvalidOperationException("Unexpected cache sharing.");

        await Parallel.ForAsync(0, 128, cancellationToken, async (index, token) =>
        {
            string key = $"example-{index % 16}";
            var keyed = await first.Get(key, token);
            if (keyed == client || keyed != await first.Get(new string(key), token) || keyed.DefaultRequestHeaders.Authorization?.Parameter != key)
                throw new InvalidOperationException("Unexpected client for token.");
        });
    }
}
