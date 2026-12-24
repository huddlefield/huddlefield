-- 0005_finding_participant_index: the order of a finding's participants (M4 Step 5b). A reply-relations finding
-- names two people, the one who replied and the one replied to; finding_participant kept only who, not which, so
-- reply counts per ordered pair could not be read back. Counts are read from stored findings (joined on
-- participant_index), so the reply codes stay lens data and no pair table holds a second copy.
-- participant_index: the participant's index in the finding's participants list as the lens listed it, duplicates
--   removed. For a reply 0 is the replier and 1 the target; for an act finding the order means nothing (its speaker
--   is among the participants, not necessarily first). NULL for rows stored before this migration, whose order is
--   unknown. Existing rows keep their data; withdrawal and merge already handle these rows by person. Named
--   participant_index because POSITION is reserved in standard SQL.

ALTER TABLE finding_participant ADD COLUMN participant_index INTEGER NULL CHECK (participant_index >= 0);
