/*
   Run as a SQL Server administrator after creating HumanToSqlDemo.
   Replace the sample password before running. Use a unique strong password.
*/
USE master;
GO
IF SUSER_ID(N'HumanToSqlReader') IS NULL
    CREATE LOGIN [HumanToSqlReader]
    WITH PASSWORD = N'Hellow@123', CHECK_POLICY = ON;
GO

USE HumanToSqlDemo;
GO
IF DATABASE_PRINCIPAL_ID(N'HumanToSqlReader') IS NULL
    CREATE USER [HumanToSqlReader] FOR LOGIN [HumanToSqlReader];
ALTER ROLE [db_datareader] ADD MEMBER [HumanToSqlReader];
GRANT VIEW DEFINITION TO [HumanToSqlReader];
GO
