# Customer Onboarding Draft: Customer

- **Status:** DRAFT, for review by the implementation team
- **Generated:** 2026-12-02 01:05 by Database Import Workbench

## 1. Executive summary

- The restored database **hackdb2509** on **INWIN2025DBSRV** was deployed with application version **10250900** (latest `ToVersion` in `dbo.SchemaHistory`, recorded 11/30/2026 07:05:44 +05:30).
- **3 database upgrade file(s)** must be run with the CAD Database Utility, in order, to bring the database from **10.25.09.00** (`10250900`) to **11.00.02.00** (`11000200`), using `C:\Program Files\Intergraph\sql\upgrade` on the Application Server.
- The **Application Server (INHACKATHONSRV)** receives .NET, Chocolatey, the OnCall prerequisites and the OnCall application, and its firewall is turned off.
- **RabbitMQ** is installed and configured on **INHACKATHONSRV** (same machine as the Application Server) with virtual host `cad-listen`.
- The application is connected to the database through entry **qa_oncall_qa3db** in `C:\ProgramData\Intergraph\Cad\cad-global.json.config`.
- **Manual checkpoint:** the implementation team verifies the global users in SQL Server after the RabbitMQ configuration and before the ISM service is started.

## 2. Environment

| Item | Value |
|---|---|
| Application Server | INHACKATHONSRV |
| RabbitMQ Server | INHACKATHONSRV |
| Setup files folder | `C:\OnCall_Setup` |
| SQL Server | INWIN2025DBSRV |
| Database | hackdb2509 |
| Database configuration name | qa_oncall_qa3db |
| Database owner / user | qua_lsv_owner / qua_lsv_user |
| High availability type | AAG |
| RabbitMQ user / virtual host | ***** / cad-listen |

## 3. Current database version

Source: `SELECT TOP 1 * FROM dbo.SchemaHistory ORDER BY CreatedTime DESC`

| Column | Value |
|---|---|
| CreatedTerminal | INHSIONCALLQA3 |
| CreatedTime | 11/30/2026 07:05:44 +05:30 |
| FamilyName | CAD |
| FromVersion | NULL |
| NumberOfErrors | 0 |
| OperatingSystemUser | INHSIONCALLQA3$ |
| OperationType | definition |
| SchemaFileModifiedTime | 11/23/2026 23:19:18 +05:30 |
| SchemaFilePath | C:\Program Files\Intergraph\sql\db_schema_both.xml |
| SchemaHistoryId | 752306aa-ce64-49ef-b318-9d78115ba170 |
| Status | finished |
| Tag | 10.2509.1.632 |
| ToVersion | 10250900 |
| UpdatedTime | 11/30/2026 07:09:12 +05:30 |
| IsUpgradeFinalized | NULL |

**Deployed application version: 10250900**

## 4. Database upgrade path

Source: `C:\Program Files\Intergraph\sql\upgrade` on INHACKATHONSRV (26 file(s)).
Database ToVersion `10250900` = upgrade file version **`10250900`**. Latest version available in the folder: **`11000200`**.
Rule: start with the file whose FromVersion matches the database ToVersion, then continue with the file whose FromVersion matches the previous file's ToVersion, up to the latest version.

| # | FromVersion | ToVersion | Upgrade file (open in CAD Database Utility) | Other files |
|---|---|---|---|---|
| 1 | 10250900 (10.25.09.00) | 11000000 (11.00.00.00) | `10250900_to_11000000.xml` | `10250900_to_11000000.htm` |
| 2 | 11000000 (11.00.00.00) | 11000100 (11.00.01.00) | `11000000_to_11000100.xml` | `11000000_to_11000100.htm` |
| 3 | 11000100 (11.00.01.00) | 11000200 (11.00.02.00) | `11000100_to_11000200.xml` | `11000100_to_11000200.htm` |

Target database version after the upgrade: **11.00.02.00** (`11000200`)

Other files in the folder, not part of the version chain (review whether they apply): `11000200fixes.xml`, `PopulateCustomData.bat`, `PopulateCustomData.sql`, `PopulateCustomData.xml`, `upgrade_finalize.xml`, `upgrade_initialize.xml`

## 5. Implementation instructions

Run all commands in an elevated (Run as administrator) PowerShell. Status reflects this tool's run when the draft was generated.

### A. Application Server (INHACKATHONSRV)

1. **.NET installation** (Completed)  
   `C:\OnCall_Setup\_CommonSetup\release\scripts\InstallDotNet.ps1 -installerPath 'C:\OnCall_Setup\_CommonSetup\dotnet-install'`
2. **Chocolatey installation** (Completed)  
   `Set-ExecutionPolicy Bypass -Scope Process -Force; [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072; iex ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1'))`
