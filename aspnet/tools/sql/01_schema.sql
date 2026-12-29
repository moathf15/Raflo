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
