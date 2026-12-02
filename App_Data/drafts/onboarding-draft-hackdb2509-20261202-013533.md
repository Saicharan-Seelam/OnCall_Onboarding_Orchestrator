# Customer Onboarding Draft: Customer

- **Status:** DRAFT, for review by the implementation team
- **Generated:** 2026-12-02 01:35 by Database Import Workbench

## 1. Executive summary

- The restored database **hackdb2509** on **INWIN2025DBSRV** was deployed with application version **10250900** (latest `ToVersion` in `dbo.SchemaHistory`, recorded 11/30/2026 07:05:44 +05:30).
- **3 database upgrade file(s)** must be run with the CAD Database Utility, in order, to bring the database from **10.25.09.00** (`10250900`) to **11.00.02.00** (`11000200`), using `C:\Program Files\Intergraph\sql\upgrade` on the Application Server.
- **Schema changes on the upgrade path:** 11 new table(s), 41 new column(s), 10 retired table(s), 7 retired column(s), 16 altered column(s), 9 key/index change(s); 18 breaking change(s). Details in section 5.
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

Source: `SELECT TOP 1 * FROM dbo.SchemaHistory ORDER BY CreatedTime DESC` (version and audit columns only)

| Column | Value |
|---|---|
| CreatedTime | 11/30/2026 07:05:44 +05:30 |
| OperatingSystemUser | INHSIONCALLQA3$ |
| SchemaFileModifiedTime | 11/23/2026 23:19:18 +05:30 |
| ToVersion | 10250900 |
| UpdatedTime | 11/30/2026 07:09:12 +05:30 |

## 4. Database upgrade path

Source: `C:\Program Files\Intergraph\sql\upgrade` on INHACKATHONSRV (26 file(s)). Latest version available: **`11000200`**.
Rule: start with the file whose FromVersion matches the database ToVersion, then continue with the file whose FromVersion matches the previous file's ToVersion, up to the latest version. Each `.xml` has a matching `.htm` report.

| # | FromVersion | ToVersion | Upgrade file (open in CAD Database Utility) |
|---|---|---|---|
| 1 | 10250900 (10.25.09.00) | 11000000 (11.00.00.00) | `10250900_to_11000000.xml` |
| 2 | 11000000 (11.00.00.00) | 11000100 (11.00.01.00) | `11000000_to_11000100.xml` |
| 3 | 11000100 (11.00.01.00) | 11000200 (11.00.02.00) | `11000100_to_11000200.xml` |

Target database version after the upgrade: **11.00.02.00** (`11000200`)

Other files in the folder, not part of the version chain (review whether they apply): `11000200fixes.xml`, `PopulateCustomData.bat`, `PopulateCustomData.sql`, `PopulateCustomData.xml`, `upgrade_finalize.xml`, `upgrade_initialize.xml`

## 5. Schema changes (10250900 → 11000200)

Read from the upgrade `.xml` files on the path. Oracle-only and disabled (`execute = no`) actions are excluded. Each change is listed once, in the first version that makes it; check constraints and default values are shown as counts; keys, indexes and columns of new tables are folded into the table.

| Upgrade | New tables | New columns | Retired tables | Retired columns | Altered columns | Keys / indexes | Procedures, functions, triggers | Data scripts | Breaking |
|---|---|---|---|---|---|---|---|---|---|
| 10250900 → 11000000 | 11 | 41 | 10 | 7 | 15 | 8 | 4 | 6 | **18** |
| 11000000 → 11000100 | 0 | 0 | 0 | 0 | 1 | 1 | 0 | 2 | 0 |
| 11000100 → 11000200 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| **Total** | **11** | **41** | **10** | **7** | **16** | **9** | **4** | **8** | **18** |

### 10250900 → 11000000 (10.25.09.00 → 11.00.00.00)

