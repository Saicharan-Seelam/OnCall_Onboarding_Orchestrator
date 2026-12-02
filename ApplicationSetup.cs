using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

record SetupRequest(
    string? AppServer,
    string? RabbitServer,
    string? Username,
    string? Password,
    string? TargetRoot,
    string? RabbitUser,
    string? RabbitPassword,
    string? RabbitVirtualHost,
    string[]? Steps,
    bool UseSsl = false,
    int? Port = null,
    string? DbServer = null,
    string? DbName = null,
    string? DbConfigName = null,
    string? DbOwner = null,
    string? DbUser = null,
    string? DbUserPassword = null,
    string? DbHaType = null,
    string? DbAuthType = null,
    string? DbLogin = null,
    string? DbLoginPassword = null,
    bool DbTrustServerCertificate = false,
    string? CustomerName = null,
    bool PauseForReview = true,
    string? UpgradeDir = null);

record SetupServerTestRequest(string? Server, string? Username, string? Password, string? TargetRoot, bool UseSsl = false, int? Port = null);

record DatabaseInfoRequest(string? Server, string? Database, string? AuthType, string? Username, string? Password, bool TrustServerCertificate = false);

/// <summary>Draft and DatabaseConnection steps run on the Application Server.</summary>
enum SetupTarget { AppServer, RabbitServer, DatabaseConnection, Draft }

/// <param name="Code">PowerShell run on the target server. <c>$p</c> holds the step parameters.</param>
sealed record SetupStepDefinition(string Id, string Title, SetupTarget Target, string Command, string Code);

static class SetupSteps
{
    public const string AppPrereqProducts = "\"cadglobalconfig\", \"ism\", \"ismadmin\", \"oncall.iis.install\", \"OnCall.iwaserver\", \"sqlsysclrtypes\", \"UrlRewrite\", \"vcredist140\", \"webdeploy\", \"maintaincaddb\", \"cad_db_utility\"";

    public const string OnCallProducts = "\"oncall.website\", \"recommendunit\", \"tracker\", \"schedulerservice\", \"cadbulkloader\", \"cadinstall.extension\", \"cfgparam\", \"restfulcad\", \"cadnotificationservice\", \"informer.CoreServices\", \"informer.ProviderModule\", \"featureflagservice\", \"devicenotification.coreservices\", \"OnCallConnectEF\", \"alertmodule\", \"OnCall.PSModule\", \"OnCall.CustomView\", \"OutlookCalendarService\", \"CalltakerConnectorTestbed\", \"OnCall.identity\", \"geomonitor\", \"AniAliTestTool\", \"oncall.webapi\", \"oncall.realtime.webapi\", \"OnCall.Strings\", \"OnCall.Configuration\", \"OnCall.Proxy\", \"admincommandsmodule\", \"adupdatemodule\", \"configserver\", \"dispatchcommandsservice\", \"geomodule\", \"infrastructuresupportservice\", \"oncall.dispatch\", \"oncall.infrastructure\", \"InquiryService\"";

    private static readonly int OnCallProductCount = OnCallProducts.Split(',').Length;

    public static readonly SetupStepDefinition[] All =
    [
        new("app-dotnet", ".NET installation", SetupTarget.AppServer,
            "C:\\OnCall_Setup\\_CommonSetup\\release\\scripts\\InstallDotNet.ps1 -installerPath 'C:\\OnCall_Setup\\_CommonSetup\\dotnet-install'",
            "Invoke-SetupScript (Join-Path $p.Root '_CommonSetup\\release\\scripts\\InstallDotNet.ps1') @{ installerPath = (Join-Path $p.Root '_CommonSetup\\dotnet-install') }"),
        new("app-choco", "Chocolatey installation", SetupTarget.AppServer,
            "iex ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1'))",
            """
            if (Get-Command choco -ErrorAction SilentlyContinue) {
                Write-Output "Chocolatey is already installed: $((Get-Command choco).Source)"
            } else {
                [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072
                $ErrorActionPreference = 'Continue'
                Invoke-Expression ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1'))
                $ErrorActionPreference = 'Stop'
                if (-not (Test-Path (Join-Path $env:ProgramData 'chocolatey\bin\choco.exe'))) { throw "Chocolatey was not installed. The server needs internet access to community.chocolatey.org." }
            }
            """),
        new("app-firewall", "Turn off Windows Firewall", SetupTarget.AppServer,
            "Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled False",
            """
            Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled False
            Get-NetFirewallProfile | ForEach-Object { "Firewall profile $($_.Name): Enabled=$($_.Enabled)" }
            """),
        new("app-prereq", "OnCall prerequisite installation", SetupTarget.AppServer,
            "C:\\OnCall_Setup\\Delivery\\Setup.ps1 -Upgrade -Products " + AppPrereqProducts,
            "Invoke-SetupScript (Join-Path $p.Root 'Delivery\\Setup.ps1') @{ Upgrade = $true; Products = @(" + AppPrereqProducts + ") }"),
        new("app-draft", "Generate onboarding draft", SetupTarget.Draft,
            "Latest SchemaHistory.ToVersion of the database + version hops in " + OnboardingDraft.UpgradeDir,
            OnboardingDraft.ListUpgradeCode),
        new("app-oncall", "OnCall installation", SetupTarget.AppServer,
            "C:\\OnCall_Setup\\Delivery\\Setup.ps1 -Upgrade -Products \"oncall.website\", \"recommendunit\", ... (" + OnCallProductCount + " products)",
            "Invoke-SetupScript (Join-Path $p.Root 'Delivery\\Setup.ps1') @{ Upgrade = $true; Products = @(" + OnCallProducts + ") }"),
        new("app-ismconfig", "Copy the services files", SetupTarget.AppServer,
            "C:\\OnCall_Setup\\_CommonSetup\\release\\deliverables\\OrganizeIsmConfigs.ps1",
            "Invoke-SetupScript (Join-Path $p.Root '_CommonSetup\\release\\deliverables\\OrganizeIsmConfigs.ps1')"),
        new("rabbit-install", "RabbitMQ installation", SetupTarget.RabbitServer,
            "C:\\OnCall_Setup\\_CommonSetup\\release\\deliverables\\Install-RabbitMQ.ps1 -installerPath 'C:\\OnCall_Setup\\_CommonSetup\\rabbitmq-install'",
            "Invoke-SetupScript (Join-Path $p.Root '_CommonSetup\\release\\deliverables\\Install-RabbitMQ.ps1') @{ installerPath = (Join-Path $p.Root '_CommonSetup\\rabbitmq-install') }"),
        new("rabbit-config", "Configure RabbitMQ", SetupTarget.RabbitServer,
            "C:\\OnCall_Setup\\_CommonSetup\\release\\deliverables\\ConfigureRabbitMQ.ps1 -RabbitMQUser <user> -RabbitMQPassword ***** -RabbitMQVirtualHost <vhost>",
            "Invoke-SetupScript (Join-Path $p.Root '_CommonSetup\\release\\deliverables\\ConfigureRabbitMQ.ps1') @{ RabbitMQUser = $p.RabbitUser; RabbitMQPassword = $p.RabbitPassword; RabbitMQVirtualHost = $p.RabbitVirtualHost }"),
        new("db-upgrade", "Upgrade the database", SetupTarget.AppServer,
            "C:\\OnCall_Setup\\Delivery\\Upgrade.ps1 -Database <dbname>",
            "Invoke-SetupScript (Join-Path $p.Root 'Delivery\\Upgrade.ps1') @{ Database = $p.DbName; Server = $p.DbServer }"),
        new("app-ism-start", "Start ISM", SetupTarget.AppServer,
            "Start-Service -Name ISM",
            """
            $service = Get-Service -Name 'ISM' -ErrorAction SilentlyContinue
            if ($service -eq $null) { throw "ISM service not found. Ensure ISM is installed." }
            if ($service.Status -eq 'Running') {
                Write-Output "ISM service is already running."
            } else {
                Start-Service -Name 'ISM' -ErrorAction Stop
                Write-Output "ISM service started successfully."
            }
            """),
        new("db-config", "Connect DB and Application", SetupTarget.DatabaseConnection,
            "Add/update <configuration name> in the HA database configurations of C:\\ProgramData\\Intergraph\\Cad\\cad-global.json.config",
            DbConfigCode),
    ];

