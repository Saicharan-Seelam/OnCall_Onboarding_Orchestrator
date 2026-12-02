using System.Data;
using System.Diagnostics;
using System.Security;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<ImportOptions>(builder.Configuration.GetSection("Import"));
builder.Services.AddSingleton<ImportService>();
builder.Services.AddSingleton<SetupJobService>();

// Kestrel (~28.6 MB) and multipart (128 MB) defaults are far below typical database file sizes.
var maxUploadBytes = builder.Configuration.GetValue<long?>("Import:MaxUploadBytes") ?? new ImportOptions().MaxUploadBytes;
var maxRequestBytes = maxUploadBytes + 10 * 1024 * 1024;
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = maxRequestBytes);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = maxRequestBytes);

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", app = "OnCall Onboarding Orchestrator" }));

app.MapPost("/api/files/upload", async (HttpRequest request, IOptions<ImportOptions> options, CancellationToken ct) =>
{
    if (!request.HasFormContentType) return Results.BadRequest(new { error = "Expected multipart/form-data." });
    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile("file");
    if (file is null || file.Length == 0) return Results.BadRequest(new { error = "Choose a non-empty file." });

    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
    if (!new[] { ".bacpac", ".bak", ".mdf", ".ldf" }.Contains(ext))
        return Results.BadRequest(new { error = "Supported extensions: .bacpac, .bak, .mdf and .ldf." });

    if (file.Length > options.Value.MaxUploadBytes)
        return Results.BadRequest(new { error = $"File exceeds the configured limit of {options.Value.MaxUploadBytes / (1024 * 1024)} MB." });

    var uploadRoot = Path.GetFullPath(options.Value.UploadDirectory);
    Directory.CreateDirectory(uploadRoot);
    var token = Guid.NewGuid().ToString("N");
    var safeName = Path.GetFileName(file.FileName);
    var storedName = token + "_" + safeName;
    var destination = Path.Combine(uploadRoot, storedName);

    await using (var output = File.Create(destination))
        await file.CopyToAsync(output, ct);

    return Results.Ok(new UploadedFile(token, safeName, destination, file.Length, ext));
});

app.MapGet("/api/files/network-share", (string path) =>
{
    if (string.IsNullOrWhiteSpace(path)) return Results.BadRequest(new { error = "Enter a UNC path, for example \\\\fileserver\\share." });
    if (!path.StartsWith(@"\\", StringComparison.Ordinal))
        return Results.BadRequest(new { error = "Only UNC network paths are accepted." });

    try
    {
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(full)) return Results.NotFound(new { error = "Folder not found or access denied to the Windows account running this application." });
        var directories = Directory.EnumerateDirectories(full)
            .Select(p => new { name = Path.GetFileName(p), path = p })
            .OrderBy(x => x.name).Take(300).ToArray();
        var files = Directory.EnumerateFiles(full)
            .Where(p => new[] { ".bacpac", ".bak", ".mdf", ".ldf" }.Contains(Path.GetExtension(p).ToLowerInvariant()))
            .Select(p => new { name = Path.GetFileName(p), path = p, sizeBytes = new FileInfo(p).Length })
            .OrderBy(x => x.name).Take(300).ToArray();
        return Results.Ok(new { path = full, directories, files });
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
    {
        return Results.Problem("Cannot browse this network path: " + ex.Message, statusCode: 400);
    }
});

app.MapPost("/api/sql/test", async (SqlRequest request, ImportService service, CancellationToken ct) =>
{
    try { return Results.Ok(await service.TestConnectionAsync(request, ct)); }
    catch (Exception ex) { return Results.BadRequest(new { success = false, error = ex.Message }); }
});

app.MapPost("/api/import", async (ImportRequest request, ImportService service, CancellationToken ct) =>
{
    try
    {
        var result = await service.ImportAsync(request, ct);
        return Results.Ok(result);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { success = false, error = ex.Message });
    }
});

app.MapApplicationSetup();

app.Run("http://127.0.0.1:5080");

