#nullable enable
using System;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Opportunities.Core.Ingestion.EmailAdapters;

public sealed partial class GenericEmailFormatAdapter : IEmailFormatAdapter
{
    public string AdapterName => "Generic";

    public bool CanHandle(string senderAddress) => false;

    public OpportunityCandidate? Parse(EmailMessage message)
    {
        // A portal's own mail (APC's daily digest, its status notices, bidder lists, account changes) is not an opportunity:
        // the postings it lists arrive through the portal's own source. Every one of the 100 rows this mailbox had made by
        // 2026-10-22 was one of these, and the newest headed the Opportunities list (Ian, 2026-10-22).
        if (IsPortalNotice(message.Subject))
        {
            return null;
        }

        var bodyText = CleanBodyText(message.BodyHtmlOrPlain);
        var lineBodyText = CleanBodyTextPreservingLineBreaks(message.BodyHtmlOrPlain);
        var url = ExtractFirstHttpsUrl(message.BodyHtmlOrPlain) ?? ExtractFirstHttpsUrl(bodyText);

        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var title = ResolveTitle(message.Subject, lineBodyText);
        var company = ParseCompany(message.Subject, lineBodyText);

        return new OpportunityCandidate
        {
            Title = title,
            Buyer = string.IsNullOrWhiteSpace(company) ? "Unknown" : company.Trim(),
            Url = url,
            Description = CreateSnippet(bodyText, 500),
            PostedDateUtc = message.ReceivedUtc,
            ExternalReference = message.MessageId,
            RawJson = JsonSerializer.Serialize(message),
        };
    }

    internal static bool IsPortalNotice(string? subject) => PortalNoticeReason(subject) is not null;

    // Shared with the intake gate and signals-cleanup: don't recreate this
    // subject vocabulary in a provider or a one-off SQL title filter.
    public static string? PortalNoticeReason(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return null;
        var match = PortalNoticeRegex().Match(WebUtility.HtmlDecode(subject));
        if (!match.Success) return null;
        if (match.Groups["digest"].Success) return "apc-digest: notification of new postings";
        if (match.Groups["closed"].Success) return "apc-closed: opportunity closed notice";
        if (match.Groups["newsletter"].Success) return "apc-newsletter: portal enhancements/newsletter";
        return "mailbox-portal-notice: status, bidder list, account or test message";
    }

    private static string ResolveTitle(string? subject, string lineBodyText)
    {
        if (!string.IsNullOrWhiteSpace(subject))
        {
            return subject.Trim();
        }

        var firstLine = FirstLineRegex().Match(lineBodyText);
        if (firstLine.Success && !string.IsNullOrWhiteSpace(firstLine.Value))
        {
            return firstLine.Value.Trim();
        }

        return "(No Subject)";
    }

    private static string? ParseCompany(string? subject, string bodyText)
    {
        var bodyMatch = CompanyRegex().Match(bodyText);
        if (bodyMatch.Success)
        {
            var company = bodyMatch.Groups["company"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(company))
            {
                return company;
            }
        }

        if (!string.IsNullOrWhiteSpace(subject))
        {
            var subjectMatch = CompanyRegex().Match(subject);
            if (subjectMatch.Success)
            {
                var company = subjectMatch.Groups["company"].Value.Trim();
                if (!string.IsNullOrWhiteSpace(company))
                {
                    return company;
                }
            }
        }

        return ParseCompanyFromSubjectFallback(subject);
    }

    private static string? ParseCompanyFromSubjectFallback(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        var normalized = subject.Trim();

        var separators = new[] { " - ", " | ", " @ ", ":" };
        foreach (var separator in separators)
        {
            var index = normalized.IndexOf(separator, StringComparison.Ordinal);
            if (index <= 0)
            {
                continue;
            }

            var candidate = normalized[..index].Trim();
            if (!string.IsNullOrWhiteSpace(candidate) && candidate.Length <= 120)
            {
                return candidate;
            }
        }

        return null;
    }

    private static string CreateSnippet(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string CleanBodyText(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        var withoutTags = HtmlTagRegex().Replace(body, " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        return MultiWhitespaceRegex().Replace(decoded, " ").Trim();
    }

    private static string CleanBodyTextPreservingLineBreaks(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        var withoutTags = HtmlTagRegex().Replace(body, "\n");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        var lines = decoded
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return string.Join("\n", lines);
    }

    private static string? ExtractFirstHttpsUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (Match match in HttpsUrlRegex().Matches(text))
        {
            if (!match.Success)
            {
                continue;
            }

            var candidate = match.Value.Trim().TrimEnd('.', ',', ';', ':', ')', ']', '}');
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            {
                continue;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return uri.AbsoluteUri;
        }

        return null;
    }

    [GeneratedRegex("https://[^\\s\"'<>\\)]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HttpsUrlRegex();

    [GeneratedRegex("<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex("\\s+", RegexOptions.Compiled)]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex("(?im)\\bCompany\\s*:\\s*(?<company>[^\\r\\n]+)", RegexOptions.Compiled)]
    private static partial Regex CompanyRegex();

    [GeneratedRegex("^[^\\r\\n]+", RegexOptions.Compiled)]
    private static partial Regex FirstLineRegex();

    [GeneratedRegex(@"(?<digest>\bNotification\s+of\s+New\s+Postings\b)|^\s*(?:(?:RE|FW|FWD)\s*:\s*)*APC\s*[-–—:]?\s*Opportunity\s+\S+\s+(Amended|(?<closed>Closed)|Awarded|Cancelled)\b|(?<newsletter>\bUpcoming\s+Enhancements\b[^\r\n]*\bAPC\b|\bAPC\b[^\r\n]*\b(?:newsletter|enhancements)\b)|\bBidders\s+(list|and\s+Pre-?qualified)|\bYour\s+APC\b|\bAccount\s+(Sign-?in|Role)\b|^\s*Test\s+RFP\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PortalNoticeRegex();
}
