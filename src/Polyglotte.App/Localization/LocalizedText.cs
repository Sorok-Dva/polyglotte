namespace Polyglotte.App.Localization;

/// <summary>Texte à afficher, gardé sous forme de clé + arguments pour être retraduit après un changement de langue.</summary>
public sealed class LocalizedText : IEquatable<LocalizedText>
{
    public LocalizedText(string key, params object?[] args)
    {
        Key = key;
        Args = args;
    }

    public string Key { get; }

    public IReadOnlyList<object?> Args { get; }

    public override string ToString() => Args.Count == 0 ? Loc.Get(Key) : Loc.Format(Key, Args.ToArray());

    public bool Equals(LocalizedText? other) =>
        other is not null && Key == other.Key && Args.SequenceEqual(other.Args);

    public override bool Equals(object? obj) => Equals(obj as LocalizedText);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
}
