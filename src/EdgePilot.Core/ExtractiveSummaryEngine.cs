using System.Text.RegularExpressions;

namespace EdgePilot.Core;

/// <summary>
/// Small, fully offline summarizer: scores sentences by word frequency and keeps the best ones
/// in their original order. It is the always-available CPU fallback when no model can run.
/// Handles English and Japanese sentence endings.
/// </summary>
public sealed partial class ExtractiveSummaryEngine : ITextEngine
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "and", "or", "of", "to", "in", "on", "for", "is", "are", "was", "were",
        "be", "it", "this", "that", "with", "as", "at", "by", "from", "we", "you", "i", "they",
    };

    private readonly int _maxSentences;

    public ExtractiveSummaryEngine(int maxSentences = 3)
    {
        if (maxSentences < 1) throw new ArgumentOutOfRangeException(nameof(maxSentences));
        _maxSentences = maxSentences;
    }

    public ExecutionTarget Target => ExecutionTarget.LocalCpu;
    public string Name => "extractive-summary (offline)";

    [GeneratedRegex(@"(?<=[.!?。！？])\s*")]
    private static partial Regex SentenceBoundary();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();

    public Task<string> CompleteAsync(string instruction, string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Summarize(text));
    }

    public string Summarize(string text)
    {
        var sentences = SentenceBoundary().Split(text)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();
        if (sentences.Count <= _maxSentences) return string.Join(" ", sentences);

        var frequency = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var tokens = sentences.Select(s => Word().Matches(s).Select(m => m.Value)
            .Where(w => !StopWords.Contains(w)).ToList()).ToList();
        foreach (var word in tokens.SelectMany(t => t))
            frequency[word] = frequency.GetValueOrDefault(word) + 1;

        var best = sentences
            .Select((sentence, index) => (index, score: tokens[index].Count == 0 ? 0.0
                : tokens[index].Sum(w => frequency[w]) / Math.Sqrt(tokens[index].Count)))
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.index)
            .Take(_maxSentences)
            .Select(x => x.index)
            .OrderBy(i => i);
        return string.Join(" ", best.Select(i => sentences[i]));
    }
}
