using System;
using System.Collections.Generic;
using System.Linq;
using SolutionLint.Core.Model;

namespace SolutionLint.Core
{
    /// <summary>How seriously a finding is treated.</summary>
    public enum DiagnosticSeverity
    {
        /// <summary>Worth knowing. Never fails a build.</summary>
        Info = 0,

        /// <summary>Should be fixed. Fails the build only when the caller asks it to.</summary>
        Warning = 1,

        /// <summary>Fails the build.</summary>
        Error = 2
    }

    /// <summary>One thing wrong with a solution.</summary>
    public sealed class Diagnostic
    {
        /// <summary>Creates a diagnostic.</summary>
        public Diagnostic(
            string ruleId,
            DiagnosticSeverity severity,
            string message,
            string remedy,
            SourceLocation location)
        {
            RuleId = ruleId;
            Severity = severity;
            Message = message;
            Remedy = remedy;
            Location = location;
        }

        /// <summary>The rule that produced this, for example <c>SL001</c>.</summary>
        public string RuleId { get; }

        /// <summary>How seriously it is treated, after any configured override.</summary>
        public DiagnosticSeverity Severity { get; }

        /// <summary>What is wrong.</summary>
        public string Message { get; }

        /// <summary>
        /// What to do about it.
        /// </summary>
        /// <remarks>
        /// Mandatory, not optional. A linter that reports a problem without saying how to fix
        /// it generates work rather than removing it, and the predictable outcome is that the
        /// rule gets suppressed rather than the problem fixed.
        /// </remarks>
        public string Remedy { get; }

        /// <summary>Where the problem is.</summary>
        public SourceLocation Location { get; }

        /// <summary>Returns a copy at a different severity.</summary>
        public Diagnostic WithSeverity(DiagnosticSeverity severity) =>
            new Diagnostic(RuleId, severity, Message, Remedy, Location);

        /// <inheritdoc />
        public override string ToString() =>
            $"{Location}: {Severity.ToString().ToLowerInvariant()} {RuleId}: {Message}";
    }

