/*
016_McpReadsEmployeeIdentityLinks.sql

Board row 10464 (D29 in /ask). Ian, 21 Dec 2026: "yes please update whatever needs updating on the mcp side". The MCP server's
get_employee_performance grades people as the app does, but its login (mcp_app) could not read the list of approved earlier
Deltek IDs, so /ask would grade Mark Bakhtavar on E0062 alone.

CHANGES: lets mcp_app into KorTransmittals and gives it SELECT on dbo.EmployeeIdentityLink, that one table and nothing else.
Until it is applied, /ask still answers and says the list could not be read.

APPLY as sa on KOR-APP01\SQLEXPRESS, on Ian's yes. Safe to run twice.
Read back: the last SELECT returns 1 row: mcp_app, SELECT, EmployeeIdentityLink.
*/
USE KorTransmittals;
GO
IF DATABASE_PRINCIPAL_ID(N'mcp_app') IS NULL
    CREATE USER mcp_app FOR LOGIN mcp_app;
GO
GRANT SELECT ON dbo.EmployeeIdentityLink TO mcp_app;
GO
SELECT pr.name AS LoginUser, pe.permission_name AS Permission, OBJECT_NAME(pe.major_id) AS TableName
FROM sys.database_permissions pe JOIN sys.database_principals pr ON pr.principal_id = pe.grantee_principal_id
WHERE pr.name = N'mcp_app' AND pe.class = 1;
GO
