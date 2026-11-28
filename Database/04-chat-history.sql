/* Run as a SQL Server administrator after the sample database exists. */
USE HumanToSqlDemo;
GO

IF OBJECT_ID(N'dbo.ChatConversations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ChatConversations
    (
        ConversationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ChatConversations PRIMARY KEY,
        OwnerId        UNIQUEIDENTIFIER NOT NULL,
        Title          NVARCHAR(160) NOT NULL CONSTRAINT DF_ChatConversations_Title DEFAULT N'New chat',
        CreatedAt      DATETIME2(0) NOT NULL CONSTRAINT DF_ChatConversations_CreatedAt DEFAULT SYSUTCDATETIME(),
        UpdatedAt      DATETIME2(0) NOT NULL CONSTRAINT DF_ChatConversations_UpdatedAt DEFAULT SYSUTCDATETIME()
    );
END;

IF OBJECT_ID(N'dbo.ChatMessages', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ChatMessages
    (
        MessageId      BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChatMessages PRIMARY KEY,
        ConversationId UNIQUEIDENTIFIER NOT NULL,
        [Role]         VARCHAR(12) NOT NULL,
        Content        NVARCHAR(MAX) NOT NULL,
        GeneratedSql   NVARCHAR(MAX) NULL,
        ResultsJson    NVARCHAR(MAX) NULL,
        CreatedAt      DATETIME2(0) NOT NULL CONSTRAINT DF_ChatMessages_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT FK_ChatMessages_ChatConversations FOREIGN KEY (ConversationId)
            REFERENCES dbo.ChatConversations(ConversationId) ON DELETE CASCADE,
        CONSTRAINT CK_ChatMessages_Role CHECK ([Role] IN ('user', 'assistant'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ChatConversations') AND name = N'IX_ChatConversations_Owner_Updated')
    CREATE INDEX IX_ChatConversations_Owner_Updated ON dbo.ChatConversations(OwnerId, UpdatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ChatMessages') AND name = N'IX_ChatMessages_Conversation_Message')
    CREATE INDEX IX_ChatMessages_Conversation_Message ON dbo.ChatMessages(ConversationId, MessageId DESC);
GO

/* Give the app read access only to sample business tables and write access only to chat tables. */
IF DATABASE_PRINCIPAL_ID(N'HumanToSqlReader') IS NOT NULL
BEGIN
    IF IS_ROLEMEMBER(N'db_datareader', N'HumanToSqlReader') = 1
        ALTER ROLE [db_datareader] DROP MEMBER [HumanToSqlReader];

    GRANT SELECT ON OBJECT::dbo.Customers TO [HumanToSqlReader];
    GRANT SELECT ON OBJECT::dbo.Orders TO [HumanToSqlReader];
    GRANT SELECT ON OBJECT::dbo.Products TO [HumanToSqlReader];
    GRANT SELECT ON OBJECT::dbo.Order_Items TO [HumanToSqlReader];
    GRANT SELECT, INSERT, UPDATE, DELETE ON OBJECT::dbo.ChatConversations TO [HumanToSqlReader];
    GRANT SELECT, INSERT, UPDATE, DELETE ON OBJECT::dbo.ChatMessages TO [HumanToSqlReader];
    GRANT VIEW DEFINITION TO [HumanToSqlReader];
END;
GO
