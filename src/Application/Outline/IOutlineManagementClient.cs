using CentralVpnController.Application.Outline.Models;

namespace CentralVpnController.Application.Outline;

public interface IOutlineManagementClient
{
    Task<OutlineServerInfoDto> GetServerInfoAsync(Guid serverId, CancellationToken cancellationToken = default);
}
