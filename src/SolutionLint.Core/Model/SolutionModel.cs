using System;
using System.Collections.Generic;
using System.Linq;

namespace SolutionLint.Core.Model
{
    /// <summary>Where a finding was located, so a developer can go straight to it.</summary>
    public sealed class SourceLocation
    {
        /// <summary>Creates a location.</summary>
        public SourceLocation(string file, int line, string componentPath)
        {
            File = file;
            Line = line;
            ComponentPath = componentPath;
        }

        /// <summary>Path of the file, relative to the solution root.</summary>
        public string File { get; }

        /// <summary>One-based line number, or zero when unknown.</summary>
        public int Line { get; }

        /// <summary>Human-readable path to the component, e.g. <c>grf_application/grf_titlefr</c>.</summary>
        public string ComponentPath { get; }

        /// <inheritdoc />
        public override string ToString() => Line > 0 ? $"{File}:{Line}" : File;
    }

    /// <summary>A display label held in one or more languages.</summary>
    public sealed class LocalizedLabel
    {
        private readonly Dictionary<int, string> _byLanguage;

        /// <summary>Creates a label from language-code/value pairs.</summary>
        public LocalizedLabel(IEnumerable<KeyValuePair<int, string>> values)
        {
            _byLanguage = new Dictionary<int, string>();

            foreach (var pair in values)
            {
                if (!string.IsNullOrWhiteSpace(pair.Value))
                {
                    _byLanguage[pair.Key] = pair.Value.Trim();
                }
            }
        }

        /// <summary>Language codes that carry a non-empty value.</summary>
        public IReadOnlyCollection<int> Languages => _byLanguage.Keys;

        /// <summary>Returns the value for a language code, or null.</summary>
        public string? For(int languageCode) =>
            _byLanguage.TryGetValue(languageCode, out var value) ? value : null;

        /// <summary>True when a non-empty value exists for the language code.</summary>
        public bool Has(int languageCode) => _byLanguage.ContainsKey(languageCode);

        /// <summary>True when no language carries a value.</summary>
        public bool IsEmpty => _byLanguage.Count == 0;
    }

    /// <summary>A column on a table.</summary>
    public sealed class AttributeComponent
    {
        /// <summary>Creates a column.</summary>
        public AttributeComponent(
            string schemaName,
            string type,
            LocalizedLabel displayNames,
            SourceLocation location,
            int? maxLength = null,
            bool isCustom = true)
        {
            SchemaName = schemaName;
            Type = type;
            DisplayNames = displayNames;
            Location = location;
            MaxLength = maxLength;
            IsCustom = isCustom;
        }

        /// <summary>Schema name, for example <c>grf_titlefr</c>.</summary>
        public string SchemaName { get; }

        /// <summary>Attribute type as declared in the solution, for example <c>nvarchar</c>.</summary>
        public string Type { get; }

        /// <summary>Display names by language code.</summary>
        public LocalizedLabel DisplayNames { get; }

        /// <summary>Declared maximum length, for text columns.</summary>
        public int? MaxLength { get; }

        /// <summary>False for columns that ship with the platform.</summary>
        public bool IsCustom { get; }

        /// <summary>Where this column is declared.</summary>
        public SourceLocation Location { get; }
    }

    /// <summary>A choice option.</summary>
    public sealed class OptionComponent
    {
        /// <summary>Creates an option.</summary>
        public OptionComponent(int value, LocalizedLabel labels, SourceLocation location)
        {
            Value = value;
            Labels = labels;
            Location = location;
        }

        /// <summary>The stored integer value.</summary>
        public int Value { get; }

        /// <summary>Labels by language code.</summary>
        public LocalizedLabel Labels { get; }

        /// <summary>Where this option is declared.</summary>
        public SourceLocation Location { get; }
    }

    /// <summary>A choice column or global choice.</summary>
    public sealed class OptionSetComponent
    {
        /// <summary>Creates a choice.</summary>
        public OptionSetComponent(
            string name, IReadOnlyList<OptionComponent> options, SourceLocation location, bool isGlobal = false)
        {
            Name = name;
            Options = options;
            Location = location;
            IsGlobal = isGlobal;
        }

        /// <summary>Choice name.</summary>
        public string Name { get; }

        /// <summary>The options it defines.</summary>
        public IReadOnlyList<OptionComponent> Options { get; }

        /// <summary>True for a global choice.</summary>
        public bool IsGlobal { get; }

        /// <summary>Where this choice is declared.</summary>
        public SourceLocation Location { get; }
    }

    /// <summary>A table.</summary>
    public sealed class EntityComponent
    {
        /// <summary>Creates a table.</summary>
        public EntityComponent(
            string schemaName,
            LocalizedLabel displayNames,
            LocalizedLabel descriptions,
            IReadOnlyList<AttributeComponent> attributes,
            IReadOnlyList<OptionSetComponent> optionSets,
            SourceLocation location,
            bool isCustom = true)
        {
            SchemaName = schemaName;
            DisplayNames = displayNames;
            Descriptions = descriptions;
            Attributes = attributes;
            OptionSets = optionSets;
            Location = location;
            IsCustom = isCustom;
        }

