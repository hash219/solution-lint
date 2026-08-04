using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolutionLint.Core;

namespace SolutionLint.Cli
{
    /// <summary>Command-line entry point.</summary>
    public static class Program
    {
        private const int ExitClean = 0;
        private const int ExitFindings = 1;
        private const int ExitUsage = 2;
        private const int ExitCouldNotRun = 3;

        /// <summary>Runs the linter.</summary>
        /// <remarks>
        /// Exit codes are distinct on purpose. A pipeline needs to tell "the solution has
        /// problems" from "the linter could not read the solution" — the first is a change to
        /// reject, the second is a broken build step, and a tool that returns 1 for both makes
        /// a misconfigured path look like a failing quality gate for as long as it takes
        /// someone to read the log.
        /// </remarks>
        public static int Main(string[] args)
        {
            if (args.Length == 0 || args.Any(IsHelpFlag))
            {
                WriteUsage();
                return args.Length == 0 ? ExitUsage : ExitClean;
            }

            try
            {
                return Run(args);
            }
            catch (SolutionParseException exception)
            {
                Console.Error.WriteLine($"solution-lint: {exception.Message}");
                return ExitCouldNotRun;
            }
            catch (ArgumentException exception)
            {
                Console.Error.WriteLine($"solution-lint: {exception.Message}");
                return ExitUsage;
            }
        }

        private static int Run(string[] args)
        {
            var path = args[0];

            if (path.StartsWith('-'))
            {
                Console.Error.WriteLine("solution-lint: the first argument must be the solution folder.");
                return ExitUsage;
            }

            var format = ParseFormat(ValueOf(args, "--format") ?? "text");
            var failOn = ParseSeverity(ValueOf(args, "--fail-on") ?? "error");
            var suppressed = SplitList(ValueOf(args, "--suppress"));
            var outputPath = ValueOf(args, "--output");

            var languages = SplitList(ValueOf(args, "--languages"))
                .Select(value => int.Parse(value, CultureInfo.InvariantCulture))
                .ToList();

            var options = new LintOptions(
                requiredLanguages: languages.Count > 0 ? languages : null,
                suppressedRules: suppressed);

            var engine = new LintEngine();
            var solution = SolutionParser.ParseDirectory(path);
            var report = engine.Run(solution, options);

            var rendered = ReportWriter.Write(report, format, engine.Rules);

            if (outputPath is null)
            {
                Console.Out.Write(rendered);
            }
            else
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));

                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(outputPath, rendered);
                Console.Out.WriteLine(
                    $"solution-lint: {report.Diagnostics.Count} finding(s) written to {outputPath}");
            }

            return report.Diagnostics.Any(d => d.Severity >= failOn) ? ExitFindings : ExitClean;
        }

        private static bool IsHelpFlag(string argument) =>
            argument is "--help" or "-h" or "-?" or "/?";

        private static string? ValueOf(string[] args, string name)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"{name} requires a value.");
                }

                return args[i + 1];
            }

            return null;
        }

        private static string[] SplitList(string? value) =>
            string.IsNullOrWhiteSpace(value)
                ? Array.Empty<string>()
                : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private static OutputFormat ParseFormat(string value) => value.ToLowerInvariant() switch
        {
            "text" => OutputFormat.Text,
            "json" => OutputFormat.Json,
            "sarif" => OutputFormat.Sarif,
            _ => throw new ArgumentException($"Unknown format '{value}'. Use text, json or sarif.")
        };

        private static DiagnosticSeverity ParseSeverity(string value) => value.ToLowerInvariant() switch
        {
            "info" or "note" => DiagnosticSeverity.Info,
            "warning" or "warn" => DiagnosticSeverity.Warning,
            "error" => DiagnosticSeverity.Error,
            "never" => (DiagnosticSeverity)int.MaxValue,
            _ => throw new ArgumentException(
                $"Unknown severity '{value}'. Use info, warning, error or never.")
        };

        private static void WriteUsage()
        {
            Console.Out.WriteLine(
                """
                solution-lint — static analysis for unpacked Microsoft Dataverse solutions

                USAGE
                  solution-lint <solution-folder> [options]

                OPTIONS
                  --format <text|json|sarif>   Output shape. Default: text.
                                               sarif uploads to code scanning, which puts each
                                               finding on the line of the pull request that
                                               introduced it.
                  --output <file>              Write to a file instead of standard output.
                  --fail-on <info|warning|error|never>
                                               Lowest severity that fails the run. Default: error.
                  --suppress <ids>             Comma-separated rule ids to switch off.
                  --languages <codes>          Comma-separated language codes every label must
                                               carry. Default: 1033,1036.
                  --help                       Show this text.

                EXIT CODES
                  0  Nothing at or above the --fail-on severity.
                  1  Findings at or above the --fail-on severity.
                  2  The command line was wrong.
                  3  The solution could not be read.

                EXAMPLES
                  solution-lint ./src/solutions/GrantFlow.Core
                  solution-lint ./src/solutions/GrantFlow.Core --format sarif --output lint.sarif
                  solution-lint ./src/solutions/GrantFlow.Core --fail-on warning --suppress SL006
                """);
        }
    }
}
