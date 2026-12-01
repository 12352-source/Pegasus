using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sls.Application.Editing;
using Sls.Application.JobRuns;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Integration.Tests;

/// <summary>The job run log and the status light (R-126 – R-131): results, the page's list and review, the permissions, and the light's colour.</summary>
[Collection(DatabaseCollection.Name)]
public class JobRunTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const int System = AppUser.SystemUserId;

    // These tests write sample runs (machine TESTBOX) into the shared database. They are removed before and after each test, so a sample Error or late job never turns a real status light red or yellow.
    public Task InitializeAsync() => RemoveSamplesAsync();

    public Task DisposeAsync() => RemoveSamplesAsync();

    private Task RemoveSamplesAsync() => fixture.AsUser(System, async (_, db) => await db.JobRuns.Where(r => r.MachineName == "TESTBOX").ExecuteDeleteAsync());

    /// <summary>A job name no other test uses (the log is shared), so a test sees only its own runs.</summary>
    private static string NewJob() => "T" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();

    [Theory]
    [InlineData(0, JobRunSeverities.Ok)]
    [InlineData(1, JobRunSeverities.Warning)]
    [InlineData(2, JobRunSeverities.Error)]
    [InlineData(91, JobRunSeverities.Error)]
    [InlineData(92, JobRunSeverities.Error)]
    [InlineData(-1, JobRunSeverities.Error)]
    [InlineData(1073741510, JobRunSeverities.Error)]
    public void An_exit_code_is_ok_a_warning_or_an_error(int exitCode, string severity) => Assert.Equal(severity, JobRunSeverities.FromExitCode(exitCode));

    [Fact]
    public void The_light_is_the_worst_of_the_unreviewed_runs_and_the_late_jobs()
    {
        var late = new[] { new LateJob("Billing", DateTime.Now, TimeSpan.FromHours(26)) };
        Assert.Equal(JobRunSeverities.Ok, JobRunService.Combine(0, 0, []).Severity);
        Assert.Equal(JobRunSeverities.Warning, JobRunService.Combine(0, 2, []).Severity);
        Assert.Equal(JobRunSeverities.Warning, JobRunService.Combine(0, 0, late).Severity);   // a late job is a warning
        Assert.Equal(JobRunSeverities.Error, JobRunService.Combine(1, 5, late).Severity);     // an error beats everything
        Assert.Equal("All scheduled jobs ran cleanly.", JobRunService.Combine(0, 0, []).Text);
        Assert.Equal("1 run with an error; 2 with a warning; late: Billing.", JobRunService.Combine(1, 2, late).Text);
    }

    [Fact]
    public void The_nightly_jobs_may_go_26_hours_and_the_15_minute_jobs_an_hour()
    {
        Assert.Equal(TimeSpan.FromHours(26), JobRunRules.MaxGap("Accrual"));
        Assert.Equal(TimeSpan.FromHours(26), JobRunRules.MaxGap("Forgiveness"));
        Assert.Equal(TimeSpan.FromHours(1), JobRunRules.MaxGap("EndOfDay"));
        Assert.Equal(TimeSpan.FromHours(1), JobRunRules.MaxGap("AchReturns"));
        Assert.All(JobRunRules.Jobs, j => Assert.True(JobRunRules.MaxGap(j) > TimeSpan.Zero));
    }

    private Task AddRunsAsync(string job, params (int ExitCode, bool Quiet, TimeSpan Ago)[] runs) => fixture.AsUser(System, async (_, db) =>
    {
        foreach (var (code, quiet, ago) in runs)
        {
            var started = DateTime.UtcNow - ago;
            db.JobRuns.Add(new JobRun
            {
                JobName = job, Target = "Test", MachineName = "TESTBOX", StartedAtUtc = started, EndedAtUtc = started.AddSeconds(5), ExitCode = code,
                Severity = JobRunSeverities.FromExitCode(code), IsQuiet = quiet, Summary = quiet ? "Nothing to do" : $"Exit code {code}",
                Output = quiet ? null : $"The job said something. Exit code {code}.",
            });
        }
        await db.SaveChangesAsync();
        return 0;
    });

    private Task<T> AsAsync<T>(int user, Func<JobRunService, Task<T>> action) => fixture.AsUser(user, (sp, _) => action(sp.GetRequiredService<JobRunService>()));

    private async Task AsAsync(int user, Func<JobRunService, Task> action) => await AsAsync(user, async s => { await action(s); return 0; });

    [Fact]
    public async Task The_list_filters_by_job_result_and_review_and_hides_quiet_runs_unless_asked()
    {
        var job = NewJob();
        await AddRunsAsync(job, (0, false, TimeSpan.FromHours(5)), (1, false, TimeSpan.FromHours(4)), (2, false, TimeSpan.FromHours(3)), (0, true, TimeSpan.FromHours(2)));

        var all = (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job)))).Rows;
        Assert.Equal(new[] { 2, 1, 0 }, all.Select(r => r.ExitCode)); // newest first, the quiet run left out
        Assert.Equal(4, (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job, IncludeQuiet: true)))).Rows.Count);
        Assert.Equal(new[] { 1 }, (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job, Severity: JobRunSeverities.Warning)))).Rows.Select(r => r.ExitCode));
        Assert.Equal(2, (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job, UnreviewedOnly: true)))).Total); // the OK run needs no review
        Assert.Empty((await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job, From: DateOnly.FromDateTime(DateTime.Today).AddDays(2))))).Rows);
    }

    [Fact]
    public async Task A_warning_or_error_is_marked_reviewed_with_a_note_and_stays_on_record()
    {
        var job = NewJob();
        await AddRunsAsync(job, (0, false, TimeSpan.FromHours(3)), (1, false, TimeSpan.FromHours(2)), (2, false, TimeSpan.FromHours(1)));
        var rows = (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job)))).Rows.ToDictionary(r => r.ExitCode);

        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.MarkReviewedAsync(rows[1].JobRunId, rows[1].RowVersion, "  "))); // a note is required
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.MarkReviewedAsync(rows[0].JobRunId, rows[0].RowVersion, "fine"))); // an OK run has nothing to review
        await AsAsync(System, async s => { await s.MarkReviewedAsync(rows[1].JobRunId, rows[1].RowVersion, "Two loans had no address: fixed."); return 0; });

        var detail = (await AsAsync(System, s => s.GetAsync(rows[1].JobRunId)))!;
        Assert.Equal("Two loans had no address: fixed.", detail.Run.ReviewNote);
        Assert.NotNull(detail.Run.ReviewedAt);
        Assert.False(detail.Run.NeedsReview);
        Assert.Contains("Exit code 1", detail.Output);                      // the run and its output are still there
        Assert.Equal(new[] { 2 }, (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job, UnreviewedOnly: true)))).Rows.Select(r => r.ExitCode)); // only the error is left
        await Assert.ThrowsAsync<ValidationException>(() => AsAsync(System, s => s.MarkReviewedAsync(rows[1].JobRunId, detail.Run.RowVersion, "again"))); // already reviewed

        // Everything unreviewed that matches, with one note.
        Assert.Equal(1, await AsAsync(System, s => s.MarkAllReviewedAsync(new JobRunFilter(Job: job), "Checked the error: the bank was down.")));
        Assert.Empty((await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job, UnreviewedOnly: true)))).Rows);
    }

    [Fact]
    public async Task The_light_counts_unreviewed_runs_and_a_reviewed_one_no_longer_counts()
    {
        var job = NewJob();
        var before = await AsAsync(System, s => s.StatusAsync());
        await AddRunsAsync(job, (1, false, TimeSpan.FromHours(2)), (2, false, TimeSpan.FromHours(1)));
        var during = await AsAsync(System, s => s.StatusAsync());
        Assert.Equal((before.UnreviewedErrors + 1, before.UnreviewedWarnings + 1), (during.UnreviewedErrors, during.UnreviewedWarnings));
        Assert.Equal(JobRunSeverities.Error, during.Severity);

        await AsAsync(System, s => s.MarkAllReviewedAsync(new JobRunFilter(Job: job), "Looked at both."));
        var after = await AsAsync(System, s => s.StatusAsync());
        Assert.Equal((before.UnreviewedErrors, before.UnreviewedWarnings), (after.UnreviewedErrors, after.UnreviewedWarnings));
    }

    [Fact]
    public async Task A_job_that_has_run_before_but_not_on_time_is_late_and_a_quiet_run_counts_as_a_run()
    {
        var late = NewJob();
        var onTime = NewJob();
        await AddRunsAsync(late, (0, false, TimeSpan.FromHours(30)));        // a nightly job: 26 hours is the most
        await AddRunsAsync(onTime, (0, true, TimeSpan.FromHours(2)));        // quiet, but it ran
        var status = await AsAsync(System, s => s.StatusAsync());
        Assert.Contains(status.Late, l => l.JobName == late);
        Assert.DoesNotContain(status.Late, l => l.JobName == onTime);
    }

    private async Task<int> UserWithAsync(params (string Field, string Access)[] grants) => await fixture.AsUser(System, async (_, db) =>
    {
        var user = new AppUser { AdLogin = $"jr-{Guid.NewGuid():N}@example.test", DisplayName = "Job tester" };
        user.FieldPermissions.AddRange(grants.Select(g => new UserFieldPermission { EntityName = nameof(JobRun), FieldName = g.Field, Access = g.Access }));
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    });

    [Fact]
    public async Task Viewing_and_reviewing_each_need_their_own_permission()
    {
        var job = NewJob();
        await AddRunsAsync(job, (1, false, TimeSpan.FromHours(1)));
        var run = (await AsAsync(System, s => s.ListAsync(new JobRunFilter(Job: job)))).Rows.Single();

        var nobody = await UserWithAsync();
        var viewer = await UserWithAsync((nameof(JobRun.Summary), AccessLevels.Inquiry));
        var reviewer = await UserWithAsync((nameof(JobRun.Summary), AccessLevels.Inquiry), (nameof(JobRun.ReviewedAtUtc), AccessLevels.Update));

        Assert.False(await AsAsync(nobody, s => s.CanViewAsync()));
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsAsync(nobody, s => s.StatusAsync()));   // no light, no page
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsAsync(nobody, s => s.ListAsync(new JobRunFilter(Job: job))));

        Assert.True(await AsAsync(viewer, s => s.CanViewAsync()));
        Assert.False(await AsAsync(viewer, s => s.CanReviewAsync()));
        Assert.Single((await AsAsync(viewer, s => s.ListAsync(new JobRunFilter(Job: job)))).Rows);
        Assert.False((await AsAsync(viewer, s => s.GetAsync(run.JobRunId)))!.CanReview);
        await Assert.ThrowsAsync<FieldPermissionException>(() => AsAsync(viewer, s => s.MarkReviewedAsync(run.JobRunId, run.RowVersion, "not allowed")));

        Assert.True((await AsAsync(reviewer, s => s.GetAsync(run.JobRunId)))!.CanReview);
        await AsAsync(reviewer, async s => { await s.MarkReviewedAsync(run.JobRunId, run.RowVersion, "Looked at it"); return 0; });
        var reviewed = (await AsAsync(System, s => s.GetAsync(run.JobRunId)))!;
        Assert.Equal("Job tester", reviewed.Run.ReviewedBy);
    }
}
