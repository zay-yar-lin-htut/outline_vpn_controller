using CentralVpnController.Infrastructure.Security;

namespace CentralVpnController.Tests;

public sealed class ApiKeySecretServiceTests
{
    [Fact]
    public void Generates_random_prefixed_keys_and_verifies_only_the_original()
    {
        var service = new ApiKeySecretService();
        var first = service.GenerateRawKey();
        var second = service.GenerateRawKey();
        var hash = service.Hash(first);

        Assert.StartsWith("mvc_", first);
        Assert.NotEqual(first, second);
        Assert.NotEqual(first, hash);
        Assert.True(service.Verify(first, hash));
        Assert.False(service.Verify(second, hash));
    }
}