    // Adds or replaces the database entry under the HA database configurations element of cad-global.json.config.
    private const string DbConfigCode = """
        $path = Join-Path $env:ProgramData 'Intergraph\Cad\cad-global.json.config'
        if (-not (Test-Path -LiteralPath $path)) { throw "$path not found. Check that the OnCall prerequisites (cadglobalconfig) are installed." }
        $bytes = [IO.File]::ReadAllBytes($path)
        $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
        $config = [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF) | ConvertFrom-Json

        function Find-HaSection($node, [string]$trail, [int]$depth) {
            if ($depth -gt 8 -or $node -isnot [System.Management.Automation.PSCustomObject]) { return $null }
            foreach ($prop in $node.PSObject.Properties) {
                if (($prop.Name -replace '[^A-Za-z]', '') -match '^(HA|HIGHAVAILABILITY)DATABASECONFIGURATIONS?$') {
                    return [pscustomobject]@{ Parent = $node; Name = $prop.Name; Path = "$trail$($prop.Name)" }
                }
            }
            foreach ($prop in $node.PSObject.Properties) {
                $found = Find-HaSection $prop.Value "$trail$($prop.Name)." ($depth + 1)
                if ($found) { return $found }
            }
            return $null
        }
        $ha = Find-HaSection $config '' 0
        if (-not $ha) { throw "No HA database configurations element found in $path. Top-level elements: $(($config.PSObject.Properties.Name) -join ', ')" }
        $section = $ha.Parent.($ha.Name)
        if ($section -isnot [System.Management.Automation.PSCustomObject]) {
            $section = New-Object PSObject
            $ha.Parent.($ha.Name) = $section
        }

        $entry = [pscustomobject][ordered]@{
            CONNECTION_STRING       = $p.ConnectionString
            DATABASE_TYPE           = 'SQL Server'
            ENCRYPTION_ALGORITHM    = 'PlainText'
            HIGH_AVAILABILITY_TYPE  = $p.HaType
            OWNER                   = $p.Owner
            USER                    = $p.User
            USER_PASSWORD           = $p.UserPassword
        }
        $existing = $section.PSObject.Properties[$p.ConfigName]
        if ($existing) { $section.PSObject.Properties.Remove($existing.Name); $action = 'Updated' } else { $action = 'Added' }
        $section | Add-Member -NotePropertyName $p.ConfigName -NotePropertyValue $entry

        $backup = "$path.$(Get-Date -Format 'yyyyMMdd-HHmmss').bak"
        Copy-Item -LiteralPath $path -Destination $backup
        Write-Output "Backup saved: $backup"
        [IO.File]::WriteAllText($path, ($config | ConvertTo-Json -Depth 100), (New-Object Text.UTF8Encoding($hasBom)))

        # Read back to confirm the file is valid JSON and contains the entry.
        $check = (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json)
        foreach ($part in $ha.Path.Split('.')) { $check = $check.$part }
        if (-not $check.($p.ConfigName)) { throw "The entry was not found after saving $path." }
        Write-Output "$action '$($p.ConfigName)' under $($ha.Path) in $path"
        Write-Output "  CONNECTION_STRING: $($p.ConnectionString)"
        Write-Output "  HIGH_AVAILABILITY_TYPE: $($p.HaType)  OWNER: $($p.Owner)  USER: $($p.User)  USER_PASSWORD: *****"
        """;

