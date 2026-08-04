using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using SolutionLint.Core.Model;

namespace SolutionLint.Core
{
    /// <summary>Raised when a folder is not a readable unpacked solution.</summary>
    public sealed class SolutionParseException : Exception
    {
        /// <summary>Creates the exception.</summary>
        public SolutionParseException(string message)
            : base(message)
        {
        }

        /// <summary>Creates the exception.</summary>
        public SolutionParseException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }

    /// <summary>
    /// Reads an unpacked Dataverse solution into the model the rules examine.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reads <c>Other/Solution.xml</c> for the publisher, and <c>Other/Customizations.xml</c>
    /// for tables, columns, choices and security roles — the layout <c>pac solution unpack</c>
    /// produces.
    /// </para>
    /// <para>
    /// Line numbers are preserved throughout. A finding that names a file but not a line makes
    /// the developer search a twelve-thousand-line XML document for a column name, and a tool
    /// that costs more to act on than to ignore gets ignored.
    /// </para>
    /// </remarks>
    public static class SolutionParser
    {
        private const string CustomizationsFile = "Customizations.xml";
        private const string SolutionFile = "Solution.xml";

        /// <summary>Reads an unpacked solution from a folder.</summary>
        /// <exception cref="SolutionParseException">The folder is not a readable unpacked solution.</exception>
        public static SolutionModel ParseDirectory(string solutionRoot)
        {
            if (string.IsNullOrWhiteSpace(solutionRoot))
            {
                throw new ArgumentException("A solution folder is required.", nameof(solutionRoot));
            }

            if (!Directory.Exists(solutionRoot))
            {
                throw new SolutionParseException($"The folder '{solutionRoot}' does not exist.");
            }

            var customizationsPath = Locate(solutionRoot, CustomizationsFile);
            var solutionPath = Locate(solutionRoot, SolutionFile);

            if (customizationsPath is null)
            {
                throw new SolutionParseException(
                    $"No {CustomizationsFile} was found under '{solutionRoot}'. Point the linter at " +
                    "the root of a solution unpacked with 'pac solution unpack'.");
            }

            var customizations = Load(customizationsPath);
            var manifest = solutionPath is null ? null : Load(solutionPath);

            return Parse(customizations, manifest, solutionRoot);
        }

        /// <summary>Reads a solution from already-loaded documents. Used by tests.</summary>
        public static SolutionModel Parse(XDocument customizations, XDocument? manifest, string root = "")
        {
            ArgumentNullException.ThrowIfNull(customizations);

            var (uniqueName, prefix, optionPrefix) = ParseManifest(manifest);

            var entities = customizations
                .Descendants("Entity")
                .Select(entity => ParseEntity(entity, root))
                .Where(entity => entity != null)
                .Select(entity => entity!)
                .ToList();

            var globalOptionSets = customizations
                .Root?
                .Element("optionsets")?
                .Elements("optionset")
                .Select(optionSet => ParseOptionSet(optionSet, root, isGlobal: true))
                .ToList() ?? new List<OptionSetComponent>();

            var roles = customizations
                .Descendants("Role")
                .Select(role => ParseRole(role, root))
                .ToList();

            return new SolutionModel(uniqueName, prefix, optionPrefix, entities, globalOptionSets, roles);
        }

        private static (string UniqueName, string Prefix, int? OptionPrefix) ParseManifest(XDocument? manifest)
        {
            var manifestRoot = manifest?.Root?.Element("SolutionManifest");

            if (manifestRoot is null)
            {
                // A solution with no manifest can still be linted; the rules that depend on
                // publisher settings simply stand down rather than reporting every component.
                return ("(unknown)", string.Empty, null);
            }

            var publisher = manifestRoot.Element("Publisher");

            return (
                (string?)manifestRoot.Element("UniqueName") ?? "(unknown)",
                ((string?)publisher?.Element("CustomizationPrefix") ?? string.Empty).Trim(),
                ParseInt((string?)publisher?.Element("CustomizationOptionValuePrefix")));
        }

        private static EntityComponent? ParseEntity(XElement entityElement, string root)
        {
            var info = entityElement.Element("EntityInfo")?.Element("entity");

            if (info is null)
            {
                return null;
            }

            var schemaName = (string?)info.Attribute("Name")
                ?? (string?)entityElement.Element("Name")
                ?? string.Empty;

            if (string.IsNullOrWhiteSpace(schemaName))
            {
                return null;
            }

            var attributes = info
                .Element("attributes")?
                .Elements("attribute")
                .Select(attribute => ParseAttribute(attribute, schemaName, root))
                .ToList() ?? new List<AttributeComponent>();

            var optionSets = info
                .Element("attributes")?
                .Elements("attribute")
                .Elements("optionset")
                .Select(optionSet => ParseOptionSet(optionSet, root, isGlobal: false))
                .ToList() ?? new List<OptionSetComponent>();

            return new EntityComponent(
                schemaName,
                ReadLabels(info.Element("LocalizedNames"), "LocalizedName", "description"),
                ReadLabels(info.Element("Descriptions"), "Description", "description"),
                attributes,
                optionSets,
                LocationOf(info, root, schemaName),
                IsFlagSet(info.Element("IsCustomEntity"), defaultValue: true));
        }

