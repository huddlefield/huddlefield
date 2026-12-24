-- 0008_session_people: each session's head count (M6 Step 0; M5 close CR6). speaking_share_vs_even multiplied a
-- stored speaking share by a live count of the session's person_session rows, so a later withdrawal (which deletes
-- that person's rows) shrank the count: past values shifted and a stored suggestion check could flip.
-- session.people: how many speakers the transcript had when it was analysed, the people its speaking shares were
--   divided over; the even share is 1 / people. A withdrawal or merge doesn't change it; a re-run of the file sets it
--   again. NULL only for a transcript with no speakers, or (backfill) a session whose people have all withdrawn
--   since it was stored; nothing reads it then.
-- Backfill: sessions stored before 0008 get today's count of their person_session rows, so values read the same as
--   before the upgrade and no stored check flips. Someone who already withdrew is left out of that count (their rows
--   were deleted), and it stays that way: the file can't be analysed again while they stay withdrawn (consent blocks
--   the run), and only a re-run after they consent again stores the true count.

ALTER TABLE session ADD COLUMN people INTEGER NULL CHECK (people IS NULL OR people >= 1);

UPDATE session SET people = NULLIF(
    (SELECT COUNT(*) FROM person_session WHERE person_session.session_id = session.id), 0);
