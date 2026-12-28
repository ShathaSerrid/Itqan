using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Presentation-layer wording for student-facing feedback. It rewrites the
/// evaluator's third-person explanations into concise second-person language
/// at display time only: stored evidence, Gemini output, historical results
/// and instructor reports are never modified, and no request is made.
///
/// Safety rules: quoted text (evidence, suggested wording) is never changed;
/// negation is preserved ("did not" becomes "didn't", never dropped);
/// sentences that are assessor instructions rather than feedback are removed;
/// technical-failure and safety wording keeps its meaning.
/// </summary>
public static class ITQANWording
{
    private static readonly Regex QuotedSpan = new Regex("(“[^”]*”|\"[^\"]*\")", RegexOptions.Compiled);

    // Assessor-facing rubric guidance occasionally reaches the student view
    // through generic recommendations. These sentences instruct markers, not students.
    private static readonly Regex AssessorSentence = new Regex(
        @"(^|(?<=[.!?]\s))(Assess\b|Credit\b|Evaluate\b|Identify any\b|Use unassessable\b|Disregard\b|Superficial acknowledg|A positive rating\b|Cite\b|Examination consent requires separate cited\b)[^.]*\.",
        RegexOptions.Compiled);

    private static readonly (Regex pattern, string replacement)[] Rules =
    {
        // Procedure log summaries
        (new Regex(@"^Procedure selected or attempted\. Verified sites: (\d+)/(\d+)\.?$"), "You performed this examination ($1 of $2 sites verified)."),
        (new Regex(@"^Procedure skipped\. Verified sites: \d+/\d+\.?$"), "You didn't perform this examination."),
        (new Regex(@"^Selected: (.+)$"), "You chose: $1"),

        // Subject + verb patterns (most specific first)
        (new Regex(@"\b[Tt]he student did not\b"), "you didn't"),
        (new Regex(@"\b[Tt]he student does not\b"), "you don't"),
        (new Regex(@"\b[Tt]he student was not\b"), "you weren't"),
        (new Regex(@"\b[Tt]he student failed to\b"), "you didn't"),
        (new Regex(@"\b[Tt]he student successfully\b"), "you"),
        (new Regex(@"\b[Tt]he student clearly\b"), "you clearly"),
        (new Regex(@"\b[Tt]he student explicitly\b"), "you explicitly"),
        (new Regex(@"\b[Tt]he student is\b"), "you are"),
        (new Regex(@"\b[Tt]he student was\b"), "you were"),
        (new Regex(@"\b[Tt]he student has\b"), "you have"),
        (new Regex(@"\b[Tt]he student's\b"), "your"),
        (new Regex(@"\b[Bb]y the student\b"), "by you"),
        (new Regex(@"\b[Tt]he student\b"), "you"),

        // Reflexives/possessives that only follow a student subject
        (new Regex(@"\b(you \w+(?: \w+)?) themselves\b"), "$1 yourself"),
        (new Regex(@"\b(you \w+) their (role|name|own)\b"), "$1 your $2"),

        // Fixed evaluator/scorer templates
        (new Regex(@"Continue this demonstrated behaviou?r in future consultations\."), "Keep doing this in future consultations."),
        (new Regex(@"This requirement was not observed in the consultation\."), "You didn't do this during the consultation."),
        (new Regex(@"Build on the cited attempt and complete the missing elements\."), "Build on what you started and cover the missing parts."),
        (new Regex(@"Replace the cited response with respectful, patient-centred communication\."), "Next time, respond with respectful, patient-centred communication."),
        (new Regex(@"You recognized and repaired the cited lapse\."), "You noticed the lapse and corrected it."),
        (new Regex(@"This item could not be assessed because its source data or functionality was unavailable\."), "This couldn't be assessed because of a technical issue. It isn't counted against you."),
        (new Regex(@"No valid assessment opportunity was established for this item\."), "There was no opportunity to assess this. It isn't counted against you."),
        (new Regex(@"Review the cited conduct with a qualified clinical assessor\."), "Discuss this moment with your instructor."),
        (new Regex(@"has not been treated as student failure"), "has not been counted against you"),
        (new Regex(@"\s+in the transcript\b"), ""),
    };

    /// <summary>Second-person rewrite of one evaluator explanation, quotes untouched.</summary>
    public static string ToStudent(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? string.Empty;
        var output = new StringBuilder(text.Length + 16);
        int last = 0;
        foreach (Match quote in QuotedSpan.Matches(text))
        {
            output.Append(RewriteSegment(text.Substring(last, quote.Index - last)));
            output.Append(quote.Value);
            last = quote.Index + quote.Length;
        }
        output.Append(RewriteSegment(text.Substring(last)));
        return CapitaliseSentences(output.ToString().Trim());
    }

    private static string RewriteSegment(string segment)
    {
        if (segment.Length == 0) return segment;
        string result = AssessorSentence.Replace(segment, " ");
        foreach (var (pattern, replacement) in Rules)
            result = pattern.Replace(result, replacement);
        return Regex.Replace(result, @"\s{2,}", " ");
    }

