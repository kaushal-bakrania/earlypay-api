using EarlyPayAPI.DTOs.EarlyAccess;

namespace EarlyPayAPI.Services;

public interface IEarlyAccessService
{
    /// <summary>
    /// Attempt to grant early salary access for a specific prediction.
    /// Fails if confidence < 0.85, not within 3 days, or a grant already exists.
    /// </summary>
    Task<EarlyAccessGrantResponse> RequestGrantAsync(Guid userId, Guid salaryPredictionId);

    Task<List<EarlyAccessGrantResponse>> GetGrantsAsync(Guid userId);
}
