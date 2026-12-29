/* =====================================================================
   RIFLO - full database: tables + data (for a NEW, EMPTY database)
   SQL Server 2019 / 2022. One batch: no GO. Safe to run again.
   1) Create the database once:  CREATE DATABASE Riflo COLLATE Arabic_100_CI_AS;
   2) Choose the Riflo database, then run this whole file.
   ===================================================================== */

/*
  RIFLO — database schema for SQL Server 2019 / 2022.
  Run on an empty database (see 00_create_database.sql). One batch: no GO, no procedures or views.
  Safe to run twice: every table is created only if it does not exist yet.
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

/* ---------- content: cities and places ---------- */
IF OBJECT_ID(N'dbo.Cities', N'U') IS NULL
CREATE TABLE dbo.Cities (
  Id        NVARCHAR(40)  NOT NULL CONSTRAINT PK_Cities PRIMARY KEY,
  NameAr    NVARCHAR(100) NOT NULL,
  Lat       FLOAT         NOT NULL,
  Lng       FLOAT         NOT NULL,
  TimeZone  NVARCHAR(60)  NOT NULL,
  Active    BIT           NOT NULL CONSTRAINT DF_Cities_Active DEFAULT (1)
);

IF OBJECT_ID(N'dbo.Places', N'U') IS NULL
CREATE TABLE dbo.Places (
  Id               NVARCHAR(80)   NOT NULL CONSTRAINT PK_Places PRIMARY KEY,
  CityId           NVARCHAR(40)   NOT NULL CONSTRAINT FK_Places_Cities REFERENCES dbo.Cities (Id),
  NameAr           NVARCHAR(200)  NOT NULL,
  SummaryAr        NVARCHAR(1000) NOT NULL CONSTRAINT DF_Places_Summary DEFAULT (N''),
  Category         NVARCHAR(20)   NOT NULL CONSTRAINT CK_Places_Category CHECK (Category IN (N'religious', N'history', N'nature', N'market', N'food', N'museum')),
  Lat              FLOAT          NOT NULL CONSTRAINT CK_Places_Lat CHECK (Lat BETWEEN -90 AND 90),
  Lng              FLOAT          NOT NULL CONSTRAINT CK_Places_Lng CHECK (Lng BETWEEN -180 AND 180),
  VisitMinutes     INT            NOT NULL CONSTRAINT CK_Places_Visit CHECK (VisitMinutes BETWEEN 5 AND 600),
  CostPerPerson    DECIMAL(10, 2) NULL,
  OpeningHoursText NVARCHAR(400)  NULL,
  -- The usual daily window in minutes from midnight (close 1440 = midnight); NULL = hours not confirmed.
  OpenMinute       INT            NULL CONSTRAINT CK_Places_Open CHECK (OpenMinute BETWEEN 0 AND 1439),
  CloseMinute      INT            NULL CONSTRAINT CK_Places_Close CHECK (CloseMinute BETWEEN 1 AND 1440),
  -- Weekdays closed, 0 = Sunday … 6 = Saturday, comma separated, e.g. N'5'.
  ClosedWeekdays   NVARCHAR(20)   NULL,
  -- Hours that differ by weekday: 7 entries Sunday first, "open-close" or "-" when closed, separated by "|".
  HoursByDay       NVARCHAR(200)  NULL,
  -- Open only after prayers, e.g. N'fajr:180,asr:60' (Al-Baqi).
  PrayerWindows    NVARCHAR(100)  NULL,
  Source           NVARCHAR(300)  NULL,
  VerifiedAt       DATE           NULL,
  BestTime         NVARCHAR(10)   NOT NULL CONSTRAINT CK_Places_BestTime CHECK (BestTime IN (N'morning', N'afternoon', N'evening', N'any')),
  Etiquette        NVARCHAR(800)  NULL,
  Status           NVARCHAR(10)   NOT NULL CONSTRAINT CK_Places_Status CHECK (Status IN (N'draft', N'review', N'published', N'hidden')),
  Sacred           BIT            NOT NULL CONSTRAINT DF_Places_Sacred DEFAULT (0),
  GooglePlaceId    NVARCHAR(200)  NULL,
  UpdatedAt        DATETIME2(0)   NOT NULL CONSTRAINT DF_Places_Updated DEFAULT (SYSUTCDATETIME()),
  CONSTRAINT CK_Places_Window CHECK (OpenMinute IS NULL OR CloseMinute IS NULL OR OpenMinute < CloseMinute)
);

IF OBJECT_ID(N'dbo.PlaceTranslations', N'U') IS NULL
CREATE TABLE dbo.PlaceTranslations (
  PlaceId      NVARCHAR(80)   NOT NULL CONSTRAINT FK_PlaceTr_Places REFERENCES dbo.Places (Id) ON DELETE CASCADE,
  Lang         CHAR(2)        NOT NULL CONSTRAINT CK_PlaceTr_Lang CHECK (Lang IN ('en', 'ur', 'id')),
  Name         NVARCHAR(200)  NULL,
  Summary      NVARCHAR(1000) NULL,
  Etiquette    NVARCHAR(800)  NULL,
  OpeningHours NVARCHAR(400)  NULL,
  CONSTRAINT PK_PlaceTranslations PRIMARY KEY (PlaceId, Lang)
);

/* ---------- accounts ---------- */
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
CREATE TABLE dbo.Users (
  Id                 INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
  UserName           NVARCHAR(40)  NOT NULL,
  -- Lower-case user name: unique, so the same name cannot be taken twice in another case.
  UserNameNormalized NVARCHAR(40)  NOT NULL CONSTRAINT UQ_Users_UserName UNIQUE,
  PasswordHash       NVARCHAR(200) NOT NULL,
  DisplayName        NVARCHAR(100) NOT NULL,
  Role               NVARCHAR(10)  NOT NULL CONSTRAINT CK_Users_Role CHECK (Role IN (N'Admin', N'Agency', N'Pilgrim')),
  Lang               CHAR(2)       NOT NULL CONSTRAINT DF_Users_Lang DEFAULT ('ar') CONSTRAINT CK_Users_Lang CHECK (Lang IN ('ar', 'en', 'ur', 'id')),
  IsActive           BIT           NOT NULL CONSTRAINT DF_Users_Active DEFAULT (1),
  CreatedAt          DATETIME2(0)  NOT NULL CONSTRAINT DF_Users_Created DEFAULT (SYSUTCDATETIME()),
  LastLoginAt        DATETIME2(0)  NULL,
  -- Changes on sign-out and password change: older login tokens stop working at once.
  SecurityStamp      NVARCHAR(64)  NOT NULL CONSTRAINT DF_Users_SecurityStamp DEFAULT (REPLACE(CONVERT(NVARCHAR(36), NEWID()), '-', '')),
  -- Wrong passwords in a row; at 5 the account is locked until LockoutEnd.
  FailedLogins       INT           NOT NULL CONSTRAINT DF_Users_FailedLogins DEFAULT (0),
  LockoutEnd         DATETIME2(0)  NULL
);
/* Databases made by an earlier version: add the new columns. */
IF COL_LENGTH(N'dbo.Users', N'SecurityStamp') IS NULL
  ALTER TABLE dbo.Users ADD SecurityStamp NVARCHAR(64) NOT NULL CONSTRAINT DF_Users_SecurityStamp DEFAULT (REPLACE(CONVERT(NVARCHAR(36), NEWID()), '-', '')) WITH VALUES;
IF COL_LENGTH(N'dbo.Users', N'FailedLogins') IS NULL
  ALTER TABLE dbo.Users ADD FailedLogins INT NOT NULL CONSTRAINT DF_Users_FailedLogins DEFAULT (0) WITH VALUES;
IF COL_LENGTH(N'dbo.Users', N'LockoutEnd') IS NULL
  ALTER TABLE dbo.Users ADD LockoutEnd DATETIME2(0) NULL;

/* Licensed companies (from the Ministry's lists, added by the admin): the licence check looks here. */
IF OBJECT_ID(N'dbo.LicensedCompanies', N'U') IS NULL
CREATE TABLE dbo.LicensedCompanies (
  Id            INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_LicensedCompanies PRIMARY KEY,
  LicenseNumber NVARCHAR(40)  NOT NULL CONSTRAINT UQ_LicensedCompanies_Number UNIQUE,
  NameAr        NVARCHAR(150) NOT NULL,
  NameEn        NVARCHAR(150) NULL,
  Kind          NVARCHAR(20)  NOT NULL CONSTRAINT CK_LicensedCompanies_Kind CHECK (Kind IN (N'umrah', N'hajj', N'foreign_agent')),
  Source        NVARCHAR(300) NULL,
  AddedAt       DATETIME2(0)  NOT NULL CONSTRAINT DF_LicensedCompanies_Added DEFAULT (SYSUTCDATETIME())
);

IF OBJECT_ID(N'dbo.Agencies', N'U') IS NULL
CREATE TABLE dbo.Agencies (
  Id               INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Agencies PRIMARY KEY,
  OwnerUserId      INT           NOT NULL CONSTRAINT FK_Agencies_Users REFERENCES dbo.Users (Id) CONSTRAINT UQ_Agencies_Owner UNIQUE,
  NameAr           NVARCHAR(150) NOT NULL,
  NameEn           NVARCHAR(150) NULL,
  LicenseNumber    NVARCHAR(40)  NOT NULL,
  CrNumber         NVARCHAR(40)  NULL,
  LicenseStatus    NVARCHAR(10)  NOT NULL CONSTRAINT DF_Agencies_Status DEFAULT (N'Pending') CONSTRAINT CK_Agencies_Status CHECK (LicenseStatus IN (N'Pending', N'Verified', N'Rejected')),
  LicenseCheckedAt DATETIME2(0)  NULL,
  VerifiedByUserId INT           NULL CONSTRAINT FK_Agencies_Verifier REFERENCES dbo.Users (Id),
  GuideWhatsApp    NVARCHAR(15)  NULL CONSTRAINT CK_Agencies_Guide CHECK (GuideWhatsApp IS NULL OR GuideWhatsApp NOT LIKE N'%[^0-9]%'),
  BookingWhatsApp  NVARCHAR(15)  NULL CONSTRAINT CK_Agencies_Booking CHECK (BookingWhatsApp IS NULL OR BookingWhatsApp NOT LIKE N'%[^0-9]%'),
  BookingUrl       NVARCHAR(500) NULL CONSTRAINT CK_Agencies_BookingUrl CHECK (BookingUrl IS NULL OR BookingUrl LIKE N'https://%'),
  CreatedAt        DATETIME2(0)  NOT NULL CONSTRAINT DF_Agencies_Created DEFAULT (SYSUTCDATETIME())
);