        private static AttributeComponent ParseAttribute(XElement element, string entityName, string root)
        {
            var schemaName = (string?)element.Attribute("PhysicalName")
                ?? (string?)element.Element("Name")
                ?? string.Empty;

            return new AttributeComponent(
                schemaName,
                (string?)element.Element("Type") ?? string.Empty,
                ReadLabels(element.Element("displaynames"), "displayname", "description"),
                LocationOf(element, root, $"{entityName}/{schemaName}"),
                ParseInt((string?)element.Element("MaxLength")),
                IsFlagSet(element.Element("IsCustomField"), defaultValue: true));
        }

        private static OptionSetComponent ParseOptionSet(XElement element, string root, bool isGlobal)
        {
            var name = (string?)element.Attribute("Name") ?? string.Empty;

            var options = element
                .Element("options")?
                .Elements("option")
                .Select(option => new OptionComponent(
                    ParseInt((string?)option.Attribute("value")) ?? 0,
                    ReadLabels(option.Element("labels"), "label", "description"),
                    LocationOf(option, root, $"{name} = {(string?)option.Attribute("value")}")))
                .ToList() ?? new List<OptionComponent>();

            return new OptionSetComponent(name, options, LocationOf(element, root, name), isGlobal);
        }

        private static RoleComponent ParseRole(XElement element, string root)
        {
            var name = (string?)element.Attribute("Name") ?? "(unnamed role)";

            var privileges = element
                .Element("RolePrivileges")?
                .Elements("RolePrivilege")
                .Select(privilege => new RolePrivilege(
                    (string?)privilege.Attribute("name") ?? string.Empty,
                    (string?)privilege.Attribute("level") ?? string.Empty,
                    LocationOf(privilege, root, $"{name}/{(string?)privilege.Attribute("name")}")))
                .ToList() ?? new List<RolePrivilege>();

            return new RoleComponent(name, privileges, LocationOf(element, root, name));
        }

        private static LocalizedLabel ReadLabels(XElement? container, string elementName, string valueAttribute)
        {
            if (container is null)
            {
                return new LocalizedLabel(Array.Empty<KeyValuePair<int, string>>());
            }

            var values = new List<KeyValuePair<int, string>>();

            foreach (var element in container.Elements(elementName))
            {
                var languageCode = ParseInt((string?)element.Attribute("languagecode"));
                var value = (string?)element.Attribute(valueAttribute);

                if (languageCode.HasValue && !string.IsNullOrWhiteSpace(value))
                {
                    values.Add(new KeyValuePair<int, string>(languageCode.Value, value!));
                }
            }

            return new LocalizedLabel(values);
        }

        private static SourceLocation LocationOf(XElement element, string root, string componentPath)
        {
            var lineInfo = (IXmlLineInfo)element;
            var file = element.Document?.BaseUri ?? string.Empty;

            if (!string.IsNullOrEmpty(file))
            {
                try
                {
                    file = new Uri(file).LocalPath;

                    if (!string.IsNullOrEmpty(root) && file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        file = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, '/');
                    }
                }
                catch (UriFormatException)
                {
                    // A document loaded from a stream has no usable base URI. The component
                    // path still identifies the finding, so this is not worth failing over.
                }
            }

            return new SourceLocation(
                string.IsNullOrEmpty(file) ? CustomizationsFile : file,
                lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0,
                componentPath);
        }

        /// <summary>
        /// Reads a solution flag.
        /// </summary>
        /// <remarks>
        /// These appear as 0/1, as true/false, and sometimes not at all depending on the
        /// platform version that produced the export. The default matters: treating a missing
        /// IsCustomEntity as "not custom" would silently exempt every table in an older
        /// export from every rule, and the linter would report a clean solution it never
        /// actually examined.
        /// </remarks>
        private static bool IsFlagSet(XElement? element, bool defaultValue)
        {
            var raw = (string?)element;

            if (string.IsNullOrWhiteSpace(raw))
            {
                return defaultValue;
            }

            raw = raw.Trim();

            return raw == "1"
                || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static int? ParseInt(string? value) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : (int?)null;

        private static XDocument Load(string path)
        {
            try
            {
                using var reader = XmlReader.Create(path, new XmlReaderSettings
                {
                    // Solution XML is an untrusted input in the sense that matters here: it
                    // arrives from an export, a merge, or a hand edit. External entity
                    // resolution and DTD processing are both off.
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    IgnoreComments = true,
                    IgnoreWhitespace = false
                });

                return XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.SetBaseUri);
            }
            catch (XmlException exception)
            {
                throw new SolutionParseException(
                    $"'{path}' is not well-formed XML: {exception.Message}", exception);
            }
            catch (IOException exception)
            {
                throw new SolutionParseException($"'{path}' could not be read.", exception);
            }
        }

        private static string? Locate(string root, string fileName)
        {
            var direct = Path.Combine(root, "Other", fileName);

            if (File.Exists(direct))
            {
                return direct;
            }

            var atRoot = Path.Combine(root, fileName);

            return File.Exists(atRoot)
                ? atRoot
                : Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories).FirstOrDefault();
        }
    }
}
