using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

/// <summary>An entry (file or folder) in the upgrade folder on the Application Server.</summary>
sealed record UpgradeItem(string Name, bool Folder, int Files, long Size);

/// <summary>One version hop, e.g. 10230900_to_10240900: the .xml is opened in CAD Database Utility, the .htm is its report.</summary>
sealed record UpgradeHop(string From, string To, UpgradeItem? UpgradeFile, IReadOnlyList<UpgradeItem> OtherFiles);

sealed record UpgradePath(IReadOnlyList<UpgradeHop> Hops, string? CurrentKey, string? TargetVersion, string? LatestAvailable, IReadOnlyList<UpgradeItem> OtherFiles, IReadOnlyList<string> Warnings);

sealed record DbVersionInfo(string Table, string ToVersion, string? CreatedTime, IReadOnlyList<KeyValuePair<string, string?>> LatestRecord);

/// <summary>One action from an upgrade .xml file (SQL definitions are not carried).</summary>
sealed record SchemaChange(string File, bool Breaking, string Group, string Action, string Name, string Descr,
    string Table, string Column, string Type, string Nullable, string KeyType, string Unique, string KeyCols, string TableCols);

/// <summary>Condensed, de-duplicated description of the schema changes in each upgrade file.</summary>
static class SchemaChangeSummary
{
    private enum Kind { NewTable, RetiredTable, NewColumn, RetiredColumn, ColumnSize, ColumnNullable, ColumnNotNull, KeyAdded, KeyDropped, IndexAdded, IndexDropped, CheckAdded, CheckDropped, DefaultAdded, DefaultDropped, Code, Script, Other }

    private static Kind Classify(SchemaChange c) => c.Group switch
    {
        "createTables" => Kind.NewTable,
        "markTablesAsOld" or "dropTables" => Kind.RetiredTable,
        "addColumns" => Kind.NewColumn,
        "markColumnsAsOld" or "dropColumns" => Kind.RetiredColumn,
        "increaseColumnSizes" => Kind.ColumnSize,
        "makeColumnsAllowNull" => Kind.ColumnNullable,
        "makeColumnsNotAllowNull" => Kind.ColumnNotNull,
        "createKeyConstraints" => Kind.KeyAdded,
        "dropKeyConstraints" => Kind.KeyDropped,
        "createIndexes" => Kind.IndexAdded,
        "dropIndexes" or "dropDomainIndexes" => Kind.IndexDropped,
        "createCheckConstraints" => Kind.CheckAdded,
        "dropCheckConstraints" => Kind.CheckDropped,
        "createDefaultValues" => Kind.DefaultAdded,
        "dropDefaultValues" => Kind.DefaultDropped,
        "createProcedures" or "createFunctions" or "createTriggers" or "createViews" or "createPackages"
            or "dropProcedures" or "dropFunctions" or "dropTriggers" or "dropViews" => Kind.Code,
        "initialize" or "updateExistingTables" or "finalize" => Kind.Script,
        _ when c.Group.StartsWith("populateNewTables", StringComparison.Ordinal) => Kind.Script,
        _ => Kind.Other,
    };

    private static string Obj(SchemaChange c) => string.IsNullOrEmpty(c.Column) ? $"`{c.Table}`" : $"`{c.Table}.{c.Column}`";

    private static string Signature(Kind k, SchemaChange c) => $"{k}|{c.Table}|{c.Column}|{c.Name}|{c.Type}".ToLowerInvariant();

    private sealed record HopChanges(UpgradeHop Hop, List<(Kind Kind, SchemaChange Change)> Items);

    private sealed record Counts(int NewTables, int RetiredTables, int NewColumns, int RetiredColumns, int AlteredColumns, int KeysIndexes, int Code, int Scripts, int Breaking);

    private static bool IsCountOnly(Kind k) => k is Kind.CheckAdded or Kind.CheckDropped or Kind.DefaultAdded or Kind.DefaultDropped;

    private static string ScriptPurpose(string group) => group switch
    {
        "initialize" => "runs before the schema changes",
        "updateExistingTables" => "updates existing data",
        "finalize" => "clean-up after the schema changes",
        _ when group.StartsWith("populateNewTables", StringComparison.Ordinal) => "populates a new table",
        _ => group,
    };

