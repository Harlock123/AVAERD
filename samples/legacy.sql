-- A legacy membership database that declares no foreign keys at all, so rows can be loaded in any order,
-- but whose column names say how the tables join. View › Show Implied Relationships (Ctrl+I) draws them.
--
-- Build it with:  sqlite3 samples/legacy.db < samples/legacy.sql

CREATE TABLE tblPlan (
    PlanID      INTEGER PRIMARY KEY,
    PlanName    TEXT NOT NULL
);

-- An autonumbering ID that other tables call MEMBERID, MemberId or member_id.
CREATE TABLE MEMBER ( -- Everyone covered by a plan, past and present.
    ID          INTEGER PRIMARY KEY AUTOINCREMENT,  -- The member number on their card.
    FIRSTNAME   TEXT NOT NULL,
    LASTNAME    TEXT NOT NULL,
    PlanID      INTEGER,                            -- Current plan; empty once coverage ends.
    GroupID     INTEGER                             -- The employer group, for members covered through work.
);

-- The group table is "GroupMain", but the tables that refer to it say GroupID, not GroupMainID.
CREATE TABLE tblGroupMain (
    ID          INTEGER PRIMARY KEY AUTOINCREMENT,
    GroupName   TEXT NOT NULL
);

CREATE TABLE tblGroupContact (
    ID          INTEGER PRIMARY KEY AUTOINCREMENT,
    groupID     INTEGER NOT NULL,
    CONTACT     TEXT
);

-- No primary key declared, but ProviderID is plainly its key.
CREATE TABLE PROVIDER (
    ProviderID  INTEGER NOT NULL,
    NAME        TEXT NOT NULL
);

CREATE TABLE CLAIM ( -- A bill from a provider for a member's care.
    CLAIMID     INTEGER PRIMARY KEY,
    MEMBERID    INTEGER NOT NULL,
    ProviderID  INTEGER,
    AMOUNT      NUMERIC(10,2) NOT NULL  -- What the provider billed, before adjustments.
);

CREATE INDEX IX_CLAIM_MEMBERID ON CLAIM (MEMBERID);

CREATE TABLE MEMBER_ADDRESS (
    ID          INTEGER PRIMARY KEY,
    MemberId    INTEGER NOT NULL,
    LINE1       TEXT,
    CITY        TEXT
);

CREATE TABLE NOTE (
    NoteID      INTEGER PRIMARY KEY,
    member_id   INTEGER,
    body        TEXT
);

-- MEMBERID here is text (a phone system's own member code), so it isn't MEMBER's key.
CREATE TABLE MEMBER_PHONE (
    PHONEID     INTEGER PRIMARY KEY,
    MEMBERID    TEXT,
    PHONE       TEXT
);

-- "paid" and "valid" end like keys but aren't; lower-case claimid is CLAIM's key.
CREATE TABLE PAYMENT (
    PAYMENTID   INTEGER PRIMARY KEY,
    claimid     INTEGER,
    paid        INTEGER,
    valid       INTEGER
);

-- Statistics, where AVAERD's row counts come from (it never counts rows): a mid-sized plan's, filled in by hand
-- since the tables above are empty.
ANALYZE;
DELETE FROM sqlite_stat1;
INSERT INTO sqlite_stat1 (tbl, idx, stat) VALUES
    ('tblPlan', NULL, '14'), ('MEMBER', NULL, '128440'), ('tblGroupMain', NULL, '612'), ('tblGroupContact', NULL, '1870'),
    ('PROVIDER', NULL, '9315'), ('CLAIM', NULL, '2416902'), ('MEMBER_ADDRESS', NULL, '141005'), ('NOTE', NULL, '388217'),
    ('MEMBER_PHONE', NULL, '156330'), ('PAYMENT', NULL, '2291648');
