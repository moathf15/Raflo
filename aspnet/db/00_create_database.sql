/*
  RIFLO — create the database (SQL Server 2019 / 2022). Run once, connected to master, then run
  01_schema.sql and 02_seed.sql connected to the new database. No GO.
*/
IF DB_ID(N'Riflo') IS NULL
  CREATE DATABASE Riflo COLLATE Arabic_100_CI_AS;
