using Microsoft.Extensions.Options;
using BoostIt.Worker.Configuration;

namespace BoostIt.Worker.Services;

/// <summary>
/// Scores how well a discovered account matches your niche
/// based on bio keywords, hashtag overlap, and content signals.
/// </summary>
public class NicheMatcherService
{
    private readonly NicheSettings _settings;
    private readonly ILogger<NicheMatcherService> _logger;

    public NicheMatcherService(IOptions<NicheSettings> settings, ILogger<NicheMatcherService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    /// <summary>
    /// Returns a 0.0-1.0 score and list of matched keywords for the given bio text.
    /// </summary>
    public (double Score, List<string> MatchedKeywords) ScoreAccount(string? bio, string? fullName)
    {
        if (string.IsNullOrWhiteSpace(bio) && string.IsNullOrWhiteSpace(fullName))
            return (0.0, new List<string>());

        var textToSearch = $"{bio} {fullName}".ToLowerInvariant();
        var matchedKeywords = new List<string>();

        foreach (var keyword in _settings.BioKeywords)
        {
            if (textToSearch.Contains(keyword.ToLowerInvariant()))
            {
                matchedKeywords.Add(keyword);
            }
        }

        // Also check for hashtag presence in bio
        foreach (var hashtag in _settings.Hashtags)
        {
            var tag = hashtag.StartsWith('#') ? hashtag : $"#{hashtag}";
            if (textToSearch.Contains(tag.ToLowerInvariant()))
            {
                matchedKeywords.Add(tag);
            }
        }

        if (_settings.BioKeywords.Count == 0 && _settings.Hashtags.Count == 0)
            return (0.5, matchedKeywords); // No filters configured = moderate match

        var totalPossible = _settings.BioKeywords.Count + _settings.Hashtags.Count;
        var score = totalPossible > 0 ? (double)matchedKeywords.Count / totalPossible : 0.0;

        // Boost score if multiple keywords match (diminishing returns)
        if (matchedKeywords.Count >= 3) score = Math.Min(1.0, score * 1.3);
        if (matchedKeywords.Count >= 1) score = Math.Max(score, 0.2); // At least 1 match = baseline

        _logger.LogDebug("Niche score for bio '{Bio}': {Score:F2} ({Count} keywords matched)",
            bio?.Substring(0, Math.Min(50, bio?.Length ?? 0)), score, matchedKeywords.Count);

        return (score, matchedKeywords);
    }

    public bool MeetsThreshold(double score) => score >= _settings.MinMatchScore;
}
