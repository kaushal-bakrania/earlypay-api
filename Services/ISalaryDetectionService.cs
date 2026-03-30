using EarlyPayAPI.DTOs.Salary;

namespace EarlyPayAPI.Services;

public interface ISalaryDetectionService
{
    /// <summary>
    /// Analyse the account's transaction history, generate or refresh salary predictions,
    /// and return all current predictions for the account.
    /// </summary>
    Task<List<SalaryPredictionResponse>> AnalyseAndPredictAsync(Guid userId);

    /// <summary>Return the latest predictions without re-running the analysis.</summary>
    Task<List<SalaryPredictionResponse>> GetPredictionsAsync(Guid userId);
}