- **⚠ Breaking changes (18):** 10 retired table(s); 7 retired column(s); check constraint `NextNumber_NextNumberValue_Check` on `NextNumber`. Applications or reports using the retired objects must be updated.
- **New table** `DefinedUnitAutoDispatch`: 9 column(s), 1 key(s)/index(es). 11.2 Change: Auto Dispatch shift information associated with defined units. _(repeated in 11000200)_
- **New table** `DispatchGroupResponseTimeHistory`: 14 column(s), 3 key(s)/index(es). This table records all of the changes to the DispatchGroupResponseTime table.
- **New table** `FeatureFlagHistory`: 12 column(s), 3 key(s)/index(es). This table is is used to record the history of changes to feature flags.
- **New table** `FeatureGroup`: 7 column(s), 2 key(s)/index(es). Defines the valid feature groups.
- **New table** `FeatureGroupHistory`: 8 column(s), 3 key(s)/index(es). The history of changes to feature groups.
- **New table** `FeatureGroupUserGroupAssociation`: 3 column(s), 1 key(s)/index(es). Defines the assoication between feature groups and user groups.
- **New table** `MacroArgument`: 9 column(s), 1 key(s)/index(es). Defines the arugments that can be associated with a macro
- **New table** `MacroCommand`: 9 column(s), 1 key(s)/index(es). Stores the commands associated with macros
- **New table** `MacroCommandArgument`: 9 column(s), 1 key(s)/index(es). The arguments for the commands used by macros
- **New table** `MacroDefinition`: 10 column(s), 2 key(s)/index(es). Stores the macro definitions. Macros will run multiple commands at a single time.
- **New table** `ParameterTableRowValue`: 22 column(s), 2 key(s)/index(es). This table contains parameter table data.
- **New columns (41):**
  - `ActiveUnit`: DestinationLocation (smallText)
  - `ActiveUnitHistory`: DestinationLocation (smallText)
  - `AgencyEvent`: ProQADispatchCode (smallIdentifier), TransportDestinationLocationId (bigint) _(repeated in 11000200)_
  - `AgencyEventHistory`: ProQADispatchCode (smallIdentifier), TransportDestinationLocationId (bigint) _(repeated in 11000200)_
  - `CommandLineKeyIn`: Description (veryLargeText)
  - `CommandLineKeyInArgument`: Description (veryLargeText)
  - `CommandLineUserPreference`: PersistRecentCommandsView (bit, NOT NULL), ShowDescriptorTextOnly (bit, NOT NULL), ShowResultsBasedOnStart (bit, NOT NULL)
  - `CommonPlace`: Area (mediumIdentifier) _(repeated in 11000200)_, City (mediumIdentifier) _(repeated in 11000200)_, State (mediumIdentifier) _(repeated in 11000200)_, StreetAddress (smallText) _(repeated in 11000200)_, SystemEsz (int) _(repeated in 11000200)_, ZipCode (smallIdentifier) _(repeated in 11000200)_
  - `DefinedEmployee`: DefinedOrganization (smallIdentifier)
  - `DefinedEventActivationCriterion`: AgencyId (smallIdentifier, NOT NULL) _(repeated in 11000200)_
  - `DefinedEventActivationCriterionHistory`: AgencyId (smallIdentifier, NOT NULL) _(repeated in 11000200)_
  - `DefinedORINumber`: PositionId (smallIdentifier)
  - `DefinedPosition`: DefinedOrganization (smallIdentifier)
  - `FeatureFlag`: AddedVersion (smallIdentifier), CreatedEmployeeId (int, NOT NULL), CreatedTime (datetimeoffset, NOT NULL), Description (mediumText), FeatureGroupId (uniqueidentifier), State (smallint, NOT NULL), UpdatedEmployeeId (int), UpdatedTime (datetimeoffset)
  - `ParameterListParameterValue`: AssociatedFeatureName (veryLargeIdentifier), AssociatedSettingName (veryLargeIdentifier)
  - `ParameterTable`: IsPrimaryKeyEnabled (bit, NOT NULL) _(repeated in 11000100)_, IsUniqueKeyEnabled (bit, NOT NULL) _(repeated in 11000200)_
  - `ParameterTableColumn`: KeyPosition (int) _(repeated in 11000100)_
  - `ScheduleComponent`: AllowSchedulingOnHolidays (bit, NOT NULL)
  - `ScheduleComponentHistory`: AllowSchedulingOnHolidays (bit, NOT NULL)
  - `SpecialAddress`: DefinedOrganization (smallIdentifier, NOT NULL)
  - `StationBoardTabDefinition`: FillListsSequentially (bit, NOT NULL) _(repeated in 11000100)_, MaxListsToDisplay (int, NOT NULL) _(repeated in 11000100)_, SyncScrollAcrossLists (bit, NOT NULL) _(repeated in 11000100)_
- **Retired tables (10):**
  - `CommonEventCommentStyleOverride`: This table was replaced by CommonEventCommentOverride.
  - `CommonEventCommentStyleOverrideHistory`: This table was replaced by CommonEventCommentOverrideHistory.
  - `DatabaseArchiveInstanceTableErasureDependency`: This table was replaced by DatabaseArchiveInstanceTableDependency.
  - `DatabaseArchiveInstanceTableErasureDependencyColumn`: This table was replaced by DatabaseArchiveInstanceTableDependencyColumn.
  - `MessageReceive`: This table was replaced by MessageDeliveryInfo.
  - `SopContact`, `SopContactCalendarComponent`, `SopContactCalendarComponentHistory`, `SopContactHistory`, `SopTaskContact`: The OnCall contact directory tables are now used instead of the SOP contact tables.