    /// <summary>Settings that govern a lint run.</summary>
    public sealed class LintOptions
    {
        /// <summary>Creates options.</summary>
        public LintOptions(
            IEnumerable<int>? requiredLanguages = null,
            int unboundedTextThreshold = 4000,
            IEnumerable<string>? suppressedRules = null,
            IDictionary<string, DiagnosticSeverity>? severityOverrides = null)
        {
            RequiredLanguages = requiredLanguages?.ToList() ?? new List<int> { 1033, 1036 };
            UnboundedTextThreshold = unboundedTextThreshold;
            SuppressedRules = new HashSet<string>(
                suppressedRules ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            SeverityOverrides = new Dictionary<string, DiagnosticSeverity>(
                severityOverrides ?? new Dictionary<string, DiagnosticSeverity>(),
                StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Language codes every user-facing label must carry. Defaults to English and French.
        /// </summary>
        public IReadOnlyList<int> RequiredLanguages { get; }

        /// <summary>Text columns at or above this length are reported as unbounded.</summary>
        public int UnboundedTextThreshold { get; }

        /// <summary>Rules that are switched off for this run.</summary>
        public ISet<string> SuppressedRules { get; }

        /// <summary>Per-rule severity overrides.</summary>
        public IDictionary<string, DiagnosticSeverity> SeverityOverrides { get; }

        /// <summary>The standard options.</summary>
        public static LintOptions Default => new LintOptions();
    }

    /// <summary>One check the linter can run.</summary>
    /// <remarks>
    /// A rule is a class with an identifier, a stated rationale, and one reason to change.
    /// The rationale is part of the interface because a rule nobody can justify is a rule
    /// that will be suppressed the first time it is inconvenient — and it should be.
    /// </remarks>
    public interface ILintRule
    {
        /// <summary>Stable identifier, for example <c>SL001</c>.</summary>
        string Id { get; }

        /// <summary>Short title.</summary>
        string Title { get; }

        /// <summary>Why this rule exists and what it costs to ignore.</summary>
        string Rationale { get; }

        /// <summary>Severity before any configured override.</summary>
        DiagnosticSeverity DefaultSeverity { get; }

        /// <summary>Examines the solution and reports what it finds.</summary>
        IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options);
    }

    /// <summary>The result of a lint run.</summary>
    public sealed class LintReport
    {
        /// <summary>Creates a report.</summary>
        public LintReport(
            string solutionName,
            int componentsExamined,
            int rulesRun,
            IReadOnlyList<Diagnostic> diagnostics)
        {
            SolutionName = solutionName;
            ComponentsExamined = componentsExamined;
            RulesRun = rulesRun;
            Diagnostics = diagnostics;
        }

        /// <summary>The solution examined.</summary>
        public string SolutionName { get; }

        /// <summary>How many components were examined.</summary>
        public int ComponentsExamined { get; }

        /// <summary>How many rules ran.</summary>
        public int RulesRun { get; }

        /// <summary>Everything found, most severe first.</summary>
        public IReadOnlyList<Diagnostic> Diagnostics { get; }

        /// <summary>Findings at error severity.</summary>
        public IReadOnlyList<Diagnostic> Errors =>
            Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

        /// <summary>Findings at warning severity.</summary>
        public IReadOnlyList<Diagnostic> Warnings =>
            Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).ToList();

        /// <summary>True when nothing was found.</summary>
        public bool IsClean => Diagnostics.Count == 0;

        /// <summary>Counts by rule identifier.</summary>
        public IReadOnlyDictionary<string, int> CountsByRule =>
            Diagnostics.GroupBy(d => d.RuleId).ToDictionary(g => g.Key, g => g.Count());

        /// <inheritdoc />
        public override string ToString() =>
            $"{SolutionName}: {Errors.Count} error(s), {Warnings.Count} warning(s) " +
            $"across {ComponentsExamined} component(s)";
    }

    /// <summary>Runs a set of rules over a solution.</summary>
    public sealed class LintEngine
    {
        private readonly IReadOnlyList<ILintRule> _rules;

        /// <summary>Creates an engine with the standard rule set.</summary>
        public LintEngine()
            : this(RuleCatalog.StandardRules())
        {
        }

        /// <summary>Creates an engine with a specific rule set.</summary>
        public LintEngine(IEnumerable<ILintRule> rules)
        {
            ArgumentNullException.ThrowIfNull(rules);

            _rules = rules.Where(r => r != null).ToList();

            var duplicates = _rules
                .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            if (duplicates.Count > 0)
            {
                throw new ArgumentException(
                    "Duplicate rule identifiers: " + string.Join(", ", duplicates), nameof(rules));
            }
        }

        /// <summary>The rules this engine will apply.</summary>
        public IReadOnlyList<ILintRule> Rules => _rules;

        /// <summary>Runs every enabled rule and returns the combined findings.</summary>
        public LintReport Run(SolutionModel solution, LintOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(solution);

            var settings = options ?? LintOptions.Default;
            var findings = new List<Diagnostic>();
            var executed = 0;

            foreach (var rule in _rules)
            {
                if (settings.SuppressedRules.Contains(rule.Id))
                {
                    continue;
                }

                executed++;

                foreach (var diagnostic in rule.Analyse(solution, settings))
                {
                    findings.Add(
                        settings.SeverityOverrides.TryGetValue(rule.Id, out var severity)
                            ? diagnostic.WithSeverity(severity)
                            : diagnostic);
                }
            }

            var ordered = findings
                .OrderByDescending(d => d.Severity)
                .ThenBy(d => d.RuleId, StringComparer.Ordinal)
                .ThenBy(d => d.Location.File, StringComparer.Ordinal)
                .ThenBy(d => d.Location.Line)
                .ToList();

            return new LintReport(solution.UniqueName, solution.ComponentCount, executed, ordered);
        }
    }
}
