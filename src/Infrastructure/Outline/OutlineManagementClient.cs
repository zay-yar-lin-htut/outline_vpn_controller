using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CentralVpnController.Domain;
using CentralVpnController.Application.Outline;
using CentralVpnController.Application.Outline.Models;
using CentralVpnController.Application.Security;
using CentralVpnController.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;

namespace CentralVpnController.Infrastructure.Outline;

public sealed class OutlineManagementClient : IOutlineManagementClient
{
    private const string HttpClientName = "OutlineManagementApi";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ApplicationDbContext _db;
    private readonly ISecretEncryptionService _encryption;
    private readonly ILogger<OutlineManagementClient> _logger;

    public OutlineManagementClient(
        IHttpClientFactory httpClientFactory,
        ApplicationDbContext db,
        ISecretEncryptionService encryption,
        ILogger<OutlineManagementClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _db = db;
        _encryption = encryption;
        _logger = logger;
    }

    public async Task<OutlineServerInfoDto> GetServerInfoAsync(
        Guid serverId,
        CancellationToken cancellationToken = default)
    {
        var server = await _db.OutlineServers
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == serverId, cancellationToken);

        if (server is null)
        {
            throw new OutlineServerNotFoundException(serverId);
        }

        if (!server.IsActive)
        {
            throw new OutlineServerInactiveException(serverId);
        }

        string credential;
        try
        {
            credential = _encryption.Decrypt(server.ManagementApiKeyEncrypted);
        }
        catch (Exception exception) when (exception is CryptographicException or InvalidOperationException)
        {
            _logger.LogError(exception, "Could not decrypt Outline credential for server {OutlineServerId}.", serverId);
            throw new OutlineCredentialException(serverId);
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);
        var endpoint = new Uri($"{server.ServerUrl.TrimEnd('/')}/server", UriKind.Absolute);
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        AddCertificatePin(request, server);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            stopwatch.Stop();

            _logger.LogInformation(
                "Outline server info request completed for {OutlineServerId} with HTTP {StatusCode} in {ElapsedMilliseconds} ms.",
                serverId,
                (int)response.StatusCode,
                stopwatch.ElapsedMilliseconds);

            if (!response.IsSuccessStatusCode)
            {
                throw CreateApiException(serverId, response.StatusCode);
            }