- **Retired columns (7):**
  - `AgencyEventTypeResponse`: IncidentCode, IncidentCodeDesc, ResponseCode, ResponseCodeDesc
  - `DatabaseArchiveInstanceHistory`: PurgeCopyInstance
  - `NextNumber`: NumberValue, RolloverFormat
- **Altered columns (15):**
  - `ActiveUnitDevice`: DeviceAlias → mediumIdentifier
  - `ActiveUnitDeviceHistory`: DeviceAlias → mediumIdentifier
  - `ActiveUnitEmployeeDevice`: DeviceAlias → mediumIdentifier
  - `ActiveUnitEmployeeDeviceHistory`: DeviceAlias → mediumIdentifier
  - `DefinedDevice`: DeviceAlias → mediumIdentifier
  - `DefinedEmployee`: DefinedOrganization now NOT NULL
  - `DefinedPosition`: DefinedOrganization now NOT NULL
  - `FeatureFlag`: FeatureName → veryLargeIdentifier
  - `LineupUnitDevice`: DeviceAlias → mediumIdentifier
  - `LineupUnitEmployeeDevice`: DeviceAlias → mediumIdentifier
  - `NextNumber`: NextNumberValue → bigint
  - `ParameterTableColumn`: ColumnPosition now NOT NULL
  - `SpecialAddress`: DefinedOrganization now NOT NULL
  - `WsiServiceScheduleState`: ErrorMessage → veryLargeText
  - `WsiServiceState`: ErrorMessage → veryLargeText
- **Keys and indexes (8):**
  - `AniAliCallInfo`: index `AniAliCallInfo_CustomData_Index` dropped
  - `DefinedEventActivationCriterion`: primaryKey `DefinedEventActivationCriterion_PrimaryKey` rebuilt (ActivationName, CriterionType, CriterionValue, AgencyId) _(repeated in 11000200)_
  - `EventTransportDestination`: index `EventTransportDestination_AgencyEventId_IsActive_Index` added (AgencyEventId, IsActive)
  - `GeoFencePermission`: uniqueKey `GeoFencePermission_UniqueKey` dropped, uniqueKey `GeoFencePermission_DeleteTrackingId_UniqueKey` added (DeleteTrackingId)
  - `ParameterTableColumn`: uniqueKey `ParameterTableColumn_UniqueKey` dropped
  - `SopTaskInstance`: index `SopTaskInstance_SopTaskName_TaskStatus_Index` added (SopTaskName, TaskStatus)
  - `Timer`: index `Timer_UnitId_TimerStatus_Index` added (UnitId, TimerStatus)
- **Constraints and defaults:** 183 check constraint(s) created and 37 dropped on 69 table(s); 30 default value(s) set on 18 table(s).
- **Procedures, functions and triggers (5):** `ingrjson_modify_datetimeoffset` (function), `CreateParameterTableUniqueKey` (procedure) _(repeated in 11000200)_, `DropParameterTableUniqueKey` (procedure) _(repeated in 11000200)_, `VerifyParameterTableUniqueKeyDefinition` (procedure) _(repeated in 11000200)_, `ParameterTableRowValue_Trigger` (trigger) _(repeated in 11000200)_
- **Data scripts run during the upgrade (6):**
  - `PopulateDatabaseArchiveInstance` (runs before the schema changes)
  - `DefinedEmployee` (updates existing data)
  - `DefinedPosition` (updates existing data)
  - `InformerRequest` (updates existing data)
  - `FeatureFlagHistory` (populates a new table)
  - `ParameterTableRowValue_ParameterTableRow` (populates a new table)

### 11000000 → 11000100 (11.00.00.00 → 11.00.01.00)

- **Altered columns (1):**
  - `ParameterTableRowValue`: ParameterTableRowValueId now allows NULL
- **Keys and indexes (1):**
  - `ParameterTableRowValue`: primaryKey `ParameterTableRowValue_PrimaryKey` rebuilt
- **Constraints and defaults:** 4 check constraint(s) created and 0 dropped on 3 table(s); 5 default value(s) set on 3 table(s).
- **Data scripts run during the upgrade (2):**
  - `set_rownumber_not_null` (runs before the schema changes): Ensure ParameterTableRowValue.RowNumber is defined as NOT NULL.
  - `CleanupInternalChanges` (clean-up after the schema changes)
- _13 further action(s) in this file repeat changes from an earlier version and are not listed again._

### 11000100 → 11000200 (11.00.01.00 → 11.00.02.00)

- **Constraints and defaults:** 9 check constraint(s) created and 1 dropped on 4 table(s); 9 default value(s) set on 5 table(s).
- _19 further action(s) in this file repeat changes from an earlier version and are not listed again._

## 6. Implementation instructions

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

## 7. Review and sign-off

| Role | Name | Date | Approved |
|---|---|---|---|
| Implementation lead | | | |
| Database administrator | | | |
| Customer representative | | | |
