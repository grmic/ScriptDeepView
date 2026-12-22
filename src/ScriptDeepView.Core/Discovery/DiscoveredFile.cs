namespace ScriptDeepView.Core.Discovery;

/// <summary>Fichier candidat trouvé pendant la découverte.</summary>
public sealed record DiscoveredFile(string FullPath, string Root, long SizeBytes, DateTime LastWriteTimeUtc);
