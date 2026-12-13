IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [AuditLogs] (
        [Id] bigint NOT NULL IDENTITY,
        [OccurredAt] datetime2(3) NOT NULL,
        [ActorId] int NULL,
        [IpAddress] varchar(45) NULL,
        [Action] varchar(50) NOT NULL,
        [TargetType] varchar(50) NULL,
        [TargetId] int NULL,
        [Succeeded] bit NOT NULL,
        [Detail] nvarchar(1000) NULL,
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] int NOT NULL IDENTITY,
        [DisplayName] nvarchar(50) NOT NULL,
        [Honorific] nvarchar(20) NULL,
        [MemberNo] nvarchar(20) NULL,
        [Email2] nvarchar(256) NULL,
        [ClassName] nvarchar(40) NULL,
        [Teacher] nvarchar(40) NULL,
        [ClassTime] nvarchar(40) NULL,
        [ClassRoom] nvarchar(40) NULL,
        [Role] tinyint NOT NULL,
        [IsRegistered] bit NOT NULL,
        [IsSuspended] bit NOT NULL,
        [SuspendedAt] datetime2(3) NULL,
        [LastNoticeSentAt] datetime2(3) NULL,
        [LastLoginAt] datetime2(3) NULL,
        [CreatedAt] datetime2(3) NOT NULL,
        [UserName] nvarchar(50) NULL,
        [NormalizedUserName] nvarchar(50) NULL,
        [Email] nvarchar(256) NULL,
        [NormalizedEmail] nvarchar(256) NULL,
        [EmailConfirmed] bit NOT NULL,
        [PasswordHash] nvarchar(max) NULL,
        [SecurityStamp] nvarchar(max) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        [TwoFactorEnabled] bit NOT NULL,
        [LockoutEnd] datetimeoffset NULL,
        [LockoutEnabled] bit NOT NULL,
        [AccessFailedCount] int NOT NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [Groups] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(100) NOT NULL,
        [ParentGroupId] int NULL,
        [LeaderId] int NULL,
        [DeputyLeaderId] int NULL,
        [LeaderCanManageMembers] bit NOT NULL,
        [LeaderCanModerate] bit NOT NULL,
        [IsArchived] bit NOT NULL,
        CONSTRAINT [PK_Groups] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Groups_Groups_ParentGroupId] FOREIGN KEY ([ParentGroupId]) REFERENCES [Groups] ([Id]),
        CONSTRAINT [FK_Groups_Users_DeputyLeaderId] FOREIGN KEY ([DeputyLeaderId]) REFERENCES [Users] ([Id]),
        CONSTRAINT [FK_Groups_Users_LeaderId] FOREIGN KEY ([LeaderId]) REFERENCES [Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [LoginLogs] (
        [Id] bigint NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [LoginAt] datetime2(3) NOT NULL,
        [IpAddress] varchar(45) NULL,
        CONSTRAINT [PK_LoginLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LoginLogs_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [UserClaims] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_UserClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_UserClaims_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [UserLogins] (
        [LoginProvider] nvarchar(450) NOT NULL,
        [ProviderKey] nvarchar(450) NOT NULL,
        [ProviderDisplayName] nvarchar(max) NULL,
        [UserId] int NOT NULL,
        CONSTRAINT [PK_UserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
        CONSTRAINT [FK_UserLogins_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [UserTokens] (
        [UserId] int NOT NULL,
        [LoginProvider] nvarchar(450) NOT NULL,
        [Name] nvarchar(450) NOT NULL,
        [Value] nvarchar(max) NULL,
        CONSTRAINT [PK_UserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
        CONSTRAINT [FK_UserTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [GroupMembers] (
        [GroupId] int NOT NULL,
        [UserId] int NOT NULL,
        CONSTRAINT [PK_GroupMembers] PRIMARY KEY ([GroupId], [UserId]),
        CONSTRAINT [FK_GroupMembers_Groups_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [Groups] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_GroupMembers_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [Topics] (
        [Id] int NOT NULL IDENTITY,
        [GroupId] int NOT NULL,
        [Subject] nvarchar(500) NOT NULL,
        [SutraNo] varchar(10) NULL,
        [VolumeNo] int NULL,
        [CreatedById] int NULL,
        [CreatedAt] datetime2(3) NOT NULL,
        [LastReplyById] int NULL,
        [LastPostAt] datetime2(3) NOT NULL,
        [ReplyCount] int NOT NULL,
        [PinOrder] int NULL,
        [IsDeleted] bit NOT NULL,
        [DeletedById] int NULL,
        [DeletedAt] datetime2(3) NULL,
        CONSTRAINT [PK_Topics] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Topics_Groups_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [Groups] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Topics_Users_CreatedById] FOREIGN KEY ([CreatedById]) REFERENCES [Users] ([Id]),
        CONSTRAINT [FK_Topics_Users_DeletedById] FOREIGN KEY ([DeletedById]) REFERENCES [Users] ([Id]),
        CONSTRAINT [FK_Topics_Users_LastReplyById] FOREIGN KEY ([LastReplyById]) REFERENCES [Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [Posts] (
        [Id] int NOT NULL IDENTITY,
        [TopicId] int NOT NULL,
        [AuthorId] int NULL,
        [Content] nvarchar(max) NOT NULL,
        [CreatedAt] datetime2(3) NOT NULL,
        [IsDeleted] bit NOT NULL,
        [DeletedById] int NULL,
        [DeletedAt] datetime2(3) NULL,
        CONSTRAINT [PK_Posts] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Posts_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [Topics] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Posts_Users_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [Users] ([Id]),
        CONSTRAINT [FK_Posts_Users_DeletedById] FOREIGN KEY ([DeletedById]) REFERENCES [Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [TopicReads] (
        [TopicId] int NOT NULL,
        [UserId] int NOT NULL,
        [LastReadAt] datetime2(3) NOT NULL,
        CONSTRAINT [PK_TopicReads] PRIMARY KEY ([UserId], [TopicId]),
        CONSTRAINT [FK_TopicReads_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [Topics] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_TopicReads_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE TABLE [Attachments] (
        [Id] int NOT NULL IDENTITY,
        [PostId] int NULL,
        [OriginalFileName] nvarchar(255) NOT NULL,
        [RelativePath] nvarchar(300) NOT NULL,
        [IsLegacy] bit NOT NULL,
        [FileSize] bigint NOT NULL,
        [UploadedById] int NULL,
        [UploadedAt] datetime2(3) NOT NULL,
        CONSTRAINT [PK_Attachments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Attachments_Posts_PostId] FOREIGN KEY ([PostId]) REFERENCES [Posts] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Attachments_Users_UploadedById] FOREIGN KEY ([UploadedById]) REFERENCES [Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Attachments_PostId] ON [Attachments] ([PostId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Attachments_UploadedAt] ON [Attachments] ([UploadedAt]) WHERE [PostId] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Attachments_UploadedById] ON [Attachments] ([UploadedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_ActorId_OccurredAt] ON [AuditLogs] ([ActorId], [OccurredAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_OccurredAt] ON [AuditLogs] ([OccurredAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_GroupMembers_UserId] ON [GroupMembers] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Groups_DeputyLeaderId] ON [Groups] ([DeputyLeaderId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Groups_LeaderId] ON [Groups] ([LeaderId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Groups_ParentGroupId] ON [Groups] ([ParentGroupId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_LoginLogs_UserId_LoginAt] ON [LoginLogs] ([UserId], [LoginAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Posts_AuthorId] ON [Posts] ([AuthorId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Posts_DeletedAt] ON [Posts] ([DeletedAt]) WHERE [IsDeleted] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Posts_DeletedById] ON [Posts] ([DeletedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Posts_TopicId_CreatedAt_Id] ON [Posts] ([TopicId], [CreatedAt], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TopicReads_TopicId] ON [TopicReads] ([TopicId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Topics_CreatedById] ON [Topics] ([CreatedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Topics_DeletedAt] ON [Topics] ([DeletedAt]) WHERE [IsDeleted] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Topics_DeletedById] ON [Topics] ([DeletedById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Topics_GroupId_IsDeleted_LastPostAt] ON [Topics] ([GroupId], [IsDeleted], [LastPostAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Topics_GroupId_SutraNo_VolumeNo] ON [Topics] ([GroupId], [SutraNo], [VolumeNo]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Topics_LastReplyById] ON [Topics] ([LastReplyById]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_UserClaims_UserId] ON [UserClaims] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_UserLogins_UserId] ON [UserLogins] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [EmailIndex] ON [Users] ([NormalizedEmail]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Users_DisplayName] ON [Users] ([DisplayName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UserNameIndex] ON [Users] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212161821_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261212161821_InitialCreate', N'10.0.16');
END;

COMMIT;
GO