record UploadedFile(string Token, string FileName, string StoredPath, long SizeBytes, string Extension);
record SqlRequest(string Server, string? Instance, int? Port, string Database, string AuthType, string? Username, string? Password, bool TrustServerCertificate = false);
record ImportRequest(SqlRequest Sql, string FilePath, string? SecondaryFilePath, string? SqlServerStagingDirectory, bool ReplaceExisting = false);
record ImportResult(bool Success, string Database, string Method, string Message, DateTime CompletedAt);

sealed class ImportOptions
{
    public string UploadDirectory { get; set; } = "App_Data/uploads";
    public long MaxUploadBytes { get; set; } = 20L * 1024 * 1024 * 1024;
    public string SqlPackagePath { get; set; } = "SqlPackage";
}

sealed class ImportService(IOptions<ImportOptions> options, IWebHostEnvironment env)
{
    private readonly ImportOptions _options = options.Value;

    internal static string BuildConnectionString(SqlRequest r, string? databaseOverride = null)
    {
        if (string.IsNullOrWhiteSpace(r.Server)) throw new InvalidOperationException("SQL Server host is required.");
        var dataSource = r.Server.Trim();
        if (!string.IsNullOrWhiteSpace(r.Instance)) dataSource += "\\" + r.Instance.Trim();
        if (r.Port is > 0) dataSource = r.Server.Trim() + "," + r.Port.Value;

        var b = new SqlConnectionStringBuilder
        {
            DataSource = dataSource,
            InitialCatalog = databaseOverride ?? (string.IsNullOrWhiteSpace(r.Database) ? "master" : r.Database),
            ConnectTimeout = 15,
            Encrypt = true,
            TrustServerCertificate = r.TrustServerCertificate,
            ApplicationName = "OnCall Onboarding Orchestrator"
        };
        if (string.Equals(r.AuthType, "windows", StringComparison.OrdinalIgnoreCase))
            b.IntegratedSecurity = true;
        else
        {
            if (string.IsNullOrWhiteSpace(r.Username)) throw new InvalidOperationException("SQL username is required.");
            b.UserID = r.Username;
            b.Password = r.Password ?? "";
        }
        return b.ConnectionString;
    }

    public async Task<object> TestConnectionAsync(SqlRequest request, CancellationToken ct)
    {
        await using var cn = new SqlConnection(BuildConnectionString(request, "master"));
        await cn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT @@SERVERNAME AS ServerName, SERVERPROPERTY('ProductVersion') AS ProductVersion, SERVERPROPERTY('Edition') AS Edition", cn);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        await rd.ReadAsync(ct);
        return new { success = true, serverName = rd["ServerName"]?.ToString(), productVersion = rd["ProductVersion"]?.ToString(), edition = rd["Edition"]?.ToString() };
    }

