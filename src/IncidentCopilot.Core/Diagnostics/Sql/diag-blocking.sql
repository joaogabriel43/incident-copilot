SELECT TOP (@maxRows)
    r.session_id AS BlockedSessionId,
    r.blocking_session_id AS BlockingSessionId,
    r.wait_type AS WaitType,
    r.wait_time AS WaitTimeMs,
    r.status AS RequestStatus,
    r.command AS CommandType,
    SUBSTRING(t.text, 1, 512) AS BlockedQueryText
FROM sys.dm_exec_requests r
OUTER APPLY sys.dm_exec_sql_text(r.sql_handle) t
WHERE r.blocking_session_id > 0
  AND r.database_id = DB_ID()
  AND r.wait_time >= (@minWaitSeconds * 1000)
ORDER BY r.wait_time DESC;
