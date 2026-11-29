using UOM.Application.Features.Public.Models;

namespace UOM.Application.Features.Public;

public interface IPublicFooterService
{
    Task<PublicFooterDto> GetAsync(CancellationToken cancellationToken = default);
}