            try
            {
                var result = await response.Content.ReadFromJsonAsync<OutlineServerInfoDto>(cancellationToken);
                return result ?? throw new JsonException("Empty response.");
            }
            catch (JsonException exception)
            {
                throw new OutlineApiException(
                    serverId,
                    OutlineApiFailureCategory.InvalidResponse,
                    (int)response.StatusCode,
                    exception);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OutlineNetworkException(serverId, new TimeoutException("Outline request timed out."));
        }
        catch (HttpRequestException exception)
        {
            throw new OutlineNetworkException(serverId, exception);
        }
    }

    public async Task<OutlineAccessKeyDto> CreateAccessKeyAsync(
        Guid serverId,
        OutlineAccessKeyCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        using var httpRequest = await CreateAuthenticatedRequestAsync(
            serverId, HttpMethod.Post, "access-keys", cancellationToken);
        httpRequest.Content = JsonContent.Create(request);
        return await SendJsonAsync<OutlineAccessKeyDto>(serverId, "create access key", httpRequest, cancellationToken);
    }

    public async Task<IReadOnlyList<OutlineAccessKeyDto>> GetAccessKeysAsync(
        Guid serverId,
        CancellationToken cancellationToken = default)
    {
        using var httpRequest = await CreateAuthenticatedRequestAsync(
            serverId, HttpMethod.Get, "access-keys", cancellationToken);
        var response = await SendJsonAsync<OutlineAccessKeyListDto>(
            serverId, "list access keys", httpRequest, cancellationToken);
        return response.AccessKeys;
    }

    public Task<OutlineAccessKeyDto> GetAccessKeyAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default) =>
        SendAccessKeyRequestAsync(serverId, HttpMethod.Get, outlineAccessKeyId, "get access key", cancellationToken);

    public async Task DeleteAccessKeyAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default)
    {
        using var httpRequest = await CreateAuthenticatedRequestAsync(
            serverId,
            HttpMethod.Delete,
            $"access-keys/{Uri.EscapeDataString(outlineAccessKeyId)}",
            cancellationToken);
        await SendNoContentAsync(serverId, "delete access key", httpRequest, cancellationToken);
    }

    public async Task SetAccessKeyDataLimitAsync(
        Guid serverId,
        string outlineAccessKeyId,
        long limitBytes,
        CancellationToken cancellationToken = default)
    {
        if (limitBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limitBytes), "The data limit must be positive.");
        }

        using var httpRequest = await CreateAuthenticatedRequestAsync(
            serverId,
            HttpMethod.Put,
            $"access-keys/{Uri.EscapeDataString(outlineAccessKeyId)}/data-limit",
            cancellationToken);
        httpRequest.Content = JsonContent.Create(new
        {
            limit = new { bytes = limitBytes }
        });
        await SendNoContentAsync(serverId, "set access key data limit", httpRequest, cancellationToken);
    }

    public async Task RemoveAccessKeyDataLimitAsync(
        Guid serverId,
        string outlineAccessKeyId,
        CancellationToken cancellationToken = default)
    {
        using var httpRequest = await CreateAuthenticatedRequestAsync(
            serverId,
            HttpMethod.Delete,
            $"access-keys/{Uri.EscapeDataString(outlineAccessKeyId)}/data-limit",
            cancellationToken);
        await SendNoContentAsync(serverId, "remove access key data limit", httpRequest, cancellationToken);
    }

    public async Task<long> GetAccessKeyUsageAsync(Guid serverId, string outlineAccessKeyId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outlineAccessKeyId))
            throw new ArgumentException("Access key identifier is required.", nameof(outlineAccessKeyId));

        using var request = await CreateAuthenticatedRequestAsync(serverId, HttpMethod.Get, "metrics/transfer", cancellationToken);
        var metrics = await SendJsonAsync<OutlineMetricsDto>(serverId, "get usage metrics", request, cancellationToken);
        if (metrics.BytesTransferredByUserId is null ||
            !metrics.BytesTransferredByUserId.TryGetValue(outlineAccessKeyId, out var bytes))
            return 0;
        return bytes;
    }

    public async Task<IReadOnlyDictionary<string, long>> GetAccessKeyUsagesAsync(
        Guid serverId,
        CancellationToken cancellationToken = default)
    {
        using var request = await CreateAuthenticatedRequestAsync(
            serverId, HttpMethod.Get, "metrics/transfer", cancellationToken);
        var metrics = await SendJsonAsync<OutlineMetricsDto>(
            serverId, "get transfer metrics", request, cancellationToken);
        return metrics.BytesTransferredByUserId
            ?? new Dictionary<string, long>(StringComparer.Ordinal);
    }

    private async Task<OutlineAccessKeyDto> SendAccessKeyRequestAsync(
        Guid serverId,
        HttpMethod method,
        string outlineAccessKeyId,
        string operation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(outlineAccessKeyId))
        {
            throw new ArgumentException("Access key identifier is required.", nameof(outlineAccessKeyId));
        }

        using var httpRequest = await CreateAuthenticatedRequestAsync(
            serverId,
            method,
            $"access-keys/{Uri.EscapeDataString(outlineAccessKeyId)}",
            cancellationToken);
        return await SendJsonAsync<OutlineAccessKeyDto>(serverId, operation, httpRequest, cancellationToken);
    }

    private async Task<HttpRequestMessage> CreateAuthenticatedRequestAsync(
        Guid serverId,
        HttpMethod method,
        string relativePath,
        CancellationToken cancellationToken)
    {
        var server = await LoadActiveServerAsync(serverId, cancellationToken);
        var credential = DecryptCredential(server);
        var endpoint = new Uri($"{server.ServerUrl.TrimEnd('/')}/{relativePath}", UriKind.Absolute);
        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        AddCertificatePin(request, server);
        return request;
    }

    private static void AddCertificatePin(HttpRequestMessage request, OutlineServer server)
    {
        if (!string.IsNullOrWhiteSpace(server.CertificateSha256))
        {
            request.Options.Set(OutlineCertificatePin.RequestOption, server.CertificateSha256);
        }
    }

    private async Task<T> SendJsonAsync<T>(
        Guid serverId,
        string operation,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            stopwatch.Stop();
            LogCompletion(serverId, operation, response.StatusCode, stopwatch.ElapsedMilliseconds);
            EnsureSuccess(serverId, response.StatusCode);

            try
            {
                var result = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
                return result ?? throw new JsonException("Empty response.");
            }
            catch (JsonException exception)
            {
                throw new OutlineApiException(
                    serverId, OutlineApiFailureCategory.InvalidResponse, (int)response.StatusCode, exception);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OutlineNetworkException(serverId, new TimeoutException("Outline request timed out."));
        }
        catch (HttpRequestException exception)
        {
            throw new OutlineNetworkException(serverId, exception);
        }
    }

    private async Task SendNoContentAsync(
        Guid serverId,
        string operation,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
            stopwatch.Stop();
            LogCompletion(serverId, operation, response.StatusCode, stopwatch.ElapsedMilliseconds);
            EnsureSuccess(serverId, response.StatusCode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OutlineNetworkException(serverId, new TimeoutException("Outline request timed out."));
        }
        catch (HttpRequestException exception)
        {
            throw new OutlineNetworkException(serverId, exception);
        }
    }

    private async Task<OutlineServer> LoadActiveServerAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await _db.OutlineServers
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == serverId, cancellationToken);
        if (server is null)
        {
            throw new OutlineServerNotFoundException(serverId);
        }

        if (!server.IsActive)
        {
            throw new OutlineServerInactiveException(serverId);
        }

        return server;
    }

    private string DecryptCredential(OutlineServer server)
    {
        try
        {
            return _encryption.Decrypt(server.ManagementApiKeyEncrypted);
        }
        catch (Exception exception) when (
            exception is CryptographicException or InvalidOperationException or ArgumentException)
        {
            _logger.LogError(exception, "Could not decrypt Outline credential for server {OutlineServerId}.", server.Id);
            throw new OutlineCredentialException(server.Id);
        }
    }

    private void LogCompletion(Guid serverId, string operation, HttpStatusCode statusCode, long elapsedMilliseconds) =>
        _logger.LogInformation(
            "Outline {Operation} completed for {OutlineServerId} with HTTP {StatusCode} in {ElapsedMilliseconds} ms.",
            operation,
            serverId,
            (int)statusCode,
            elapsedMilliseconds);

    private static void EnsureSuccess(Guid serverId, HttpStatusCode statusCode)
    {
        if (!((int)statusCode >= 200 && (int)statusCode < 300))
        {
            throw CreateApiException(serverId, statusCode);
        }
    }

    private static OutlineApiException CreateApiException(Guid serverId, HttpStatusCode statusCode)
    {
        var category = statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? OutlineApiFailureCategory.Authentication
            : (int)statusCode >= 500
                ? OutlineApiFailureCategory.ServerError
                : OutlineApiFailureCategory.ClientError;

        return new OutlineApiException(serverId, category, (int)statusCode);
    }
}
