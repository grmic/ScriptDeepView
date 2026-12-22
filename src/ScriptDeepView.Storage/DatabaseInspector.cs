using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ScriptDeepView.Storage;

/// <summary>Contenu d'une base contrôlée, montré avant de la charger.</summary>
public sealed record DatabaseSummary(int Scans, DateTime? LastScanUtc, int Annotations, int Chats);

/// <summary>
/// Contrôles de sécurité d'une base d'origine inconnue, à faire sur une copie : signature et taille, structure identique à celle que
/// créent les migrations de ScriptDeepView (donc ni déclencheur, ni vue, ni table virtuelle), intégrité, puis valeurs lisibles.
/// </summary>
/// <remarks>Une base bien formée peut contenir de faux résultats : cela n'est pas détectable.</remarks>
public static class DatabaseInspector
{
    /// <summary>Taille maximale acceptée.</summary>
    public const long MaxBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>Taille maximale d'un texte.</summary>
    private const int MaxTextBytes = 16 * 1024 * 1024;

    private const string HistoryTable = "__EFMigrationsHistory";

    /// <exception cref="DatabaseException">Base refusée.</exception>
    public static async Task<DatabaseSummary> InspectAsync(string path, CancellationToken ct = default)
    {
        CheckFile(path);
        try
        {
            var connection = new SqliteConnection(ConnectionString(path));
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync(ct).ConfigureAwait(false);
                // Le schéma d'un fichier inconnu n'a droit à aucune fonction à effet de bord ; pages vérifiées à la lecture.
                await ExecuteAsync(connection, "PRAGMA trusted_schema=OFF; PRAGMA cell_size_check=ON; PRAGMA mmap_size=0;", ct).ConfigureAwait(false);

                var schema = await ReadSchemaAsync(connection, ct).ConfigureAwait(false);
                var options = new DbContextOptionsBuilder<ScriptDeepViewDbContext>().UseSqlite(connection).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options;
                var db = new ScriptDeepViewDbContext(options);
                await using (db.ConfigureAwait(false))
                {
                    await CheckSchemaAsync(connection, db, schema, ct).ConfigureAwait(false);
                    await CheckIntegrityAsync(connection, ct).ConfigureAwait(false);
                    await CheckValuesAsync(connection, db.Model, schema, ct).ConfigureAwait(false);
                    return await SummarizeAsync(connection, schema, ct).ConfigureAwait(false);
                }
            }
        }
        catch (SqliteException ex)
        {
            throw new DatabaseException(DatabaseProblem.Corrupt, ex.Message, ex);
        }
    }

    /// <summary>Intégrité seule, pour la copie d'une base de l'application.</summary>
    internal static async Task CheckIntegrityAsync(string path, CancellationToken ct)
    {
        var connection = new SqliteConnection(ConnectionString(path));
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(ct).ConfigureAwait(false);
            await CheckIntegrityAsync(connection, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Signature et taille, sans ouvrir la base.</summary>
    internal static void CheckFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new DatabaseException(DatabaseProblem.NotFound, path);
        }

        if (info.Length > MaxBytes)
        {
            throw new DatabaseException(DatabaseProblem.TooLarge);
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> start = stackalloc byte[16];
        if (stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.SequenceEqual("SQLite format 3\0"u8))
        {
            throw new DatabaseException(DatabaseProblem.NotADatabase);
        }
    }

    internal static string ConnectionString(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = mode,
        Pooling = false,
        // Attente maximale (secondes) si la base est verrouillée par un autre programme.
        DefaultTimeout = 3,
    }.ToString();

    private static async Task CheckSchemaAsync(SqliteConnection connection, ScriptDeepViewDbContext db, Dictionary<string, string> schema, CancellationToken ct)
    {
        if (schema.Keys.FirstOrDefault(k => !k.StartsWith("table:", StringComparison.Ordinal) && !k.StartsWith("index:", StringComparison.Ordinal)) is { } active)
        {
            throw new DatabaseException(DatabaseProblem.UnexpectedSchema, active);
        }

        if (!schema.ContainsKey("table:" + HistoryTable))
        {
            throw new DatabaseException(DatabaseProblem.Foreign);
        }

        var applied = await ReadStringsAsync(connection, $"SELECT CAST(MigrationId AS TEXT) FROM {HistoryTable} ORDER BY MigrationId LIMIT 1000", ct).ConfigureAwait(false);
        var known = db.Database.GetMigrations().ToList();
        if (applied.Count == 0 || applied[0] != known[0])
        {
            throw new DatabaseException(DatabaseProblem.Foreign);
        }

        if (applied.Except(known, StringComparer.Ordinal).Any())
        {
            throw new DatabaseException(DatabaseProblem.Newer);
        }

        if (!applied.SequenceEqual(known.Take(applied.Count), StringComparer.Ordinal))
        {
            throw new DatabaseException(DatabaseProblem.UnexpectedSchema, HistoryTable);
        }

        // Comparaison avec une base neuve créée en mémoire, à la même version.
        var expected = await ReferenceSchemaAsync(applied[^1], ct).ConfigureAwait(false);
        foreach (var (name, sql) in schema)
        {
            if (!expected.TryGetValue(name, out var reference) || reference != sql)
            {
                throw new DatabaseException(DatabaseProblem.UnexpectedSchema, name);
            }
        }

        if (expected.Keys.FirstOrDefault(k => !schema.ContainsKey(k)) is { } missing)
        {
            throw new DatabaseException(DatabaseProblem.UnexpectedSchema, missing);
        }
    }

    private static async Task<Dictionary<string, string>> ReferenceSchemaAsync(string migration, CancellationToken ct)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(ct).ConfigureAwait(false);
            var db = new ScriptDeepViewDbContext(new DbContextOptionsBuilder<ScriptDeepViewDbContext>().UseSqlite(connection).Options);
            await using (db.ConfigureAwait(false))
            {
                await db.Database.MigrateAsync(migration, ct).ConfigureAwait(false);
                return await ReadSchemaAsync(connection, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Objets de la base : « type:nom » et leur définition SQL, espaces normalisés.</summary>
    private static async Task<Dictionary<string, string>> ReadSchemaAsync(SqliteConnection connection, CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = "SELECT CAST(type AS TEXT), CAST(name AS TEXT), CAST(tbl_name AS TEXT), CAST(sql AS TEXT) FROM sqlite_schema LIMIT 1000";
            var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var sql = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                    var definition = reader.GetString(2) + "|" + string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (!result.TryAdd(reader.GetString(0) + ":" + reader.GetString(1), definition))
                    {
                        throw new DatabaseException(DatabaseProblem.UnexpectedSchema, reader.GetString(1));
                    }
                }
            }
        }

        return result;
    }

    private static async Task CheckIntegrityAsync(SqliteConnection connection, CancellationToken ct)
    {
        var result = await ReadStringsAsync(connection, "PRAGMA integrity_check(1)", ct).ConfigureAwait(false);
        if (result is not ["ok"])
        {
            throw new DatabaseException(DatabaseProblem.Corrupt, result.FirstOrDefault());
        }

        if ((await ReadStringsAsync(connection, "SELECT \"table\" FROM pragma_foreign_key_check LIMIT 1", ct).ConfigureAwait(false)).Count > 0)
        {
            throw new DatabaseException(DatabaseProblem.Corrupt);
        }
    }

    /// <summary>SQLite accepte n'importe quelle valeur dans une colonne : vérifie que l'application saura les lire toutes.</summary>
    private static async Task CheckValuesAsync(SqliteConnection connection, IModel model, Dictionary<string, string> schema, CancellationToken ct)
    {
        foreach (var entity in model.GetEntityTypes())
        {
            var table = entity.GetTableName()!;
            if (!schema.ContainsKey("table:" + table))
            {
                continue; // Table ajoutée par une migration plus récente que cette base.
            }

            var columns = await ReadStringsAsync(connection, $"SELECT name FROM pragma_table_info('{table}')", ct).ConfigureAwait(false);
            var conditions = entity.GetProperties()
                .Where(p => columns.Contains(p.GetColumnName(), StringComparer.Ordinal))
                .Select(Invalid)
                .ToList();
            var bad = await ReadStringsAsync(connection, $"SELECT 1 FROM \"{table}\" WHERE {string.Join(" OR ", conditions)} LIMIT 1", ct).ConfigureAwait(false);
            if (bad.Count > 0)
            {
                throw new DatabaseException(DatabaseProblem.InvalidData, table);
            }
        }
    }

    /// <summary>Condition SQL vraie pour une valeur illisible ; les noms viennent du modèle, jamais du fichier contrôlé.</summary>
    private static string Invalid(IProperty property)
    {
        var column = $"\"{property.GetColumnName()}\"";
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        var condition = new StringBuilder($"({column} IS NOT NULL AND (");
        switch (property.GetColumnType())
        {
            case "INTEGER":
                condition.Append(CultureInfo.InvariantCulture, $"typeof({column}) <> 'integer'");
                if (type == typeof(int))
                {
                    condition.Append(CultureInfo.InvariantCulture, $" OR {column} NOT BETWEEN {int.MinValue} AND {int.MaxValue}");
                }

                break;
            case "REAL":
                condition.Append(CultureInfo.InvariantCulture, $"typeof({column}) NOT IN ('real', 'integer')");
                break;
            default:
                condition.Append(CultureInfo.InvariantCulture, $"typeof({column}) <> 'text' OR octet_length({column}) > {MaxTextBytes}");
                if (type.IsEnum)
                {
                    condition.Append(CultureInfo.InvariantCulture, $" OR {column} NOT IN ({string.Join(", ", Enum.GetNames(type).Select(n => $"'{n}'"))})");
                }
                else if (type == typeof(DateTime))
                {
                    condition.Append(CultureInfo.InvariantCulture, $" OR {column} NOT GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]*' OR {column} LIKE '0000%' OR datetime({column}) IS NULL");
                }

                break;
        }

        return condition.Append("))").ToString();
    }

    private static async Task<DatabaseSummary> SummarizeAsync(SqliteConnection connection, Dictionary<string, string> schema, CancellationToken ct)
    {
        async Task<int> CountAsync(string table) => schema.ContainsKey("table:" + table)
            ? int.Parse((await ReadStringsAsync(connection, $"SELECT CAST(COUNT(*) AS TEXT) FROM \"{table}\"", ct).ConfigureAwait(false))[0], CultureInfo.InvariantCulture)
            : 0;

        var last = await ReadStringsAsync(connection, "SELECT datetime(MAX(StartedAtUtc)) FROM Scans HAVING COUNT(*) > 0", ct).ConfigureAwait(false);
        return new DatabaseSummary(
            await CountAsync("Scans").ConfigureAwait(false),
            last.Count == 0 ? null : DateTime.Parse(last[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
            await CountAsync("FindingAnnotations").ConfigureAwait(false),
            await CountAsync("ChatConversations").ConfigureAwait(false));
    }

    // Requêtes composées uniquement de constantes et de noms du modèle EF, jamais de texte venant de l'utilisateur ou du fichier.
#pragma warning disable CA2100
    internal static async Task<List<string>> ReadStringsAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        var result = new List<string>();
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = sql;
            var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    result.Add(reader.IsDBNull(0) ? string.Empty : reader.GetString(0));
                }
            }
        }

        return result;
    }

    internal static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }
#pragma warning restore CA2100
}
