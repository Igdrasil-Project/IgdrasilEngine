namespace SynLex.Utils;

/// <summary>Prefix tree supporting shortest and longest terminal matches.</summary>
public class Trie
{
    private bool _endOfWord;
    private readonly Dictionary<char, Trie> _children = new();

    public Trie Add(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var node = this;
        foreach (var character in text)
        {
            if (!node._children.TryGetValue(character, out var child))
            {
                child = new Trie();
                node._children.Add(character, child);
            }
            node = child;
        }
        node._endOfWord = true;
        return this;
    }

    public Trie AddAll(IEnumerable<string> texts)
    {
        foreach (var text in texts)
            Add(text);
        return this;
    }

    public bool ContainStartOf(string text) => ContainStartMinDepth(text) >= 0;
    public int ContainStartMinDepth(string text) => ContainStartMinDepth(text.AsSpan());
    public int ContainStartMaxDepth(string text) => ContainStartMaxDepth(text.AsSpan());
    public int ContainStartMinDepth(ReadOnlySpan<char> text) => FindDepth(text, longest: false);
    public int ContainStartMaxDepth(ReadOnlySpan<char> text) => FindDepth(text, longest: true);

    private int FindDepth(ReadOnlySpan<char> text, bool longest)
    {
        var node = this;
        var match = node._endOfWord ? 0 : -1;
        if (!longest && match == 0)
            return match;

        for (var index = 0; index < text.Length; index++)
        {
            if (!node._children.TryGetValue(text[index], out var child))
                break;
            node = child;
            if (!node._endOfWord)
                continue;
            match = index + 1;
            if (!longest)
                break;
        }
        return match;
    }
}