        /// <summary>Schema name, for example <c>grf_application</c>.</summary>
        public string SchemaName { get; }

        /// <summary>Display names by language code.</summary>
        public LocalizedLabel DisplayNames { get; }

        /// <summary>Descriptions by language code.</summary>
        public LocalizedLabel Descriptions { get; }

        /// <summary>Columns declared on this table.</summary>
        public IReadOnlyList<AttributeComponent> Attributes { get; }

        /// <summary>Choices declared on this table.</summary>
        public IReadOnlyList<OptionSetComponent> OptionSets { get; }

        /// <summary>False for tables that ship with the platform.</summary>
        public bool IsCustom { get; }

        /// <summary>Where this table is declared.</summary>
        public SourceLocation Location { get; }
    }

    /// <summary>One privilege granted by a security role.</summary>
    public sealed class RolePrivilege
    {
        /// <summary>Creates a privilege.</summary>
        public RolePrivilege(string name, string depth, SourceLocation location)
        {
            Name = name;
            Depth = depth;
            Location = location;
        }

        /// <summary>Privilege name, for example <c>prvDeletegrf_application</c>.</summary>
        public string Name { get; }

        /// <summary>
        /// Scope: <c>Basic</c> (user), <c>Local</c> (business unit), <c>Deep</c> (parent-child),
        /// or <c>Global</c> (organisation).
        /// </summary>
        public string Depth { get; }

        /// <summary>Where this privilege is declared.</summary>
        public SourceLocation Location { get; }

        /// <summary>True when the privilege is granted across the whole organisation.</summary>
        public bool IsOrganisationScoped =>
            string.Equals(Depth, "Global", StringComparison.OrdinalIgnoreCase);

        /// <summary>The action the privilege permits, inferred from its name.</summary>
        public string Action
        {
            get
            {
                foreach (var action in new[] { "Create", "Read", "Write", "Delete", "Append", "AppendTo", "Assign", "Share" })
                {
                    if (Name.StartsWith("prv" + action, StringComparison.OrdinalIgnoreCase))
                    {
                        return action;
                    }
                }

                return "Unknown";
            }
        }
    }

    /// <summary>A security role.</summary>
    public sealed class RoleComponent
    {
        /// <summary>Creates a role.</summary>
        public RoleComponent(string name, IReadOnlyList<RolePrivilege> privileges, SourceLocation location)
        {
            Name = name;
            Privileges = privileges;
            Location = location;
        }

        /// <summary>Role name.</summary>
        public string Name { get; }

        /// <summary>Privileges the role grants.</summary>
        public IReadOnlyList<RolePrivilege> Privileges { get; }

        /// <summary>Where this role is declared.</summary>
        public SourceLocation Location { get; }
    }

    /// <summary>An unpacked Dataverse solution, as far as the linter models it.</summary>
    public sealed class SolutionModel
    {
        /// <summary>Creates a solution model.</summary>
        public SolutionModel(
            string uniqueName,
            string publisherPrefix,
            int? optionValuePrefix,
            IReadOnlyList<EntityComponent> entities,
            IReadOnlyList<OptionSetComponent> globalOptionSets,
            IReadOnlyList<RoleComponent> roles)
        {
            UniqueName = uniqueName;
            PublisherPrefix = publisherPrefix;
            OptionValuePrefix = optionValuePrefix;
            Entities = entities;
            GlobalOptionSets = globalOptionSets;
            Roles = roles;
        }

        /// <summary>The solution's unique name.</summary>
        public string UniqueName { get; }

        /// <summary>The publisher's customisation prefix, for example <c>grf</c>.</summary>
        public string PublisherPrefix { get; }

        /// <summary>
        /// The publisher's option value prefix.
        /// </summary>
        /// <remarks>
        /// Choice values are allocated from a range owned by the publisher. A value outside
        /// that range was created against a different publisher, and it collides the first
        /// time two solutions meet in one environment.
        /// </remarks>
        public int? OptionValuePrefix { get; }

        /// <summary>Tables in the solution.</summary>
        public IReadOnlyList<EntityComponent> Entities { get; }

        /// <summary>Global choices in the solution.</summary>
        public IReadOnlyList<OptionSetComponent> GlobalOptionSets { get; }

        /// <summary>Security roles in the solution.</summary>
        public IReadOnlyList<RoleComponent> Roles { get; }

        /// <summary>Every choice, whether global or declared on a table.</summary>
        public IEnumerable<OptionSetComponent> AllOptionSets =>
            GlobalOptionSets.Concat(Entities.SelectMany(e => e.OptionSets));

        /// <summary>Total number of components the linter examined.</summary>
        public int ComponentCount =>
            Entities.Count
            + Entities.Sum(e => e.Attributes.Count)
            + AllOptionSets.Count()
            + Roles.Count;
    }
}
