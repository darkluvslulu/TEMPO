-- Reminders, per-event colours and soft deletion.
-- Existing rows keep their meaning: no column is rewritten, every new column is NULL for them, and
-- NULL already means "no reminder", "inherit the calendar colour" and "not deleted".

ALTER TABLE events ADD COLUMN deleted_ms INTEGER NULL;
ALTER TABLE events ADD COLUMN reminder_minutes INTEGER NULL;
ALTER TABLE events ADD COLUMN color_hex TEXT NULL;

CREATE INDEX ix_events_alive ON events (calendar_id) WHERE deleted_ms IS NULL;

-- Deliberately no trigger enforcing that timing_kind agrees with which columns are populated.
-- SQLite cannot add a CHECK to an existing table, and a trigger would also reject rows written by any
-- other tool or by an older build — including the deliberately malformed rows the fault-isolation tests
-- need in order to prove one bad record cannot hide the rest of a calendar. Ambiguity is therefore
-- detected where it matters: EventMapper reads timing_kind first, ignores the other column set, and
-- reports the row instead of guessing. See docs/DATABASE.md.
