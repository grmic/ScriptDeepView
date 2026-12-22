namespace ScriptDeepView.Storage.Entities;

/// <summary>Discussion enregistrée sur un script. Comme les avis, elle est rattachée au chemin du fichier et survit aux scans.</summary>
public sealed class ChatConversationEntity
{
    public long Id { get; set; }

    public string Path { get; set; } = string.Empty;

    /// <summary>Empreinte du script au début de la discussion ; <c>null</c> s'il n'a pas pu être lu.</summary>
    public string? Sha256 { get; set; }

    /// <summary>Début de la première question.</summary>
    public string Title { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public List<ChatMessageEntity> Messages { get; set; } = [];
}

/// <summary>Question et sa réponse.</summary>
public sealed class ChatMessageEntity
{
    public long Id { get; set; }

    public long ConversationId { get; set; }

    public ChatConversationEntity? Conversation { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Question, secrets masqués.</summary>
    public string Question { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;

    /// <summary>Le modèle a refusé la question, jugée hors sujet.</summary>
    public bool Refused { get; set; }

    /// <summary>Modèle qui a répondu.</summary>
    public string Model { get; set; } = string.Empty;
}

/// <summary>Script dont l'utilisateur veut conserver les discussions.</summary>
public sealed class ChatKeptScriptEntity
{
    public string Path { get; set; } = string.Empty;
}
