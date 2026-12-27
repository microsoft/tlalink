using System.Text.RegularExpressions;

namespace TlaLink;

internal static class LeanCilAxiomAudit
{
    private static readonly string[] Allowed = ["propext", "Classical.choice", "Quot.sound"];

    internal static List<Issue> Validate(LeanCilMethod method, LeanCilNativeReceipt receipt, LeanCilAudit audit,
        string proof, string identitySha256, string assemblySha256, bool externalEffects = false)
    {
        List<Issue> issues = [];
        void Error(string message) => issues.Add(new(ErrorCode.WorkflowStageFailed, method.Binding + ": " + message));
        if (receipt.Schema != 9 || receipt.AssemblySha256 != assemblySha256 ||
            receipt.IdentitySha256 != identitySha256 || receipt.Theorem != method.Theorem ||
            audit.Theorem != method.Theorem || !audit.Extracted || audit.Method != 0 ||
            audit.Head is not ("CIL.Safety.MethodContract.Holds" or "CIL.Safety.Ensures" or
                "CIL.Safety.External.Ensures" or "CIL.Safety.HoldsGiven") ||
            audit.Head == "CIL.Safety.HoldsGiven" && receipt.Imports is not { Count: > 0 } ||
            audit.Head == "CIL.Safety.External.Ensures" && !externalEffects ||
            string.IsNullOrWhiteSpace(receipt.LibraryKey))
            Error("Native certificate/theorem does not identify the selected extracted entry.");
        if (audit.Axioms.Except(Allowed, StringComparer.Ordinal).Any() ||
            receipt.Axioms.Except(Allowed, StringComparer.Ordinal).Any() ||
            audit.Axioms.Distinct(StringComparer.Ordinal).Count() != audit.Axioms.Count ||
            receipt.Axioms.Distinct(StringComparer.Ordinal).Count() != receipt.Axioms.Count ||
            !audit.Axioms.Order(StringComparer.Ordinal).SequenceEqual(receipt.Axioms.Order(StringComparer.Ordinal)))
            Error("The selected theorem has forbidden or inconsistent axioms.");
        MatchCollection extractionAudit = Regex.Matches(receipt.ExtractionAudit ?? "",
            @"'Extracted\.translation_valid'\s+depends on axioms:\s*\[(.*?)\]", RegexOptions.Singleline);
        List<string> extractionAxioms = extractionAudit.SelectMany(m => m.Groups[1].Value.Split(','))
            .Select(a => string.Concat(a.Where(c => !char.IsWhiteSpace(c)))).Where(a => a.Length > 0).ToList();
        if (extractionAudit.Count != 1 ||
            extractionAxioms.Except(Allowed, StringComparer.Ordinal).Any())
            Error("Missing or forbidden extraction-certificate axiom audit.");
        int offset = Offset(proof, audit.Line, audit.Column);
        var comments = FormalCorrespondence.Comments(proof, true, lean: true);
        var owners = comments.Where(c => c.End <= offset &&
            Markup.OnlyTrivia(proof, c.End, offset, comments))
            .SelectMany(c => Markup.Parse(c.Content, c.Start, c.End)).Select(a => a.Declaration)
            .OfType<BindAnnotation>().Where(b => b.Id == method.Binding).ToList();
        if (owners is not [BindAnnotation { Source: not null }])
            Error("The binding must immediately precede the native audited theorem.");
        return issues;
    }

    private static int Offset(string text, int line, int column)
    {
        if (line < 1 || column < 0) throw new InputException(ErrorCode.InvalidCommandOutput, "Invalid Lean theorem range.");
        int start = 0;
        for (int current = 1; current < line; current++)
        {
            int next = text.IndexOf('\n', start);
            if (next < 0) throw new InputException(ErrorCode.InvalidCommandOutput, "Lean theorem range exceeds proof.");
            start = next + 1;
        }
        int end = text.IndexOf('\n', start);
        if (start + column > (end < 0 ? text.Length : end))
            throw new InputException(ErrorCode.InvalidCommandOutput, "Lean theorem column exceeds proof.");
        return start + column;
    }
}