    public static string Wrap(string code) => """
        param($p)
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        try { Set-ExecutionPolicy Bypass -Scope Process -Force } catch { }
        # Remote sessions inherit the WinRM service's environment, so variables added by earlier installers
        # (e.g. ISM/OnCall paths) are missing until a reboot. Reload them from the registry.
        foreach ($scope in 'Machine', 'User') {
            foreach ($e in [Environment]::GetEnvironmentVariables($scope).GetEnumerator()) {
                if ($e.Key -notin 'Path', 'PSModulePath', 'USERNAME', 'TEMP', 'TMP') { Set-Item -Path "env:$($e.Key)" -Value $e.Value }
            }
        }
        $env:Path = (@([Environment]::GetEnvironmentVariable('Path', 'Machine'), [Environment]::GetEnvironmentVariable('Path', 'User')) | Where-Object { $_ }) -join ';'
        $env:PSModulePath = (@($env:PSModulePath -split ';') + @([Environment]::GetEnvironmentVariable('PSModulePath', 'Machine') -split ';') | Where-Object { $_ } | Select-Object -Unique) -join ';'
        function Invoke-SetupScript([string]$Path, [hashtable]$Arguments = @{}) {
            if (-not (Test-Path -LiteralPath $Path)) { throw "Script not found: $Path. Check that the setup files were copied to $($p.Root)." }
            Write-Output "> $Path"
            $global:LASTEXITCODE = 0
            Push-Location (Split-Path -Parent $Path)
            try {
                # Setup scripts may rely on non-terminating errors, so do not force them to stop.
                $ErrorActionPreference = 'Continue'
                & $Path @Arguments
            } finally { Pop-Location }
            if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Path) exited with code $LASTEXITCODE." }
        }
        try {
        """ + "\n" + code + "\n" + """
            Write-Output '__STEP_OK__'
        } catch {
            Write-Output "__STEP_FAILED__ $($_.Exception.Message)"
        }
        """;
}

