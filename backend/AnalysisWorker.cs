using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace MeetFlow.Api;

public sealed class AnalysisWorker(IServiceScopeFactory scopes, ILogger<AnalysisWorker> log) : BackgroundService
{
    //checks if analyses were interrupted and marks them as failed, then processes pending analyses one at a time
    //if error occurs, logs it and waits for the next iteration to try again
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var recoveryRequired = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (recoveryRequired)
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                    await db.Meetings.Where(m => m.AnalysisStatus == "processing").ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.AnalysisStatus, "failed")
                        .SetProperty(m => m.AnalysisError,
                            "Analysis was interrupted or its result could not be saved. Your transcript is safe. Please retry."), stoppingToken);
                    recoveryRequired = false;
                }
                await ProcessNext(stoppingToken);
                await Task.Delay(750, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                recoveryRequired = true;
                log.LogError(e, "Analysis worker failed; abandoned jobs will be made retryable when the database is available.");
                try { await Task.Delay(2000, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

//chooses the next pending analysis, marks it as processing, and runs the analysis
    private async Task ProcessNext(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var m = await db.Meetings.Where(m => m.AnalysisStatus == "pending" &&
            db.Users.Any(u => u.Id == m.UserId && u.DeletedAt == null)).OrderBy(m => m.Id).FirstOrDefaultAsync(ct);
        if (m is null) return;
        m.AnalysisStatus = "processing";
        m.AnalysisError = null;
        await db.SaveChangesAsync(ct);
        var originalSummary = m.Summary;
        var originalDecisions = m.DecisionsJson;
        AiResult? result = null;
        string? error = null;
        try
        {
            result = await scope.ServiceProvider.GetRequiredService<AiService>()
                .AnalyseAsync(m.Transcript, m.MeetingDate, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (AiException e) { error = e.Message; }
        catch (Exception e)
        {
            log.LogError(e, "Analysis failed for meeting {MeetingId}.", m.Id);
            error = "Analysis could not finish. Your transcript is saved. Please retry.";
        }
        db.ChangeTracker.Clear();
        var current = await db.Meetings.Include(x => x.Actions).FirstOrDefaultAsync(x => x.Id == m.Id &&
            db.Users.Any(u => u.Id == x.UserId && u.DeletedAt == null), ct);
        if (current is null) return;
        if (result is not null)
        {
            if (current.Summary == originalSummary) current.Summary = result.Summary;
            if (current.DecisionsJson == originalDecisions) current.DecisionsJson = JsonSerializer.Serialize(result.Decisions);
            foreach (var a in result.Actions)
                if (!current.Actions.Any(existing =>
                    string.Equals(existing.Description.Trim(), a.Description, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.Owner?.Trim(), a.Owner, StringComparison.OrdinalIgnoreCase) &&
                    existing.DueDate == a.DueDate))
                    current.Actions.Add(new ActionItem { UserId = current.UserId, Description = a.Description,
                        Owner = a.Owner, DueDate = a.DueDate, SourceQuote = a.Quote });
        }
        current.AnalysisStatus = error is null ? "done" : "failed";
        current.AnalysisError = error;
        await db.SaveChangesAsync(ct);
    }
}
