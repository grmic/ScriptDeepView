using Microsoft.EntityFrameworkCore;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Storage;

/// <summary>Discussions avec le modèle.</summary>
public sealed partial class ScanStore
{
    /// <summary>Vrai si les discussions de ce script sont conservées.</summary>
    public Task<bool> KeepsChatsAsync(string path, CancellationToken ct = default) =>
        _db.ChatKeptScripts.AnyAsync(s => s.Path == path, ct);

    /// <summary>Conserve (ou cesse de conserver) les prochaines discussions de ce script ; celles déjà enregistrées ne changent pas.</summary>
    public async Task SetKeepsChatsAsync(string path, bool keep, CancellationToken ct = default)
    {
        // Une seule instruction : une lecture simultanée ne voit jamais le choix absent pendant qu'il est réenregistré.
        if (keep)
        {
            await _db.Database.ExecuteSqlAsync($"INSERT OR IGNORE INTO ChatKeptScripts (Path) VALUES ({path})", ct).ConfigureAwait(false);
        }
        else
        {
            await _db.ChatKeptScripts.Where(s => s.Path == path).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Discussions d'un script, sans leurs messages, de la plus récente à la plus ancienne.</summary>
    public Task<List<ChatConversationEntity>> ListChatsAsync(string path, CancellationToken ct = default) =>
        _db.ChatConversations.AsNoTracking().Where(c => c.Path == path).OrderByDescending(c => c.UpdatedAtUtc).ThenByDescending(c => c.Id).ToListAsync(ct);

    public Task<int> CountChatsAsync(CancellationToken ct = default) => _db.ChatConversations.CountAsync(ct);

    public Task<List<ChatMessageEntity>> GetChatMessagesAsync(long conversationId, CancellationToken ct = default) =>
        _db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == conversationId).OrderBy(m => m.Id).ToListAsync(ct);

    /// <summary>
    /// Enregistre de nouveaux messages. Une discussion sans identifiant, ou effacée entre-temps, est créée. Renvoie son identifiant.
    /// </summary>
    public async Task<long> SaveChatAsync(ChatConversationEntity conversation, IReadOnlyList<ChatMessageEntity> messages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(messages);
        await using var transaction = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var id = conversation.Id;
        if (id == 0 || await _db.ChatConversations.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.UpdatedAtUtc, now), ct).ConfigureAwait(false) == 0)
        {
            var created = new ChatConversationEntity { Path = conversation.Path, Sha256 = conversation.Sha256, Title = conversation.Title, CreatedAtUtc = now, UpdatedAtUtc = now };
            _db.ChatConversations.Add(created);
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
            id = created.Id;
        }

        foreach (var m in messages)
        {
            _db.ChatMessages.Add(new ChatMessageEntity { ConversationId = id, CreatedAtUtc = m.CreatedAtUtc, Question = m.Question, Answer = m.Answer, Refused = m.Refused, Model = m.Model });
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
        return id;
    }

    public async Task<bool> DeleteChatAsync(long id, CancellationToken ct = default) =>
        await _db.ChatConversations.Where(c => c.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0;

    /// <summary>Efface toutes les discussions, de tous les scripts, et rend l'espace au disque. Les scripts à conserver restent choisis.</summary>
    public async Task<int> DeleteAllChatsAsync(CancellationToken ct = default)
    {
        var removed = await _db.ChatConversations.ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await CompactAsync(ct).ConfigureAwait(false);
        return removed;
    }

    private async Task CompactAsync(CancellationToken ct)
    {
        await _db.Database.ExecuteSqlRawAsync("VACUUM;", ct).ConfigureAwait(false);
        await _db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);", ct).ConfigureAwait(false);
    }
}
