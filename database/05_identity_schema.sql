/* ============================================================================
   GridEye: Camera-Based Library Seat Monitoring System
   Script:  05_identity_schema.sql
   Purpose: Idempotently creates ASP.NET Core Identity tables in GridEyeDb
            (AspNetRoles, AspNetUsers with GridEye staff metadata, claims,
            logins, user-roles, and user-tokens). Safe to run on an existing
            GridEyeDb without altering existing occupancy or alert records.
   Target:  Microsoft SQL Server (SSMS / sqlcmd)
   ============================================================================ */

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE [GridEyeDb];
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.AspNetRoles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetRoles
    (
        Id               NVARCHAR(450) NOT NULL,
        Name             NVARCHAR(256) NULL,
        NormalizedName   NVARCHAR(256) NULL,
        ConcurrencyStamp NVARCHAR(MAX) NULL,

        CONSTRAINT PK_AspNetRoles PRIMARY KEY CLUSTERED (Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'RoleNameIndex' AND object_id = OBJECT_ID(N'dbo.AspNetRoles'))
    CREATE UNIQUE NONCLUSTERED INDEX RoleNameIndex
    ON dbo.AspNetRoles (NormalizedName)
    WHERE NormalizedName IS NOT NULL;
GO

IF OBJECT_ID(N'dbo.AspNetUsers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetUsers
    (
        Id                   NVARCHAR(450)      NOT NULL,
        FullName             NVARCHAR(150)      NOT NULL,
        IsActive             BIT                NOT NULL CONSTRAINT DF_AspNetUsers_IsActive DEFAULT (1),
        MustChangePassword   BIT                NOT NULL CONSTRAINT DF_AspNetUsers_MustChangePassword DEFAULT (0),
        CreatedAtUtc         DATETIME2(3)       NOT NULL CONSTRAINT DF_AspNetUsers_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
        LastLoginAtUtc       DATETIME2(3)       NULL,
        PasswordChangedAtUtc DATETIME2(3)       NULL,
        UserName             NVARCHAR(256)      NULL,
        NormalizedUserName   NVARCHAR(256)      NULL,
        Email                NVARCHAR(256)      NULL,
        NormalizedEmail      NVARCHAR(256)      NULL,
        EmailConfirmed       BIT                NOT NULL CONSTRAINT DF_AspNetUsers_EmailConfirmed DEFAULT (0),
        PasswordHash         NVARCHAR(MAX)      NULL,
        SecurityStamp        NVARCHAR(MAX)      NULL,
        ConcurrencyStamp     NVARCHAR(MAX)      NULL,
        PhoneNumber          NVARCHAR(MAX)      NULL,
        PhoneNumberConfirmed BIT                NOT NULL CONSTRAINT DF_AspNetUsers_PhoneNumberConfirmed DEFAULT (0),
        TwoFactorEnabled     BIT                NOT NULL CONSTRAINT DF_AspNetUsers_TwoFactorEnabled DEFAULT (0),
        LockoutEnd           DATETIMEOFFSET(7)  NULL,
        LockoutEnabled       BIT                NOT NULL CONSTRAINT DF_AspNetUsers_LockoutEnabled DEFAULT (1),
        AccessFailedCount    INT                NOT NULL CONSTRAINT DF_AspNetUsers_AccessFailedCount DEFAULT (0),

        CONSTRAINT PK_AspNetUsers PRIMARY KEY CLUSTERED (Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'EmailIndex' AND object_id = OBJECT_ID(N'dbo.AspNetUsers'))
    CREATE NONCLUSTERED INDEX EmailIndex
    ON dbo.AspNetUsers (NormalizedEmail);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UserNameIndex' AND object_id = OBJECT_ID(N'dbo.AspNetUsers'))
    CREATE UNIQUE NONCLUSTERED INDEX UserNameIndex
    ON dbo.AspNetUsers (NormalizedUserName)
    WHERE NormalizedUserName IS NOT NULL;
GO

IF OBJECT_ID(N'dbo.AspNetRoleClaims', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetRoleClaims
    (
        Id         INT           IDENTITY(1,1) NOT NULL,
        RoleId     NVARCHAR(450) NOT NULL,
        ClaimType  NVARCHAR(MAX) NULL,
        ClaimValue NVARCHAR(MAX) NULL,

        CONSTRAINT PK_AspNetRoleClaims PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_AspNetRoleClaims_AspNetRoles_RoleId FOREIGN KEY (RoleId)
            REFERENCES dbo.AspNetRoles (Id) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AspNetRoleClaims_RoleId' AND object_id = OBJECT_ID(N'dbo.AspNetRoleClaims'))
    CREATE NONCLUSTERED INDEX IX_AspNetRoleClaims_RoleId
    ON dbo.AspNetRoleClaims (RoleId);
GO

IF OBJECT_ID(N'dbo.AspNetUserClaims', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetUserClaims
    (
        Id         INT           IDENTITY(1,1) NOT NULL,
        UserId     NVARCHAR(450) NOT NULL,
        ClaimType  NVARCHAR(MAX) NULL,
        ClaimValue NVARCHAR(MAX) NULL,

        CONSTRAINT PK_AspNetUserClaims PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_AspNetUserClaims_AspNetUsers_UserId FOREIGN KEY (UserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AspNetUserClaims_UserId' AND object_id = OBJECT_ID(N'dbo.AspNetUserClaims'))
    CREATE NONCLUSTERED INDEX IX_AspNetUserClaims_UserId
    ON dbo.AspNetUserClaims (UserId);
GO

IF OBJECT_ID(N'dbo.AspNetUserLogins', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetUserLogins
    (
        LoginProvider       NVARCHAR(450) NOT NULL,
        ProviderKey         NVARCHAR(450) NOT NULL,
        ProviderDisplayName NVARCHAR(MAX) NULL,
        UserId              NVARCHAR(450) NOT NULL,

        CONSTRAINT PK_AspNetUserLogins PRIMARY KEY CLUSTERED (LoginProvider, ProviderKey),
        CONSTRAINT FK_AspNetUserLogins_AspNetUsers_UserId FOREIGN KEY (UserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AspNetUserLogins_UserId' AND object_id = OBJECT_ID(N'dbo.AspNetUserLogins'))
    CREATE NONCLUSTERED INDEX IX_AspNetUserLogins_UserId
    ON dbo.AspNetUserLogins (UserId);
GO

IF OBJECT_ID(N'dbo.AspNetUserRoles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetUserRoles
    (
        UserId NVARCHAR(450) NOT NULL,
        RoleId NVARCHAR(450) NOT NULL,

        CONSTRAINT PK_AspNetUserRoles PRIMARY KEY CLUSTERED (UserId, RoleId),
        CONSTRAINT FK_AspNetUserRoles_AspNetRoles_RoleId FOREIGN KEY (RoleId)
            REFERENCES dbo.AspNetRoles (Id) ON DELETE CASCADE,
        CONSTRAINT FK_AspNetUserRoles_AspNetUsers_UserId FOREIGN KEY (UserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AspNetUserRoles_RoleId' AND object_id = OBJECT_ID(N'dbo.AspNetUserRoles'))
    CREATE NONCLUSTERED INDEX IX_AspNetUserRoles_RoleId
    ON dbo.AspNetUserRoles (RoleId);
GO

IF OBJECT_ID(N'dbo.AspNetUserTokens', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AspNetUserTokens
    (
        UserId        NVARCHAR(450) NOT NULL,
        LoginProvider NVARCHAR(450) NOT NULL,
        Name          NVARCHAR(450) NOT NULL,
        Value         NVARCHAR(MAX) NULL,

        CONSTRAINT PK_AspNetUserTokens PRIMARY KEY CLUSTERED (UserId, LoginProvider, Name),
        CONSTRAINT FK_AspNetUserTokens_AspNetUsers_UserId FOREIGN KEY (UserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE
    );
END;
GO

PRINT 'GridEyeDb ASP.NET Core Identity schema created/verified successfully.';
GO