    public static void Write(Action<string> emit, UpgradePath path, IReadOnlyList<SchemaChange> changes, out string headline)
    {
        void L(string line = "") => emit(line);
        var hops = path.Hops.Select(h => new HopChanges(h, changes
            .Where(c => h.UpgradeFile is not null && c.File.Equals(h.UpgradeFile.Name, StringComparison.OrdinalIgnoreCase))
            .Select(c => (Classify(c), c)).ToList())).ToList();

        // Each change is listed once, in the first version that makes it; later versions that repeat it are noted there.
        var versionsOf = new Dictionary<string, List<string>>();
        foreach (var h in hops)
            foreach (var (k, c) in h.Items.Where(i => !IsCountOnly(i.Kind)))
            {
                var sig = Signature(k, c);
                if (!versionsOf.TryGetValue(sig, out var list)) versionsOf[sig] = list = [];
                if (!list.Contains(h.Hop.To)) list.Add(h.Hop.To);
            }
        bool First(HopChanges h, Kind k, SchemaChange c) => IsCountOnly(k) || versionsOf[Signature(k, c)][0] == h.Hop.To;
        string Also(HopChanges h, Kind k, SchemaChange c)
        {
            var later = versionsOf.GetValueOrDefault(Signature(k, c))?.Where(v => string.CompareOrdinal(v, h.Hop.To) > 0).ToList();
            return later is { Count: > 0 } ? $" _(repeated in {string.Join(", ", later)})_" : "";
        }

        var counts = hops.Select(h => Count(h, (k, c) => First(h, k, c))).ToList();
        var total = new Counts(counts.Sum(c => c.NewTables), counts.Sum(c => c.RetiredTables), counts.Sum(c => c.NewColumns),
            counts.Sum(c => c.RetiredColumns), counts.Sum(c => c.AlteredColumns), counts.Sum(c => c.KeysIndexes), counts.Sum(c => c.Code), counts.Sum(c => c.Scripts), counts.Sum(c => c.Breaking));
        headline = hops.Count == 0 ? "" :
            $"{total.NewTables} new table(s), {total.NewColumns} new column(s), {total.RetiredTables} retired table(s), {total.RetiredColumns} retired column(s), {total.AlteredColumns} altered column(s), {total.KeysIndexes} key/index change(s); {total.Breaking} breaking change(s).";

        if (hops.Count == 0) { L("No upgrade files are on the upgrade path, so there are no schema changes to report."); return; }

        L("Read from the upgrade `.xml` files on the path. Oracle-only and disabled (`execute = no`) actions are excluded. Each change is listed once, in the first version that makes it; check constraints and default values are shown as counts; keys, indexes and columns of new tables are folded into the table.");
        L();
        L("| Upgrade | New tables | New columns | Retired tables | Retired columns | Altered columns | Keys / indexes | Procedures, functions, triggers | Data scripts | Breaking |");
        L("|---|---|---|---|---|---|---|---|---|---|");
        for (var i = 0; i < hops.Count; i++)
        {
            var c = counts[i];
            L($"| {hops[i].Hop.From} → {hops[i].Hop.To} | {c.NewTables} | {c.NewColumns} | {c.RetiredTables} | {c.RetiredColumns} | {c.AlteredColumns} | {c.KeysIndexes} | {c.Code} | {c.Scripts} | {(c.Breaking > 0 ? $"**{c.Breaking}**" : "0")} |");
        }
        L($"| **Total** | **{total.NewTables}** | **{total.NewColumns}** | **{total.RetiredTables}** | **{total.RetiredColumns}** | **{total.AlteredColumns}** | **{total.KeysIndexes}** | **{total.Code}** | **{total.Scripts}** | **{total.Breaking}** |");
        foreach (var h in hops.Where(h => h.Items.Count == 0))
        {
            L();
            L($"> ⚠ No changes could be read from `{h.Hop.UpgradeFile?.Name ?? $"{h.Hop.From}_to_{h.Hop.To}.xml"}`. Review that file manually.");
        }

        foreach (var h in hops.Where(h => h.Items.Count > 0))
        {
            L();
            L($"### {h.Hop.From} → {h.Hop.To} ({OnboardingDraft.Dotted(h.Hop.From)} → {OnboardingDraft.Dotted(h.Hop.To)})");
            L();
            var newTables = h.Items.Where(i => i.Kind == Kind.NewTable).Select(i => i.Change.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<(Kind Kind, SchemaChange Change)> Of(params Kind[] kinds) =>
                h.Items.Where(i => kinds.Contains(i.Kind) && !newTables.Contains(i.Change.Table) && First(h, i.Kind, i.Change)).ToList();

            var breaking = h.Items.Where(i => i.Change.Breaking && First(h, i.Kind, i.Change)).ToList();
            if (breaking.Count > 0)
            {
                var parts = new List<string>();
                var bt = breaking.Count(b => b.Kind == Kind.RetiredTable);
                var bc = breaking.Count(b => b.Kind == Kind.RetiredColumn);
                if (bt > 0) parts.Add($"{bt} retired table(s)");
                if (bc > 0) parts.Add($"{bc} retired column(s)");
                parts.AddRange(breaking.Where(b => b.Kind is not (Kind.RetiredTable or Kind.RetiredColumn))
                    .Select(b => b.Kind == Kind.CheckAdded ? $"check constraint `{b.Change.Name}` on `{b.Change.Table}`" : $"{b.Change.Group} `{b.Change.Name}`"));
                L($"- **⚠ Breaking changes ({breaking.Count}):** {string.Join("; ", parts)}. Applications or reports using the retired objects must be updated.");
            }

            foreach (var (k, t) in h.Items.Where(i => i.Kind == Kind.NewTable && First(h, i.Kind, i.Change)))
            {
                var cols = string.IsNullOrEmpty(t.TableCols) ? 0 : t.TableCols.Split("; ").Length;
                var extras = h.Items.Count(i => i.Kind is Kind.KeyAdded or Kind.IndexAdded && i.Change.Table.Equals(t.Name, StringComparison.OrdinalIgnoreCase));
                L($"- **New table** `{t.Name}`: {cols} column(s){(extras > 0 ? $", {extras} key(s)/index(es)" : "")}{(string.IsNullOrEmpty(t.Descr) ? "" : $". {t.Descr}")}{Also(h, k, t)}");
            }

            void Grouped(string label, List<(Kind Kind, SchemaChange Change)> items, Func<SchemaChange, string> fmt)
            {
                if (items.Count == 0) return;
                L($"- **{label} ({items.Count}):**");
                foreach (var g in items.GroupBy(i => i.Change.Table, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                    L($"  - `{g.Key}`: {string.Join(", ", g.Select(i => fmt(i.Change) + Also(h, i.Kind, i.Change)))}");
            }

            Grouped("New columns", Of(Kind.NewColumn), c => $"{c.Column}{(string.IsNullOrEmpty(c.Type) && c.Nullable != "no" ? "" : $" ({string.Join(", ", new[] { c.Type, c.Nullable == "no" ? "NOT NULL" : "" }.Where(s => s.Length > 0))})")}");
            var retiredTables = Of(Kind.RetiredTable);
            if (retiredTables.Count > 0)
            {
                L($"- **Retired tables ({retiredTables.Count}):**");
                foreach (var g in retiredTables.GroupBy(i => i.Change.Descr))
                    L($"  - {string.Join(", ", g.Select(i => $"`{i.Change.Name}`" + Also(h, i.Kind, i.Change)))}{(string.IsNullOrEmpty(g.Key) ? "" : $": {g.Key}")}");
            }
            Grouped("Retired columns", Of(Kind.RetiredColumn), c => c.Column);
            Grouped("Altered columns", Of(Kind.ColumnSize, Kind.ColumnNullable, Kind.ColumnNotNull), c => Classify(c) switch
            {
                Kind.ColumnSize => $"{c.Column} → {(string.IsNullOrEmpty(c.Type) ? "larger size" : c.Type)}",
                Kind.ColumnNullable => $"{c.Column} now allows NULL",
                _ => $"{c.Column} now NOT NULL",
            });

            // A key or index dropped and re-created in the same file is reported once as "rebuilt".
            var keyItems = Of(Kind.KeyAdded, Kind.KeyDropped, Kind.IndexAdded, Kind.IndexDropped);
            var created = keyItems.Where(i => i.Kind is Kind.KeyAdded or Kind.IndexAdded).Select(i => i.Change.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var createdAll = h.Items.Where(i => i.Kind is Kind.KeyAdded or Kind.IndexAdded).Select(i => i.Change.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dropped = h.Items.Where(i => i.Kind is Kind.KeyDropped or Kind.IndexDropped).Select(i => i.Change.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Grouped("Keys and indexes", keyItems.Where(i => !(i.Kind is Kind.KeyDropped or Kind.IndexDropped && created.Contains(i.Change.Name))).ToList(), c =>
            {
                var kind = Classify(c);
                var what = kind is Kind.KeyAdded or Kind.KeyDropped ? (string.IsNullOrEmpty(c.KeyType) ? "key" : c.KeyType) : (c.Unique == "yes" ? "unique index" : "index");
                var verb = kind is Kind.KeyDropped or Kind.IndexDropped ? (createdAll.Contains(c.Name) ? "rebuilt" : "dropped") : dropped.Contains(c.Name) ? "rebuilt" : "added";
                return $"{what} `{c.Name}` {verb}{(string.IsNullOrEmpty(c.KeyCols) || verb == "dropped" ? "" : $" ({c.KeyCols})")}";
            });

            var checks = h.Items.Where(i => i.Kind is Kind.CheckAdded or Kind.CheckDropped && !i.Change.Breaking).ToList();
            var defaults = h.Items.Where(i => i.Kind is Kind.DefaultAdded or Kind.DefaultDropped).ToList();
            if (checks.Count + defaults.Count > 0)
            {
                var parts = new List<string>();
                if (checks.Count > 0)
                    parts.Add($"{checks.Count(i => i.Kind == Kind.CheckAdded)} check constraint(s) created and {checks.Count(i => i.Kind == Kind.CheckDropped)} dropped on {checks.Select(i => i.Change.Table).Distinct(StringComparer.OrdinalIgnoreCase).Count()} table(s)");
                if (defaults.Count > 0)
                    parts.Add($"{defaults.Count} default value(s) set on {defaults.Select(i => i.Change.Table).Distinct(StringComparer.OrdinalIgnoreCase).Count()} table(s)");
                L($"- **Constraints and defaults:** {string.Join("; ", parts)}.");
            }

            var code = h.Items.Where(i => i.Kind == Kind.Code && First(h, i.Kind, i.Change)).ToList();
            if (code.Count > 0)
                L($"- **Procedures, functions and triggers ({code.Count}):** " + string.Join(", ", code.Select(i =>
                    $"`{i.Change.Name}` ({(i.Change.Group.StartsWith("drop", StringComparison.Ordinal) ? "dropped " : "")}{i.Change.Group.Replace("create", "").Replace("drop", "").TrimEnd('s').ToLowerInvariant()}){Also(h, i.Kind, i.Change)}")));

            var scripts = h.Items.Where(i => i.Kind == Kind.Script && First(h, i.Kind, i.Change)).ToList();
            if (scripts.Count > 0)
            {
                L($"- **Data scripts run during the upgrade ({scripts.Count}):**");
                foreach (var (k, s) in scripts) L($"  - `{s.Name}` ({ScriptPurpose(s.Group)}){(string.IsNullOrEmpty(s.Descr) ? "" : $": {s.Descr}")}{Also(h, k, s)}");
            }

            var other = h.Items.Where(i => i.Kind == Kind.Other && First(h, i.Kind, i.Change)).GroupBy(i => i.Change.Group).ToList();
            if (other.Count > 0)
                L($"- **Other actions:** {string.Join(", ", other.Select(g => $"{g.Key} ({g.Count()})"))}.");

            var repeats = h.Items.Count(i => !First(h, i.Kind, i.Change));
            if (repeats > 0)
                L($"- _{repeats} further action(s) in this file repeat changes from an earlier version and are not listed again._");
        }
    }

    private static Counts Count(HopChanges h, Func<Kind, SchemaChange, bool> first)
    {
        var items = h.Items.Where(i => first(i.Kind, i.Change)).ToList();
        var newTables = items.Where(i => i.Kind == Kind.NewTable).Select(i => i.Change.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allNewTables = h.Items.Where(i => i.Kind == Kind.NewTable).Select(i => i.Change.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int N(params Kind[] k) => items.Count(i => k.Contains(i.Kind) && !allNewTables.Contains(i.Change.Table));
        var keyNames = items.Where(i => i.Kind is Kind.KeyAdded or Kind.KeyDropped or Kind.IndexAdded or Kind.IndexDropped && !allNewTables.Contains(i.Change.Table))
            .Select(i => i.Change.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return new Counts(newTables.Count, N(Kind.RetiredTable), N(Kind.NewColumn), N(Kind.RetiredColumn),
            N(Kind.ColumnSize, Kind.ColumnNullable, Kind.ColumnNotNull), keyNames, N(Kind.Code), N(Kind.Script), items.Count(i => i.Change.Breaking));
    }
}
/// <summary>Builds the customer onboarding draft: database version, upgrade path and implementation instructions.</summary>
static class OnboardingDraft
{
    public const string UpgradeDir = @"C:\Program Files\Intergraph\sql\upgrade";

    public static string UpgradeDirFor(SetupRequest r) => string.IsNullOrWhiteSpace(r.UpgradeDir) ? UpgradeDir : r.UpgradeDir.Trim().TrimEnd('\\');

    // Lists the version-hop entries of the upgrade folder on the Application Server.
    public const string ListUpgradeCode = """
        $dir = $p.UpgradeDir
        if (-not (Test-Path -LiteralPath $dir -PathType Container)) { throw "Upgrade folder $dir was not found on $env:COMPUTERNAME. It is installed with the OnCall prerequisites (cad_db_utility, maintaincaddb); run step 4 first." }
        $items = @(Get-ChildItem -LiteralPath $dir -Force)
        foreach ($i in $items) {
            $files = if ($i.PSIsContainer) { @(Get-ChildItem -LiteralPath $i.FullName -Recurse -File -Force -ErrorAction SilentlyContinue).Count } else { 1 }
            $size = if ($i.PSIsContainer) { 0 } else { $i.Length }
            Write-Output ('__ITEM__' + (@{ name = $i.Name; folder = [bool]$i.PSIsContainer; files = $files; size = $size } | ConvertTo-Json -Compress))
        }
        Write-Output "Found $($items.Count) item(s) in $dir on $env:COMPUTERNAME."

        # Extract the schema actions of each upgrade file from the database version onwards (SQL definitions are not sent).
        function Get-Text($node, [string]$name) { $e = $node.SelectSingleNode($name); if ($e) { $e.InnerText.Trim() } else { '' } }
        $fromKey = [string]$p.FromKey
        $xmlFiles = @($items | Where-Object { -not $_.PSIsContainer -and $_.Name -match '^(\d{8})_to_(\d{8})\.xml$' -and (-not $fromKey -or $Matches[1] -ge $fromKey) })
        foreach ($f in $xmlFiles) {
            $x = New-Object System.Xml.XmlDocument
            try { $x.Load($f.FullName) } catch { Write-Output "WARNING: could not read $($f.Name): $($_.Exception.Message)"; continue }
            $count = 0
            foreach ($kind in 'nonBreakingGroups', 'breakingGroups') {
                $container = $x.SelectSingleNode("/databaseSchema/upgrade/$kind")
                if (-not $container) { continue }
                foreach ($g in $container.ChildNodes) {
                    if ($g.NodeType -ne 'Element' -or (Get-Text $g 'execute') -eq 'no') { continue }
                    foreach ($a in $g.ChildNodes) {
                        if ($a.NodeType -ne 'Element' -or $a.LocalName -eq 'execute') { continue }
                        if ((Get-Text $a 'execute') -eq 'no' -or (Get-Text $a 'forDatabase') -eq 'oracle') { continue }
                        $col = Get-Text $a 'colName'; if (-not $col) { $col = Get-Text $a 'columnName' }
                        $kt = Get-Text $a 'keyConstraintType'; if (-not $kt) { $kt = Get-Text $a 'constraintType' }; if (-not $kt) { $kt = Get-Text $a 'indexType' }
                        $keyCols = @($a.SelectNodes('sqlServerKeyCols/keyCol/colName') | ForEach-Object { $_.InnerText }) -join ', '
                        $tableCols = @($a.SelectNodes('tableCols/tableCol') | Where-Object { (Get-Text $_ 'forDatabase') -ne 'oracle' } | ForEach-Object { ((Get-Text $_ 'colName') + ' ' + (Get-Text $_ 'sqlServerColInfo/dataType')).Trim() }) -join '; '
                        $descr = Get-Text $a 'descr'; if ($descr.Length -gt 240) { $descr = $descr.Substring(0, 240) + '...' }
                        $type = Get-Text $a 'columnType'
                        if (-not $type) { $type = Get-Text $a 'sqlServerColInfo/dataType'; $len = Get-Text $a 'sqlServerColInfo/dataLength'; if ($type -and $len) { $type = "$type($len)" } }
                        $change = [ordered]@{
                            File = $f.Name; Breaking = ($kind -eq 'breakingGroups'); Group = $g.LocalName; Action = $a.LocalName
                            Name = (Get-Text $a 'name'); Descr = $descr; Table = (Get-Text $a 'tableName'); Column = $col
                            Type = $type; Nullable = (Get-Text $a 'nullable'); KeyType = $kt; Unique = (Get-Text $a 'isUnique')
                            KeyCols = $keyCols; TableCols = $tableCols
                        }
                        Write-Output ('__CHANGE__' + ($change | ConvertTo-Json -Compress))
                        $count++
                    }
                }
            }
            Write-Output "Read $count schema change(s) from $($f.Name)."
        }
        """;

    public static async Task<DbVersionInfo> ReadDatabaseVersionAsync(SetupRequest r, CancellationToken ct)
    {
        var sql = new SqlRequest(r.DbServer!.Trim(), null, null, r.DbName!.Trim(), r.DbAuthType ?? "windows", r.DbLogin, r.DbLoginPassword, r.DbTrustServerCertificate);
        await using var cn = new SqlConnection(ImportService.BuildConnectionString(sql));
        await cn.OpenAsync(ct);

        string? schema;
        await using (var cmd = new SqlCommand("SELECT TOP 1 TABLE_SCHEMA FROM INFORMATION_SCHEMA.TABLES WHERE LOWER(TABLE_NAME) = 'schemahistory' ORDER BY CASE WHEN TABLE_SCHEMA = 'dbo' THEN 1 ELSE 0 END", cn))
            schema = await cmd.ExecuteScalarAsync(ct) as string;
        if (schema is null) throw new InvalidOperationException($"Table SchemaHistory was not found in database '{r.DbName}'.");

        var table = $"[{schema.Replace("]", "]]")}].[SchemaHistory]";
        var row = new List<KeyValuePair<string, string?>>();
        await using (var cmd = new SqlCommand($"SELECT TOP 1 * FROM {table} ORDER BY CreatedTime DESC", cn))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) throw new InvalidOperationException($"{schema}.SchemaHistory has no records.");
            for (var i = 0; i < rd.FieldCount; i++)
                row.Add(new(rd.GetName(i), rd.IsDBNull(i) ? null : Convert.ToString(rd.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)));
        }
        string? Col(string name) => row.FirstOrDefault(c => c.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        var toVersion = Col("ToVersion");
        if (string.IsNullOrWhiteSpace(toVersion)) throw new InvalidOperationException($"The latest {schema}.SchemaHistory record has no ToVersion value.");
        return new DbVersionInfo($"{schema}.SchemaHistory", toVersion.Trim(), Col("CreatedTime"), row);
    }

    private static readonly Regex HopPattern = new(@"^(?<from>\d{8})_to_(?<to>\d{8})\.(?<ext>[A-Za-z0-9]+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Converts a version to the 8-digit form used by the upgrade file names (two digits per part):
    /// "10230900" stays as is, "10.23.09.00" and "10.23.9" become "10230900".
    /// </summary>
    public static string? ToKey(string version)
    {
        var v = version.Trim();
        if (Regex.IsMatch(v, @"^\d{8}$")) return v;
        // Numeric columns drop the leading zero (09040000 -> 9040000).
        if (Regex.IsMatch(v, @"^\d{7}$")) return "0" + v;
        var m = Regex.Match(v, @"\d+(?:\.\d+)+");
        if (!m.Success) return null;
        var parts = m.Value.Split('.').Take(4).ToList();
        if (parts.Any(p => p.Length > 2)) return null;
        while (parts.Count < 4) parts.Add("00");
        return string.Concat(parts.Select(p => p.PadLeft(2, '0')));
    }

    /// <summary>"10230900" → "10.23.09.00"</summary>
    public static string Dotted(string key) => key.Length == 8 ? $"{key[..2]}.{key[2..4]}.{key[4..6]}.{key[6..]}" : key;

    /// <summary>
    /// Chains the "&lt;from&gt;_to_&lt;to&gt;" upgrade files starting with the hop whose FromVersion equals the database ToVersion,
    /// following each hop's ToVersion to the next hop, up to the latest version available.
    /// </summary>
    public static UpgradePath BuildUpgradePath(string dbVersion, IReadOnlyList<UpgradeItem> items)
    {
        var warnings = new List<string>();
        var hops = new Dictionary<(string From, string To), List<UpgradeItem>>();
        var other = new List<UpgradeItem>();
        foreach (var item in items)
        {
            var m = item.Folder ? Match.Empty : HopPattern.Match(item.Name);
            if (!m.Success) { other.Add(item); continue; }
            var key = (m.Groups["from"].Value, m.Groups["to"].Value);
            if (!hops.TryGetValue(key, out var list)) hops[key] = list = [];
            list.Add(item);
        }
        var all = hops.Select(h => new UpgradeHop(h.Key.From, h.Key.To,
                h.Value.FirstOrDefault(i => i.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)),
                h.Value.Where(i => !i.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList()))
            .OrderBy(h => h.From, StringComparer.Ordinal).ToList();
        var latest = all.Select(h => h.To).OrderBy(v => v, StringComparer.Ordinal).LastOrDefault();

        var current = ToKey(dbVersion);
        if (current is null)
            return new([], null, null, latest, other, [$"The database version '{dbVersion}' could not be converted to the 8-digit form used by the upgrade files (e.g. 10230900). Select the starting file manually."]);
        if (all.Count == 0)
            return new([], current, null, null, other, ["No '<from>_to_<to>' upgrade files were found in the upgrade folder."]);

        var chain = new List<UpgradeHop>();
        var version = current;
        var seen = new HashSet<string>();
        while (seen.Add(version))
        {
            // If several files start at the same version, take the one that goes furthest.
            var next = all.Where(h => h.From == version).OrderByDescending(h => h.To, StringComparer.Ordinal).FirstOrDefault();
            if (next is null) break;
            chain.Add(next);
            version = next.To;
        }

        if (chain.Count == 0)
        {
            if (string.CompareOrdinal(current, latest) >= 0)
                warnings.Add($"The database version {current} is already at or above the latest upgrade file version {latest}. No upgrade is needed.");
            else
                warnings.Add($"No upgrade file has a FromVersion of {current} (the database ToVersion). Available FromVersions: {string.Join(", ", all.Select(h => h.From).Distinct())}. The implementation team must determine the starting file.");
            return new([], current, chain.Count > 0 ? chain[^1].To : current, latest, other, warnings);
        }
        if (string.CompareOrdinal(chain[^1].To, latest) < 0)
            warnings.Add($"The upgrade chain stops at {chain[^1].To}, but files up to {latest} exist. No file has a FromVersion of {chain[^1].To}; check the upgrade folder.");
        foreach (var h in chain.Where(h => h.UpgradeFile is null))
            warnings.Add($"Hop {h.From} → {h.To} has no .xml upgrade file.");
        return new(chain, current, chain[^1].To, latest, other, warnings);
    }
    public static string BuildMarkdown(SetupRequest r, SetupJob job, DbVersionInfo db, UpgradePath path, int upgradeItemCount, IReadOnlyList<SchemaChange> changes)
    {
        var root = r.TargetRoot!.Trim().TrimEnd('\\');
        var app = r.AppServer?.Trim() ?? "";
        var rabbit = r.RabbitServer?.Trim() ?? "";
        var customer = string.IsNullOrWhiteSpace(r.CustomerName) ? "Customer" : r.CustomerName.Trim();
        string State(string id)
        {
            var s = job.Steps.FirstOrDefault(x => x.Definition.Id == id);
            return s is null ? "" : !s.Selected ? "Not selected in this run" : s.Status switch
            {
                SetupStatus.Succeeded => "Completed",
                SetupStatus.Running => "In progress",
                SetupStatus.Failed => "Failed",
                _ => "Planned",
            };
        }
        var target = path.TargetVersion ?? "not determined";
        var sb = new StringBuilder();
        void L(string line = "") => sb.AppendLine(line);
        var schema = new StringBuilder();
        SchemaChangeSummary.Write(s => schema.AppendLine(s), path, changes, out var schemaHeadline);

        L($"# Customer Onboarding Draft: {customer}");
        L();
        L($"- **Status:** DRAFT, for review by the implementation team");
        L($"- **Generated:** {DateTime.Now:yyyy-MM-dd HH:mm} by OnCall Onboarding Orchestrator");
        L();
        L("## 1. Executive summary");
        L();
        L($"- The restored database **{r.DbName}** on **{r.DbServer}** was deployed with application version **{db.ToVersion}** (latest `ToVersion` in `{db.Table}`{(db.CreatedTime is null ? "" : $", recorded {db.CreatedTime}")}).");
        L(path.Hops.Count > 0
            ? $"- **{path.Hops.Count} database upgrade file(s)** must be run with the CAD Database Utility, in order, to bring the database from **{Dotted(path.CurrentKey!)}** (`{path.CurrentKey}`) to **{Dotted(target)}** (`{target}`), using `{UpgradeDirFor(r)}` on the Application Server."
            : $"- **No database upgrade files** were identified (see the notes in section 4).");
        if (schemaHeadline.Length > 0) L($"- **Schema changes on the upgrade path:** {schemaHeadline} Details in section 5.");
        L($"- The **Application Server ({app})** receives .NET, Chocolatey, the OnCall prerequisites and the OnCall application, and its firewall is turned off.");
        L($"- **RabbitMQ** is installed and configured on **{rabbit}**{(string.Equals(app, rabbit, StringComparison.OrdinalIgnoreCase) ? " (same machine as the Application Server)" : "")} with virtual host `{r.RabbitVirtualHost}`.");
        L($"- The application is connected to the database through entry **{r.DbConfigName}** in `C:\\ProgramData\\Intergraph\\Cad\\cad-global.json.config`.");
        L("- **Manual checkpoint:** the implementation team verifies the global users in SQL Server after the RabbitMQ configuration and before the ISM service is started.");
        L();
        L("## 2. Environment");
        L();
        L("| Item | Value |");
        L("|---|---|");
        L($"| Application Server | {app} |");
        L($"| RabbitMQ Server | {rabbit} |");
        L($"| Setup files folder | `{root}` |");
        L($"| SQL Server | {r.DbServer} |");
        L($"| Database | {r.DbName} |");
        L($"| Database configuration name | {r.DbConfigName} |");
        L($"| Database owner / user | {r.DbOwner} / {r.DbUser} |");
        L($"| High availability type | {r.DbHaType} |");
        L($"| RabbitMQ user / virtual host | {r.RabbitUser} / {r.RabbitVirtualHost} |");
        L();
        L("## 3. Current database version");
        L();
        L($"Source: `SELECT TOP 1 * FROM {db.Table} ORDER BY CreatedTime DESC` (version and audit columns only)");
        L();
        L("| Column | Value |");
        L("|---|---|");
        var keyCols = db.LatestRecord.Where(c => Regex.IsMatch(c.Key, "version|time|date|user|by|descr|comment", RegexOptions.IgnoreCase) && !string.IsNullOrWhiteSpace(c.Value)).ToList();
        foreach (var c in keyCols.Count > 0 ? keyCols : db.LatestRecord) L($"| {c.Key} | {(c.Value ?? "NULL").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ")} |");
        L();
        L("## 4. Database upgrade path");
        L();
        L($"Source: `{UpgradeDirFor(r)}` on {app} ({upgradeItemCount} file(s)). Latest version available: **`{path.LatestAvailable ?? "?"}`**.");
        L("Rule: start with the file whose FromVersion matches the database ToVersion, then continue with the file whose FromVersion matches the previous file's ToVersion, up to the latest version. Each `.xml` has a matching `.htm` report.");
        L();
        if (path.Hops.Count > 0)
        {
            L("| # | FromVersion | ToVersion | Upgrade file (open in CAD Database Utility) |");
            L("|---|---|---|---|");
            var n = 0;
            foreach (var h in path.Hops)
                L($"| {++n} | {h.From} ({Dotted(h.From)}) | {h.To} ({Dotted(h.To)}) | `{h.UpgradeFile?.Name ?? "missing"}` |");
            L();
            L($"Target database version after the upgrade: **{Dotted(target)}** (`{target}`)");
        }
        if (path.OtherFiles.Count > 0)
        {
            L();
            L($"Other files in the folder, not part of the version chain (review whether they apply): {string.Join(", ", path.OtherFiles.Select(o => $"`{o.Name}`"))}");
        }
        foreach (var w in path.Warnings) { L(); L($"> ⚠ {w}"); }
        L();
        L($"## 5. Schema changes ({path.CurrentKey ?? db.ToVersion} → {target})");
        L();
        sb.Append(schema);
        L();
        L("## 6. Implementation instructions");
        L();
        L("Run all commands in an elevated (Run as administrator) PowerShell. Status reflects this tool's run when the draft was generated.");
        L();
        L($"### A. Application Server ({app})");
        L();
        L($"1. **.NET installation** ({State("app-dotnet")})  ");
        L($"   `{root}\\_CommonSetup\\release\\scripts\\InstallDotNet.ps1 -installerPath '{root}\\_CommonSetup\\dotnet-install'`");
        L($"2. **Chocolatey installation** ({State("app-choco")})  ");
        L("   `Set-ExecutionPolicy Bypass -Scope Process -Force; [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072; iex ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1'))`");
        L($"3. **Turn off the Windows Firewall** ({State("app-firewall")})  ");
        L("   `Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled False`");
        L($"4. **OnCall prerequisite installation** ({State("app-prereq")})  ");
        L($"   `{root}\\Delivery\\Setup.ps1 -Upgrade -Products {SetupSteps.AppPrereqProducts}`");
        L($"5. **OnCall installation** ({State("app-oncall")})  ");
        L($"   `{root}\\Delivery\\Setup.ps1 -Upgrade -Products {SetupSteps.OnCallProducts}`");
        L($"6. **Copy the services files** ({State("app-ismconfig")})  ");
        L($"   `{root}\\_CommonSetup\\release\\deliverables\\OrganizeIsmConfigs.ps1`");
        L();
        L($"### B. RabbitMQ Server ({rabbit})");
        L();
        L($"1. **RabbitMQ installation** ({State("rabbit-install")})  ");
        L($"   `{root}\\_CommonSetup\\release\\deliverables\\Install-RabbitMQ.ps1 -installerPath '{root}\\_CommonSetup\\rabbitmq-install'`");
        L($"2. **Configure RabbitMQ** ({State("rabbit-config")})  ");
        L($"   `{root}\\_CommonSetup\\release\\deliverables\\ConfigureRabbitMQ.ps1 -RabbitMQUser \"{r.RabbitUser}\" -RabbitMQPassword \"*****\" -RabbitMQVirtualHost \"{r.RabbitVirtualHost}\"`");
        L();
        L("### C. Manual checkpoint: global users");
        L();
        L($"1. **Verification of global users under SQL Server ({r.DbServer}) is to be performed by the Implementation team after the RabbitMQ configuration and prior to starting the ISM service.** Confirm at least that the owner `{r.DbOwner}` and the user `{r.DbUser}` exist with the expected permissions.");
        L();
        L($"### D. Connect DB and Application ({app})");
        L();
        L($"1. **Connect DB and Application** ({State("db-config")})  ");
        L($"   Add `{r.DbConfigName}` to the HA database configurations of `C:\\ProgramData\\Intergraph\\Cad\\cad-global.json.config`:");
        L("   ```json");
        L($"   \"{r.DbConfigName}\": {{");
        L($"       \"CONNECTION_STRING\": \"Server={r.DbServer};Database={r.DbName}\",");
        L("       \"DATABASE_TYPE\": \"SQL Server\",");
        L("       \"ENCRYPTION_ALGORITHM\": \"PlainText\",");
        L($"       \"HIGH_AVAILABILITY_TYPE\": \"{r.DbHaType}\",");
        L($"       \"OWNER\": \"{r.DbOwner}\",");
        L($"       \"USER\": \"{r.DbUser}\",");
        L("       \"USER_PASSWORD\": \"*****\"");
        L("   }");
        L("   ```");
        L();
        L($"### E. Database upgrade ({path.CurrentKey ?? db.ToVersion} → {target})");
        L();
        L($"1. **Get the current version of the database:** run `select * from SchemaHistory order by CreatedTime desc` on `{r.DbName}` ({r.DbServer}). The latest `ToVersion` is **{db.ToVersion}** (upgrade file version `{path.CurrentKey ?? "?"}`).");
        L($"2. **Run the CAD Database Utility** on the Application Server ({app}).");
        if (path.Hops.Count == 0)
            L("3. Use the **File** menu to open the upgrade file whose FromVersion matches the database ToVersion. No matching file was identified; see section 4.");
        var k = 2;
        foreach (var h in path.Hops)
            L($"{++k}. Use the **File** menu to open `{UpgradeDirFor(r)}\\{h.UpgradeFile?.Name ?? $"{h.From}_to_{h.To}.xml"}` (FromVersion {h.From} → ToVersion {h.To}) and run the upgrade.{(k == 3 ? " Its FromVersion matches the database ToVersion." : "")}");
        if (path.Hops.Count > 0)
            L($"{++k}. Run `select * from SchemaHistory order by CreatedTime desc` again and confirm the latest `ToVersion` is **{Dotted(target)}** (`{target}`).");
        L();
        L("### F. Start the ISM service");
        L();
        L("1. Start the ISM service only after checkpoint C is complete and the database upgrade (E) has been applied and verified.");
        L();
        L("## 7. Review and sign-off");
        L();
        L("| Role | Name | Date | Approved |");
        L("|---|---|---|---|");
        L("| Implementation lead | | | |");
        L("| Database administrator | | | |");
        L("| Customer representative | | | |");
        return sb.ToString();
    }
}