/// <summary>Runs PowerShell locally or on a remote server (WinRM) and streams its output.</summary>
static class PowerShellRunner
{
    private const string RunnerScript = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        $payload = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd().Trim())) | ConvertFrom-Json
        $body = [ScriptBlock]::Create($payload.Body)
        try {
            if ($payload.Local) {
                & $body $payload.Params *>&1 | Out-String -Stream -Width 300
            } else {
                $opt = @{ ComputerName = $payload.Computer; ErrorAction = 'Stop' }
                if ($payload.User) { $opt.Credential = New-Object System.Management.Automation.PSCredential($payload.User, (ConvertTo-SecureString ([string]$payload.Password) -AsPlainText -Force)) }
                # HTTPS (5986) works with non-domain machines without TrustedHosts; VM certificates are typically self-signed.
                if ($payload.UseSsl) { $opt.UseSSL = $true; $opt.SessionOption = New-PSSessionOption -SkipCACheck -SkipCNCheck -SkipRevocationCheck }
                # Over HTTP, a client that is not domain-joined (e.g. Entra ID-joined) can still use Kerberos with explicit credentials.
                elseif ($payload.User) { $opt.Authentication = 'Kerberos' }
                if ($payload.Port) { $opt.Port = [int]$payload.Port }
                Invoke-Command @opt -ScriptBlock $body -ArgumentList $payload.Params *>&1 | Out-String -Stream -Width 300
            }
        } catch {
            Write-Output "__STEP_FAILED__ $($_.Exception.Message)"
            exit 1
        }
        """;

    private static readonly object WriteGate = new();
    private static string? _runnerPath;

    private static string EnsureRunner()
    {
        lock (WriteGate)
        {
            if (_runnerPath is not null && File.Exists(_runnerPath)) return _runnerPath;
            var dir = Path.GetFullPath("App_Data");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "setup-runner.ps1");
            File.WriteAllText(path, RunnerScript, new UTF8Encoding(true));
            return _runnerPath = path;
        }
    }

    public static bool IsLocal(string server)
    {
        var s = server.Trim();
        return s is "." or "localhost" or "127.0.0.1" or "::1"
            || s.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            || s.StartsWith(Environment.MachineName + ".", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<int> RunAsync(object payload, Action<string> onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", EnsureRunner() })
            psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // Passwords travel over stdin, never on the command line.
        var json = JsonSerializer.Serialize(payload);
        await process.StandardInput.WriteAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));
        process.StandardInput.Close();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        process.WaitForExit();
        return process.ExitCode;
    }
}

enum SetupStatus { Pending, Running, Succeeded, Failed, Skipped, Cancelled }

sealed class SetupStepState(SetupStepDefinition definition, string server, bool selected)
{
    public SetupStepDefinition Definition { get; } = definition;
    public string Server { get; } = server;
    public bool Selected { get; } = selected;
    public SetupStatus Status { get; set; } = selected ? SetupStatus.Pending : SetupStatus.Skipped;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Message { get; set; }
    public List<string> Log { get; } = [];
}

sealed class SetupJob
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..12];
    public DateTime StartedAt { get; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public SetupStatus Status { get; set; } = SetupStatus.Running;
    public required List<SetupStepState> Steps { get; init; }
    public required string LogFile { get; init; }
    public CancellationTokenSource Cancellation { get; } = new();
    public object Gate { get; } = new();
    public bool AwaitingReview { get; set; }
    public string? DraftFile { get; set; }
    public TaskCompletionSource ReviewGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

sealed class SetupJobService(ILogger<SetupJobService> logger)
{
    private const int MaxLogLinesReturned = 400;
    private static readonly Regex RootPattern = new(@"^[A-Za-z]:\\", RegexOptions.Compiled);
    private readonly object _gate = new();
    private SetupJob? _current;

    public SetupJob? Current => _current;

    public SetupJob Start(SetupRequest r)
    {
        var selected = new HashSet<string>(r.Steps ?? [], StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0) throw new InvalidOperationException("Select at least one installation step.");
        var unknown = selected.Where(s => SetupSteps.All.All(d => d.Id != s)).ToArray();
        if (unknown.Length > 0) throw new InvalidOperationException("Unknown step(s): " + string.Join(", ", unknown));

        var chosen = SetupSteps.All.Where(d => selected.Contains(d.Id)).ToArray();
        if (!string.IsNullOrWhiteSpace(r.Username) && string.IsNullOrEmpty(r.Password))
            throw new InvalidOperationException($"Enter the password for '{r.Username.Trim()}' (passwords are not kept after the page is reloaded), or clear the user name to use the Windows account running this application.");
        if (chosen.Any(d => d.Target != SetupTarget.RabbitServer) && string.IsNullOrWhiteSpace(r.AppServer))
            throw new InvalidOperationException("Enter the Application Server machine name.");
        if (chosen.Any(d => d.Target == SetupTarget.RabbitServer) && string.IsNullOrWhiteSpace(r.RabbitServer))
            throw new InvalidOperationException("Enter the RabbitMQ Server machine name.");
        if (string.IsNullOrWhiteSpace(r.TargetRoot) || !RootPattern.IsMatch(r.TargetRoot.Trim()))
            throw new InvalidOperationException("The setup folder on the servers must be a local path such as C:\\OnCall_Setup.");
        if (selected.Contains("rabbit-config") && (string.IsNullOrWhiteSpace(r.RabbitUser) || string.IsNullOrEmpty(r.RabbitPassword) || string.IsNullOrWhiteSpace(r.RabbitVirtualHost)))
            throw new InvalidOperationException("Enter the RabbitMQ user, password and virtual host to configure RabbitMQ.");
        if (selected.Contains("db-config"))
        {
            var missing = new (string? Value, string Label)[]
            {
                (r.DbServer, "SQL Server"), (r.DbName, "database name"), (r.DbConfigName, "database configuration name"),
                (r.DbOwner, "owner"), (r.DbUser, "user"), (r.DbUserPassword, "user password"), (r.DbHaType, "high availability type"),
            }.Where(x => string.IsNullOrWhiteSpace(x.Value)).Select(x => x.Label).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException("Database connection: enter the " + string.Join(", ", missing) + ".");
        }
        if (selected.Contains("app-draft"))
        {
            if (string.IsNullOrWhiteSpace(r.DbServer) || string.IsNullOrWhiteSpace(r.DbName))
                throw new InvalidOperationException("Onboarding draft: enter the SQL Server and database name in 'Connect DB and Application'; the draft reads the database version from them.");
            if (string.Equals(r.DbAuthType, "sql", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(r.DbLogin))
                throw new InvalidOperationException("Onboarding draft: enter the SQL login used to read the database.");
        }

        lock (_gate)
        {
            if (_current is { Status: SetupStatus.Running })
                throw new InvalidOperationException("An installation is already running. Wait for it to finish or cancel it.");

            var logDir = Path.GetFullPath(Path.Combine("App_Data", "setup-logs"));
            Directory.CreateDirectory(logDir);
            var job = new SetupJob
            {
                Steps = SetupSteps.All.Select(d => new SetupStepState(d,
                    (d.Target == SetupTarget.RabbitServer ? r.RabbitServer : r.AppServer)?.Trim() ?? "",
                    selected.Contains(d.Id))).ToList(),
                LogFile = Path.Combine(logDir, $"setup-{DateTime.Now:yyyyMMdd-HHmmss}.log"),
            };
            _current = job;
            _ = Task.Run(() => RunAsync(job, r));
            return job;
        }
    }

    public bool Cancel(string id)
    {
        var job = _current;
        if (job is null || job.Id != id || job.Status != SetupStatus.Running) return false;
        job.Cancellation.Cancel();
        return true;
    }

    private async Task RunAsync(SetupJob job, SetupRequest r)
    {
        var ct = job.Cancellation.Token;
        var secrets = new[] { r.Password, r.RabbitPassword, r.DbUserPassword, r.DbLoginPassword }.Where(s => !string.IsNullOrEmpty(s)).Cast<string>().ToArray();
        try
        {
            foreach (var step in job.Steps.Where(s => s.Selected))
            {
                if (ct.IsCancellationRequested) break;
                var d = step.Definition;
                lock (job.Gate) { step.Status = SetupStatus.Running; step.StartedAt = DateTime.UtcNow; }
                Append(job, step, $"=== {d.Title} on {step.Server} ===", secrets);

                var local = PowerShellRunner.IsLocal(step.Server);
                DbVersionInfo? draftDb = null;
                var parameters = new Dictionary<string, object?>
                {
                    ["Root"] = r.TargetRoot!.Trim(),
                    ["RabbitUser"] = d.Id == "rabbit-config" ? r.RabbitUser : null,
                    ["RabbitPassword"] = d.Id == "rabbit-config" ? r.RabbitPassword : null,
                    ["RabbitVirtualHost"] = d.Id == "rabbit-config" ? r.RabbitVirtualHost : null,
                };
                if (d.Id == "db-config")
                {
                    parameters["ConfigName"] = r.DbConfigName!.Trim();
                    parameters["ConnectionString"] = $"Server={r.DbServer!.Trim()};Database={r.DbName!.Trim()}";
                    parameters["Owner"] = r.DbOwner!.Trim();
                    parameters["User"] = r.DbUser!.Trim();
                    parameters["UserPassword"] = r.DbUserPassword;
                    parameters["HaType"] = r.DbHaType!.Trim();
                }
                if (d.Id == "app-draft")
                {
                    parameters["UpgradeDir"] = OnboardingDraft.UpgradeDirFor(r);
                    try
                    {
                        Append(job, step, $"Reading the latest SchemaHistory record from {r.DbName} on {r.DbServer} ...", secrets);
                        draftDb = await OnboardingDraft.ReadDatabaseVersionAsync(r, ct);
                        Append(job, step, $"Database deployed with version {draftDb.ToVersion} (from {draftDb.Table}{(draftDb.CreatedTime is null ? "" : $", {draftDb.CreatedTime}")}).", secrets);
                        parameters["FromKey"] = OnboardingDraft.ToKey(draftDb.ToVersion);
                    }
                    catch (OperationCanceledException)
                    {
                        Append(job, step, "Cancelled by user.", secrets);
                        Finish(job, step, SetupStatus.Cancelled, "Cancelled by user.");
                        break;
                    }
                    catch (Exception ex)
                    {
                        var message = Mask("Could not read the database version: " + ex.Message, secrets);
                        Append(job, step, "FAILED: " + message, secrets);
                        Finish(job, step, SetupStatus.Failed, message);
                        break;
                    }
                }
                var upgradeItems = new List<UpgradeItem>();
                var schemaChanges = new List<SchemaChange>();
                var payload = new
                {
                    Local = local,
                    Computer = step.Server,
                    User = string.IsNullOrWhiteSpace(r.Username) ? null : r.Username.Trim(),
                    Password = r.Password,
                    r.UseSsl,
                    r.Port,
                    Body = SetupSteps.Wrap(d.Code),
                    Params = parameters,
                };

                string? failure = null;
                var ok = false;
                int exitCode;
                try
                {
                    exitCode = await PowerShellRunner.RunAsync(payload, line =>
                    {
                        if (line.StartsWith("__STEP_OK__", StringComparison.Ordinal)) ok = true;
                        else if (line.StartsWith("__STEP_FAILED__", StringComparison.Ordinal)) failure = Mask(line["__STEP_FAILED__".Length..].Trim(), secrets);
                        else if (line.StartsWith("__ITEM__", StringComparison.Ordinal))
                        {
                            using var item = JsonDocument.Parse(line["__ITEM__".Length..]);
                            var e = item.RootElement;
                            upgradeItems.Add(new UpgradeItem(e.GetProperty("name").GetString() ?? "", e.GetProperty("folder").GetBoolean(), e.GetProperty("files").GetInt32(), e.GetProperty("size").GetInt64()));
                        }
                        else if (line.StartsWith("__CHANGE__", StringComparison.Ordinal))
                        {
                            var change = JsonSerializer.Deserialize<SchemaChange>(line["__CHANGE__".Length..]);
                            if (change is not null) schemaChanges.Add(change);
                        }
                        else Append(job, step, line, secrets);
                    }, ct);
                }
                catch (OperationCanceledException)
                {
                    Append(job, step, "Cancelled by user.", secrets);
                    Finish(job, step, SetupStatus.Cancelled, "Cancelled by user.");
                    break;
                }

                if (ok && failure is null && exitCode == 0 && d.Id == "app-draft")
                {
                    try
                    {
                        failure = await CompleteDraftAsync(job, step, r, draftDb!, upgradeItems, schemaChanges, secrets, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        Finish(job, step, SetupStatus.Cancelled, "Cancelled by user.");
                        break;
                    }
                    catch (Exception ex)
                    {
                        failure = Mask("Could not generate the draft: " + ex.Message, secrets);
                    }
                }

                if (ok && failure is null && exitCode == 0)
                {
                    Finish(job, step, SetupStatus.Succeeded, null);
                    if (d.Id == "app-draft" && r.PauseForReview && job.Steps.Any(s => s.Status == SetupStatus.Pending))
                    {
                        Append(job, step, "Paused: review the onboarding draft, then click 'Continue installation'.", secrets);
                        lock (job.Gate) job.AwaitingReview = true;
                        try { await job.ReviewGate.Task.WaitAsync(ct); }
                        catch (OperationCanceledException) { break; }
                        finally { lock (job.Gate) job.AwaitingReview = false; }
                        Append(job, step, "Draft reviewed; continuing the installation.", secrets);
                    }
                }
                else
                {
                    var message = failure ?? $"PowerShell exited with code {exitCode} without reporting success.";
                    Append(job, step, "FAILED: " + message, secrets);
                    Finish(job, step, SetupStatus.Failed, message);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Setup job {JobId} crashed", job.Id);
            var running = job.Steps.FirstOrDefault(s => s.Status == SetupStatus.Running);
            if (running is not null) Finish(job, running, SetupStatus.Failed, ex.Message);
        }
        finally
        {
            lock (job.Gate)
            {
                var cancelled = ct.IsCancellationRequested;
                foreach (var s in job.Steps.Where(s => s.Status == SetupStatus.Pending))
                {
                    s.Status = cancelled ? SetupStatus.Cancelled : SetupStatus.Skipped;
                    s.Message = cancelled ? "Cancelled before it started." : "Not run because an earlier step failed.";
                }
                job.Status = job.Steps.Any(s => s.Status == SetupStatus.Failed) ? SetupStatus.Failed
                    : job.Steps.Any(s => s.Status == SetupStatus.Cancelled) ? SetupStatus.Cancelled
                    : SetupStatus.Succeeded;
                job.CompletedAt = DateTime.UtcNow;
            }
        }
    }

    /// <summary>Builds the upgrade path and schema summary and saves the draft. Returns an error message, or null on success.</summary>
    private static async Task<string?> CompleteDraftAsync(SetupJob job, SetupStepState step, SetupRequest r, DbVersionInfo db, List<UpgradeItem> items, List<SchemaChange> changes, string[] secrets, CancellationToken ct)
    {
        var path = OnboardingDraft.BuildUpgradePath(db.ToVersion, items);
        Append(job, step, path.Hops.Count > 0
            ? $"Upgrade path: {path.Hops.Count} file(s) from {path.CurrentKey} to {path.TargetVersion}: {string.Join(" -> ", path.Hops.Select(h => h.UpgradeFile?.Name ?? $"{h.From}_to_{h.To}"))}"
            : "No upgrade files identified.", secrets);
        foreach (var w in path.Warnings) Append(job, step, "WARNING: " + w, secrets);
        Append(job, step, $"Schema changes read from the upgrade files: {changes.Count}.", secrets);

        var dir = Path.GetFullPath(Path.Combine("App_Data", "drafts"));
        Directory.CreateDirectory(dir);
        var name = string.IsNullOrWhiteSpace(r.CustomerName) ? r.DbName!.Trim() : r.CustomerName.Trim();
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c));
        var file = Path.Combine(dir, $"onboarding-draft-{safe}-{DateTime.Now:yyyyMMdd-HHmmss}.md");
        await File.WriteAllTextAsync(file, Mask(OnboardingDraft.BuildMarkdown(r, job, db, path, items.Count, changes), secrets), ct);
        lock (job.Gate) job.DraftFile = file;
        Append(job, step, $"Draft saved: {file}", secrets);
        return null;
    }

    public bool Continue(string id)
    {
        var job = _current;
        if (job is null || job.Id != id || !job.AwaitingReview) return false;
        return job.ReviewGate.TrySetResult();
    }

    private static string Mask(string line, string[] secrets)
    {
        foreach (var s in secrets) line = line.Replace(s, "*****", StringComparison.Ordinal);
        return line;
    }

    private static void Append(SetupJob job, SetupStepState step, string line, string[] secrets)
    {
        line = Mask(line, secrets);
        lock (job.Gate)
        {
            step.Log.Add(line);
            try { File.AppendAllText(job.LogFile, $"{DateTime.Now:HH:mm:ss} [{step.Definition.Id}] {line}{Environment.NewLine}"); }
            catch (IOException) { }
        }
    }

    private static void Finish(SetupJob job, SetupStepState step, SetupStatus status, string? message)
    {
        lock (job.Gate)
        {
            step.Status = status;
            step.Message = message;
            step.CompletedAt = DateTime.UtcNow;
        }
    }

    public static object Snapshot(SetupJob job)
    {
        lock (job.Gate)
        {
            return new
            {
                id = job.Id,
                status = job.Status.ToString(),
                startedAt = job.StartedAt,
                completedAt = job.CompletedAt,
                logFile = job.LogFile,
                awaitingReview = job.AwaitingReview,
                draftFile = job.DraftFile,
                steps = job.Steps.Select(s => new
                {
                    id = s.Definition.Id,
                    title = s.Definition.Title,
                    server = s.Server,
                    selected = s.Selected,
                    status = s.Status.ToString(),
                    startedAt = s.StartedAt,
                    completedAt = s.CompletedAt,
                    message = s.Message,
                    logLineCount = s.Log.Count,
                    log = s.Log.Skip(Math.Max(0, s.Log.Count - MaxLogLinesReturned)).ToArray(),
                }).ToArray(),
            };
        }
    }

    private static async Task CheckReachableAsync(string server, int port, bool ssl, CancellationToken ct)
    {
        try { await System.Net.Dns.GetHostAddressesAsync(server, ct); }
        catch (System.Net.Sockets.SocketException)
        {
            throw new InvalidOperationException($"The name '{server}' cannot be resolved from this machine. For an Azure VM, use its IP address (public IP, or private IP if you are connected through VPN) or a DNS name that resolves.");
        }
        using var client = new System.Net.Sockets.TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try { await client.ConnectAsync(server, port, timeout.Token); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException)
        {
            throw new InvalidOperationException($"'{server}' resolves, but PowerShell remoting port {port} ({(ssl ? "HTTPS" : "HTTP")}) is not reachable from this machine. A company network may block outgoing connections on this port; try another port such as 10443 (run Enable-RemoteSetup.ps1 -Port 10443 on the server). On the server, enable remoting{(ssl ? " with an HTTPS listener" : "")} and allow port {port} in Windows Firewall; for an Azure VM also allow it in the VM's network security group (NSG) for your IP address.");
        }
    }

    public static async Task<object> TestServerAsync(SetupServerTestRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Server)) throw new InvalidOperationException("Enter a server name.");
        if (!string.IsNullOrWhiteSpace(r.Username) && string.IsNullOrEmpty(r.Password))
            throw new InvalidOperationException($"Enter the password for '{r.Username.Trim()}' (passwords are not kept after the page is reloaded).");
        var server = r.Server.Trim();
        var root = string.IsNullOrWhiteSpace(r.TargetRoot) ? "C:\\OnCall_Setup" : r.TargetRoot.Trim();
        const string code = """
            $id = [Security.Principal.WindowsIdentity]::GetCurrent()
            $info = [ordered]@{
                computer = $env:COMPUTERNAME
                user = $id.Name
                isAdmin = ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
                os = (Get-CimInstance Win32_OperatingSystem).Caption
                powershell = $PSVersionTable.PSVersion.ToString()
                setupFolder = $p.Root
                setupFolderExists = (Test-Path -LiteralPath $p.Root)
                missingFiles = @(@('Delivery\Setup.ps1', '_CommonSetup\release\scripts\InstallDotNet.ps1', '_CommonSetup\release\deliverables\Install-RabbitMQ.ps1') | Where-Object { -not (Test-Path -LiteralPath (Join-Path $p.Root $_)) })
            }
            Write-Output ('__RESULT__' + ($info | ConvertTo-Json -Compress))
            """;
        var local = PowerShellRunner.IsLocal(server);
        if (!local) await CheckReachableAsync(server, r.Port ?? (r.UseSsl ? 5986 : 5985), r.UseSsl, ct);
        var payload = new
        {
            Local = local,
            Computer = server,
            User = string.IsNullOrWhiteSpace(r.Username) ? null : r.Username.Trim(),
            Password = r.Password,
            r.UseSsl,
            r.Port,
            Body = SetupSteps.Wrap(code),
            Params = new Dictionary<string, object?> { ["Root"] = root },
        };
        string? result = null, failure = null;
        var output = new List<string>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        await PowerShellRunner.RunAsync(payload, line =>
        {
            if (line.StartsWith("__RESULT__", StringComparison.Ordinal)) result = line["__RESULT__".Length..];
            else if (line.StartsWith("__STEP_FAILED__", StringComparison.Ordinal)) failure = line["__STEP_FAILED__".Length..].Trim();
            else if (!line.StartsWith("__STEP_OK__", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(line)) output.Add(line);
        }, timeout.Token);
        if (result is null)
            throw new InvalidOperationException(failure ?? (output.Count > 0 ? string.Join(" ", output.TakeLast(5)) : "No response from the server."));
        return new { connection = local ? "this machine" : "PowerShell remoting (WinRM)", details = JsonDocument.Parse(result).RootElement };
    }
}

static class ApplicationSetupEndpoints
{
    /// <summary>Reads the configuration name (cadsysteminfo) and candidate owner/user principals from the OnCall database.</summary>
    private static async Task<object> ReadDatabaseInfoAsync(DatabaseInfoRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Server) || string.IsNullOrWhiteSpace(r.Database))
            throw new InvalidOperationException("Enter the SQL Server and database name.");
        var sql = new SqlRequest(r.Server.Trim(), null, null, r.Database.Trim(), r.AuthType ?? "windows", r.Username, r.Password, r.TrustServerCertificate);
        await using var cn = new Microsoft.Data.SqlClient.SqlConnection(ImportService.BuildConnectionString(sql));
        await cn.OpenAsync(ct);

        string? schema = null, column = null;
        await using (var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SELECT TOP 1 TABLE_SCHEMA, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS
            WHERE LOWER(TABLE_NAME) = 'cadsysteminfo' AND LOWER(REPLACE(COLUMN_NAME, '_', '')) = 'databaseconfigurationname'
            ORDER BY CASE WHEN TABLE_SCHEMA = 'dbo' THEN 1 ELSE 0 END
            """, cn))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (await rd.ReadAsync(ct)) { schema = rd.GetString(0); column = rd.GetString(1); }
        }
        if (schema is null || column is null)
            throw new InvalidOperationException($"Table cadsysteminfo with a database configuration name column was not found in database '{r.Database}'.");

        var configNames = new List<string>();
        var q = $"SELECT DISTINCT CAST([{column.Replace("]", "]]")}] AS nvarchar(256)) FROM [{schema.Replace("]", "]]")}].[cadsysteminfo] WHERE [{column.Replace("]", "]]")}] IS NOT NULL";
        await using (var cmd = new Microsoft.Data.SqlClient.SqlCommand(q, cn))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) if (!rd.IsDBNull(0) && rd.GetString(0).Trim().Length > 0) configNames.Add(rd.GetString(0).Trim());

        var principals = new List<string>();
        await using (var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SELECT name FROM sys.database_principals
            WHERE type IN ('S', 'U', 'E', 'X') AND principal_id > 4 AND name NOT LIKE '##%'
            ORDER BY name
            """, cn))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) principals.Add(rd.GetString(0));

        // The OnCall owner usually owns the schema holding the CAD tables; the application user mirrors its name.
        var owner = !string.Equals(schema, "dbo", StringComparison.OrdinalIgnoreCase) ? schema
            : principals.FirstOrDefault(p => p.EndsWith("_owner", StringComparison.OrdinalIgnoreCase));
        var user = owner is not null && owner.EndsWith("_owner", StringComparison.OrdinalIgnoreCase)
            ? principals.FirstOrDefault(p => p.Equals(owner[..^"_owner".Length] + "_user", StringComparison.OrdinalIgnoreCase))
            : null;
        user ??= principals.FirstOrDefault(p => p.EndsWith("_user", StringComparison.OrdinalIgnoreCase));

        return new { configurationNames = configNames, owner, user, principals, cadSystemInfo = $"{schema}.cadsysteminfo.{column}" };
    }

    private static async Task<string[]> ListSharesAsync(string server, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("net.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        psi.ArgumentList.Add("view");
        psi.ArgumentList.Add(@"\\" + server);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not run 'net view'.");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        try { await p.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(30), ct); }
        catch (TimeoutException) { try { p.Kill(true); } catch (InvalidOperationException) { } throw; }
        if (p.ExitCode != 0)
        {
            var err = (await stderr).Trim();
            throw new InvalidOperationException($"Cannot list shared folders on '{server}'. {(string.IsNullOrEmpty(err) ? "" : err + " ")}You can still type the full share path, e.g. \\\\{server}\\OnCall_Setup (hidden $ shares are not listed).");
        }
        // Lines look like "ShareName   Disk   Comment"; only disk shares can hold setup files.
        return (await stdout).Split('\n')
            .Select(l => Regex.Match(l.TrimEnd('\r'), @"^(\S.*?)\s{2,}Disk\b"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value.Trim())
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static void MapApplicationSetup(this WebApplication app)
    {
        app.MapGet("/api/fs/browse", async (string? path, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                var drives = DriveInfo.GetDrives().Where(d => d.IsReady)
                    .Select(d => new { name = d.Name, path = d.RootDirectory.FullName }).ToArray();
                return Results.Ok(new { path = "", parent = (string?)null, directories = drives, files = Array.Empty<object>() });
            }
            var trimmed = path.Trim().TrimEnd('\\');
            var serverOnly = Regex.Match(trimmed, @"^\\\\([^\\/]+)$");
            try
            {
                if (serverOnly.Success)
                {
                    var server = serverOnly.Groups[1].Value;
                    var shares = await ListSharesAsync(server, ct);
                    return Results.Ok(new
                    {
                        path = @"\\" + server,
                        parent = "",
                        directories = shares.Select(s => new { name = s, path = $@"\\{server}\{s}" }).ToArray(),
                        files = Array.Empty<object>(),
                    });
                }

                // Unreachable or slow network shares can block for minutes; give up with a clear message instead.
                var listing = await Task.Run(() =>
                {
                    var full = Path.GetFullPath(path.Trim());
                    if (!Directory.Exists(full)) return null;
                    var directories = Directory.EnumerateDirectories(full)
                        .Select(p => new { name = Path.GetFileName(p), path = p })
                        .OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase).Take(500).ToArray();
                    var files = Directory.EnumerateFiles(full)
                        .Select(p => new { name = Path.GetFileName(p), sizeBytes = new FileInfo(p).Length })
                        .OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase).Take(200).ToArray();
                    var parent = Directory.GetParent(full)?.FullName
                        ?? (Regex.Match(full, @"^(\\\\[^\\]+)\\[^\\]+\\?$") is { Success: true } m ? m.Groups[1].Value : "");
                    return new { path = full, parent, directories, files };
                }, ct).WaitAsync(TimeSpan.FromSeconds(30), ct);

                return listing is null
                    ? Results.NotFound(new { error = $"Folder '{path.Trim()}' was not found or the Windows account running this application ({Environment.UserDomainName}\\{Environment.UserName}) cannot access it. For another server, enter a shared folder such as \\\\server\\share, or just \\\\server to list its shares." })
                    : Results.Ok(listing);
            }
            catch (TimeoutException)
            {
                return Results.BadRequest(new { error = $"'{path.Trim()}' did not respond within 30 seconds. The server or network share is slow or unreachable from this machine." });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = "Cannot open this folder: " + ex.Message });
            }
        });

        app.MapGet("/api/setup/steps", () => Results.Ok(SetupSteps.All.Select(d => new
        {
            id = d.Id,
            title = d.Title,
            target = d.Target switch { SetupTarget.AppServer => "app", SetupTarget.RabbitServer => "rabbit", SetupTarget.Draft => "draft", _ => "db" },
            command = d.Command,
        })));

        app.MapPost("/api/setup/database-info", async (DatabaseInfoRequest request, CancellationToken ct) =>
        {
            try { return Results.Ok(await ReadDatabaseInfoAsync(request, ct)); }
            catch (Exception ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapPost("/api/setup/test-server", async (SetupServerTestRequest request, CancellationToken ct) =>
        {
            try { return Results.Ok(await SetupJobService.TestServerAsync(request, ct)); }
            catch (OperationCanceledException) { return Results.BadRequest(new { error = "Timed out after 60 seconds waiting for the server." }); }
            catch (Exception ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapPost("/api/setup/jobs", (SetupRequest request, SetupJobService service) =>
        {
            try { return Results.Ok(SetupJobService.Snapshot(service.Start(request))); }
            catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        app.MapGet("/api/setup/jobs/current", (SetupJobService service) =>
            service.Current is { } job ? Results.Ok(SetupJobService.Snapshot(job)) : Results.NoContent());

        app.MapPost("/api/setup/jobs/{id}/continue", (string id, SetupJobService service) =>
            service.Continue(id) ? Results.Ok(new { continued = true }) : Results.BadRequest(new { error = "This installation is not waiting for draft review." }));

        app.MapGet("/api/setup/jobs/{id}/draft", (string id, bool? download, SetupJobService service) =>
        {
            var job = service.Current;
            if (job is null || job.Id != id || job.DraftFile is null || !File.Exists(job.DraftFile))
                return Results.NotFound(new { error = "No draft has been generated for this installation." });
            var text = File.ReadAllText(job.DraftFile);
            return download == true
                ? Results.File(Encoding.UTF8.GetBytes(text), "text/markdown; charset=utf-8", Path.GetFileName(job.DraftFile))
                : Results.Text(text, "text/plain; charset=utf-8");
        });

        app.MapGet("/api/drafts", () =>
        {
            var dir = Path.GetFullPath(Path.Combine("App_Data", "drafts"));
            if (!Directory.Exists(dir)) return Results.Ok(Array.Empty<object>());
            return Results.Ok(new DirectoryInfo(dir).GetFiles("*.md").OrderByDescending(f => f.LastWriteTimeUtc).Take(30)
                .Select(f => new { name = f.Name, created = f.LastWriteTime, sizeBytes = f.Length }).ToArray());
        });

        app.MapGet("/api/drafts/{name}", (string name, bool? download) =>
        {
            var dir = Path.GetFullPath(Path.Combine("App_Data", "drafts"));
            var file = Path.Combine(dir, Path.GetFileName(name));
            if (!file.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                return Results.NotFound(new { error = "Draft not found." });
            var bytes = File.ReadAllBytes(file);
            return download == true
                ? Results.File(bytes, "text/markdown; charset=utf-8", Path.GetFileName(file))
                : Results.Text(Encoding.UTF8.GetString(bytes), "text/plain; charset=utf-8");
        });

        app.MapPost("/api/setup/jobs/{id}/cancel", (string id, SetupJobService service) =>
            service.Cancel(id) ? Results.Ok(new { cancelled = true }) : Results.BadRequest(new { error = "No running installation with this id." }));
    }
}
