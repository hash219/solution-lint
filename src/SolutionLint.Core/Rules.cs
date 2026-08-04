using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolutionLint.Core.Model;

namespace SolutionLint.Core
{
    /// <summary>The rules that ship with the linter.</summary>
    public static class RuleCatalog
    {
        /// <summary>The standard rule set.</summary>
        public static IReadOnlyList<ILintRule> StandardRules() => new ILintRule[]
        {
            new MissingLanguageLabelRule(),
            new PublisherPrefixRule(),
            new OrganisationScopedPrivilegeRule(),
            new MissingTableDescriptionRule(),
            new OptionValueRangeRule(),
            new UnboundedTextColumnRule()
        };
    }

    /// <summary>SL001 — every user-facing label exists in every required language.</summary>
    public sealed class MissingLanguageLabelRule : ILintRule
    {
        /// <inheritdoc />
        public string Id => "SL001";

        /// <inheritdoc />
        public string Title => "Label missing a required language";

        /// <inheritdoc />
        public string Rationale =>
            "Bilingual delivery never fails because somebody decided French did not matter. It " +
            "fails one label at a time, under deadline, in a column added the Thursday before a " +
            "release. Nobody notices until a French-preference user opens the form and reads an " +
            "English column heading. Catching it at the solution boundary costs seconds; catching " +
            "it after release costs a translation backlog and a complaint.";

        /// <inheritdoc />
        public DiagnosticSeverity DefaultSeverity => DiagnosticSeverity.Error;

        /// <inheritdoc />
        public IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options)
        {
            foreach (var entity in solution.Entities.Where(e => e.IsCustom))
            {
                foreach (var missing in Missing(entity.DisplayNames, options))
                {
                    yield return Report("Table", entity.SchemaName, missing, entity.Location);
                }

                foreach (var attribute in entity.Attributes.Where(a => a.IsCustom))
                {
                    foreach (var missing in Missing(attribute.DisplayNames, options))
                    {
                        yield return Report(
                            "Column", $"{entity.SchemaName}.{attribute.SchemaName}", missing, attribute.Location);
                    }
                }
            }

            foreach (var optionSet in solution.AllOptionSets)
            {
                foreach (var option in optionSet.Options)
                {
                    foreach (var missing in Missing(option.Labels, options))
                    {
                        yield return Report(
                            "Choice option",
                            $"{optionSet.Name} = {option.Value}",
                            missing,
                            option.Location);
                    }
                }
            }
        }

        private static IEnumerable<int> Missing(LocalizedLabel label, LintOptions options)
        {
            // A label with no languages at all is a different problem — usually an inherited
            // or system component the solution merely references. Reporting it here would bury
            // the genuine findings.
            if (label.IsEmpty)
            {
                yield break;
            }

            foreach (var language in options.RequiredLanguages)
            {
                if (!label.Has(language))
                {
                    yield return language;
                }
            }
        }

        private Diagnostic Report(string kind, string path, int languageCode, SourceLocation location) =>
            new Diagnostic(
                Id,
                DefaultSeverity,
                $"{kind} '{path}' has no label for language {languageCode} ({LanguageName(languageCode)}).",
                $"Add a label for language {languageCode}. In a model-driven app this is set through " +
                "the maker portal's language switcher, then exported; do not hand-edit the solution XML.",
                location);

