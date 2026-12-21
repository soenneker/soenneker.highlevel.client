using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Hashing.XxHash;
using Soenneker.HighLevel.Client.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.HighLevel.Client;

/// <inheritdoc cref="IHighLevelHttpClient" />
public sealed class HighLevelHttpClient : IHighLevelHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly string _version;
    private readonly ConditionalWeakTable<string, string> _lookups = new();
    private readonly HashSet<string> _clientIds = new(StringComparer.Ordinal);
    private static readonly string _prefix = nameof(HighLevelHttpClient) + ":" + System.Security.Cryptography.RandomNumberGenerator.GetHexString(16, lowercase: true);
    private static long _nextId;
    private readonly string _cachePrefix = string.Create(_prefix.Length + 16, Interlocked.Increment(ref _nextId), static (buffer, id) =>
    {
        _prefix.AsSpan().CopyTo(buffer);
        id.TryFormat(buffer[_prefix.Length..], out _, "x16");
    });

    private static readonly Uri _prodBaseUrl = new("https://services.leadconnectorhq.com/", UriKind.Absolute);

    public HighLevelHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _version = config["HighLevel:Version"] ?? "2021-07-28";
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return _httpClientCache.Get(_cachePrefix, _version, static version => new HttpClientOptions
        {
            BaseAddress = _prodBaseUrl,
            DefaultRequestHeaders = new Dictionary<string, string>
            {
                {"Version", version}
            }
        }, cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        string clientId = _lookups.GetOrAdd(apiKey, static (key, provider) =>
        {
            string id = $"{provider._cachePrefix}:{XxHash3Util.Hash(key)}";
            lock (provider._clientIds)
                provider._clientIds.Add(id);
            return id;
        }, this);

        return _httpClientCache.Get(clientId, (apiKey, version: _version), static state => new HttpClientOptions
        {
            BaseAddress = _prodBaseUrl,
            DefaultRequestHeaders = new Dictionary<string, string>
            {
                {"Authorization", "Bearer " + state.apiKey},
                {"Version", state.version}
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Releases resources used by the current instance.
    /// </summary>
    private string[] SnapshotClientIds()
    {
        lock (_clientIds)
        {
            if (_clientIds.Count == 0)
                return [];

            var ids = new string[_clientIds.Count];
            _clientIds.CopyTo(ids);
            return ids;
        }
    }

    public void Dispose()
    {
        _httpClientCache.RemoveSync(_cachePrefix);

        foreach (string clientId in SnapshotClientIds())
        {
            _httpClientCache.RemoveSync(clientId);
        }
    }

    /// <summary>
    /// Asynchronously releases resources used by the current instance.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async ValueTask DisposeAsync()
    {
        await _httpClientCache.Remove(_cachePrefix);

        foreach (string clientId in SnapshotClientIds())
        {
            await _httpClientCache.Remove(clientId);
        }
    }
}