    public async Task<ImportResult> ImportAsync(ImportRequest request, CancellationToken ct)
    {
        var file = request.FilePath;
        if (string.IsNullOrWhiteSpace(file)) throw new InvalidOperationException("Select a source file.");
        var ext = Path.GetExtension(file).ToLowerInvariant();
        if (!File.Exists(file)) throw new FileNotFoundException("The selected source file was not found by the application backend.", file);
        if (string.IsNullOrWhiteSpace(request.Sql.Database)) throw new InvalidOperationException("Target database name is required.");
        ValidateDatabaseName(request.Sql.Database);

        await using var master = new SqlConnection(BuildConnectionString(request.Sql, "master"));
        await master.OpenAsync(ct);
        var exists = await DatabaseExistsAsync(master, request.Sql.Database, ct);
        if (exists && !request.ReplaceExisting)
            throw new InvalidOperationException($"Database '{request.Sql.Database}' already exists. Enable the explicit replace option only after confirming you have a backup.");

        if (ext == ".bacpac")
        {
            if (exists) throw new InvalidOperationException("For safety, BACPAC import to an existing database is not enabled in this initial build. Choose a new target database name.");
            await ImportBacpacAsync(request, file, ct);
            return new(true, request.Sql.Database, "BACPAC import", "SqlPackage import completed. Verify the database in SQL Server before using it.", DateTime.UtcNow);
        }

        if (ext == ".bak")
        {
            var (sqlPath, copied) = await StageFileAsync(file, request.SqlServerStagingDirectory, ct);
            try
            {
                await RestoreBackupAsync(master, request, sqlPath, ct);
            }
            finally
            {
                // The restored database files live separately; the staged backup copy is no longer needed.
                if (copied) TryDelete(sqlPath);
            }
            return new(true, request.Sql.Database, "Backup restore", "RESTORE DATABASE completed. Verify database state and application objects.", DateTime.UtcNow);
        }

        if (ext == ".mdf")
        {
            if (string.IsNullOrWhiteSpace(request.SecondaryFilePath) || Path.GetExtension(request.SecondaryFilePath).ToLowerInvariant() != ".ldf")
                throw new InvalidOperationException("For MDF attach, select the matching .ldf file as the secondary file.");
            if (!File.Exists(request.SecondaryFilePath))
                throw new FileNotFoundException("The selected .ldf file was not found by the application backend.", request.SecondaryFilePath);
            var (dataPath, dataCopied) = await StageFileAsync(file, request.SqlServerStagingDirectory, ct);
            var logPath = "";
            var logCopied = false;
            try
            {
                (logPath, logCopied) = await StageFileAsync(request.SecondaryFilePath, request.SqlServerStagingDirectory, ct);
                var sql = $"CREATE DATABASE {QuoteIdentifier(request.Sql.Database)} ON (FILENAME = N'{EscapeSql(dataPath)}'), (FILENAME = N'{EscapeSql(logPath)}') FOR ATTACH;";
                await using var cmd = new SqlCommand(sql, master) { CommandTimeout = 0 };
                await cmd.ExecuteNonQueryAsync(ct);
            }
            catch
            {
                // On success the staged copies become the live database files, so only clean up on failure.
                if (dataCopied) TryDelete(dataPath);
                if (logCopied) TryDelete(logPath);
                throw;
            }
            return new(true, request.Sql.Database, "MDF/LDF attach", "Database attach completed. Verify database state and application objects.", DateTime.UtcNow);
        }

        throw new InvalidOperationException("Choose a .bacpac, .bak, or .mdf file. An .ldf file must be paired with its .mdf file.");
    }

    private async Task ImportBacpacAsync(ImportRequest request, string file, CancellationToken ct)
    {
        var exe = _options.SqlPackagePath;
        var args = new List<string>
        {
            "/Action:Import",
            "/SourceFile:" + file,
            "/TargetServerName:" + BuildServerName(request.Sql),
            "/TargetDatabaseName:" + request.Sql.Database,
            "/TargetEncryptConnection:True",
            "/TargetTrustServerCertificate:" + (request.Sql.TrustServerCertificate ? "True" : "False")
        };
        if (string.Equals(request.Sql.AuthType, "sql", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("/TargetUser:" + (request.Sql.Username ?? ""));
            args.Add("/TargetPassword:" + (request.Sql.Password ?? ""));
        }
        else args.Add("/TargetIntegratedSecurity:True");

        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start SqlPackage. Install SqlPackage or set Import:SqlPackagePath in appsettings.json.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(ct);
        var output = await stdout;
        var error = await stderr;
        if (p.ExitCode != 0)
            throw new InvalidOperationException("SqlPackage failed (exit " + p.ExitCode + "). " + Tail(error + Environment.NewLine + output));
    }

    private async Task RestoreBackupAsync(SqlConnection master, ImportRequest request, string backupPath, CancellationToken ct)
    {
        var logical = new List<(string Name, string Type)>();
        await using (var cmd = new SqlCommand($"RESTORE FILELISTONLY FROM DISK = N'{EscapeSql(backupPath)}'", master) { CommandTimeout = 0 })
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            var nameOrdinal = reader.GetOrdinal("LogicalName");
            var typeOrdinal = reader.GetOrdinal("Type");
            while (await reader.ReadAsync(ct))
                logical.Add((reader.GetString(nameOrdinal), reader.GetString(typeOrdinal)));
        }
        if (logical.Count == 0) throw new InvalidOperationException("The backup contains no database files.");

        // Restored files go to the instance's default data/log folders, as seen by the SQL Server machine.
        string dataDir, logDir;
        await using (var cmd = new SqlCommand("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000)), CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(4000))", master))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            dataDir = reader.IsDBNull(0) ? "" : reader.GetString(0);
            logDir = reader.IsDBNull(1) ? "" : reader.GetString(1);
        }
        if (string.IsNullOrWhiteSpace(dataDir)) throw new InvalidOperationException("Could not determine the SQL Server instance's default data folder (InstanceDefaultDataPath).");
        if (string.IsNullOrWhiteSpace(logDir)) logDir = dataDir;
        static string Join(string dir, string name) => dir.TrimEnd('\\', '/') + "\\" + name;

