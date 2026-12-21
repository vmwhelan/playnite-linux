using Microsoft.Data.Sqlite;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// Minimal read-only stand-in for the Windows-only SqlNado library that upstream
// Playnite uses. It covers only what Playnite calls: attributes on DatGame and
// SQLiteDatabase.Load<T>(), so the upstream emulation code compiles unchanged.
// Backed by Microsoft.Data.Sqlite, which ships native SQLite for Linux.
namespace SqlNado
{
    [Flags]
    public enum SQLiteOpenOptions
    {
        SQLITE_OPEN_READONLY = 1,
        SQLITE_OPEN_READWRITE = 2,
        SQLITE_OPEN_CREATE = 4
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SQLiteColumnAttribute : Attribute
    {
        public string Name { get; set; }
        public bool Ignore { get; set; }
        public bool IsPrimaryKey { get; set; }
        public bool AutoIncrements { get; set; }
    }

    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
    public sealed class SQLiteIndexAttribute : Attribute
    {
        public string Name { get; }
        public SQLiteIndexAttribute(string name) => Name = name;
    }

    public sealed class SQLiteDatabase : IDisposable
    {
        private readonly SqliteConnection connection;
        private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> columnCache = new();

        public SQLiteDatabase(string filePath, SQLiteOpenOptions options = SQLiteOpenOptions.SQLITE_OPEN_READWRITE | SQLiteOpenOptions.SQLITE_OPEN_CREATE)
        {
            var mode = options.HasFlag(SQLiteOpenOptions.SQLITE_OPEN_READONLY) ? SqliteOpenMode.ReadOnly
                : options.HasFlag(SQLiteOpenOptions.SQLITE_OPEN_CREATE) ? SqliteOpenMode.ReadWriteCreate
                : SqliteOpenMode.ReadWrite;
            var builder = new SqliteConnectionStringBuilder { DataSource = filePath, Mode = mode };
            connection = new SqliteConnection(builder.ToString());
            connection.Open();
        }

        /// <summary>
        /// Like SqlNado: a statement that doesn't start with SELECT is treated as a
        /// clause appended to "SELECT * FROM {TypeName}". Args bind to ?, ?1 etc.
        /// </summary>
        public IEnumerable<T> Load<T>(string sql, params object[] args) where T : new()
        {
            sql ??= string.Empty;
            if (!sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                sql = $"SELECT * FROM \"{typeof(T).Name}\" {sql}";
            }

            var columns = GetColumns(typeof(T));
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            for (int i = 0; i < (args?.Length ?? 0); i++)
            {
                cmd.Parameters.AddWithValue($"?{i + 1}", args[i] ?? DBNull.Value);
            }

            using var reader = cmd.ExecuteReader();
            var result = new List<T>();
            while (reader.Read())
            {
                var item = new T();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    if (reader.IsDBNull(i) || !columns.TryGetValue(reader.GetName(i), out var prop))
                    {
                        continue;
                    }

                    var target = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                    var value = reader.GetValue(i);
                    prop.SetValue(item, target.IsEnum
                        ? Enum.ToObject(target, value)
                        : Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture));
                }

                result.Add(item);
            }

            return result;
        }

        private static Dictionary<string, PropertyInfo> GetColumns(Type type)
        {
            return columnCache.GetOrAdd(type, t => t
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.GetCustomAttribute<SQLiteColumnAttribute>()?.Ignore != true)
                .ToDictionary(p => p.GetCustomAttribute<SQLiteColumnAttribute>()?.Name ?? p.Name, StringComparer.OrdinalIgnoreCase));
        }

        public bool TableExists(string name)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name";
            cmd.Parameters.AddWithValue("$name", name);
            return cmd.ExecuteScalar() != null;
        }

        /// <summary>No-op: Microsoft.Data.Sqlite manages its own statement cache.</summary>
        public void ClearStatementsCache()
        {
        }

        public void Dispose() => connection.Dispose();
    }
}
