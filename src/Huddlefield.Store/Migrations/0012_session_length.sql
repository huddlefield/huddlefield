-- 0012_session_length: each session's length (M8 Step 6c, ADR 0020), for the team averages report. The stored speaking
-- time can't stand in for it: it leaves out pauses and counts overlaps twice.
-- session.length_seconds: from the first timed utterance's start to the last end. A withdrawal doesn't change it: it is
--   an anonymous team number, like the totals. A re-run of the file sets it again.
-- No backfill, as no transcript is stored to measure: NULL means unknown, for sessions stored before 0012 (until
--   analyze runs on the file again) and for transcripts without timing. The report leaves those meetings out.

ALTER TABLE session ADD COLUMN length_seconds REAL NULL CHECK (length_seconds IS NULL OR length_seconds >= 0);