        var moves = new List<string>();
        var dataIndex = 0;
        var logIndex = 0;
        foreach (var item in logical)
        {
            string destination;
            if (item.Type == "L")
                destination = Join(logDir, request.Sql.Database + (logIndex++ == 0 ? "_log.ldf" : $"_log{logIndex}.ldf"));
            else if (item.Type == "D")
                destination = Join(dataDir, request.Sql.Database + (dataIndex++ == 0 ? ".mdf" : $"_{dataIndex}.ndf"));
            else
                destination = Join(dataDir, request.Sql.Database + "_" + item.Name);
            moves.Add($"MOVE N'{EscapeSql(item.Name)}' TO N'{EscapeSql(destination)}'");
        }
        var replace = request.ReplaceExisting ? ", REPLACE" : "";
        var sql = $"RESTORE DATABASE {QuoteIdentifier(request.Sql.Database)} FROM DISK = N'{EscapeSql(backupPath)}' WITH {string.Join(", ", moves)}, RECOVERY, STATS = 5{replace};";
        await using var restore = new SqlCommand(sql, master) { CommandTimeout = 0 };
        await restore.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Copies the source file into the SQL Server-accessible staging directory so SQL Server can read it.
    /// Returns the staged path and whether a copy was made (false when the file is already in that directory).
    /// </summary>
    private static async Task<(string Path, bool Copied)> StageFileAsync(string source, string? staging, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(staging))
            throw new InvalidOperationException("Set a SQL Server-accessible staging directory (preferably a UNC share) for .bak and .mdf/.ldf operations.");
        var stageDir = Path.GetFullPath(staging.Trim()).TrimEnd(Path.DirectorySeparatorChar);
        if (!Directory.Exists(stageDir))
            throw new InvalidOperationException($"Staging directory '{stageDir}' was not found or is not accessible to the Windows account running this application.");

        var sourceFull = Path.GetFullPath(source);
        var sourceDir = (Path.GetDirectoryName(sourceFull) ?? "").TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(sourceDir, stageDir, StringComparison.OrdinalIgnoreCase))
            return (sourceFull, false);

        var destination = Path.Combine(stageDir, Path.GetFileName(sourceFull));
        if (File.Exists(destination))
            destination = Path.Combine(stageDir, Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(sourceFull));
        var partial = destination + ".partial";
        try
        {
            const int bufferSize = 4 * 1024 * 1024;
            await using (var input = new FileStream(sourceFull, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize, FileOptions.Asynchronous))
                await input.CopyToAsync(output, bufferSize, ct);
            File.Move(partial, destination);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(partial);
            throw new InvalidOperationException($"Copying '{Path.GetFileName(sourceFull)}' to staging directory '{stageDir}' failed: {ex.Message}", ex);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
        return (destination, true);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static async Task<bool> DatabaseExistsAsync(SqlConnection cn, string name, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name = @name", cn);
        cmd.Parameters.AddWithValue("@name", name);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    private static void ValidateDatabaseName(string name)
    {
        if (name.Length > 128 || name.IndexOfAny(new[] { '[', ']', '\'', ';', '\0' }) >= 0)
            throw new InvalidOperationException("Target database name contains unsupported characters.");
    }
    private static string QuoteIdentifier(string value) => "[" + value.Replace("]", "]]") + "]";
    private static string EscapeSql(string value) => value.Replace("'", "''");
    private static string BuildServerName(SqlRequest r) => r.Port is > 0 ? r.Server + "," + r.Port.Value : string.IsNullOrWhiteSpace(r.Instance) ? r.Server : r.Server + "\\" + r.Instance;
    private static string Tail(string s) => s.Length <= 5000 ? s : s[^5000..];
}
