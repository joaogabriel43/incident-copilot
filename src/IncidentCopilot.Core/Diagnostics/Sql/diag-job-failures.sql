SELECT TOP (@maxRows)
    IssueType,
    JobName,
    OccurredAt,
    Detail
FROM (
    SELECT
        'FailedRun' AS IssueType,
        r.JobName,
        r.StartedAt AS OccurredAt,
        COALESCE(SUBSTRING(r.ErrorMessage, 1, 512), 'Job failed without message.') AS Detail
    FROM ops.JobRuns r
    CROSS JOIN ops.SimulationClock c
    WHERE r.Status = 'Failed'
      AND r.StartedAt >= DATEADD(HOUR, -@lookbackHours, c.UtcNow)
      AND (@jobName = N'' OR r.JobName = @jobName)

    UNION ALL

    SELECT
        'OverdueJob' AS IssueType,
        s.JobName,
        COALESCE(lr.LastStartedAt, CAST('1900-01-01' AS DATETIME2(3))) AS OccurredAt,
        CONCAT('Last run exceeded max allowed delay of ', s.MaxAllowedDelayMinutes, ' minutes.') AS Detail
    FROM ops.JobSchedules s
    CROSS JOIN ops.SimulationClock c
    OUTER APPLY (
        SELECT MAX(r.StartedAt) AS LastStartedAt
        FROM ops.JobRuns r
        WHERE r.JobName = s.JobName
    ) lr
    WHERE s.IsEnabled = 1
      AND (@jobName = N'' OR s.JobName = @jobName)
      AND (lr.LastStartedAt IS NULL OR DATEDIFF(MINUTE, lr.LastStartedAt, c.UtcNow) > s.MaxAllowedDelayMinutes)
) issues
ORDER BY OccurredAt DESC;