3. **Turn off the Windows Firewall** (Completed)  
   `Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled False`
4. **OnCall prerequisite installation** (Completed)  
   `C:\OnCall_Setup\Delivery\Setup.ps1 -Upgrade -Products "cadglobalconfig", "ism", "ismadmin", "oncall.iis.install", "OnCall.iwaserver", "sqlsysclrtypes", "UrlRewrite", "vcredist140", "webdeploy", "maintaincaddb", "cad_db_utility"`
5. **OnCall installation** (Not selected in this run)  
   `C:\OnCall_Setup\Delivery\Setup.ps1 -Upgrade -Products "oncall.website", "recommendunit", "tracker", "schedulerservice", "cadbulkloader", "cadinstall.extension", "cfgparam", "restfulcad", "cadnotificationservice", "informer.CoreServices", "informer.ProviderModule", "featureflagservice", "devicenotification.coreservices", "OnCallConnectEF", "alertmodule", "OnCall.PSModule", "OnCall.CustomView", "OutlookCalendarService", "CalltakerConnectorTestbed", "OnCall.identity", "geomonitor", "AniAliTestTool", "oncall.webapi", "oncall.realtime.webapi", "OnCall.Strings", "OnCall.Configuration", "OnCall.Proxy", "admincommandsmodule", "adupdatemodule", "configserver", "dispatchcommandsservice", "geomodule", "infrastructuresupportservice", "oncall.dispatch", "oncall.infrastructure", "InquiryService"`
6. **Copy the services files** (Not selected in this run)  
   `C:\OnCall_Setup\_CommonSetup\release\deliverables\OrganizeIsmConfigs.ps1`

### B. RabbitMQ Server (INHACKATHONSRV)

1. **RabbitMQ installation** (Not selected in this run)  
   `C:\OnCall_Setup\_CommonSetup\release\deliverables\Install-RabbitMQ.ps1 -installerPath 'C:\OnCall_Setup\_CommonSetup\rabbitmq-install'`
2. **Configure RabbitMQ** (Not selected in this run)  
   `C:\OnCall_Setup\_CommonSetup\release\deliverables\ConfigureRabbitMQ.ps1 -RabbitMQUser "*****" -RabbitMQPassword "*****" -RabbitMQVirtualHost "cad-listen"`

### C. Manual checkpoint: global users

1. **Verification of global users under SQL Server (INWIN2025DBSRV) is to be performed by the Implementation team after the RabbitMQ configuration and prior to starting the ISM service.** Confirm at least that the owner `qua_lsv_owner` and the user `qua_lsv_user` exist with the expected permissions.

### D. Connect DB and Application (INHACKATHONSRV)

1. **Connect DB and Application** (Not selected in this run)  
   Add `qa_oncall_qa3db` to the HA database configurations of `C:\ProgramData\Intergraph\Cad\cad-global.json.config`:
   ```json
   "qa_oncall_qa3db": {
       "CONNECTION_STRING": "Server=INWIN2025DBSRV;Database=hackdb2509",
       "DATABASE_TYPE": "SQL Server",
       "ENCRYPTION_ALGORITHM": "PlainText",
       "HIGH_AVAILABILITY_TYPE": "AAG",
       "OWNER": "qua_lsv_owner",
       "USER": "qua_lsv_user",
       "USER_PASSWORD": "*****"
   }
   ```

### E. Database upgrade (10250900 → 11000200)

1. **Get the current version of the database:** run `select * from SchemaHistory order by CreatedTime desc` on `hackdb2509` (INWIN2025DBSRV). The latest `ToVersion` is **10250900** (upgrade file version `10250900`).
2. **Run the CAD Database Utility** on the Application Server (INHACKATHONSRV).
3. Use the **File** menu to open `C:\Program Files\Intergraph\sql\upgrade\10250900_to_11000000.xml` (FromVersion 10250900 → ToVersion 11000000) and run the upgrade. Its FromVersion matches the database ToVersion.
4. Use the **File** menu to open `C:\Program Files\Intergraph\sql\upgrade\11000000_to_11000100.xml` (FromVersion 11000000 → ToVersion 11000100) and run the upgrade.
5. Use the **File** menu to open `C:\Program Files\Intergraph\sql\upgrade\11000100_to_11000200.xml` (FromVersion 11000100 → ToVersion 11000200) and run the upgrade.
6. Run `select * from SchemaHistory order by CreatedTime desc` again and confirm the latest `ToVersion` is **11.00.02.00** (`11000200`).

### F. Start the ISM service

1. Start the ISM service only after checkpoint C is complete and the database upgrade (E) has been applied and verified.

## 6. Review and sign-off

| Role | Name | Date | Approved |
|---|---|---|---|
| Implementation lead | | | |
| Database administrator | | | |
| Customer representative | | | |
