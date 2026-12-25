using System.Globalization;
using Microsoft.Data.Sqlite;
using Youling.Application.Abstractions;
using Youling.Domain.Memory;

namespace Youling.Infrastructure.Local.Memory;

/// <summary>
/// SQLite 本地记忆存储。原始屏幕和音频不属于此 schema，也不允许通过本接口保存。
/// </summary>
public sealed class SqliteMemoryStore : ILocalMemoryStore
{
    private readonly string _connectionString;

    public SqliteMemoryStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString();
    }

    public async ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = Schema;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask AddMemoryAsync(
        MemoryRecord memory,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO memories(
                id, pet_id, kind, title, content, source_kind, source_reference,
                created_at, expires_at, mention_disabled, sensitivity)
            VALUES(
                $id, $pet_id, $kind, $title, $content, $source_kind, $source_reference,
                $created_at, $expires_at, $mention_disabled, $sensitivity);
            """;
        BindMemory(command, memory);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask UpdateMemoryAsync(
        MemoryRecord memory,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE memories
            SET kind = $kind,
                title = $title,
                content = $content,
                source_reference = $source_reference,
                expires_at = $expires_at,
                mention_disabled = $mention_disabled,
                sensitivity = $sensitivity
            WHERE id = $id;
            """;
        BindMemory(command, memory);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<MemoryRecord?> GetMemoryAsync(
        Guid memoryId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = MemorySelect + " WHERE id = $id;";
        command.Parameters.AddWithValue("$id", memoryId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadMemory(reader)
            : null;
    }

    public async ValueTask<IReadOnlyList<MemoryRecord>> ListMemoriesAsync(
        Guid petId,
        bool includeMentionDisabled,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = MemorySelect +
                              " WHERE pet_id = $pet_id" +
                              (includeMentionDisabled ? string.Empty : " AND mention_disabled = 0") +
                              " ORDER BY created_at DESC;";
        command.Parameters.AddWithValue("$pet_id", petId.ToString("D"));

        var result = new List<MemoryRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(ReadMemory(reader));
        }

        return result;
    }

    public async ValueTask<bool> DeleteMemoryAsync(
        Guid memoryId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM memories WHERE id = $id;";
        command.Parameters.AddWithValue("$id", memoryId.ToString("D"));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async ValueTask AddMementoAsync(
        MementoRecord memento,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO mementos(
                id, memory_id, kind, behavior_type, behavior_target, behavior_value, created_at)
            VALUES(
                $id, $memory_id, $kind, $behavior_type, $behavior_target, $behavior_value, $created_at);
            """;
        command.Parameters.AddWithValue("$id", memento.Id.ToString("D"));
        command.Parameters.AddWithValue("$memory_id", memento.MemoryId.ToString("D"));
        command.Parameters.AddWithValue("$kind", memento.Kind.ToString());
        command.Parameters.AddWithValue("$behavior_type", memento.Behavior.Type.ToString());
        command.Parameters.AddWithValue("$behavior_target", memento.Behavior.Target);
        command.Parameters.AddWithValue("$behavior_value", memento.Behavior.Value);
        command.Parameters.AddWithValue("$created_at", Format(memento.CreatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<MementoRecord>> ListMementosAsync(
        Guid petId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT m.id, m.memory_id, m.kind, m.behavior_type, m.behavior_target,
                   m.behavior_value, m.created_at
            FROM mementos m
            INNER JOIN memories n ON n.id = m.memory_id
            WHERE n.pet_id = $pet_id
            ORDER BY m.created_at DESC;
            """;
        command.Parameters.AddWithValue("$pet_id", petId.ToString("D"));

        var result = new List<MementoRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new MementoRecord(
                Guid.Parse(reader.GetString(0)),
                Guid.Parse(reader.GetString(1)),
                Enum.Parse<MementoKind>(reader.GetString(2)),
                new MementoBehavior(
                    Enum.Parse<MementoBehaviorType>(reader.GetString(3)),
                    reader.GetString(4),
                    reader.GetString(5)),
                ParseDate(reader.GetString(6))));
        }

        return result;
    }

    public async ValueTask AddDiaryEntryAsync(
        DiaryEntry entry,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText =
                """
                INSERT INTO diary_entries(
                    id, pet_id, title, body, period_start, period_end, created_at, is_user_edited)
                VALUES(
                    $id, $pet_id, $title, $body, $period_start, $period_end, $created_at, $is_user_edited);
                """;
            command.Parameters.AddWithValue("$id", entry.Id.ToString("D"));
            command.Parameters.AddWithValue("$pet_id", entry.PetId.ToString("D"));
            command.Parameters.AddWithValue("$title", entry.Title);
            command.Parameters.AddWithValue("$body", entry.Body);
            command.Parameters.AddWithValue("$period_start", Format(entry.PeriodStart));
            command.Parameters.AddWithValue("$period_end", Format(entry.PeriodEnd));
            command.Parameters.AddWithValue("$created_at", Format(entry.CreatedAt));
            command.Parameters.AddWithValue("$is_user_edited", entry.IsUserEdited ? 1 : 0);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var memoryId in entry.SourceMemoryIds.Distinct())
        {
            await using var sourceCommand = connection.CreateCommand();
            sourceCommand.Transaction = (SqliteTransaction)transaction;
            sourceCommand.CommandText =
                """
                INSERT INTO diary_sources(diary_id, memory_id)
                VALUES($diary_id, $memory_id);
                """;
            sourceCommand.Parameters.AddWithValue("$diary_id", entry.Id.ToString("D"));
            sourceCommand.Parameters.AddWithValue("$memory_id", memoryId.ToString("D"));
            await sourceCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<DiaryEntry>> ListDiaryEntriesAsync(
        Guid petId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var entries = new List<DiaryEntry>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                SELECT id, pet_id, title, body, period_start, period_end, created_at, is_user_edited
                FROM diary_entries
                WHERE pet_id = $pet_id
                ORDER BY created_at DESC;
                """;
            command.Parameters.AddWithValue("$pet_id", petId.ToString("D"));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                entries.Add(new DiaryEntry(
                    Guid.Parse(reader.GetString(0)),
                    Guid.Parse(reader.GetString(1)),
                    reader.GetString(2),
                    reader.GetString(3),
                    ParseDate(reader.GetString(4)),
                    ParseDate(reader.GetString(5)),
                    Array.Empty<Guid>(),
                    ParseDate(reader.GetString(6)),
                    reader.GetInt64(7) != 0));
            }
        }

        var sources = new Dictionary<Guid, List<Guid>>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                SELECT s.diary_id, s.memory_id
                FROM diary_sources s
                INNER JOIN diary_entries d ON d.id = s.diary_id
                WHERE d.pet_id = $pet_id
                ORDER BY s.rowid;
                """;
            command.Parameters.AddWithValue("$pet_id", petId.ToString("D"));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var diaryId = Guid.Parse(reader.GetString(0));
                if (!sources.TryGetValue(diaryId, out var list))
                {
                    list = new List<Guid>();
                    sources[diaryId] = list;
                }

                list.Add(Guid.Parse(reader.GetString(1)));
            }
        }

        return entries
            .Select(entry => entry with
            {
                SourceMemoryIds = sources.TryGetValue(entry.Id, out var ids)
                    ? ids.ToArray()
                    : Array.Empty<Guid>()
            })
            .ToArray();
    }

    public async ValueTask<bool> DeleteDiaryEntryAsync(
        Guid diaryId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM diary_entries WHERE id = $id;";
        command.Parameters.AddWithValue("$id", diaryId.ToString("D"));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async ValueTask AddPocketItemAsync(
        MemoryPocketItem item,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO memory_pocket(id, pet_id, kind, display_name, content_or_reference, added_at)
            VALUES($id, $pet_id, $kind, $display_name, $content_or_reference, $added_at);
            """;
        command.Parameters.AddWithValue("$id", item.Id.ToString("D"));
        command.Parameters.AddWithValue("$pet_id", item.PetId.ToString("D"));
        command.Parameters.AddWithValue("$kind", item.Kind.ToString());
        command.Parameters.AddWithValue("$display_name", item.DisplayName);
        command.Parameters.AddWithValue("$content_or_reference", item.ContentOrReference);
        command.Parameters.AddWithValue("$added_at", Format(item.AddedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<MemoryPocketItem>> ListPocketItemsAsync(
        Guid petId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, pet_id, kind, display_name, content_or_reference, added_at
            FROM memory_pocket
            WHERE pet_id = $pet_id
            ORDER BY added_at DESC;
            """;
        command.Parameters.AddWithValue("$pet_id", petId.ToString("D"));
        var result = new List<MemoryPocketItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new MemoryPocketItem(
                Guid.Parse(reader.GetString(0)),
                Guid.Parse(reader.GetString(1)),
                Enum.Parse<MemoryPocketKind>(reader.GetString(2)),
                reader.GetString(3),
                reader.GetString(4),
                ParseDate(reader.GetString(5))));
        }

        return result;
    }

    public async ValueTask<bool> DeletePocketItemAsync(
        Guid itemId,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM memory_pocket WHERE id = $id;";
        command.Parameters.AddWithValue("$id", itemId.ToString("D"));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private async ValueTask<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static void BindMemory(SqliteCommand command, MemoryRecord memory)
    {
        command.Parameters.AddWithValue("$id", memory.Id.ToString("D"));
        command.Parameters.AddWithValue("$pet_id", memory.PetId.ToString("D"));
        command.Parameters.AddWithValue("$kind", memory.Kind.ToString());
        command.Parameters.AddWithValue("$title", memory.Title);
        command.Parameters.AddWithValue("$content", memory.Content);
        command.Parameters.AddWithValue("$source_kind", memory.SourceKind.ToString());
        command.Parameters.AddWithValue(
            "$source_reference",
            (object?)memory.SourceReference ?? DBNull.Value);
        command.Parameters.AddWithValue("$created_at", Format(memory.CreatedAt));
        command.Parameters.AddWithValue(
            "$expires_at",
            memory.ExpiresAt is { } expiresAt ? Format(expiresAt) : DBNull.Value);
        command.Parameters.AddWithValue("$mention_disabled", memory.MentionDisabled ? 1 : 0);
        command.Parameters.AddWithValue("$sensitivity", memory.Sensitivity.ToString());
    }

    private static MemoryRecord ReadMemory(SqliteDataReader reader) =>
        new(
            Guid.Parse(reader.GetString(0)),
            Guid.Parse(reader.GetString(1)),
            Enum.Parse<MemoryKind>(reader.GetString(2)),
            reader.GetString(3),
            reader.GetString(4),
            Enum.Parse<MemorySourceKind>(reader.GetString(5)),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            ParseDate(reader.GetString(7)),
            reader.IsDBNull(8) ? null : ParseDate(reader.GetString(8)),
            reader.GetInt64(9) != 0,
            Enum.Parse<MemorySensitivity>(reader.GetString(10)));

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private const string MemorySelect =
        """
        SELECT id, pet_id, kind, title, content, source_kind, source_reference,
               created_at, expires_at, mention_disabled, sensitivity
        FROM memories
        """;

    private const string Schema =
        """
        PRAGMA foreign_keys = ON;
        PRAGMA journal_mode = WAL;

        CREATE TABLE IF NOT EXISTS memories(
            id TEXT PRIMARY KEY,
            pet_id TEXT NOT NULL,
            kind TEXT NOT NULL,
            title TEXT NOT NULL,
            content TEXT NOT NULL,
            source_kind TEXT NOT NULL,
            source_reference TEXT NULL,
            created_at TEXT NOT NULL,
            expires_at TEXT NULL,
            mention_disabled INTEGER NOT NULL DEFAULT 0 CHECK(mention_disabled IN (0, 1)),
            sensitivity TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_memories_pet_created
            ON memories(pet_id, created_at DESC);

        CREATE TABLE IF NOT EXISTS mementos(
            id TEXT PRIMARY KEY,
            memory_id TEXT NOT NULL,
            kind TEXT NOT NULL,
            behavior_type TEXT NOT NULL,
            behavior_target TEXT NOT NULL,
            behavior_value TEXT NOT NULL,
            created_at TEXT NOT NULL,
            FOREIGN KEY(memory_id) REFERENCES memories(id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS ix_mementos_memory
            ON mementos(memory_id);

        CREATE TABLE IF NOT EXISTS diary_entries(
            id TEXT PRIMARY KEY,
            pet_id TEXT NOT NULL,
            title TEXT NOT NULL,
            body TEXT NOT NULL,
            period_start TEXT NOT NULL,
            period_end TEXT NOT NULL,
            created_at TEXT NOT NULL,
            is_user_edited INTEGER NOT NULL CHECK(is_user_edited IN (0, 1))
        );

        CREATE INDEX IF NOT EXISTS ix_diary_pet_created
            ON diary_entries(pet_id, created_at DESC);

        CREATE TABLE IF NOT EXISTS diary_sources(
            diary_id TEXT NOT NULL,
            memory_id TEXT NOT NULL,
            PRIMARY KEY(diary_id, memory_id),
            FOREIGN KEY(diary_id) REFERENCES diary_entries(id) ON DELETE CASCADE,
            FOREIGN KEY(memory_id) REFERENCES memories(id) ON DELETE CASCADE
        );

        CREATE TRIGGER IF NOT EXISTS trg_delete_orphan_diary
        AFTER DELETE ON diary_sources
        WHEN NOT EXISTS(
            SELECT 1 FROM diary_sources WHERE diary_id = OLD.diary_id
        )
        BEGIN
            DELETE FROM diary_entries WHERE id = OLD.diary_id;
        END;

        CREATE TABLE IF NOT EXISTS memory_pocket(
            id TEXT PRIMARY KEY,
            pet_id TEXT NOT NULL,
            kind TEXT NOT NULL,
            display_name TEXT NOT NULL,
            content_or_reference TEXT NOT NULL,
            added_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_pocket_pet_added
            ON memory_pocket(pet_id, added_at DESC);
        """;
}