    private static string CapitaliseSentences(string text)
    {
        var chars = text.ToCharArray();
        bool start = true;
        bool inQuote = false;
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c == '“') inQuote = true;
            else if (c == '”') inQuote = false;
            else if (c == '"') inQuote = !inQuote;
            if (inQuote || c == '”' || c == '"') { start = false; continue; }
            if (start && char.IsLetter(c))
            {
                chars[i] = char.ToUpperInvariant(c);
                start = false;
            }
            else if (c == '.' || c == '!' || c == '?' || c == '\n' || c == ':')
            {
                start = true;
            }
            else if (!char.IsWhiteSpace(c) && c != '*' && c != '<')
            {
                if (char.IsLetterOrDigit(c)) start = false;
            }
        }
        return new string(chars);
    }

    /// <summary>
    /// Breaks multi-part explanations ("Location: … Severity: …") onto separate
    /// lines with the part names in bold, so long feedback scans quickly.
    /// </summary>
    public static string FormatParts(string text, string accentHex)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string formatted = Regex.Replace(text,
            @"(^|(?<=[.!?])\s+)([A-Z][A-Za-z\- ]{2,40}(?: or [a-z\-]+)?):\s",
            m => (m.Groups[1].Length > 0 || m.Index > 0 ? "\n" : string.Empty) +
                 "<b><color=#" + accentHex + ">" + m.Groups[2].Value + "</color></b>  ");
        return formatted.TrimStart('\n');
    }

    // --------------------------------------------------------------- labels

    public const string StrengthsTitle = "What you did well";
    public const string ImprovementsTitle = "What needs improvement";
    public const string RecommendationsTitle = "How to improve";

    public static string FindingKind(OSCEStructuredFeedbackItem item)
    {
        if (item.rating == "review_required") return "SAFETY REVIEW";
        if (item.isTechnicalLimitation) return "TECHNICAL ISSUE — NOT COUNTED AGAINST YOU";
        if (item.isUnassessable) return "NOT ASSESSABLE — NOT COUNTED AGAINST YOU";
        if (item.isObservedMisconduct) return "COMMUNICATION CONCERN";
        if (item.isOmittedRequirement) return "MISSED";
        if (item.isSuccessfulRepair) return "CORRECTED DURING THE CONSULTATION";
        if (item.rating == "partially_met") return "PARTLY DONE";
        if (item.rating == "met") return "WHAT YOU DID WELL";
        return "NOT ASSESSABLE — NOT COUNTED AGAINST YOU";
    }

    public static bool IsNotCounted(OSCEStructuredFeedbackItem item) =>
        item != null && (item.isTechnicalLimitation || item.isUnassessable);

    public static string EvidenceHeading(string source)
    {
        switch ((source ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "transcript": return "FROM THE CONSULTATION TRANSCRIPT";
            case "examination_log": return "FROM YOUR EXAMINATION RECORD";
            default: return "EVIDENCE";
        }
    }

    public const string SuggestedWordingHeading = "YOU COULD SAY (EXAMPLE, NOT FROM YOUR CONSULTATION)";
    public const string OriginalHeading = "ORIGINAL EVALUATOR WORDING";

    /// <summary>Calm, student-facing text for evaluator errors; unknown messages pass through.</summary>
    public static string EvaluationError(string message)
    {
        string m = (message ?? string.Empty).Trim();
        if (m.Length == 0) return "The evaluator couldn't be reached.";
        var known = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Hosted evaluator is unavailable or does not support V3 device pairing.", "The evaluator is unavailable right now." },
            { "Set the hosted evaluator to its HTTPS /evaluate URL.", "The evaluator address isn't set up. Please tell your instructor." },
            { "Could not check device approval. Retry evaluation.", "Approval couldn't be checked." },
            { "Could not start device pairing. Retry evaluation shortly.", "Pairing couldn't start. Try again in a moment." },
            { "Hosted sign-in expired. Select Retry Evaluation to pair again.", "Your approval expired. Retry to get a new code." },
            { "Hosted evaluator authentication failed.", "This headset couldn't be authorised." },
            { "The evaluator returned invalid or untraceable V3 evidence.", "The evaluator's response couldn't be verified." },
            { "No completed V3 consultation was found on this device.", "No saved consultation was found on this headset." },
            { "The saved V3 session identifiers are invalid.", "The saved consultation couldn't be read." },
            { "Use a hosted HTTPS evaluator on this platform.", "The evaluator isn't available on this headset." },
        };
        return known.TryGetValue(m, out string friendly) ? friendly : m;
    }

    /// <summary>Student-facing version of the evaluator's assessment notice.</summary>
    public static string Notice(string notice)
    {
        if (string.IsNullOrWhiteSpace(notice)) return notice;
        string text = notice
            .Replace("Assessment evidence is incomplete. Review the breakdown and retry evaluation.",
                "Some evidence was incomplete. Review the breakdown or retry the evaluation.")
            .Replace("Assessment evidence is incomplete.", "Some evidence was incomplete.");
        return ToStudent(text);
    }
}