        private static string LanguageName(int languageCode) => languageCode switch
        {
            1033 => "English",
            1036 => "French",
            _ => CultureInfo.InvariantCulture.Name
        };
    }

    /// <summary>SL002 — custom components carry the solution publisher's prefix.</summary>
    public sealed class PublisherPrefixRule : ILintRule
    {
        /// <inheritdoc />
        public string Id => "SL002";

        /// <inheritdoc />
        public string Title => "Component does not use the publisher prefix";

        /// <inheritdoc />
        public string Rationale =>
            "A component created under a different publisher belongs to a different solution " +
            "layer. It will not travel with this solution, will not be removed when this " +
            "solution is uninstalled, and produces the failure everyone eventually meets: a " +
            "deployment that succeeds in Test and leaves a missing-dependency error in " +
            "Production. Almost always caused by a developer working in the default solution.";

        /// <inheritdoc />
        public DiagnosticSeverity DefaultSeverity => DiagnosticSeverity.Error;

        /// <inheritdoc />
        public IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options)
        {
            if (string.IsNullOrWhiteSpace(solution.PublisherPrefix))
            {
                yield break;
            }

            var expected = solution.PublisherPrefix.Trim().ToLowerInvariant() + "_";

            foreach (var entity in solution.Entities.Where(e => e.IsCustom))
            {
                if (!entity.SchemaName.StartsWith(expected, StringComparison.OrdinalIgnoreCase))
                {
                    yield return Report("Table", entity.SchemaName, expected, entity.Location);
                }

                foreach (var attribute in entity.Attributes.Where(a => a.IsCustom))
                {
                    if (!attribute.SchemaName.StartsWith(expected, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return Report(
                            "Column",
                            $"{entity.SchemaName}.{attribute.SchemaName}",
                            expected,
                            attribute.Location);
                    }
                }
            }

            foreach (var optionSet in solution.GlobalOptionSets)
            {
                if (!optionSet.Name.StartsWith(expected, StringComparison.OrdinalIgnoreCase))
                {
                    yield return Report("Global choice", optionSet.Name, expected, optionSet.Location);
                }
            }
        }

        private Diagnostic Report(string kind, string name, string expected, SourceLocation location) =>
            new Diagnostic(
                Id,
                DefaultSeverity,
                $"{kind} '{name}' does not start with the publisher prefix '{expected}'.",
                "Recreate the component with the solution's publisher selected. A schema name " +
                "cannot be changed after creation, so this needs the component rebuilt and any " +
                "data migrated — which is exactly why it is worth catching on the first commit.",
                location);
    }

    /// <summary>SL003 — organisation-scoped destructive privileges are declared deliberately.</summary>
    public sealed class OrganisationScopedPrivilegeRule : ILintRule
    {
        private static readonly string[] DestructiveActions = { "Delete", "Write", "Assign", "Share" };

        /// <inheritdoc />
        public string Id => "SL003";

        /// <inheritdoc />
        public string Title => "Organisation-scoped destructive privilege";

        /// <inheritdoc />
        public string Rationale =>
            "Organisation scope means every record, including records belonging to business " +
            "units the user has no relationship with. It is granted almost entirely by accident: " +
            "the privilege slider in the role editor is a set of concentric circles, and filling " +
            "it in is one click further than filling in the one that was intended. The result is " +
            "a role that passes every functional test and fails a security assessment.";

        /// <inheritdoc />
        public DiagnosticSeverity DefaultSeverity => DiagnosticSeverity.Warning;

        /// <inheritdoc />
        public IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options)
        {
            foreach (var role in solution.Roles)
            {
                foreach (var privilege in role.Privileges)
                {
                    if (!privilege.IsOrganisationScoped)
                    {
                        continue;
                    }

                    if (!DestructiveActions.Contains(privilege.Action, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    yield return new Diagnostic(
                        Id,
                        DefaultSeverity,
                        $"Role '{role.Name}' grants {privilege.Action} at organisation scope " +
                        $"({privilege.Name}).",
                        "Confirm this is intended and record why. If it is not, reduce the scope to " +
                        "business unit or user. If it is, suppress SL003 for this role in the " +
                        "configuration file with the justification alongside it, so the decision is " +
                        "visible in review rather than invisible in a role editor.",
                        privilege.Location);
                }
            }
        }
    }

    /// <summary>SL004 — tables carry a description.</summary>
    public sealed class MissingTableDescriptionRule : ILintRule
    {
        /// <inheritdoc />
        public string Id => "SL004";

        /// <inheritdoc />
        public string Title => "Table has no description";

        /// <inheritdoc />
        public string Rationale =>
            "The description is what the next developer reads, what appears in maker tooling, and " +
            "what a data steward relies on to answer whether a table holds personal information. " +
            "Two years on, an undescribed table is one nobody will delete and nobody can explain.";

        /// <inheritdoc />
        public DiagnosticSeverity DefaultSeverity => DiagnosticSeverity.Warning;

        /// <inheritdoc />
        public IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options)
        {
            foreach (var entity in solution.Entities.Where(e => e.IsCustom && e.Descriptions.IsEmpty))
            {
                yield return new Diagnostic(
                    Id,
                    DefaultSeverity,
                    $"Table '{entity.SchemaName}' has no description in any language.",
                    "Add a description saying what the table holds and who owns it. One sentence is " +
                    "enough; an empty field is not.",
                    entity.Location);
            }
        }
    }

    /// <summary>SL005 — choice values fall inside the publisher's allocated range.</summary>
    public sealed class OptionValueRangeRule : ILintRule
    {
        /// <inheritdoc />
        public string Id => "SL005";

        /// <inheritdoc />
        public string Title => "Choice value outside the publisher's range";

        /// <inheritdoc />
        public string Rationale =>
            "Each publisher owns a block of choice values so that two solutions installed side by " +
            "side cannot allocate the same number to different meanings. A value outside the block " +
            "was created under another publisher. Nothing breaks until the day another solution " +
            "claims the same number, and then two different meanings share one stored value in " +
            "historical data — which cannot be unpicked afterwards, because the records no longer " +
            "record which meaning was intended.";

        /// <inheritdoc />
        public DiagnosticSeverity DefaultSeverity => DiagnosticSeverity.Error;

        /// <inheritdoc />
        public IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options)
        {
            if (!solution.OptionValuePrefix.HasValue)
            {
                yield break;
            }

            // Values are allocated as the five-digit publisher prefix followed by a
            // four-digit sequence, giving a ten-thousand-value block per publisher.
            var lower = solution.OptionValuePrefix.Value * 10_000;
            var upper = lower + 9_999;

            foreach (var optionSet in solution.AllOptionSets)
            {
                foreach (var option in optionSet.Options.Where(o => o.Value < lower || o.Value > upper))
                {
                    yield return new Diagnostic(
                        Id,
                        DefaultSeverity,
                        $"Choice '{optionSet.Name}' has option value {option.Value}, outside this " +
                        $"publisher's range {lower}–{upper}.",
                        "Recreate the option with the solution's publisher selected so a value is " +
                        "allocated from the correct block. If the choice already carries production " +
                        "data, this needs a migration rather than an edit.",
                        option.Location);
                }
            }
        }
    }

    /// <summary>SL006 — text columns declare a length someone chose.</summary>
    public sealed class UnboundedTextColumnRule : ILintRule
    {
        /// <inheritdoc />
        public string Id => "SL006";

        /// <inheritdoc />
        public string Title => "Text column left at the maximum length";

        /// <inheritdoc />
        public string Rationale =>
            "A text column left at the platform maximum is one where nobody decided what it holds. " +
            "The costs arrive later and separately: rows too wide to index efficiently, exports " +
            "that no longer fit a downstream fixed-width interface, and a validation gap that " +
            "surfaces as a user pasting an entire document into a field labelled 'Title'.";

        /// <inheritdoc />
        public DiagnosticSeverity DefaultSeverity => DiagnosticSeverity.Info;

        /// <inheritdoc />
        public IEnumerable<Diagnostic> Analyse(SolutionModel solution, LintOptions options)
        {
            foreach (var entity in solution.Entities.Where(e => e.IsCustom))
            {
                foreach (var attribute in entity.Attributes)
                {
                    if (!attribute.IsCustom || !attribute.MaxLength.HasValue)
                    {
                        continue;
                    }

                    if (attribute.MaxLength.Value < options.UnboundedTextThreshold)
                    {
                        continue;
                    }

                    yield return new Diagnostic(
                        Id,
                        DefaultSeverity,
                        $"Column '{entity.SchemaName}.{attribute.SchemaName}' declares a maximum " +
                        $"length of {attribute.MaxLength.Value}.",
                        "Set a length that reflects what the column actually holds. If it genuinely " +
                        "needs to be long, a multi-line text column states that intent more clearly " +
                        "than a very wide single line.",
                        attribute.Location);
                }
            }
        }
    }
}