/* ---------- agency trips (campaigns) ---------- */
IF OBJECT_ID(N'dbo.AgencyTrips', N'U') IS NULL
CREATE TABLE dbo.AgencyTrips (
  Id                  INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_AgencyTrips PRIMARY KEY,
  AgencyId            INT           NOT NULL CONSTRAINT FK_AgencyTrips_Agencies REFERENCES dbo.Agencies (Id),
  -- Random id of the public link /t/{PublicId}: not guessable, carries nothing else.
  PublicId            CHAR(24)      NOT NULL CONSTRAINT UQ_AgencyTrips_PublicId UNIQUE,
  Title               NVARCHAR(150) NOT NULL,
  HotelName           NVARCHAR(150) NOT NULL,
  HotelLat            FLOAT         NOT NULL,
  HotelLng            FLOAT         NOT NULL,
  StartDate           DATE          NOT NULL,
  EndDate             DATE          NOT NULL,
  -- Join code made by the admin, from the organization's name, and the welcome message joiners see.
  JoinCode            NVARCHAR(40)  NULL,
  WelcomeMessage      NVARCHAR(500) NULL,
  CodeCreatedByUserId INT           NULL CONSTRAINT FK_AgencyTrips_CodeBy REFERENCES dbo.Users (Id),
  CodeCreatedAt       DATETIME2(0)  NULL,
  CreatedAt           DATETIME2(0)  NOT NULL CONSTRAINT DF_AgencyTrips_Created DEFAULT (SYSUTCDATETIME()),
  CONSTRAINT CK_AgencyTrips_Dates CHECK (EndDate >= StartDate AND DATEDIFF(DAY, StartDate, EndDate) < 7)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_AgencyTrips_JoinCode')
CREATE UNIQUE INDEX UX_AgencyTrips_JoinCode ON dbo.AgencyTrips (JoinCode) WHERE JoinCode IS NOT NULL;

IF OBJECT_ID(N'dbo.LockedEvents', N'U') IS NULL
CREATE TABLE dbo.LockedEvents (
  Id          INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_LockedEvents PRIMARY KEY,
  TripId      INT           NOT NULL CONSTRAINT FK_LockedEvents_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  EventDate   DATE          NOT NULL,
  StartMinute INT           NOT NULL CONSTRAINT CK_LockedEvents_Start CHECK (StartMinute BETWEEN 0 AND 1439),
  EndMinute   INT           NOT NULL CONSTRAINT CK_LockedEvents_End CHECK (EndMinute BETWEEN 1 AND 1440),
  EventType   NVARCHAR(12)  NOT NULL CONSTRAINT CK_LockedEvents_Type CHECK (EventType IN (N'bus', N'group_visit', N'travel', N'other')),
  Note        NVARCHAR(120) NOT NULL CONSTRAINT DF_LockedEvents_Note DEFAULT (N''),
  CONSTRAINT CK_LockedEvents_Order CHECK (EndMinute > StartMinute)
);

IF OBJECT_ID(N'dbo.LockedEventPlaces', N'U') IS NULL
CREATE TABLE dbo.LockedEventPlaces (
  EventId INT          NOT NULL CONSTRAINT FK_LockedEventPlaces_Events REFERENCES dbo.LockedEvents (Id) ON DELETE CASCADE,
  PlaceId NVARCHAR(80) NOT NULL CONSTRAINT FK_LockedEventPlaces_Places REFERENCES dbo.Places (Id),
  CONSTRAINT PK_LockedEventPlaces PRIMARY KEY (EventId, PlaceId)
);

/* Places outside RIFLO's list: a name and a point on the map, given by the agency. */
IF OBJECT_ID(N'dbo.LockedEventCustomPlaces', N'U') IS NULL
CREATE TABLE dbo.LockedEventCustomPlaces (
  Id      INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_LockedEventCustomPlaces PRIMARY KEY,
  EventId INT          NOT NULL CONSTRAINT FK_LockedEventCustom_Events REFERENCES dbo.LockedEvents (Id) ON DELETE CASCADE,
  Name    NVARCHAR(80) NOT NULL,
  Lat     FLOAT        NOT NULL CONSTRAINT CK_LockedEventCustom_Lat CHECK (Lat BETWEEN -90 AND 90),
  Lng     FLOAT        NOT NULL CONSTRAINT CK_LockedEventCustom_Lng CHECK (Lng BETWEEN -180 AND 180)
);

IF OBJECT_ID(N'dbo.Buses', N'U') IS NULL
CREATE TABLE dbo.Buses (
  Id          INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Buses PRIMARY KEY,
  TripId      INT          NOT NULL CONSTRAINT FK_Buses_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  Name        NVARCHAR(60) NOT NULL,
  PlateNumber NVARCHAR(20) NULL,
  Capacity    INT          NOT NULL CONSTRAINT CK_Buses_Capacity CHECK (Capacity BETWEEN 1 AND 100),
  DriverName  NVARCHAR(80) NULL,
  DriverPhone NVARCHAR(20) NULL
);

/* Pilgrims who joined a campaign with its code. BusId: the bus they ride (set by the agency). */
IF OBJECT_ID(N'dbo.TripMembers', N'U') IS NULL
CREATE TABLE dbo.TripMembers (
  Id       INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TripMembers PRIMARY KEY,
  TripId   INT          NOT NULL CONSTRAINT FK_TripMembers_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  -- A rider with an account (UserId), or a guest who joined with the code and a display name only (GuestName).
  UserId    INT          NULL CONSTRAINT FK_TripMembers_Users REFERENCES dbo.Users (Id),
  GuestName NVARCHAR(80) NULL,
  BusId     INT          NULL CONSTRAINT FK_TripMembers_Buses REFERENCES dbo.Buses (Id),
  Status    NVARCHAR(10) NOT NULL CONSTRAINT DF_TripMembers_Status DEFAULT (N'Active') CONSTRAINT CK_TripMembers_Status CHECK (Status IN (N'Active', N'Removed')),
  JoinedAt  DATETIME2(0) NOT NULL CONSTRAINT DF_TripMembers_Joined DEFAULT (SYSUTCDATETIME()),
  CONSTRAINT CK_TripMembers_Who CHECK (UserId IS NOT NULL OR GuestName IS NOT NULL)
);

/* Counter: what happened on a campaign, per day. No user, device or address. */
IF OBJECT_ID(N'dbo.AgencyTripEvents', N'U') IS NULL
CREATE TABLE dbo.AgencyTripEvents (
  Id        BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_AgencyTripEvents PRIMARY KEY,
  TripId    INT          NOT NULL CONSTRAINT FK_AgencyTripEvents_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  EventType NVARCHAR(30) NOT NULL CONSTRAINT CK_AgencyTripEvents_Type CHECK (EventType IN (N'link_opened', N'plan_created', N'plan_opened_on_visit_day', N'join_clicked', N'joined')),
  EventDate DATE         NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AgencyTripEvents_Trip')
CREATE INDEX IX_AgencyTripEvents_Trip ON dbo.AgencyTripEvents (TripId, EventType);

/* ---------- trip-creation codes: a campaign creates a trip only with a code the admin issued ---------- */
-- Only a SHA-256 hash of each code is stored (the admin sees the code once, when it is made), with its last 4 characters
-- to tell codes apart. One code = one trip. AgencyId set: only that campaign may use it.
IF OBJECT_ID(N'dbo.TripCreationCodes', N'U') IS NULL
CREATE TABLE dbo.TripCreationCodes (
  Id              INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TripCreationCodes PRIMARY KEY,
  CodeHash        CHAR(64)      NOT NULL CONSTRAINT UQ_TripCreationCodes_Hash UNIQUE,
  Hint            NVARCHAR(4)   NOT NULL,
  AgencyId        INT           NULL CONSTRAINT FK_TripCreationCodes_Agency REFERENCES dbo.Agencies (Id),
  Note            NVARCHAR(200) NULL,
  CreatedByUserId INT           NOT NULL CONSTRAINT FK_TripCreationCodes_By REFERENCES dbo.Users (Id),
  CreatedAt       DATETIME2(0)  NOT NULL CONSTRAINT DF_TripCreationCodes_Created DEFAULT (SYSUTCDATETIME()),
  ExpiresAt       DATETIME2(0)  NULL,
  UsedAt          DATETIME2(0)  NULL,
  UsedByAgencyId  INT           NULL CONSTRAINT FK_TripCreationCodes_UsedBy REFERENCES dbo.Agencies (Id),
  UsedTripId      INT           NULL CONSTRAINT FK_TripCreationCodes_Trip REFERENCES dbo.AgencyTrips (Id) ON DELETE SET NULL,
  RevokedAt       DATETIME2(0)  NULL
);

/* ---------- pilgrims' own plans ---------- */
IF OBJECT_ID(N'dbo.PilgrimPlans', N'U') IS NULL
CREATE TABLE dbo.PilgrimPlans (
  Id             INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_PilgrimPlans PRIMARY KEY,
  -- The plan's owner: an account (UserId) or a guest rider (MemberId).
  UserId         INT           NULL CONSTRAINT FK_PilgrimPlans_Users REFERENCES dbo.Users (Id),
  MemberId       INT           NULL CONSTRAINT FK_PilgrimPlans_Members REFERENCES dbo.TripMembers (Id),
  AgencyTripId   INT           NULL CONSTRAINT FK_PilgrimPlans_AgencyTrips REFERENCES dbo.AgencyTrips (Id),
  Title          NVARCHAR(120) NOT NULL,
  CityId         NVARCHAR(40)  NOT NULL CONSTRAINT FK_PilgrimPlans_Cities REFERENCES dbo.Cities (Id),
  StartDate      DATE          NOT NULL,
  EndDate        DATE          NOT NULL,
  Travellers     INT           NOT NULL CONSTRAINT CK_PilgrimPlans_Travellers CHECK (Travellers BETWEEN 1 AND 20),
  Interests      NVARCHAR(100) NOT NULL,
  RelaxedPace    BIT           NOT NULL CONSTRAINT DF_PilgrimPlans_Relaxed DEFAULT (0),
  Transport      NVARCHAR(5)   NOT NULL CONSTRAINT DF_PilgrimPlans_Transport DEFAULT (N'auto') CONSTRAINT CK_PilgrimPlans_Transport CHECK (Transport IN (N'walk', N'taxi', N'auto')),
  StartAfterFajr BIT           NOT NULL CONSTRAINT DF_PilgrimPlans_Fajr DEFAULT (0),
  RestAfterDhuhr INT           NULL CONSTRAINT CK_PilgrimPlans_Rest CHECK (RestAfterDhuhr IS NULL OR RestAfterDhuhr BETWEEN 30 AND 240),
  FirstDayStart  INT           NULL,
  LastDayEnd     INT           NULL,
  StartLat       FLOAT         NULL,
  StartLng       FLOAT         NULL,
  StartLabel     NVARCHAR(80)  NULL,
  RawdahDate     DATE          NULL,
  RawdahStart    INT           NULL,
  RawdahEnd      INT           NULL,
  CreatedAt      DATETIME2(0)  NOT NULL CONSTRAINT DF_PilgrimPlans_Created DEFAULT (SYSUTCDATETIME()),
  UpdatedAt      DATETIME2(0)  NOT NULL CONSTRAINT DF_PilgrimPlans_Updated DEFAULT (SYSUTCDATETIME()),
  CONSTRAINT CK_PilgrimPlans_Owner CHECK (UserId IS NOT NULL OR MemberId IS NOT NULL),
  CONSTRAINT CK_PilgrimPlans_Dates CHECK (EndDate >= StartDate AND DATEDIFF(DAY, StartDate, EndDate) < 7),
  CONSTRAINT CK_PilgrimPlans_Rawdah CHECK ((RawdahDate IS NULL AND RawdahStart IS NULL AND RawdahEnd IS NULL) OR (RawdahDate IS NOT NULL AND RawdahStart IS NOT NULL AND RawdahEnd IS NOT NULL AND RawdahStart < RawdahEnd))
);

IF OBJECT_ID(N'dbo.PlanStops', N'U') IS NULL
CREATE TABLE dbo.PlanStops (
  PlanId   INT          NOT NULL CONSTRAINT FK_PlanStops_Plans REFERENCES dbo.PilgrimPlans (Id) ON DELETE CASCADE,
  DayIndex INT          NOT NULL CONSTRAINT CK_PlanStops_Day CHECK (DayIndex BETWEEN 0 AND 6),
  Position INT          NOT NULL,
  PlaceId  NVARCHAR(80) NOT NULL CONSTRAINT FK_PlanStops_Places REFERENCES dbo.Places (Id),
  CONSTRAINT PK_PlanStops PRIMARY KEY (PlanId, DayIndex, Position)
);


/* ---------- field operations and bookings (v2) ---------- */
-- Trips the admin allows a verified campaign to create without asking for a code each time (0 = codes only).
IF COL_LENGTH(N'dbo.Agencies', N'TripAllowance') IS NULL
  ALTER TABLE dbo.Agencies ADD TripAllowance INT NOT NULL CONSTRAINT DF_Agencies_TripAllowance DEFAULT (0) WITH VALUES;
-- The rider's hotel room, set by the campaign (shown to that rider only).
IF COL_LENGTH(N'dbo.TripMembers', N'RoomNumber') IS NULL
  ALTER TABLE dbo.TripMembers ADD RoomNumber NVARCHAR(20) NULL;

/* A booking request from the campaign page: kept so the campaign can follow it up and count what RIFLO brought. */
IF OBJECT_ID(N'dbo.BookingRequests', N'U') IS NULL
CREATE TABLE dbo.BookingRequests (
  Id         INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_BookingRequests PRIMARY KEY,
  TripId     INT           NOT NULL CONSTRAINT FK_BookingRequests_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  UserId     INT           NULL CONSTRAINT FK_BookingRequests_Users REFERENCES dbo.Users (Id),
  Name       NVARCHAR(80)  NOT NULL,
  Phone      NVARCHAR(20)  NULL,
  People     INT           NOT NULL CONSTRAINT CK_BookingRequests_People CHECK (People BETWEEN 1 AND 50),
  Note       NVARCHAR(300) NULL,
  Status     NVARCHAR(12)  NOT NULL CONSTRAINT DF_BookingRequests_Status DEFAULT (N'New')
             CONSTRAINT CK_BookingRequests_Status CHECK (Status IN (N'New', N'Contacted', N'Confirmed', N'Declined')),
  CreatedAt  DATETIME2(0)  NOT NULL CONSTRAINT DF_BookingRequests_Created DEFAULT (SYSUTCDATETIME()),
  UpdatedAt  DATETIME2(0)  NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_BookingRequests_Trip')
CREATE INDEX IX_BookingRequests_Trip ON dbo.BookingRequests (TripId, Status);

/* Notices from the campaign to its riders: a new meeting point, a changed time, anything urgent. */
IF OBJECT_ID(N'dbo.TripNotices', N'U') IS NULL
CREATE TABLE dbo.TripNotices (
  Id              INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TripNotices PRIMARY KEY,
  TripId          INT           NOT NULL CONSTRAINT FK_TripNotices_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  Kind            NVARCHAR(12)  NOT NULL CONSTRAINT CK_TripNotices_Kind CHECK (Kind IN (N'general', N'meeting', N'time', N'urgent')),
  Text            NVARCHAR(300) NOT NULL,
  CreatedByUserId INT           NOT NULL CONSTRAINT FK_TripNotices_Users REFERENCES dbo.Users (Id),
  CreatedAt       DATETIME2(0)  NOT NULL CONSTRAINT DF_TripNotices_Created DEFAULT (SYSUTCDATETIME())
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TripNotices_Trip')
CREATE INDEX IX_TripNotices_Trip ON dbo.TripNotices (TripId, CreatedAt DESC);

/* Bus boarding: the guide ticks each rider who got on, per day and leg (go / back). */
IF OBJECT_ID(N'dbo.BoardingChecks', N'U') IS NULL
CREATE TABLE dbo.BoardingChecks (
  Id              INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_BoardingChecks PRIMARY KEY,
  TripId          INT          NOT NULL CONSTRAINT FK_BoardingChecks_Trips REFERENCES dbo.AgencyTrips (Id) ON DELETE CASCADE,
  MemberId        INT          NOT NULL CONSTRAINT FK_BoardingChecks_Members REFERENCES dbo.TripMembers (Id),
  CheckDate       DATE         NOT NULL,
  Leg             NVARCHAR(6)  NOT NULL CONSTRAINT CK_BoardingChecks_Leg CHECK (Leg IN (N'go', N'back')),
  CheckedAt       DATETIME2(0) NOT NULL CONSTRAINT DF_BoardingChecks_At DEFAULT (SYSUTCDATETIME()),
  CheckedByUserId INT          NOT NULL CONSTRAINT FK_BoardingChecks_Users REFERENCES dbo.Users (Id),
  CONSTRAINT UQ_BoardingChecks UNIQUE (MemberId, CheckDate, Leg)
);

/* ---------- guests (v3): a pilgrim joins with the join code and a name, no account ---------- */
-- Databases made before v3: riders and plans may now belong to a guest rider instead of an account.
IF COL_LENGTH(N'dbo.TripMembers', N'GuestName') IS NULL
BEGIN
  ALTER TABLE dbo.TripMembers DROP CONSTRAINT UQ_TripMembers;
  ALTER TABLE dbo.TripMembers DROP CONSTRAINT FK_TripMembers_Users;
  ALTER TABLE dbo.TripMembers ALTER COLUMN UserId INT NULL;
  ALTER TABLE dbo.TripMembers ADD CONSTRAINT FK_TripMembers_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id);
  ALTER TABLE dbo.TripMembers ADD GuestName NVARCHAR(80) NULL;
  EXEC (N'ALTER TABLE dbo.TripMembers ADD CONSTRAINT CK_TripMembers_Who CHECK (UserId IS NOT NULL OR GuestName IS NOT NULL);');
END;
-- one membership per account and trip (guests have no account, so the rule is only for accounts)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_TripMembers_User')
  EXEC (N'CREATE UNIQUE INDEX UX_TripMembers_User ON dbo.TripMembers (TripId, UserId) WHERE UserId IS NOT NULL;');
IF COL_LENGTH(N'dbo.PilgrimPlans', N'MemberId') IS NULL
BEGIN
  ALTER TABLE dbo.PilgrimPlans DROP CONSTRAINT FK_PilgrimPlans_Users;
  ALTER TABLE dbo.PilgrimPlans ALTER COLUMN UserId INT NULL;
  ALTER TABLE dbo.PilgrimPlans ADD CONSTRAINT FK_PilgrimPlans_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id);
  ALTER TABLE dbo.PilgrimPlans ADD MemberId INT NULL CONSTRAINT FK_PilgrimPlans_Members REFERENCES dbo.TripMembers (Id);
  EXEC (N'ALTER TABLE dbo.PilgrimPlans ADD CONSTRAINT CK_PilgrimPlans_Owner CHECK (UserId IS NOT NULL OR MemberId IS NOT NULL);');
END;

/* A guest's key: a long random token kept on the phone (cookie) and in the personal link; only its SHA-256 hash is stored.
   Revoked when the campaign issues a new link; useless once the rider is removed or the trip is over (+7 days). */
IF OBJECT_ID(N'dbo.GuestTokens', N'U') IS NULL
CREATE TABLE dbo.GuestTokens (
  Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_GuestTokens PRIMARY KEY,
  MemberId  INT          NOT NULL CONSTRAINT FK_GuestTokens_Members REFERENCES dbo.TripMembers (Id) ON DELETE CASCADE,
  TokenHash CHAR(64)     NOT NULL CONSTRAINT UQ_GuestTokens_Hash UNIQUE,
  CreatedAt DATETIME2(0) NOT NULL CONSTRAINT DF_GuestTokens_Created DEFAULT (SYSUTCDATETIME()),
  RevokedAt DATETIME2(0) NULL
);

COMMIT TRANSACTION;

/* ===================== Data: Madinah places (RIFLO v3.1) ===================== */

/*
  RIFLO — content for SQL Server 2019 / 2022: the city and the Madinah catalogue (RIFLO database v3.1, verified
  2026-11-20, plus sourced additions). Generated by tools/Riflo.SeedGen; 42 places,
  35 published. One batch, no GO. Safe to run twice: existing rows are left as they are.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.Cities WHERE Id = N'madinah')
  INSERT INTO dbo.Cities (Id, NameAr, Lat, Lng, TimeZone, Active) VALUES (N'madinah', N'المدينة المنورة', 24.4672, 39.6112, N'Asia/Riyadh', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'prophets-mosque')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'prophets-mosque', N'madinah', N'المسجد النبوي الشريف', N'ثاني أقدس المساجد في الإسلام بناه النبي محمد ﷺ، ويضم الروضة الشريفة والحجرة النبوية.', N'religious', 24.4672, 39.6111, 120, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'alharamain.gov.sa، Google Maps', '2026-11-20', N'any', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين. دخول غير المسلمين مقصور على الساحات الخارجية والمحيط الخارجي وفق الأنظمة.', N'published', 0, N'ChIJFUyNcqq_vRURL4656KnMyTk');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'prophets-mosque' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'prophets-mosque', 'en', N'The Prophet''s Mosque', N'The second holiest mosque in Islam, built by the Prophet Muhammad ﷺ; it holds the Noble Rawdah and the Prophet''s Chamber.', N'Modest dress, a low voice, and respect for prayer times and worshippers. Non-Muslim visitors are limited to the outer courtyards and surroundings, as regulated.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'prophets-mosque' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'prophets-mosque', 'ur', N'مسجدِ نبوی', N'اسلام کی دوسری مقدس ترین مسجد، جسے نبی کریم ﷺ نے تعمیر فرمایا؛ اس میں روضۂ شریفہ اور حجرۂ مبارکہ ہیں۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔ غیر مسلموں کا داخلہ قواعد کے مطابق بیرونی صحنوں اور اطراف تک محدود ہے۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'prophets-mosque' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'prophets-mosque', 'id', N'Masjid Nabawi', N'Masjid tersuci kedua dalam Islam, dibangun oleh Nabi Muhammad ﷺ; di dalamnya terdapat Raudhah dan Kamar Nabi.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah. Pengunjung non-Muslim terbatas di pelataran luar dan sekitarnya, sesuai peraturan.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'quba')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'quba', N'madinah', N'مسجد قباء', N'أول مسجد أسس في الإسلام، يرتبط بالمسجد النبوي عبر ممشى جادة قباء.', N'religious', 24.4392, 39.6173, 60, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'moia.gov.sa، Google Maps', '2026-11-20', N'morning', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين. دخول المسجد للمسلمين؛ الساحات والممشى متاحة للزوار.', N'published', 0, N'ChIJVamqs4S_vRURTvpFL0MLx2g');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'quba' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'quba', 'en', N'Quba Mosque', N'The first mosque founded in Islam, linked to the Prophet''s Mosque by the Quba walkway.', N'Modest dress, a low voice, and respect for prayer times and worshippers. The mosque is open to Muslims; the courtyards and the walkway are open to all visitors.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'quba' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'quba', 'ur', N'مسجدِ قباء', N'اسلام میں قائم ہونے والی پہلی مسجد، جو قباء واک وے کے ذریعے مسجدِ نبوی سے ملتی ہے۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔ مسجد میں داخلہ مسلمانوں کے لیے ہے؛ صحن اور واک وے سب زائرین کے لیے کھلے ہیں۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'quba' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'quba', 'id', N'Masjid Quba', N'Masjid pertama yang didirikan dalam Islam, terhubung dengan Masjid Nabawi melalui jalur pejalan kaki Quba.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah. Masjid untuk umat Muslim; pelataran dan jalur pejalan kaki terbuka untuk semua pengunjung.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'archers-hill-jabal-ar-rumah')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'archers-hill-jabal-ar-rumah', N'madinah', N'جبل الرماة (جبل عينين)', N'تل صخري تاريخي في ساحة معركة أحد تمركز عليه الرماة بأمر النبي ﷺ، يطل على مقبرة شهداء أحد وجبل أحد.', N'history', 24.5015, 39.6119, 40, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'any', N'الصعود متاح عبر الدرج المخصص للزوار مع الالتزام بعدم التسلق العشوائي للحفاظ على الموقع.', N'published', 0, N'ChIJNzsfPH2-vRUR0lOO4Axgw4k');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'archers-hill-jabal-ar-rumah' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'archers-hill-jabal-ar-rumah', 'en', N'Archers'' Hill (Jabal ar-Rumah)', N'A rocky hill on the Uhud battlefield where the archers were posted by the Prophet''s ﷺ order; it overlooks the Uhud Martyrs Cemetery and Mount Uhud.', N'Climb by the visitors'' stairs only; do not climb elsewhere, to protect the site.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'archers-hill-jabal-ar-rumah' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'archers-hill-jabal-ar-rumah', 'ur', N'جبلِ رُماۃ (جبلِ عینین)', N'میدانِ احد کی ایک چٹانی پہاڑی جہاں نبی کریم ﷺ کے حکم سے تیر انداز تعینات تھے؛ یہاں سے شہدائے احد کا قبرستان اور جبلِ احد نظر آتے ہیں۔', N'صرف زائرین کے لیے بنی سیڑھیوں سے اوپر جائیں؛ جگہ کی حفاظت کے لیے کہیں اور سے نہ چڑھیں۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'archers-hill-jabal-ar-rumah' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'archers-hill-jabal-ar-rumah', 'id', N'Bukit Pemanah (Jabal ar-Rumah)', N'Bukit berbatu di medan Perang Uhud tempat para pemanah ditempatkan atas perintah Nabi ﷺ; menghadap Makam Syuhada Uhud dan Gunung Uhud.', N'Naik hanya lewat tangga khusus pengunjung; jangan memanjat sembarangan demi menjaga situs.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'uhud')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'uhud', N'madinah', N'مقبرة شهداء أحد', N'موقع دفن شهداء غزوة أحد رضوان الله عليهم وفي مقدمتهم حمزة بن عبدالمطلب رضي الله عنه.', N'history', 24.5023, 39.6126, 25, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'any', N'المقبرة مسوّرة بسياج زجاجي وتُزار للسلام والدعاء من الخارج وفق الضوابط الشرعية والتنظيمية.', N'published', 1, N'ChIJNV83dX2-vRUR2ohgbOv73t4');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'uhud' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'uhud', 'en', N'Uhud Martyrs Cemetery', N'The burial place of the martyrs of the Battle of Uhud, foremost among them Hamzah ibn Abd al-Muttalib, may Allah be pleased with them.', N'The cemetery is enclosed by a glass fence; it is visited from outside, to greet and supplicate, following religious and official guidelines.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'uhud' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'uhud', 'ur', N'شہدائے احد کا قبرستان', N'غزوۂ احد کے شہداء کی آرام گاہ، جن میں سرِفہرست حضرت حمزہ بن عبدالمطلب رضی اللہ عنہ ہیں۔', N'قبرستان شیشے کی باڑ سے گھرا ہے؛ شرعی اور انتظامی ضوابط کے مطابق باہر سے سلام اور دعا کے لیے زیارت کی جاتی ہے۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'uhud' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'uhud', 'id', N'Makam Syuhada Uhud', N'Tempat dimakamkannya para syuhada Perang Uhud, yang terdepan di antara mereka Hamzah bin Abdul Muthalib radhiyallahu ''anhu.', N'Makam dikelilingi pagar kaca; diziarahi dari luar untuk salam dan doa, sesuai ketentuan syariat dan peraturan.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'qiblatayn')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'qiblatayn', N'madinah', N'مسجد القبلتين', N'المسجد التاريخي الذي نزل فيه الوحي بتحويل القبلة من بيت المقدس إلى الكعبة المشرفة.', N'religious', 24.4842, 39.5786, 35, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'heritage.moc.gov.sa، Google Maps', '2026-11-20', N'any', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين. دخول قاعة الصلاة للمسلمين.', N'published', 0, N'ChIJuVCjmde-vRURPporyViUQdo');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qiblatayn' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qiblatayn', 'en', N'Masjid al-Qiblatayn', N'The historic mosque where the revelation came to change the qiblah from Jerusalem to the Kaaba.', N'Modest dress, a low voice, and respect for prayer times and worshippers. The prayer hall is open to Muslims.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qiblatayn' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qiblatayn', 'ur', N'مسجدِ قبلتین', N'وہ تاریخی مسجد جہاں قبلہ بیت المقدس سے کعبہ مشرفہ کی طرف بدلنے کی وحی نازل ہوئی۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔ نماز ہال مسلمانوں کے لیے ہے۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qiblatayn' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qiblatayn', 'id', N'Masjid Qiblatain', N'Masjid bersejarah tempat turunnya wahyu perpindahan kiblat dari Baitul Maqdis ke Ka''bah.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah. Ruang salat untuk umat Muslim.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'urwah-bin-al-zubayr-palace')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'urwah-bin-al-zubayr-palace', N'madinah', N'قصر عروة بن الزبير', N'قصر أثري تاريخي على ضفاف وادي العقيق يعود للقرن الأول الهجري، تم ترميمه وإعادة تأهيله للزوار.', N'history', 24.4488, 39.5752, 45, 0, N'يوميًا 17:00–23:00', 1020, 1380, NULL, NULL, NULL, N'visitsaudi.com، Google Maps', '2026-11-20', N'evening', NULL, N'published', 0, N'ChIJ4xAm0Vq_vRURqd3GFYzY2fg');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'urwah-bin-al-zubayr-palace' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'urwah-bin-al-zubayr-palace', 'en', N'Urwah bin Al-Zubayr Palace', N'An archaeological palace on the banks of Wadi al-Aqiq from the first century AH, restored and opened to visitors.', NULL, N'Daily 17:00–23:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'urwah-bin-al-zubayr-palace' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'urwah-bin-al-zubayr-palace', 'ur', N'قصرِ عروہ بن زبیر', N'وادیٔ عقیق کے کنارے پہلی صدی ہجری کا ایک تاریخی محل، جسے مرمت کر کے زائرین کے لیے کھولا گیا ہے۔', NULL, N'روزانہ 17:00–23:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'urwah-bin-al-zubayr-palace' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'urwah-bin-al-zubayr-palace', 'id', N'Istana Urwah bin Az-Zubair', N'Istana kuno di tepi Wadi Al-Aqiq dari abad pertama Hijriah, telah dipugar dan dibuka untuk pengunjung.', NULL, N'Setiap hari 17:00–23:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'al-mustadhall-orchard-athq-well')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'al-mustadhall-orchard-athq-well', N'madinah', N'بستان المستظل وبئر عذق', N'بستان نخيل تاريخي بجوار مسجد قباء يضم بئر عذق التي ارتبطت بهجرة النبي ﷺ إلى المدينة المنورة.', N'history', 24.4375, 39.6165, 45, NULL, N'السبت–الخميس: 05:00–13:20، 16:30–23:20؛ الجمعة: 05:00–13:00، 16:30–23:20', 300, 800, NULL, N'300-800|300-800|300-800|300-800|300-800|300-780|300-800', NULL, N'alsirah.sa', '2026-11-20', N'any', NULL, N'review', 0, N'ChIJGT11g4S_vRURxpYoelAcA2w');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-mustadhall-orchard-athq-well' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-mustadhall-orchard-athq-well', 'en', N'Al-Mustadhall Orchard & Athq Well', N'A historic palm orchard next to Quba Mosque, with the Athq Well, linked to the Prophet''s ﷺ migration to Madinah.', NULL, N'Sat–Thu: 05:00–13:20, 16:30–23:20; Fri: 05:00–13:00, 16:30–23:20');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-mustadhall-orchard-athq-well' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-mustadhall-orchard-athq-well', 'ur', N'بستانِ مستظل اور بئرِ عذق', N'مسجدِ قباء کے ساتھ کھجوروں کا تاریخی باغ، جس میں بئرِ عذق ہے جس کا تعلق نبی کریم ﷺ کی ہجرتِ مدینہ سے ہے۔', NULL, N'ہفتہ–جمعرات: 05:00–13:20، 16:30–23:20؛ جمعہ: 05:00–13:00، 16:30–23:20');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-mustadhall-orchard-athq-well' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-mustadhall-orchard-athq-well', 'id', N'Kebun Al-Mustadhall dan Sumur Adzq', N'Kebun kurma bersejarah di sebelah Masjid Quba, dengan Sumur Adzq yang terkait dengan hijrah Nabi ﷺ ke Madinah.', NULL, N'Sab–Kam: 05:00–13:20, 16:30–23:20; Jum: 05:00–13:00, 16:30–23:20');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'seven-mosques')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'seven-mosques', N'madinah', N'المساجد السبعة التاريخية (منطقة الخندق)', N'مجموعة مساجد تاريخية عند السفح الغربي لجبل سلع ارتبطت بمواقع مرابطة النبي ﷺ وأصحابه في غزوة الخندق، أبرزها مسجد الفتح.', N'history', 24.4775, 39.596, 40, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'heritage.moc.gov.sa، Google Maps', '2026-11-20', N'any', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين. الساحات الخارجية مفتوحة دائماً؛ مسجد الفتح يقع في مستوى مرتفع يتطلب صعود درج.', N'published', 0, N'ChIJ84efc-K-vRUR2h2Z_b1UFOQ');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'seven-mosques' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'seven-mosques', 'en', N'The Seven Mosques (Al-Khandaq)', N'A group of historic mosques at the western foot of Mount Sal'', at the positions held by the Prophet ﷺ and his Companions in the Battle of the Trench; the best known is Al-Fath Mosque.', N'Modest dress, a low voice, and respect for prayer times and worshippers. The outer courtyards are always open; Al-Fath Mosque is on higher ground and needs a climb up stairs.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'seven-mosques' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'seven-mosques', 'ur', N'مساجدِ سبعہ (خندق)', N'جبلِ سلع کے مغربی دامن میں تاریخی مساجد کا مجموعہ، جو غزوۂ خندق میں نبی کریم ﷺ اور صحابہ کے مورچوں کی جگہوں پر ہیں؛ ان میں سب سے مشہور مسجدِ فتح ہے۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔ بیرونی صحن ہمیشہ کھلے رہتے ہیں؛ مسجدِ فتح اونچائی پر ہے اور سیڑھیاں چڑھنی پڑتی ہیں۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'seven-mosques' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'seven-mosques', 'id', N'Masjid Tujuh (Khandaq)', N'Kumpulan masjid bersejarah di kaki barat Gunung Sal'', di posisi yang ditempati Nabi ﷺ dan para sahabat dalam Perang Khandaq; yang paling terkenal adalah Masjid Al-Fath.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah. Pelataran luar selalu terbuka; Masjid Al-Fath berada di tempat tinggi dan perlu menaiki tangga.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'ghamama')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'ghamama', N'madinah', N'مسجد الغمامة التاريخي', N'مسجد تاريخي جنوب غرب المسجد النبوي يُعد الموضع الذي صلى فيه النبي ﷺ صلاة العيد وصلاة الاستسقاء، مبني من الحجارة البازلتية السوداء.', N'religious', 24.4658, 39.6075, 25, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'heritage.moc.gov.sa، Google Maps', '2026-11-20', N'any', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين. الساحات المحيطة مفتوحة للجميع؛ قاعة الصلاة مخصصة للمسلمين.', N'published', 0, N'ChIJJSqqWAa_vRURViqW1ezAeok');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ghamama' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ghamama', 'en', N'Al-Ghamamah Mosque', N'A historic mosque south-west of the Prophet''s Mosque, taken to be where the Prophet ﷺ prayed the Eid prayer and the prayer for rain; built of black basalt stone.', N'Modest dress, a low voice, and respect for prayer times and worshippers. The surrounding courtyards are open to all; the prayer hall is for Muslims.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ghamama' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ghamama', 'ur', N'مسجدِ غمامہ', N'مسجدِ نبوی کے جنوب مغرب میں ایک تاریخی مسجد، جسے وہ مقام مانا جاتا ہے جہاں نبی کریم ﷺ نے نمازِ عید اور نمازِ استسقاء ادا فرمائی؛ سیاہ بسالٹ پتھر سے بنی ہے۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔ اطراف کے صحن سب کے لیے کھلے ہیں؛ نماز ہال مسلمانوں کے لیے ہے۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ghamama' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ghamama', 'id', N'Masjid Ghamamah', N'Masjid bersejarah di barat daya Masjid Nabawi, diyakini sebagai tempat Nabi ﷺ salat Id dan salat istisqa; dibangun dari batu basal hitam.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah. Pelataran sekitarnya terbuka untuk semua; ruang salat untuk umat Muslim.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'al-baqi-cemetery-baqi-al-gharqad')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'al-baqi-cemetery-baqi-al-gharqad', N'madinah', N'مقبرة البقيع (بقيع الغرقد)', N'المقبرة الرئيسية لأهل المدينة المنورة منذ عهد النبي ﷺ وتقع جنوب شرق المسجد النبوي، وتضم رفات آلاف الصحابة وأهل البيت.', N'religious', 24.467, 39.6155, 30, 0, N'يوميًا بعد صلاة الفجر (نحو 3 ساعات) وبعد صلاة العصر (نحو ساعة). الدخول للرجال، والمواعيد تتغير في المواسم.', 330, 480, NULL, NULL, N'fajr:180,asr:60', N'alharamain.gov.sa، Google Maps', '2026-11-20', N'any', N'الزيارة الداخلية مخصصة للرجال فقط في فترتي ما بعد صلاة الفجر وما بعد صلاة العصر؛ يمكن للنساء السلام من الساحات الخارجية.', N'published', 1, N'ChIJAUtLZ4K_vRURQtTcuxAVRCw');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-baqi-cemetery-baqi-al-gharqad' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-baqi-cemetery-baqi-al-gharqad', 'en', N'Al-Baqi Cemetery', N'The main cemetery of the people of Madinah since the time of the Prophet ﷺ, south-east of the Prophet''s Mosque; thousands of Companions and members of the Prophet''s family are buried there.', N'Visits inside are for men only, after the Fajr and Asr prayers; women can give greetings from the outer courtyards.', N'Daily after Fajr prayer (about 3 hours) and after Asr prayer (about 1 hour). Entry for men; times change in the seasons.');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-baqi-cemetery-baqi-al-gharqad' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-baqi-cemetery-baqi-al-gharqad', 'ur', N'جنت البقیع', N'نبی کریم ﷺ کے زمانے سے اہلِ مدینہ کا مرکزی قبرستان، مسجدِ نبوی کے جنوب مشرق میں؛ یہاں ہزاروں صحابہ اور اہلِ بیت مدفون ہیں۔', N'اندر کی زیارت صرف مردوں کے لیے ہے، نمازِ فجر اور نمازِ عصر کے بعد؛ خواتین بیرونی صحنوں سے سلام کر سکتی ہیں۔', N'روزانہ نمازِ فجر کے بعد (تقریباً 3 گھنٹے) اور نمازِ عصر کے بعد (تقریباً ایک گھنٹہ)۔ داخلہ مردوں کے لیے؛ اوقات موسم کے ساتھ بدلتے ہیں۔');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-baqi-cemetery-baqi-al-gharqad' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-baqi-cemetery-baqi-al-gharqad', 'id', N'Pemakaman Baqi', N'Pemakaman utama penduduk Madinah sejak masa Nabi ﷺ, di tenggara Masjid Nabawi; ribuan sahabat dan Ahlul Bait dimakamkan di sana.', N'Ziarah ke dalam hanya untuk laki-laki, setelah salat Subuh dan Asar; perempuan dapat memberi salam dari pelataran luar.', N'Setiap hari setelah salat Subuh (sekitar 3 jam) dan setelah salat Asar (sekitar 1 jam). Masuk untuk laki-laki; jam berubah sesuai musim.');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'uthmans-well-bir-rumah')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'uthmans-well-bir-rumah', N'madinah', N'بئر عثمان (بئر رومة التاريخية)', N'البئر التاريخية في حي العيون التي اشتراها الصحابي عثمان بن عفان رضي الله عنه وجعلها وقفاً للمسلمين، وتحيط بها مزرعة نخيل تاريخية.', N'history', 24.496, 39.5895, 30, 0, N'يوميًا 07:00–18:00', 420, 1080, NULL, NULL, NULL, N'heritage.moc.gov.sa، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJERFzTMS-vRURzKNIJMxziDs');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'uthmans-well-bir-rumah' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'uthmans-well-bir-rumah', 'en', N'Uthman''s Well (Bir Rumah)', N'The historic well in Al-Uyun that the Companion Uthman ibn Affan bought and gave as an endowment for the Muslims, surrounded by a historic palm farm.', NULL, N'Daily 07:00–18:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'uthmans-well-bir-rumah' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'uthmans-well-bir-rumah', 'ur', N'بئرِ عثمان (بئرِ رومہ)', N'محلہ العیون کا تاریخی کنواں جسے صحابیٔ رسول حضرت عثمان بن عفان رضی اللہ عنہ نے خرید کر مسلمانوں کے لیے وقف کیا؛ اس کے گرد کھجوروں کا تاریخی باغ ہے۔', NULL, N'روزانہ 07:00–18:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'uthmans-well-bir-rumah' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'uthmans-well-bir-rumah', 'id', N'Sumur Utsman (Sumur Raumah)', N'Sumur bersejarah di Al-Uyun yang dibeli sahabat Utsman bin Affan radhiyallahu ''anhu dan diwakafkan untuk kaum Muslim, dikelilingi kebun kurma bersejarah.', NULL, N'Setiap hari 07:00–18:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'dar-almadinah')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'dar-almadinah', N'madinah', N'متحف دار المدينة للتراث العمراني والحضاري', N'أول متحف متخصص في التاريخ الحضاري والعمراني للمدينة المنورة والسيرة النبوية، يضم مجسمات دقيقة للمسجد النبوي والمعارك.', N'museum', 24.4628, 39.6695, 75, 25, N'السبت–الخميس: 11:00–18:00؛ الجمعة: مغلق', 660, 1080, N'5', NULL, NULL, N'dar-almadinah.com، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJgX6_Ds6VvRURExnN5yAcx4w');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'dar-almadinah' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'dar-almadinah', 'en', N'Dar Al Madinah Museum', N'The first museum devoted to the urban and cultural history of Madinah and the Prophet''s biography, with detailed models of the Prophet''s Mosque and the battles.', NULL, N'Sat–Thu: 11:00–18:00; Fri: closed');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'dar-almadinah' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'dar-almadinah', 'ur', N'دار المدینہ میوزیم', N'مدینہ منورہ کی تہذیبی و تعمیراتی تاریخ اور سیرتِ نبوی کے لیے مخصوص پہلا میوزیم، جس میں مسجدِ نبوی اور غزوات کے تفصیلی ماڈل ہیں۔', NULL, N'ہفتہ–جمعرات: 11:00–18:00؛ جمعہ: بند');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'dar-almadinah' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'dar-almadinah', 'id', N'Museum Dar Al Madinah', N'Museum pertama tentang sejarah peradaban dan arsitektur Madinah serta sirah Nabi, dengan maket detail Masjid Nabawi dan peperangan.', NULL, N'Sab–Kam: 11:00–18:00; Jum: tutup');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'the-international-fair-and-museum-of-the-prophets-biography-')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'the-international-fair-and-museum-of-the-prophets-biography-', N'madinah', N'المعرض والمتحف الدولي للسيرة النبوية والحضارة الإسلامية', N'متحف تفاعلي حديث بجوار المسجد النبوي يعرض السيرة النبوية والحجرة الشريفة بتقنيات ثلاثية الأبعاد وشاشات عرض.', N'museum', 24.4655, 39.6118, 60, 40, N'السبت: 16:00–23:30؛ الأحد–الخميس: 08:00–22:30؛ الجمعة: 13:00–22:30', 480, 1350, NULL, N'480-1350|480-1350|480-1350|480-1350|480-1350|780-1350|960-1410', NULL, N'med.ethaf.com، Google Maps', '2026-11-20', N'morning', NULL, N'published', 0, N'ChIJhbRH2yC_vRUR9JbcFou8vus');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'the-international-fair-and-museum-of-the-prophets-biography-' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'the-international-fair-and-museum-of-the-prophets-biography-', 'en', N'International Museum of the Prophet''s Biography and Islamic Civilization', N'A modern interactive museum next to the Prophet''s Mosque presenting the Prophet''s biography and the Noble Chamber with 3D technology and screens.', NULL, N'Sat: 16:00–23:30; Sun–Thu: 08:00–22:30; Fri: 13:00–22:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'the-international-fair-and-museum-of-the-prophets-biography-' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'the-international-fair-and-museum-of-the-prophets-biography-', 'ur', N'سیرتِ نبوی اور اسلامی تہذیب کا بین الاقوامی میوزیم', N'مسجدِ نبوی کے ساتھ ایک جدید انٹرایکٹو میوزیم، جو سہ جہتی ٹیکنالوجی اور اسکرینوں کے ذریعے سیرتِ نبوی اور حجرۂ مبارکہ دکھاتا ہے۔', NULL, N'ہفتہ: 16:00–23:30؛ اتوار–جمعرات: 08:00–22:30؛ جمعہ: 13:00–22:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'the-international-fair-and-museum-of-the-prophets-biography-' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'the-international-fair-and-museum-of-the-prophets-biography-', 'id', N'Museum Internasional Sirah Nabi dan Peradaban Islam', N'Museum interaktif modern di sebelah Masjid Nabawi yang menampilkan sirah Nabi dan Kamar Nabi dengan teknologi 3D dan layar.', NULL, N'Sab: 16:00–23:30; Min–Kam: 08:00–22:30; Jum: 13:00–22:30');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'creation-story-museum-assafiyyah-museum-park')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'creation-story-museum-assafiyyah-museum-park', N'madinah', N'متحف قصة الخلق (متحف وبستان الصافية)', N'متحف تفاعلي بصري وسمعي داخل مجمع وبستان الصافية جنوب المسجد النبوي يستعرض قصة الخلق والأنبياء بأحدث التقنيات.', N'museum', 24.4638, 39.6122, 45, 25, N'السبت–الخميس: 07:00–23:30؛ الجمعة: 13:00–00:00', 420, 1410, NULL, N'420-1410|420-1410|420-1410|420-1410|420-1410|780-1440|420-1410', NULL, N'assafiyyah.com، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJIxVrNwC_vRURrlVh8DYrymg');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'creation-story-museum-assafiyyah-museum-park' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'creation-story-museum-assafiyyah-museum-park', 'en', N'Creation Story Museum (Assafiyyah)', N'An interactive audio-visual museum in the Assafiyyah complex and garden, south of the Prophet''s Mosque, telling the story of creation and the prophets with the latest technology.', NULL, N'Sat–Thu: 07:00–23:30; Fri: 13:00–00:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'creation-story-museum-assafiyyah-museum-park' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'creation-story-museum-assafiyyah-museum-park', 'ur', N'قصۂ تخلیق میوزیم (الصافیہ)', N'مسجدِ نبوی کے جنوب میں الصافیہ کمپلیکس اور باغ کے اندر ایک انٹرایکٹو سمعی و بصری میوزیم، جو جدید ٹیکنالوجی سے تخلیق اور انبیاء کی کہانی پیش کرتا ہے۔', NULL, N'ہفتہ–جمعرات: 07:00–23:30؛ جمعہ: 13:00–00:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'creation-story-museum-assafiyyah-museum-park' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'creation-story-museum-assafiyyah-museum-park', 'id', N'Museum Kisah Penciptaan (Assafiyyah)', N'Museum interaktif audio-visual di kompleks dan taman Assafiyyah, selatan Masjid Nabawi, yang mengisahkan penciptaan dan para nabi dengan teknologi terkini.', NULL, N'Sab–Kam: 07:00–23:30; Jum: 13:00–00:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'abubakr-al-amoudi-museum')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'abubakr-al-amoudi-museum', N'madinah', N'متحف أبوبكر العمودي', N'متحف تراثي خاص مبني من الطين من ثلاثة طوابق قرب جبل أحد يعرض مقتنيات حجازية قديمة ويتميز بسطح مطل على جبل أحد.', N'museum', 24.4965, 39.6135, 40, 3, N'السبت–الخميس: 08:00–21:00؛ الجمعة: 15:00–21:00', 480, 1260, NULL, N'480-1260|480-1260|480-1260|480-1260|480-1260|900-1260|480-1260', NULL, N'Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJp2Kx-E-_vRURfKmnheAywPU');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'abubakr-al-amoudi-museum' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'abubakr-al-amoudi-museum', 'en', N'Abubakr Al-Amoudi Museum', N'A private three-storey heritage museum built of mud near Mount Uhud, showing old Hijazi objects, with a roof overlooking Mount Uhud.', NULL, N'Sat–Thu: 08:00–21:00; Fri: 15:00–21:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'abubakr-al-amoudi-museum' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'abubakr-al-amoudi-museum', 'ur', N'ابوبکر العمودی میوزیم', N'جبلِ احد کے قریب مٹی سے بنا تین منزلہ نجی ورثہ میوزیم، جس میں پرانی حجازی اشیاء ہیں اور اس کی چھت سے جبلِ احد نظر آتا ہے۔', NULL, N'ہفتہ–جمعرات: 08:00–21:00؛ جمعہ: 15:00–21:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'abubakr-al-amoudi-museum' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'abubakr-al-amoudi-museum', 'id', N'Museum Abubakr Al-Amoudi', N'Museum warisan pribadi tiga lantai dari tanah liat dekat Gunung Uhud, memamerkan benda-benda Hijaz lama, dengan atap yang menghadap Gunung Uhud.', NULL, N'Sab–Kam: 08:00–21:00; Jum: 15:00–21:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'madinah-arts-center')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'madinah-arts-center', N'madinah', N'مركز المدينة للفنون', N'مركز ثقافي وفني بجوار حديقة الملك فهد المركزية يستضيف المعارض الفنية الدائمة والمؤقتة وورش العمل.', N'museum', 24.4265, 39.6052, 50, 0, N'السبت: 17:00–23:00؛ الأحد: مغلق؛ الاثنين–الجمعة: 17:00–23:00', 1020, 1380, N'0', NULL, NULL, N'Google Maps', '2026-11-20', N'evening', NULL, N'published', 0, N'ChIJGU3GHjLBvRURqOTy3qLm4qA');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'madinah-arts-center' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'madinah-arts-center', 'en', N'Madinah Arts Center', N'A cultural and arts centre next to King Fahd Central Park, with permanent and temporary art exhibitions and workshops.', NULL, N'Sat: 17:00–23:00; Sun: closed; Mon–Fri: 17:00–23:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'madinah-arts-center' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'madinah-arts-center', 'ur', N'مدینہ آرٹس سینٹر', N'کنگ فہد سینٹرل پارک کے ساتھ ایک ثقافتی و فنی مرکز، جہاں مستقل اور عارضی آرٹ نمائشیں اور ورکشاپس ہوتی ہیں۔', NULL, N'ہفتہ: 17:00–23:00؛ اتوار: بند؛ پیر–جمعہ: 17:00–23:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'madinah-arts-center' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'madinah-arts-center', 'id', N'Pusat Seni Madinah', N'Pusat budaya dan seni di sebelah Taman Pusat Raja Fahd, dengan pameran seni tetap dan sementara serta lokakarya.', NULL, N'Sab: 17:00–23:00; Min: tutup; Sen–Jum: 17:00–23:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'prince-mohammed-bin-salman-global-center-for-arabic-calligra')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'prince-mohammed-bin-salman-global-center-for-arabic-calligra', N'madinah', N'متحف مركز الأمير محمد بن سلمان العالمي للخط العربي', N'منارة فنية وثقافية على طريق الملك فيصل تحتفي بجماليات الخط العربي وتطوره التاريخي عبر مخطوطات نادرة وتقنيات حديثة.', N'museum', 24.4635, 39.613, 50, NULL, NULL, NULL, NULL, NULL, NULL, NULL, N'moc.gov.sa، Google Maps', '2026-11-20', N'any', NULL, N'review', 0, N'ChIJf9q0LwC_vRURVmswB4cDrHI');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'prince-mohammed-bin-salman-global-center-for-arabic-calligra' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'prince-mohammed-bin-salman-global-center-for-arabic-calligra', 'en', N'Prince Mohammed bin Salman Global Center for Arabic Calligraphy', N'A cultural landmark on King Faisal Road celebrating the beauty of Arabic calligraphy and its history through rare manuscripts and modern technology.', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'prince-mohammed-bin-salman-global-center-for-arabic-calligra' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'prince-mohammed-bin-salman-global-center-for-arabic-calligra', 'ur', N'شہزادہ محمد بن سلمان عالمی مرکز برائے عربی خطاطی', N'شاہ فیصل روڈ پر ایک ثقافتی مرکز، جو نایاب مخطوطات اور جدید ٹیکنالوجی کے ذریعے عربی خطاطی کے حسن اور اس کی تاریخ کو پیش کرتا ہے۔', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'prince-mohammed-bin-salman-global-center-for-arabic-calligra' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'prince-mohammed-bin-salman-global-center-for-arabic-calligra', 'id', N'Pusat Global Kaligrafi Arab Pangeran Mohammed bin Salman', N'Pusat budaya di Jalan Raja Faisal yang merayakan keindahan kaligrafi Arab dan sejarahnya melalui manuskrip langka dan teknologi modern.', NULL, NULL);

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'hejaz-railway')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'hejaz-railway', N'madinah', N'متحف المدينة (محطة سكة حديد الحجاز)', N'متحف تاريخي يقع في مبنى محطة سكة حديد الحجاز العثمانية بحي السقيا ويعرض حقب المدينة المنورة ونقوشاً إسلامية قديمة.', N'museum', 24.4605, 39.6005, 45, NULL, NULL, NULL, NULL, NULL, NULL, NULL, N'heritage.moc.gov.sa، Google Maps', '2026-11-20', N'morning', NULL, N'review', 0, N'ChIJ_QuguQ-_vRUR9kJrZN4oXDg');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'hejaz-railway' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'hejaz-railway', 'en', N'Al Madinah Museum (Hejaz Railway Station)', N'A history museum in the Ottoman Hejaz Railway station building in As-Suqya, showing the eras of Madinah and old Islamic inscriptions.', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'hejaz-railway' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'hejaz-railway', 'ur', N'مدینہ میوزیم (حجاز ریلوے اسٹیشن)', N'محلہ السقیا میں عثمانی دور کے حجاز ریلوے اسٹیشن کی عمارت میں تاریخی میوزیم، جس میں مدینہ منورہ کے ادوار اور قدیم اسلامی کتبے ہیں۔', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'hejaz-railway' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'hejaz-railway', 'id', N'Museum Madinah (Stasiun Kereta Hijaz)', N'Museum sejarah di gedung stasiun Kereta Api Hijaz era Utsmani di As-Suqya, menampilkan masa-masa Madinah dan prasasti Islam kuno.', NULL, NULL);

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'qasim-popular-food-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'qasim-popular-food-restaurant', N'madinah', N'مطعم قاسم للمأكولات الشعبية', N'مطعم مأكولات شعبية سعودية ويمنية يقدم المعصوب والعريكة والمطبق والفطور الشعبي بأقسام للعائلات والأفراد.', N'food', 24.4426, 39.6341, 45, 28, N'يوميًا 05:00–02:00', 300, 1440, NULL, NULL, NULL, N'twitter.com، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJ0fTGGzS-vRURT0A3-lpRSDI');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qasim-popular-food-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qasim-popular-food-restaurant', 'en', N'Qasim Popular Food Restaurant', N'Saudi and Yemeni home-style food — ma''soub, areekah, mutabbaq and traditional breakfast — with family and singles sections.', NULL, N'Daily 05:00–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qasim-popular-food-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qasim-popular-food-restaurant', 'ur', N'مطعم قاسم (روایتی کھانے)', N'سعودی اور یمنی روایتی کھانے — معصوب، عریکہ، مطبق اور روایتی ناشتہ — فیملی اور سنگل سیکشن کے ساتھ۔', NULL, N'روزانہ 05:00–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qasim-popular-food-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qasim-popular-food-restaurant', 'id', N'Restoran Qasim (Masakan Tradisional)', N'Masakan rumahan Saudi dan Yaman — ma''soub, areekah, mutabbaq dan sarapan tradisional — dengan bagian keluarga dan perorangan.', NULL, N'Setiap hari 05:00–02:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'al-dar-al-yemeni-traditional-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'al-dar-al-yemeni-traditional-restaurant', N'madinah', N'مطعم الدار اليمني للأكلات الشعبية', N'مطعم يمني شعبي يعمل على مدار 24 ساعة في حي الجمعة (قربان الطالع) يقدم اللحم الحري والأكلات الشعبية.', N'food', 24.4485, 39.6221, 50, 35, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJyU0LaAG_vRURLceHxja5tkw');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-dar-al-yemeni-traditional-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-dar-al-yemeni-traditional-restaurant', 'en', N'Al Dar Al Yemeni Traditional Restaurant', N'A traditional Yemeni restaurant open 24 hours in Al-Jumu''ah (Qurban), serving haneeth-style meat and home dishes.', NULL, N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-dar-al-yemeni-traditional-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-dar-al-yemeni-traditional-restaurant', 'ur', N'مطعم الدار الیمنی', N'محلہ الجمعہ (قربان) میں 24 گھنٹے کھلا روایتی یمنی ریستوران، جو حری گوشت اور روایتی کھانے پیش کرتا ہے۔', NULL, N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-dar-al-yemeni-traditional-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-dar-al-yemeni-traditional-restaurant', 'id', N'Restoran Al Dar Al Yemeni', N'Restoran tradisional Yaman yang buka 24 jam di Al-Jumu''ah (Qurban), menyajikan daging hari dan masakan rumahan.', NULL, N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'marasim-al-madinah-traditional-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'marasim-al-madinah-traditional-restaurant', N'madinah', N'مطاعم مراسيم المدينة للأكلات الشعبية اليمنية', N'مطعم متخصص في البرمة والحنيذ والفحسة والسلتة والأرز الحضرمي في شارع الأمير عبدالمحسن (قربان).', N'food', 24.4492, 39.6235, 55, 45, N'يوميًا 05:00–03:00', 300, 1440, NULL, NULL, NULL, N'linktr.ee، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJH0xPGvK_vRURcmT7zMXc1Vs');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'marasim-al-madinah-traditional-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'marasim-al-madinah-traditional-restaurant', 'en', N'Marasim Al Madinah Traditional Restaurant', N'Specialises in burmah, haneeth, fahsa, saltah and Hadrami rice, on Prince Abdulmohsen Street (Qurban).', NULL, N'Daily 05:00–03:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'marasim-al-madinah-traditional-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'marasim-al-madinah-traditional-restaurant', 'ur', N'مراسم المدینہ ریستوران', N'شہزادہ عبدالمحسن اسٹریٹ (قربان) پر برمہ، حنیذ، فحسہ، سلتہ اور حضرمی چاول کا خصوصی ریستوران۔', NULL, N'روزانہ 05:00–03:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'marasim-al-madinah-traditional-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'marasim-al-madinah-traditional-restaurant', 'id', N'Restoran Marasim Al Madinah', N'Khusus burmah, haneeth, fahsa, saltah dan nasi Hadrami, di Jalan Pangeran Abdulmohsen (Qurban).', NULL, N'Setiap hari 05:00–03:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'memaz-restaurants')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'memaz-restaurants', N'madinah', N'مطاعم ميماز', N'مطعم راقٍ واسع على طريق الملك عبدالله يقدم المأكولات اللبنانية والإيطالية والمشويات والباستا.', N'food', 24.4558, 39.6482, 75, 110, N'السبت–الأربعاء: 13:00–01:00؛ الخميس–الجمعة: 13:00–01:30', 780, 1440, NULL, NULL, NULL, N'instagram.com، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJgc3t6JiVvRURjfmWyJ_A5mI');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'memaz-restaurants' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'memaz-restaurants', 'en', N'Memaz Restaurants', N'A large upscale restaurant on King Abdullah Road serving Lebanese and Italian food, grills and pasta.', NULL, N'Sat–Wed: 13:00–01:00; Thu–Fri: 13:00–01:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'memaz-restaurants' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'memaz-restaurants', 'ur', N'میماز ریستوران', N'شاہ عبداللہ روڈ پر ایک بڑا اعلیٰ درجے کا ریستوران، جہاں لبنانی اور اطالوی کھانے، گرل اور پاستا ملتے ہیں۔', NULL, N'ہفتہ–بدھ: 13:00–01:00؛ جمعرات–جمعہ: 13:00–01:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'memaz-restaurants' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'memaz-restaurants', 'id', N'Restoran Memaz', N'Restoran mewah yang luas di Jalan Raja Abdullah dengan masakan Lebanon dan Italia, panggangan dan pasta.', NULL, N'Sab–Rab: 13:00–01:00; Kam–Jum: 13:00–01:30');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'else-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'else-restaurant', N'madinah', N'مطعم إلس', N'مطعم عصري راقٍ على طريق الملك عبدالله يقدم أطباقاً عالمية وباستا وسلطات بأجواء عائلية مميزة.', N'food', 24.4565, 39.6495, 70, 95, N'السبت–الخميس: 12:00–02:00؛ الجمعة: 13:00–02:00', 720, 1440, NULL, N'720-1440|720-1440|720-1440|720-1440|720-1440|780-1440|720-1440', NULL, N'Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJV7GckOeVvRURKGGdluHbGEc');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'else-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'else-restaurant', 'en', N'Else Restaurant', N'A modern upscale restaurant on King Abdullah Road with international dishes, pasta and salads in a family atmosphere.', NULL, N'Sat–Thu: 12:00–02:00; Fri: 13:00–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'else-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'else-restaurant', 'ur', N'ایلس ریستوران', N'شاہ عبداللہ روڈ پر ایک جدید اعلیٰ درجے کا ریستوران، خاندانی ماحول میں بین الاقوامی کھانے، پاستا اور سلاد۔', NULL, N'ہفتہ–جمعرات: 12:00–02:00؛ جمعہ: 13:00–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'else-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'else-restaurant', 'id', N'Restoran Else', N'Restoran modern kelas atas di Jalan Raja Abdullah dengan hidangan internasional, pasta dan salad dalam suasana keluarga.', NULL, N'Sab–Kam: 12:00–02:00; Jum: 13:00–02:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'zaitoon-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'zaitoon-restaurant', N'madinah', N'مطعم زيتون', N'مطعم هندي وآسيوي شهير داخل مركز طيبة التجاري بجوار المسجد النبوي يقدم البرياني والمشاوي.', N'food', 24.4705, 39.6102, 50, 55, N'يوميًا 12:30–00:30', 750, 1440, NULL, NULL, NULL, N'zaitoonksa.com، Google Maps', '2026-11-20', N'afternoon', NULL, N'published', 0, N'ChIJ94a-adC_vRURYd7NZAkQ9zE');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'zaitoon-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'zaitoon-restaurant', 'en', N'Zaitoon Restaurant', N'A well-known Indian and Asian restaurant in the Taiba commercial centre next to the Prophet''s Mosque, serving biryani and grills.', NULL, N'Daily 12:30–00:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'zaitoon-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'zaitoon-restaurant', 'ur', N'زیتون ریستوران', N'مسجدِ نبوی کے ساتھ طیبہ کمرشل سینٹر میں مشہور ہندوستانی اور ایشیائی ریستوران، بریانی اور گرل کے ساتھ۔', NULL, N'روزانہ 12:30–00:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'zaitoon-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'zaitoon-restaurant', 'id', N'Restoran Zaitoon', N'Restoran India dan Asia terkenal di pusat perbelanjaan Taiba di sebelah Masjid Nabawi, menyajikan biryani dan panggangan.', NULL, N'Setiap hari 12:30–00:30');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'albaik-king-faisal-rd-central-area')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'albaik-king-faisal-rd-central-area', N'madinah', N'مطعم البيك (فرع طريق الملك فيصل - المنطقة المركزية)', N'أشهر مطعم وجبات سريعة اقتصادي في المملكة قرب المسجد النبوي يقدم وجبات الدجاج والمسحب والمأكولات البحرية.', N'food', 24.4648, 39.6115, 25, 20, N'يوميًا 06:30–02:00', 390, 1440, NULL, NULL, NULL, N'albaik.com، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJrS8Eya6_vRURz9gwvdZX2pQ');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'albaik-king-faisal-rd-central-area' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'albaik-king-faisal-rd-central-area', 'en', N'ALBAIK (King Faisal Road, Central Area)', N'The kingdom''s best-known budget fast-food restaurant, near the Prophet''s Mosque, serving chicken meals, chicken strips and seafood.', NULL, N'Daily 06:30–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'albaik-king-faisal-rd-central-area' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'albaik-king-faisal-rd-central-area', 'ur', N'البیک (شاہ فیصل روڈ، مرکزی علاقہ)', N'مسجدِ نبوی کے قریب مملکت کا سب سے مشہور کم خرچ فاسٹ فوڈ ریستوران، چکن، چکن اسٹرپس اور سی فوڈ کے ساتھ۔', NULL, N'روزانہ 06:30–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'albaik-king-faisal-rd-central-area' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'albaik-king-faisal-rd-central-area', 'id', N'ALBAIK (Jalan Raja Faisal, Pusat Kota)', N'Restoran cepat saji hemat paling terkenal di Saudi, dekat Masjid Nabawi, dengan menu ayam, potongan ayam dan makanan laut.', NULL, N'Setiap hari 06:30–02:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'qasr-al-rayhan-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'qasr-al-rayhan-restaurant', N'madinah', N'مطعم قصر الريحان', N'مطعم مصري عائلي في حي القصواء يقدم المشويات والممبار والحواوشي والفطور المصري بأجواء هادئة.', N'food', 24.4268, 39.5892, 60, 60, N'يوميًا 13:00–01:00', 780, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJhyzcBjvBvRUR-VuJIOqJHGA');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qasr-al-rayhan-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qasr-al-rayhan-restaurant', 'en', N'Qasr Al Rayhan Restaurant', N'An Egyptian family restaurant in Al-Qaswa serving grills, mumbar, hawawshi and Egyptian breakfast in a calm setting.', NULL, N'Daily 13:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qasr-al-rayhan-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qasr-al-rayhan-restaurant', 'ur', N'قصر الریحان ریستوران', N'محلہ القصواء میں مصری فیملی ریستوران، پُرسکون ماحول میں گرل، ممبار، حواوشی اور مصری ناشتہ۔', NULL, N'روزانہ 13:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'qasr-al-rayhan-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'qasr-al-rayhan-restaurant', 'id', N'Restoran Qasr Al Rayhan', N'Restoran keluarga Mesir di Al-Qaswa dengan panggangan, mumbar, hawawshi dan sarapan Mesir dalam suasana tenang.', NULL, N'Setiap hari 13:00–01:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'arabesque-restaurant')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'arabesque-restaurant', N'madinah', N'مطعم أرابيسك', N'مطعم فاخر داخل فندق شذا المدينة يقدم بوفيه عالمي وعربي في أجواء هادئة بالقرب من المسجد النبوي.', N'food', 24.4695, 39.6128, 75, NULL, NULL, NULL, NULL, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'evening', NULL, N'review', 0, N'ChIJwX9JRlW-vRURduU_SyqnGAM');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'arabesque-restaurant' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'arabesque-restaurant', 'en', N'Arabesque Restaurant', N'A fine-dining restaurant in the Shaza Madinah hotel near the Prophet''s Mosque, with an international and Arabic buffet in a calm setting.', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'arabesque-restaurant' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'arabesque-restaurant', 'ur', N'اربیسک ریستوران', N'مسجدِ نبوی کے قریب شذا مدینہ ہوٹل میں اعلیٰ درجے کا ریستوران، پُرسکون ماحول میں بین الاقوامی اور عربی بوفے۔', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'arabesque-restaurant' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'arabesque-restaurant', 'id', N'Restoran Arabesque', N'Restoran mewah di hotel Shaza Madinah dekat Masjid Nabawi, dengan prasmanan internasional dan Arab dalam suasana tenang.', NULL, NULL);

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'al-romansiah-restaurant-al-iskan-branch')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'al-romansiah-restaurant-al-iskan-branch', N'madinah', N'مطعم الرومانسية (فرع الإسكان)', N'من أشهر مطاعم الأكلات السعودية التقليدية، يقدم المندي والمضغوط والمقلوبة والمشاوي بصالات واسعة للعائلات والأفراد.', N'food', 24.444, 39.635, 55, 55, N'يوميًا 11:00–01:00', 660, 1440, NULL, NULL, NULL, N'alromansiah.com، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJo2sV1S--vRURNXFoeNXPuUs');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-romansiah-restaurant-al-iskan-branch' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-romansiah-restaurant-al-iskan-branch', 'en', N'Al Romansiah (Al Iskan branch)', N'One of the best-known traditional Saudi restaurants, serving mandi, madghout, maqluba and grills, with large halls for families and singles.', NULL, N'Daily 11:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-romansiah-restaurant-al-iskan-branch' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-romansiah-restaurant-al-iskan-branch', 'ur', N'الرومانسیہ (الاسکان برانچ)', N'روایتی سعودی کھانوں کے مشہور ترین ریستورانوں میں سے ایک — مندی، مضغوط، مقلوبہ اور گرل — فیملی اور سنگل کے بڑے ہال۔', NULL, N'روزانہ 11:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'al-romansiah-restaurant-al-iskan-branch' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'al-romansiah-restaurant-al-iskan-branch', 'id', N'Al Romansiah (cabang Al Iskan)', N'Salah satu restoran masakan tradisional Saudi paling terkenal, menyajikan mandi, madghout, maqluba dan panggangan, dengan aula luas untuk keluarga dan perorangan.', NULL, N'Setiap hari 11:00–01:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'shing-yang-chinese-restaurant-ring-road')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'shing-yang-chinese-restaurant-ring-road', N'madinah', N'مطعم شينج يانج (فرع الدائري)', N'من أشهر مطاعم المطبخ الصيني والآسيوي في المدينة المنورة، يشتهر بالدجاج بصلصة الكاجو والنودلز والجمبري.', N'food', 24.461, 39.655, 60, 65, N'يوميًا 13:00–01:00', 780, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'evening', NULL, N'published', 0, N'ChIJl5x6tIyVvRUR_eWj5RzovrM');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'shing-yang-chinese-restaurant-ring-road' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'shing-yang-chinese-restaurant-ring-road', 'en', N'Shing Yang (Ring Road branch)', N'One of Madinah''s best-known Chinese and Asian restaurants, known for cashew chicken, noodles and shrimp.', NULL, N'Daily 13:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'shing-yang-chinese-restaurant-ring-road' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'shing-yang-chinese-restaurant-ring-road', 'ur', N'شنگ یانگ (رنگ روڈ برانچ)', N'مدینہ منورہ کے مشہور ترین چینی اور ایشیائی ریستورانوں میں سے ایک، کاجو چکن، نوڈلز اور جھینگوں کے لیے مشہور۔', NULL, N'روزانہ 13:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'shing-yang-chinese-restaurant-ring-road' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'shing-yang-chinese-restaurant-ring-road', 'id', N'Shing Yang (cabang Jalan Lingkar)', N'Salah satu restoran Tiongkok dan Asia paling terkenal di Madinah, dikenal dengan ayam saus kacang mete, mi dan udang.', NULL, N'Setiap hari 13:00–01:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'makan-ewan')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'makan-ewan', N'madinah', N'مكان إيوان', N'وجهة عصرية على ممشى الهجرة تجمع بين المأكولات العالمية والبرجر والمقاهي بجلسات داخلية وخارجية.', N'food', 24.422, 39.615, 75, 75, NULL, NULL, NULL, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'evening', NULL, N'review', 0, N'ChIJcei82ivBvRURV5pf_EmMfPE');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'makan-ewan' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'makan-ewan', 'en', N'Makan Ewan', N'A modern spot on the Hijrah Walkway combining international food, burgers and cafés, with indoor and outdoor seating.', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'makan-ewan' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'makan-ewan', 'ur', N'مکان ایوان', N'ممشیٰ الہجرہ پر ایک جدید جگہ، جہاں بین الاقوامی کھانے، برگر اور کیفے ہیں، اندر اور باہر بیٹھنے کی جگہ کے ساتھ۔', NULL, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'makan-ewan' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'makan-ewan', 'id', N'Makan Ewan', N'Tempat modern di Jalur Hijrah yang memadukan makanan internasional, burger dan kafe, dengan tempat duduk di dalam dan luar.', NULL, NULL);

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'rate-cafe')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'rate-cafe', N'madinah', N'ريت كافيه', N'كافيه قهوة مختصة شهير في حي الروابي يتميز بجلسات مناسبة للدراسة والعمل وإطلالات مميزة.', N'food', 24.4355, 39.6185, 90, 32, N'السبت: 07:00–02:00؛ الأحد–الخميس: 06:00–02:00؛ الجمعة: 07:00–11:30، 13:00–02:00', 360, 1440, NULL, N'360-1440|360-1440|360-1440|360-1440|360-1440|780-1440|420-1440', NULL, N'ratecafe.sa، Google Maps', '2026-11-20', N'morning', NULL, N'published', 0, N'ChIJ1eDDGTS_vRURuaOR_CZSkNg');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'rate-cafe' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'rate-cafe', 'en', N'Rate Cafe', N'A popular specialty coffee café in Ar-Rawabi, with seating suited to studying and working, and fine views.', NULL, N'Sat: 07:00–02:00; Sun–Thu: 06:00–02:00; Fri: 07:00–11:30, 13:00–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'rate-cafe' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'rate-cafe', 'ur', N'ریٹ کیفے', N'الروابی میں مشہور اسپیشلٹی کافی کیفے، پڑھنے اور کام کے لیے موزوں نشستیں اور عمدہ مناظر۔', NULL, N'ہفتہ: 07:00–02:00؛ اتوار–جمعرات: 06:00–02:00؛ جمعہ: 07:00–11:30، 13:00–02:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'rate-cafe' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'rate-cafe', 'id', N'Rate Cafe', N'Kafe kopi spesialti populer di Ar-Rawabi, dengan tempat duduk cocok untuk belajar dan bekerja, serta pemandangan menarik.', NULL, N'Sab: 07:00–02:00; Min–Kam: 06:00–02:00; Jum: 07:00–11:30, 13:00–02:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'tols-specialty-coffee')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'tols-specialty-coffee', N'madinah', N'مقهى تولز - قهوة مختصة', N'مقهى قهوة مختصة يعمل على مدار 24 ساعة في حي الدفاع، ملائم للدراسة والعمل الفردي.', N'food', 24.431, 39.568, 90, 28, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'tols.sa، Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJw058hEHHvRURd9PzaoVMSGM');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'tols-specialty-coffee' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'tols-specialty-coffee', 'en', N'Tols Specialty Coffee', N'A specialty coffee café open 24 hours in Ad-Difa, suited to studying and working alone.', NULL, N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'tols-specialty-coffee' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'tols-specialty-coffee', 'ur', N'ٹولز اسپیشلٹی کافی', N'الدفاع میں 24 گھنٹے کھلا اسپیشلٹی کافی کیفے، اکیلے پڑھنے اور کام کرنے کے لیے موزوں۔', NULL, N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'tols-specialty-coffee' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'tols-specialty-coffee', 'id', N'Tols Specialty Coffee', N'Kafe kopi spesialti yang buka 24 jam di Ad-Difa, cocok untuk belajar dan bekerja sendiri.', NULL, N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'maknoon-cafe')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'maknoon-cafe', N'madinah', N'مكنون كافيه', N'كافيه بإطلالة وجلسات عصرية على طريق الملك عبدالله في حي الأصيفرين يعمل على مدار الساعة.', N'food', 24.4515, 39.6198, 75, 38, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'linktr.ee، Google Maps', '2026-11-20', N'evening', NULL, N'published', 0, N'ChIJOYCnv_i_vRUR1EDpxuU3FeQ');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'maknoon-cafe' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'maknoon-cafe', 'en', N'Maknoon Cafe', N'A café with a view and modern seating on King Abdullah Road in Al-Usayfirin, open around the clock.', NULL, N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'maknoon-cafe' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'maknoon-cafe', 'ur', N'مکنون کیفے', N'الاصیفرین میں شاہ عبداللہ روڈ پر منظر اور جدید نشستوں والا کیفے، چوبیس گھنٹے کھلا۔', NULL, N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'maknoon-cafe' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'maknoon-cafe', 'id', N'Maknoon Cafe', N'Kafe dengan pemandangan dan tempat duduk modern di Jalan Raja Abdullah, Al-Usayfirin, buka sepanjang waktu.', NULL, N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'the-palm-cafe')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'the-palm-cafe', N'madinah', N'ذا بالم كافيه', N'كافيه بإطلالة وأجواء عصرية على طريق سلطانة في حي القبلتين يعمل 24 ساعة.', N'food', 24.482, 39.5845, 75, 42, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'bio.site، Google Maps', '2026-11-20', N'evening', NULL, N'published', 0, N'ChIJzQkRWfG_vRURJIwl2JHwmFA');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'the-palm-cafe' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'the-palm-cafe', 'en', N'The Palm Cafe', N'A café with a view and a modern atmosphere on Sultanah Road in Al-Qiblatayn, open 24 hours.', NULL, N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'the-palm-cafe' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'the-palm-cafe', 'ur', N'دی پام کیفے', N'القبلتین میں سلطانہ روڈ پر منظر اور جدید ماحول والا کیفے، 24 گھنٹے کھلا۔', NULL, N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'the-palm-cafe' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'the-palm-cafe', 'id', N'The Palm Cafe', N'Kafe dengan pemandangan dan suasana modern di Jalan Sultanah, Al-Qiblatayn, buka 24 jam.', NULL, N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'ost-cafe')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'ost-cafe', N'madinah', N'اوست كافيه', N'مقهى قهوة مختصة في حي الملك فهد يتميز بالهدوء والتقييم المرتفع (4.7) وملاءمته للجلسات الهادئة.', N'food', 24.4925, 39.671, 80, 30, N'السبت–الخميس: 06:00–03:00؛ الجمعة: 13:00–03:00', 360, 1440, NULL, N'360-1440|360-1440|360-1440|360-1440|360-1440|780-1440|360-1440', NULL, N'linktr.ee، Google Maps', '2026-11-20', N'morning', NULL, N'published', 0, N'ChIJPQsf8qeXvRURF7ez7JeimDw');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ost-cafe' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ost-cafe', 'en', N'Ost Cafe', N'A quiet specialty coffee café in King Fahd district, highly rated (4.7), suited to calm sittings.', NULL, N'Sat–Thu: 06:00–03:00; Fri: 13:00–03:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ost-cafe' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ost-cafe', 'ur', N'اوسٹ کیفے', N'کنگ فہد محلے میں پُرسکون اسپیشلٹی کافی کیفے، اعلیٰ ریٹنگ (4.7)، آرام سے بیٹھنے کے لیے موزوں۔', NULL, N'ہفتہ–جمعرات: 06:00–03:00؛ جمعہ: 13:00–03:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ost-cafe' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ost-cafe', 'id', N'Ost Cafe', N'Kafe kopi spesialti yang tenang di distrik Raja Fahd, berperingkat tinggi (4,7), cocok untuk duduk santai.', NULL, N'Sab–Kam: 06:00–03:00; Jum: 13:00–03:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'mount-uhud-viewpoint-peak-experience')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'mount-uhud-viewpoint-peak-experience', N'madinah', N'مطل جبل أحد (تجربة الصعود لقمة جبل أحد)', N'مطل سياحي على ارتفاع يتجاوز 1100م فوق سطح البحر يكشف كامل المدينة المنورة، يتم الصعود إليه عبر مركبات مخصصة للمنشأة بتذاكر.', N'nature', 24.5151, 39.6191, 90, 50, N'يوميًا 09:00–18:30', 540, 1110, NULL, NULL, NULL, N'visitmadinahsa.com، Google Maps', '2026-11-20', N'evening', N'يُمنع صعود السيارات الخاصة؛ الصعود للقمة يتم حصراً عبر سيارات المنشأة المخصصة (دفع رباعي) بتذكرة 50 ريال، والمسارات الجبلية غير الممهدة غير آمنة للتسلق الفردي دون مرشد.', N'published', 0, N'ChIJqzsKbQa9vRURbWRzc0eUsLM');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'mount-uhud-viewpoint-peak-experience' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'mount-uhud-viewpoint-peak-experience', 'en', N'Mount Uhud Viewpoint', N'A viewpoint over 1,100 m above sea level overlooking all of Madinah, reached by the site''s own vehicles with a ticket.', N'Private cars may not drive up; the summit is reached only by the site''s 4×4 vehicles with a 50 SAR ticket. The unpaved mountain paths are not safe to climb alone without a guide.', N'Daily 09:00–18:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'mount-uhud-viewpoint-peak-experience' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'mount-uhud-viewpoint-peak-experience', 'ur', N'جبلِ احد ویو پوائنٹ', N'سطحِ سمندر سے 1100 میٹر سے زیادہ بلند ویو پوائنٹ جہاں سے پورا مدینہ منورہ نظر آتا ہے؛ ٹکٹ کے ساتھ انتظامیہ کی گاڑیوں سے اوپر جایا جاتا ہے۔', N'نجی گاڑیوں سے اوپر جانا منع ہے؛ چوٹی تک صرف انتظامیہ کی 4×4 گاڑیوں سے 50 ریال کے ٹکٹ پر جایا جاتا ہے۔ کچے پہاڑی راستے رہنما کے بغیر اکیلے چڑھنے کے لیے محفوظ نہیں۔', N'روزانہ 09:00–18:30');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'mount-uhud-viewpoint-peak-experience' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'mount-uhud-viewpoint-peak-experience', 'id', N'Titik Pandang Gunung Uhud', N'Titik pandang di ketinggian lebih dari 1.100 m di atas permukaan laut yang memperlihatkan seluruh Madinah, dicapai dengan kendaraan pengelola dan tiket.', N'Mobil pribadi tidak boleh naik; puncak hanya dapat dicapai dengan kendaraan 4×4 pengelola dengan tiket 50 SAR. Jalur gunung yang tidak beraspal tidak aman didaki sendiri tanpa pemandu.', N'Setiap hari 09:00–18:30');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'jabal-ayr-viewpoint')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'jabal-ayr-viewpoint', N'madinah', N'مطل جبل عَيْر', N'مطل جبلي جنوب غرب المسجد النبوي يمثل الحد الجنوبي لحرم المدينة، يوفر إطلالة ليلية ونهارية مع مقاهي وجلسات وخدمة نقل للقمة.', N'nature', 24.415, 39.565, 90, 37, N'السبت: 16:30–01:00؛ الأحد: 16:30–00:00؛ الاثنين: مفتوح طوال اليوم؛ الثلاثاء: 00:00–01:00، 16:30–01:00؛ الأربعاء–الجمعة: 16:30–01:00', 990, 1440, NULL, N'990-1440|0-1440|990-1440|990-1440|990-1440|990-1440|990-1440', NULL, N'visitsaudi.com، Google Maps', '2026-11-20', N'evening', N'الصعود للقمة يتم عبر سيارات النقل التابعة للمشروع من أسفل الجبل؛ لا يُنصح بالصعود العشوائي لوعورة التضاريس.', N'published', 0, N'ChIJnzjlSz7HvRURsvZ4upe6afs');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'jabal-ayr-viewpoint' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'jabal-ayr-viewpoint', 'en', N'Jabal Ayr Viewpoint', N'A mountain viewpoint south-west of the Prophet''s Mosque marking the southern boundary of the Haram of Madinah, with day and night views, cafés, seating and a shuttle to the top.', N'The summit is reached by the project''s shuttle from the foot of the mountain; climbing elsewhere is not advised on the rough terrain.', N'Sat: 16:30–01:00; Sun: 16:30–00:00; Mon: Open all day; Tue: 00:00–01:00, 16:30–01:00; Wed–Fri: 16:30–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'jabal-ayr-viewpoint' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'jabal-ayr-viewpoint', 'ur', N'جبلِ عیر ویو پوائنٹ', N'مسجدِ نبوی کے جنوب مغرب میں پہاڑی ویو پوائنٹ جو حرمِ مدینہ کی جنوبی حد ہے؛ دن اور رات کے مناظر، کیفے، نشستیں اور چوٹی تک شٹل۔', N'چوٹی تک پہاڑ کے دامن سے منصوبے کی شٹل کے ذریعے جایا جاتا ہے؛ ناہموار زمین کی وجہ سے کہیں اور سے چڑھنا مناسب نہیں۔', N'ہفتہ: 16:30–01:00؛ اتوار: 16:30–00:00؛ پیر: پورا دن کھلا؛ منگل: 00:00–01:00، 16:30–01:00؛ بدھ–جمعہ: 16:30–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'jabal-ayr-viewpoint' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'jabal-ayr-viewpoint', 'id', N'Titik Pandang Jabal Ayr', N'Titik pandang pegunungan di barat daya Masjid Nabawi yang menandai batas selatan Tanah Haram Madinah, dengan pemandangan siang dan malam, kafe, tempat duduk dan antar-jemput ke puncak.', N'Puncak dicapai dengan antar-jemput proyek dari kaki gunung; mendaki di tempat lain tidak disarankan karena medannya kasar.', N'Sab: 16:30–01:00; Min: 16:30–00:00; Sen: Buka sepanjang hari; Sel: 00:00–01:00, 16:30–01:00; Rab–Jum: 16:30–01:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'quba-walk')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'quba-walk', N'madinah', N'جادة قباء / ممشى قباء', N'ممشى سياحي وتراثي بطول نحو 3-4 كم يربط المسجد النبوي بمسجد قباء، يضم مقاهي ومطاعم ومتاجر وعربات قولف.', N'nature', 24.452, 39.6145, 60, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'any', N'مخصص للمشاة وعربات القولف.', N'published', 0, N'ChIJqY3lrSe_vRURXEHsdVdrqDA');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'quba-walk' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'quba-walk', 'en', N'Quba Walkway', N'A 3–4 km heritage walkway linking the Prophet''s Mosque with Quba Mosque, with cafés, restaurants, shops and golf carts.', N'For pedestrians and golf carts.', N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'quba-walk' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'quba-walk', 'ur', N'قباء واک وے', N'تقریباً 3 سے 4 کلومیٹر لمبا ورثہ واک وے جو مسجدِ نبوی کو مسجدِ قباء سے ملاتا ہے، کیفے، ریستوران، دکانوں اور گالف کارٹس کے ساتھ۔', N'پیدل چلنے والوں اور گالف کارٹس کے لیے۔', N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'quba-walk' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'quba-walk', 'id', N'Jalur Pejalan Kaki Quba', N'Jalur warisan sepanjang 3–4 km yang menghubungkan Masjid Nabawi dengan Masjid Quba, dengan kafe, restoran, toko dan mobil golf.', N'Untuk pejalan kaki dan mobil golf.', N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'king-fahd-central-park')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'king-fahd-central-park', N'madinah', N'حديقة الملك فهد المركزية', N'أكبر حديقة ومتنزه عائلي في المدينة المنورة تضم مساحات خضراء شاسعة، مسارات مشي ودراجات، ملاعب أطفال، ومناطق تنزه.', N'nature', 24.4252, 39.6038, 120, 0, N'مفتوح طوال اليوم', 0, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'any', NULL, N'published', 0, N'ChIJicL5gYzAvRURvNvIj0HuMjw');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'king-fahd-central-park' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'king-fahd-central-park', 'en', N'King Fahd Central Park', N'Madinah''s largest family park, with wide green spaces, walking and cycling paths, children''s playgrounds and picnic areas.', NULL, N'Open all day');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'king-fahd-central-park' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'king-fahd-central-park', 'ur', N'کنگ فہد سینٹرل پارک', N'مدینہ منورہ کا سب سے بڑا فیملی پارک، وسیع سبزہ زار، پیدل اور سائیکل کے راستے، بچوں کے کھیل کے میدان اور تفریحی جگہیں۔', NULL, N'پورا دن کھلا');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'king-fahd-central-park' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'king-fahd-central-park', 'id', N'Taman Pusat Raja Fahd', N'Taman keluarga terbesar di Madinah, dengan ruang hijau luas, jalur jalan kaki dan sepeda, taman bermain anak dan area piknik.', NULL, N'Buka sepanjang hari');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'madinah-boulevard')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'madinah-boulevard', N'madinah', N'بوليفارد المدينة', N'وجهة ترفيهية مفتوحة مقابل النور مول على طريق الملك عبدالله تضم مطاعم ومقاهي وجلسات خارجية.', N'food', 24.4962, 39.5965, 90, 45, N'يوميًا 16:00–01:00', 960, 1440, NULL, NULL, NULL, N'Google Maps', '2026-11-20', N'evening', NULL, N'published', 0, N'ChIJMao10YC_vRURBshrbGLIUvk');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'madinah-boulevard' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'madinah-boulevard', 'en', N'Madinah Boulevard', N'An open-air leisure destination opposite Al Noor Mall on King Abdullah Road, with restaurants, cafés and outdoor seating.', NULL, N'Daily 16:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'madinah-boulevard' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'madinah-boulevard', 'ur', N'مدینہ بولیوارڈ', N'شاہ عبداللہ روڈ پر النور مال کے سامنے کھلی تفریحی جگہ، ریستورانوں، کیفے اور باہر بیٹھنے کی جگہوں کے ساتھ۔', NULL, N'روزانہ 16:00–01:00');
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'madinah-boulevard' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'madinah-boulevard', 'id', N'Madinah Boulevard', N'Destinasi rekreasi terbuka di seberang Al Noor Mall, Jalan Raja Abdullah, dengan restoran, kafe dan tempat duduk luar ruangan.', NULL, N'Setiap hari 16:00–01:00');

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'jumuah-mosque')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'jumuah-mosque', N'madinah', N'مسجد الجمعة', N'مسجد تاريخي بين قباء والمسجد النبوي، صلّى فيه النبي ﷺ أول صلاة جمعة عند قدومه إلى المدينة المنورة.', N'religious', 24.445494, 39.615217, 25, 0, NULL, NULL, NULL, NULL, NULL, NULL, N'wikidata.org (Q14921963)، Wikipedia', '2026-12-01', N'any', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين.', N'review', 0, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'jumuah-mosque' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'jumuah-mosque', 'en', N'Al-Jumu''ah Mosque', N'A historic mosque between Quba and the Prophet''s Mosque, where the Prophet ﷺ led the first Friday prayer on arriving in Madinah.', N'Modest dress, a low voice, and respect for prayer times and worshippers.', NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'jumuah-mosque' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'jumuah-mosque', 'ur', N'مسجدِ جمعہ', N'قباء اور مسجدِ نبوی کے درمیان ایک تاریخی مسجد، جہاں نبی کریم ﷺ نے مدینہ تشریف آوری پر پہلی نمازِ جمعہ ادا فرمائی۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔', NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'jumuah-mosque' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'jumuah-mosque', 'id', N'Masjid Jumu''ah', N'Masjid bersejarah antara Quba dan Masjid Nabawi, tempat Nabi ﷺ memimpin salat Jumat pertama saat tiba di Madinah.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah.', NULL);

IF NOT EXISTS (SELECT 1 FROM dbo.Places WHERE Id = N'ijabah-mosque')
  INSERT INTO dbo.Places (Id, CityId, NameAr, SummaryAr, Category, Lat, Lng, VisitMinutes, CostPerPerson, OpeningHoursText, OpenMinute, CloseMinute, ClosedWeekdays, HoursByDay, PrayerWindows, Source, VerifiedAt, BestTime, Etiquette, Status, Sacred, GooglePlaceId)
  VALUES (N'ijabah-mosque', N'madinah', N'مسجد الإجابة', N'مسجد تاريخي شمال البقيع ويُعرف بمسجد بني معاوية، دعا فيه النبي ﷺ فاستُجيب له في دعوتين.', N'religious', 24.471944, 39.618333, 25, 0, NULL, NULL, NULL, NULL, NULL, NULL, N'wikidata.org (Q12242695)، Wikipedia', '2026-12-01', N'any', N'احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين.', N'review', 0, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ijabah-mosque' AND Lang = 'en')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ijabah-mosque', 'en', N'Al-Ijabah Mosque', N'A historic mosque north of Al-Baqi, also called the Bani Muawiyah Mosque, where the Prophet ﷺ made supplications and two were answered.', N'Modest dress, a low voice, and respect for prayer times and worshippers.', NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ijabah-mosque' AND Lang = 'ur')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ijabah-mosque', 'ur', N'مسجدِ اجابہ', N'البقیع کے شمال میں ایک تاریخی مسجد، جسے مسجدِ بنی معاویہ بھی کہتے ہیں، جہاں نبی کریم ﷺ نے دعا فرمائی اور دو دعائیں قبول ہوئیں۔', N'باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔', NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.PlaceTranslations WHERE PlaceId = N'ijabah-mosque' AND Lang = 'id')
  INSERT INTO dbo.PlaceTranslations (PlaceId, Lang, Name, Summary, Etiquette, OpeningHours) VALUES (N'ijabah-mosque', 'id', N'Masjid Ijabah', N'Masjid bersejarah di utara Baqi, disebut juga Masjid Bani Muawiyah, tempat Nabi ﷺ berdoa dan dua doanya dikabulkan.', N'Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah.', NULL);

COMMIT TRANSACTION;
