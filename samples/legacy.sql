-- A legacy membership database that declares no foreign keys at all, so rows can be loaded in any order,
-- but whose column names say how the tables join. View › Show Implied Relationships (Ctrl+I) draws them.
--
-- Build it with:  sqlite3 samples/legacy.db < samples/legacy.sql

CREATE TABLE tblPlan (
    PlanID      INTEGER PRIMARY KEY,
    PlanName    TEXT NOT NULL
);

-- An autonumbering ID that other tables call MEMBERID, MemberId or member_id.
CREATE TABLE MEMBER (
    ID          INTEGER PRIMARY KEY AUTOINCREMENT,
    FIRSTNAME   TEXT NOT NULL,
    LASTNAME    TEXT NOT NULL,
    PlanID      INTEGER,
    GroupID     INTEGER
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

CREATE TABLE CLAIM (
    CLAIMID     INTEGER PRIMARY KEY,
    MEMBERID    INTEGER NOT NULL,
    ProviderID  INTEGER,
    AMOUNT      NUMERIC(10,2) NOT NULL
);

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
