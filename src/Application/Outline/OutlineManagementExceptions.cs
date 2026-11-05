namespace CentralVpnController.Application.Outline;

public sealed class OutlineServerNotFoundException(Guid serverId)
    : Exception($"Registered Outline server '{serverId}' was not found.");

public sealed class OutlineServerInactiveException(Guid serverId)
    : Exception($"Registered Outline server '{serverId}' is inactive.");

public sealed class OutlineCredentialException(Guid serverId, Exception? innerException = null)
    : Exception($"The Outline credential for server '{serverId}' could not be used.", innerException);

public sealed class OutlineAccessKeySecretException(Guid accessKeyId, Exception? innerException = null)
    : Exception($"The stored access key secret for '{accessKeyId}' could not be used.", innerException);

public enum OutlineApiFailureCategory
{
    Authentication,
    ClientError,
    ServerError,
    InvalidResponse
}

public sealed class OutlineApiException(
    Guid serverId,
    OutlineApiFailureCategory category,
    int? statusCode = null,
    Exception? innerException = null)
    : Exception($"Outline API request failed for server '{serverId}' ({category}).", innerException)
{
    public Guid ServerId { get; } = serverId;

    public OutlineApiFailureCategory Category { get; } = category;

    public int? StatusCode { get; } = statusCode;
}

public sealed class OutlineNetworkException(Guid serverId, Exception? innerException = null)
    : Exception($"The Outline server '{serverId}' could not be reached.", innerException);
