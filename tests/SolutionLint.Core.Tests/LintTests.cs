using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SolutionLint.Core;
using SolutionLint.Core.Model;
using Xunit;

namespace SolutionLint.Core.Tests
{
    /// <summary>
    /// Exercises the linter against a fixture solution carrying one instance of each defect.
    /// </summary>
    /// <remarks>
    /// The counts asserted below are exact rather than "at least one". A rule that starts
    /// reporting components it should not is a rule that will be suppressed, and the whole
    /// tool with it — so a false positive has to fail the build just as loudly as a miss.
    /// </remarks>
    public class LintTests
    {
        private static readonly SolutionModel Solution = LoadFixture();

        private static SolutionModel LoadFixture()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "SampleSolution");

            if (!Directory.Exists(root))
            {
                throw new DirectoryNotFoundException(
                    $"The fixture solution was not copied to the test output: {root}");
            }

            return SolutionParser.ParseDirectory(root);
        }

        private static IReadOnlyList<Diagnostic> Run(LintOptions? options = null) =>
            new LintEngine().Run(Solution, options).Diagnostics;

        private static int CountOf(string ruleId) =>
            Run().Count(d => string.Equals(d.RuleId, ruleId, StringComparison.Ordinal));

        // ── Parsing ───────────────────────────────────────────────────────────────────

        [Fact]
        public void The_publisher_is_read_from_the_manifest()
        {
            Assert.Equal("SampleSolution", Solution.UniqueName);
            Assert.Equal("grf", Solution.PublisherPrefix);
            Assert.Equal(10_000, Solution.OptionValuePrefix);
        }

        [Fact]
        public void Tables_columns_choices_and_roles_are_all_found()
        {
            Assert.Equal(2, Solution.Entities.Count);
            Assert.Equal(5, Solution.Entities.Single(e => e.SchemaName == "grf_application").Attributes.Count);
            Assert.Equal(2, Solution.Roles.Count);
            Assert.Single(Solution.GlobalOptionSets);
        }

        [Fact]
        public void Choices_declared_on_a_column_are_found_as_well_as_global_ones()
        {
            Assert.Equal(2, Solution.AllOptionSets.Count());
        }

        [Fact]
        public void Findings_carry_a_line_number()
        {
            // A finding that names a file but not a line makes the developer search a
            // twelve-thousand-line document. A tool that costs more to act on than to ignore
            // gets ignored.
            Assert.All(Run(), diagnostic => Assert.True(
                diagnostic.Location.Line > 0,
                $"{diagnostic.RuleId} reported no line number for {diagnostic.Location.ComponentPath}."));
        }

        [Fact]
        public void Findings_name_the_component_they_relate_to()
        {
            Assert.All(Run(), d => Assert.False(string.IsNullOrWhiteSpace(d.Location.ComponentPath)));
        }

        // ── Each rule finds exactly what it should ────────────────────────────────────

        [Fact]
        public void SL001_finds_the_two_labels_missing_French()
        {
            Assert.Equal(2, CountOf("SL001"));
        }

        [Fact]
        public void SL001_names_the_component_and_the_language()
        {
            var findings = Run().Where(d => d.RuleId == "SL001").ToList();

            Assert.Contains(findings, d => d.Message.Contains("grf_titleen", StringComparison.Ordinal));
            Assert.All(findings, d => Assert.Contains("1036", d.Message, StringComparison.Ordinal));
        }

        [Fact]
        public void SL001_does_not_report_a_label_that_has_both_languages()
        {
            Assert.DoesNotContain(
                Run().Where(d => d.RuleId == "SL001"),
                d => d.Message.Contains("grf_titlefr", StringComparison.Ordinal));
        }

        [Fact]
        public void SL002_finds_the_column_created_under_another_publisher()
        {
            var findings = Run().Where(d => d.RuleId == "SL002").ToList();

            Assert.Single(findings);
            Assert.Contains("new_legacyfield", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SL003_finds_the_organisation_scoped_delete()
        {
            var findings = Run().Where(d => d.RuleId == "SL003").ToList();

            Assert.Single(findings);
            Assert.Contains("Programme Officer", findings[0].Message, StringComparison.Ordinal);
            Assert.Contains("Delete", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SL003_does_not_report_an_organisation_scoped_read()
        {
            // Reading everything is what a programme officer's role is for. A rule that
            // reports it alongside the genuine finding trains people to skim the output.
            Assert.DoesNotContain(
                Run().Where(d => d.RuleId == "SL003"),
                d => d.Message.Contains("prvRead", StringComparison.Ordinal));
        }

        [Fact]
        public void SL003_does_not_report_a_business_unit_scoped_write()
        {
            Assert.DoesNotContain(
                Run().Where(d => d.RuleId == "SL003"),
                d => d.Message.Contains("grf_award", StringComparison.Ordinal));
        }

        [Fact]
        public void SL004_finds_the_table_with_no_description()
        {
            var findings = Run().Where(d => d.RuleId == "SL004").ToList();

            Assert.Single(findings);
            Assert.Contains("grf_award", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SL005_finds_the_choice_value_outside_the_publisher_range()
        {
            var findings = Run().Where(d => d.RuleId == "SL005").ToList();

            Assert.Single(findings);
            Assert.Contains("200000000", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SL005_states_the_range_it_expected()
        {
            var finding = Run().Single(d => d.RuleId == "SL005");

            Assert.Contains("100000000", finding.Message, StringComparison.Ordinal);
            Assert.Contains("100009999", finding.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SL006_finds_the_column_left_at_the_maximum_length()
        {
            var findings = Run().Where(d => d.RuleId == "SL006").ToList();

            Assert.Single(findings);
            Assert.Contains("grf_notes", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SL006_threshold_is_configurable()
        {
            var relaxed = new LintEngine()
                .Run(Solution, new LintOptions(unboundedTextThreshold: 8000))
                .Diagnostics;

            Assert.DoesNotContain(relaxed, d => d.RuleId == "SL006");
        }

        [Fact]
        public void The_fixture_produces_exactly_seven_findings()
        {
            // The number is asserted so that a new rule, or a rule that broadens, has to be
            // acknowledged here rather than quietly changing what a clean run looks like.
            Assert.Equal(7, Run().Count);
        }

        // ── Engine behaviour ──────────────────────────────────────────────────────────

        [Fact]
        public void Every_finding_says_how_to_fix_it()
        {
            // A linter that reports a problem without saying how to fix it generates work
            // rather than removing it, and the rule gets suppressed instead of the problem
            // fixed.
            Assert.All(Run(), d => Assert.False(string.IsNullOrWhiteSpace(d.Remedy)));
        }

        [Fact]
        public void Findings_are_ordered_most_severe_first()
        {
            var severities = Run().Select(d => d.Severity).ToList();

            Assert.Equal(severities.OrderByDescending(s => s), severities);
        }

        [Fact]
        public void A_suppressed_rule_does_not_run()
        {
            var diagnostics = Run(new LintOptions(suppressedRules: new[] { "SL001", "SL006" }));

            Assert.DoesNotContain(diagnostics, d => d.RuleId is "SL001" or "SL006");
            Assert.Equal(4, diagnostics.Count);
        }

        [Fact]
        public void Suppression_is_case_insensitive()
        {
            Assert.DoesNotContain(Run(new LintOptions(suppressedRules: new[] { "sl001" })), d => d.RuleId == "SL001");
        }

        [Fact]
        public void A_severity_override_is_applied()
        {
            var diagnostics = Run(new LintOptions(
                severityOverrides: new Dictionary<string, DiagnosticSeverity>
                {
                    ["SL006"] = DiagnosticSeverity.Error
                }));

            Assert.Equal(DiagnosticSeverity.Error, diagnostics.Single(d => d.RuleId == "SL006").Severity);
        }

        [Fact]
        public void The_required_languages_are_configurable()
        {
            // A programme running in English only should be able to say so, rather than
            // suppressing the rule and losing it everywhere.
            var englishOnly = Run(new LintOptions(requiredLanguages: new[] { 1033 }));

            Assert.DoesNotContain(englishOnly, d => d.RuleId == "SL001");
        }

        [Fact]
        public void The_report_counts_what_it_examined()
        {
            var report = new LintEngine().Run(Solution);

            Assert.Equal(6, report.RulesRun);
            Assert.True(report.ComponentsExamined > 10);
            Assert.False(report.IsClean);
        }

        [Fact]
        public void Duplicate_rule_identifiers_are_refused()
        {
            Assert.Throws<ArgumentException>(() =>
                new LintEngine(new ILintRule[] { new MissingTableDescriptionRule(), new MissingTableDescriptionRule() }));
        }

        [Fact]
        public void Every_standard_rule_states_why_it_exists()
        {
            // A rule nobody can justify is a rule that will be suppressed the first time it
            // is inconvenient — and it should be.
            Assert.All(RuleCatalog.StandardRules(), rule =>
            {
                Assert.False(string.IsNullOrWhiteSpace(rule.Rationale));
                Assert.True(rule.Rationale.Length > 80, $"{rule.Id} has a token rationale.");
            });
        }

        [Fact]
        public void Rule_identifiers_follow_the_expected_shape()
        {
            Assert.All(RuleCatalog.StandardRules(), rule => Assert.Matches(@"^SL\d{3}$", rule.Id));
        }

        // ── Output ────────────────────────────────────────────────────────────────────

        [Fact]
        public void Text_output_includes_the_remedy()
        {
            var engine = new LintEngine();
            var text = ReportWriter.Write(engine.Run(Solution), OutputFormat.Text, engine.Rules);

            Assert.Contains("Fix:", text, StringComparison.Ordinal);
            Assert.Contains("SL001", text, StringComparison.Ordinal);
        }

        [Fact]
        public void Json_output_is_valid_json_and_carries_the_findings()
        {
            var engine = new LintEngine();
            var json = ReportWriter.Write(engine.Run(Solution), OutputFormat.Json, engine.Rules);

            using var document = JsonDocument.Parse(json);

            Assert.Equal("SampleSolution", document.RootElement.GetProperty("solution").GetString());
            Assert.Equal(7, document.RootElement.GetProperty("diagnostics").GetArrayLength());
        }

        [Fact]
        public void Sarif_output_matches_the_shape_code_scanning_expects()
        {
            var engine = new LintEngine();
            var sarif = ReportWriter.Write(engine.Run(Solution), OutputFormat.Sarif, engine.Rules);

            using var document = JsonDocument.Parse(sarif);
            var root = document.RootElement;

            Assert.Equal("2.1.0", root.GetProperty("version").GetString());
            Assert.True(root.TryGetProperty("$schema", out _));

            var run = root.GetProperty("runs")[0];
            var driver = run.GetProperty("tool").GetProperty("driver");

            Assert.Equal("solution-lint", driver.GetProperty("name").GetString());
            Assert.Equal(6, driver.GetProperty("rules").GetArrayLength());
            Assert.Equal(7, run.GetProperty("results").GetArrayLength());
        }

        [Fact]
        public void Sarif_results_carry_a_file_and_line_so_annotations_land_on_the_diff()
        {
            var engine = new LintEngine();
            var sarif = ReportWriter.Write(engine.Run(Solution), OutputFormat.Sarif, engine.Rules);

            using var document = JsonDocument.Parse(sarif);

            foreach (var result in document.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray())
            {
                var physical = result.GetProperty("locations")[0].GetProperty("physicalLocation");

                Assert.False(string.IsNullOrWhiteSpace(
                    physical.GetProperty("artifactLocation").GetProperty("uri").GetString()));
                Assert.True(physical.GetProperty("region").GetProperty("startLine").GetInt32() > 0);
            }
        }

        [Fact]
        public void Sarif_severity_maps_onto_the_levels_code_scanning_understands()
        {
            var engine = new LintEngine();
            var sarif = ReportWriter.Write(engine.Run(Solution), OutputFormat.Sarif, engine.Rules);

            using var document = JsonDocument.Parse(sarif);

            var levels = document.RootElement.GetProperty("runs")[0].GetProperty("results")
                .EnumerateArray()
                .Select(r => r.GetProperty("level").GetString())
                .Distinct()
                .ToList();

            Assert.All(levels, level => Assert.Contains(level, new[] { "error", "warning", "note" }));
        }

        [Fact]
        public void The_rule_catalogue_can_be_generated_from_the_rules()
        {
            // Generated rather than hand-maintained, because a rule list written by hand in a
            // README is wrong within two releases.
            var markdown = ReportWriter.WriteRuleCatalogue(RuleCatalog.StandardRules());

            Assert.Contains("| `SL001` |", markdown, StringComparison.Ordinal);
            Assert.Contains("| `SL006` |", markdown, StringComparison.Ordinal);
        }

        // ── Failure handling ──────────────────────────────────────────────────────────

        [Fact]
        public void A_missing_folder_is_reported_clearly()
        {
            var exception = Assert.Throws<SolutionParseException>(() =>
                SolutionParser.ParseDirectory(Path.Combine(AppContext.BaseDirectory, "no-such-folder")));

            Assert.Contains("does not exist", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void A_folder_that_is_not_a_solution_is_reported_clearly()
        {
            var empty = Path.Combine(Path.GetTempPath(), "solution-lint-empty-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(empty);

            try
            {
                var exception = Assert.Throws<SolutionParseException>(
                    () => SolutionParser.ParseDirectory(empty));

                // The message names the command that produces the expected layout, because the
                // person hitting this has usually pointed the tool at the packed .zip instead.
                Assert.Contains("pac solution unpack", exception.Message, StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(empty, recursive: true);
            }
        }

        [Fact]
        public void A_solution_with_no_manifest_still_lints()
        {
            // Rules that depend on publisher settings stand down rather than reporting every
            // component in the solution as wrong.
            var customizations = System.Xml.Linq.XDocument.Parse(
                "<ImportExportXml><Entities /><Roles /></ImportExportXml>");

            var model = SolutionParser.Parse(customizations, manifest: null);
            var report = new LintEngine().Run(model);

            Assert.Equal("(unknown)", model.UniqueName);
            Assert.True(report.IsClean);
        }
    }
}
