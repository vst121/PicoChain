using PicoChain.Application.Evaluations;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Infrastructure.Evaluations;

public sealed class EvaluationRecordService(PicoChainDbContext dbContext) : IEvaluationRecordService
{
    public Task RecordAsync(EvaluationRecordInput input, CancellationToken cancellationToken = default) =>
        RecordManyAsync([input], cancellationToken);

    public async Task RecordManyAsync(
        IReadOnlyCollection<EvaluationRecordInput> inputs,
        CancellationToken cancellationToken = default)
    {
        dbContext.EvaluationRecords.AddRange(inputs.Select(input => new EvaluationRecord
        {
            AgentTaskId = input.AgentTaskId,
            ScenarioId = input.ScenarioId,
            EvaluatorType = input.EvaluatorType,
            ScoresJson = input.ScoresJson,
            OverallScore = input.OverallScore,
            Passed = input.Passed,
            FailureReasonsJson = input.FailureReasonsJson,
            AgentVersion = input.AgentVersion,
            PromptVersion = input.PromptVersion,
            ModelIdentifier = input.ModelIdentifier,
            InputTokens = input.InputTokens,
            OutputTokens = input.OutputTokens,
            EstimatedCost = input.EstimatedCost
        }));
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
