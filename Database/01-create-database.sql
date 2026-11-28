/* Run this script from a connection that can create databases. */
IF DB_ID(N'HumanToSqlDemo') IS NULL
    CREATE DATABASE HumanToSqlDemo;
GO

