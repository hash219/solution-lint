using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SolutionLint.Core
{
    /// <summary>Output shapes the linter can produce.</summary>
    public enum OutputFormat
    {
        /// <summary>Human-readable text for a terminal or a build log.</summary>
        Text = 0,

        /// <summary>JSON, for a script that needs to do something with the findings.</summary>
        Json = 1,

        /// <summary>
        /// SARIF 2.1.0, the interchange format code scanning tools consume.
        /// </summary>
        /// <remarks>
        /// The one that changes behaviour rather than presentation. A SARIF file uploaded from
        /// a pipeline puts each finding as an annotation on the exact line of the pull request
        /// that introduced it. A reviewer sees "this column has no French label" against the
        /// column, in the diff — not in a build log nobody opens.
        /// </remarks>
        Sarif = 2
    }

    /// <summary>Renders a report.</summary>
    public static class ReportWriter
    {
        private const string ToolName = "solution-lint";
        private const string ToolVersion = "1.0.0";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>Renders a report in the requested format.</summary>
        public static string Write(LintReport report, OutputFormat format, IEnumerable<ILintRule> rules)
        {
            ArgumentNullException.ThrowIfNull(report);

            return format switch
            {
                OutputFormat.Json => WriteJson(report),
                OutputFormat.Sarif => WriteSarif(report, rules),
                _ => WriteText(report)
            };
        }

        private static string WriteText(LintReport report)
        {
            var builder = new StringBuilder();

            // Report text is machine-invariant by design: it goes into build logs that are
            // read and grepped across locales, so a comma appearing where a reader expects a
            // point is a hazard rather than a courtesy. Stating the culture at every call site
            // makes that a decision rather than an accident of the build agent's locale.
            void Line(FormattableString text) => builder.AppendLine(FormattableString.Invariant(text));

            if (report.IsClean)
            {
                Line($"{report.SolutionName}: clean. {report.RulesRun} rule(s) over {report.ComponentsExamined} component(s).");
                return builder.ToString();
            }

            // Grouped by rule rather than by file. A developer fixing missing French labels
            // fixes all of them in one pass; interleaving them with unrelated findings makes
            // that one pass into several.
            foreach (var group in report.Diagnostics.GroupBy(d => d.RuleId).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var first = group.First();

                builder.AppendLine();
                Line($"{group.Key} — {first.Severity.ToString().ToUpperInvariant()} ({group.Count()})");
                builder.AppendLine(new string('-', 72));

                foreach (var diagnostic in group.OrderBy(d => d.Location.File, StringComparer.Ordinal)
                                                .ThenBy(d => d.Location.Line))
                {
                    Line($"  {diagnostic.Location}");
                    Line($"    {diagnostic.Message}");
                }

                builder.AppendLine();
                Line($"  Fix: {first.Remedy}");
            }

            var notes = report.Diagnostics.Count - report.Errors.Count - report.Warnings.Count;

            builder.AppendLine();
            builder.AppendLine(new string('=', 72));
            Line($"{report.SolutionName}: {report.Errors.Count} error(s), {report.Warnings.Count} warning(s), {notes} note(s) across {report.ComponentsExamined} component(s).");

            return builder.ToString();
        }

        private static string WriteJson(LintReport report) =>
            JsonSerializer.Serialize(
                new
                {
                    solution = report.SolutionName,
                    componentsExamined = report.ComponentsExamined,
                    rulesRun = report.RulesRun,
                    summary = new
                    {
                        errors = report.Errors.Count,
                        warnings = report.Warnings.Count,
                        byRule = report.CountsByRule
                    },
                    diagnostics = report.Diagnostics.Select(d => new
                    {
                        ruleId = d.RuleId,
                        severity = d.Severity.ToString().ToLowerInvariant(),
                        message = d.Message,
                        remedy = d.Remedy,
                        file = d.Location.File,
                        line = d.Location.Line,
                        component = d.Location.ComponentPath
                    })
                },
                JsonOptions);

        private static string WriteSarif(LintReport report, IEnumerable<ILintRule> rules)
        {
            var ruleList = rules?.ToList() ?? new List<ILintRule>();

            var descriptors = ruleList.Select(rule => new
            {
                id = rule.Id,
                name = rule.Title,
                shortDescription = new { text = rule.Title },
                fullDescription = new { text = rule.Rationale },
                defaultConfiguration = new { level = SarifLevel(rule.DefaultSeverity) },
                help = new { text = rule.Rationale }
            });

            var results = report.Diagnostics.Select(diagnostic => new
            {
                ruleId = diagnostic.RuleId,
                level = SarifLevel(diagnostic.Severity),
                message = new { text = diagnostic.Message + " " + diagnostic.Remedy },
                locations = new[]
                {
                    new
                    {
                        physicalLocation = new
                        {
                            artifactLocation = new { uri = ToUri(diagnostic.Location.File) },
                            region = diagnostic.Location.Line > 0
                                ? new { startLine = diagnostic.Location.Line }
                                : null
                        }
                    }
                }
            });

            return JsonSerializer.Serialize(
                new
                {
                    schema = "https://json.schemastore.org/sarif-2.1.0.json",
                    version = "2.1.0",
                    runs = new[]
                    {
                        new
                        {
                            tool = new
                            {
                                driver = new
                                {
                                    name = ToolName,
                                    version = ToolVersion,
                                    informationUri = "https://github.com/",
                                    rules = descriptors
                                }
                            },
                            results
                        }
                    }
                },
                JsonOptions)
                // System.Text.Json cannot emit a property named "$schema" from an anonymous
                // type. Renaming it after serialisation is blunt but honest, and it keeps the
                // output validating against the published schema.
                .Replace("\"schema\":", "\"$schema\":", StringComparison.Ordinal);
        }

        private static string SarifLevel(DiagnosticSeverity severity) => severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "note"
        };

        private static string ToUri(string file) =>
            file.Replace('\\', '/').TrimStart('/');

        /// <summary>
        /// Renders the rule catalogue as markdown, so the documentation cannot fall behind
        /// the rules.
        /// </summary>
        /// <remarks>
        /// A rule list maintained by hand in a README is wrong within two releases. This is
        /// generated from the rules themselves and committed, and a pipeline step fails if
        /// the committed copy differs from the generated one.
        /// </remarks>
        public static string WriteRuleCatalogue(IEnumerable<ILintRule> rules)
        {
            var builder = new StringBuilder();

            builder.AppendLine("| Rule | Title | Default | Why it exists |");
            builder.AppendLine("|---|---|---|---|");

            foreach (var rule in rules.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var rationale = rule.Rationale.Replace("|", "\\|", StringComparison.Ordinal);

                builder.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "| `{0}` | {1} | {2} | {3} |",
                    rule.Id,
                    rule.Title,
                    rule.DefaultSeverity.ToString().ToLowerInvariant(),
                    rationale));
            }

            return builder.ToString();
        }
    }
}
