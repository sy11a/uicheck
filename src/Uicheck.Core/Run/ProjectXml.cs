using System.Buffers;
using System.Xml;

namespace Uicheck.Core.Run;

// The XML of the files of the test project, read as data of the operator: no DTD, no
// resolver, no entity, no processing instruction, no character data, no namespace; comments
// are skipped, and no element lies deeper than MaxDepth. What is left (elements, attributes,
// text) goes to the allow-lists, which compare every name exactly: MSBuild takes property and
// item names in any case, so a name in another case is refused, never mapped.
internal static class ProjectXml
{
    // The deepest node: the template needs four levels (configuration, packageSourceMapping,
    // packageSource, package), the text of a property lies at three.
    private const int MaxDepth = 6;

    /// <summary>
    /// Reads the bytes of one file as a plain XML document: one pass of the reader refuses a
    /// node of another kind or deeper than the limit before any document is built, so nothing
    /// walks a deep document.
    /// </summary>
    /// <param name="content">The bytes of the file.</param>
    /// <returns>The document, or null when it is no plain XML.</returns>
    internal static XmlDocument? Load(byte[] content)
    {
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = false,
            IgnoreWhitespace = true,
            CloseInput = false,
        };

        try
        {
            if (!IsPlain(content, settings))
            {
                return null;
            }

            using MemoryStream stream = new(content, writable: false);
            using XmlReader reader = XmlReader.Create(stream, settings);
            XmlDocument document = new() { XmlResolver = null };
            document.Load(reader);
            return document.DocumentElement is not null ? document : null;
        }
        catch (Exception exception) when (
            exception is XmlException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // A file of another shape, a DTD or an entity.
            return null;
        }
    }

    /// <summary>
    /// The child elements of the element, in order.
    /// </summary>
    /// <param name="parent">The element.</param>
    /// <returns>The child elements.</returns>
    internal static IEnumerable<XmlElement> Elements(XmlElement parent) => parent.ChildNodes.OfType<XmlElement>();

    /// <summary>
    /// Tells whether the element holds text of its own: only a property has a value there.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>True when a text node is a child of the element.</returns>
    internal static bool HasText(XmlElement element) =>
        element.ChildNodes.Cast<XmlNode>().Any(node => node.NodeType is XmlNodeType.Text);

    /// <summary>
    /// The refusal of the attributes of an element: every attribute must be required or
    /// optional and pass the check of its value, and every required one must be there.
    /// </summary>
    /// <param name="file">The file of the template.</param>
    /// <param name="element">The element.</param>
    /// <param name="required">The attributes the element must carry.</param>
    /// <param name="optional">The attributes the element may carry.</param>
    /// <param name="isValid">Tells whether the value of the named attribute is allowed.</param>
    /// <returns>The reason, or null when the attributes pass.</returns>
    internal static string? AttributeRefusal(
        string file,
        XmlElement element,
        string[] required,
        string[] optional,
        Func<string, string, bool> isValid)
    {
        foreach (XmlAttribute attribute in element.Attributes)
        {
            string name = attribute.Name;
            if (!required.Contains(name, StringComparer.Ordinal) && !optional.Contains(name, StringComparer.Ordinal))
            {
                return ProjectReason.Attribute(file, name);
            }

            if (!isValid(name, attribute.Value))
            {
                return ProjectReason.Value(file, element.Name + "." + name);
            }
        }

        foreach (string name in required)
        {
            if (element.Attributes[name] is null)
            {
                return ProjectReason.NoAttribute(file, element.Name + "." + name);
            }
        }

        return null;
    }

    /// <summary>
    /// The refusal of an element that must hold nothing: no attribute, no child element and
    /// no text.
    /// </summary>
    /// <param name="file">The file of the template.</param>
    /// <param name="element">The element.</param>
    /// <returns>The reason, or null when the element is empty.</returns>
    internal static string? EmptyRefusal(string file, XmlElement element)
    {
        return AttributeRefusal(file, element, [], [], static (_, _) => false)
            ?? EmptyChildrenRefusal(file, element);
    }

    /// <summary>
    /// The refusal of an element that must hold no child element and no text; its attributes
    /// are looked at elsewhere.
    /// </summary>
    /// <param name="file">The file of the template.</param>
    /// <param name="element">The element.</param>
    /// <returns>The reason, or null when the element holds nothing.</returns>
    internal static string? EmptyChildrenRefusal(string file, XmlElement element) =>
        ChildRefusal(file, element) ?? (HasText(element) ? ProjectReason.NotPlainXml(file) : null);

    /// <summary>
    /// The refusal of an element that must hold no child element.
    /// </summary>
    /// <param name="file">The file of the template.</param>
    /// <param name="element">The element.</param>
    /// <returns>The reason, or null when there is no child element.</returns>
    internal static string? ChildRefusal(string file, XmlElement element)
    {
        XmlElement? child = Elements(element).FirstOrDefault();
        return child is null ? null : ProjectReason.Element(file, child.Name);
    }

    /// <summary>
    /// Tells whether the text has a length in the bounds and only characters of the set.
    /// </summary>
    /// <param name="value">The text.</param>
    /// <param name="allowed">The characters the text may hold.</param>
    /// <param name="min">The shortest length.</param>
    /// <param name="max">The longest length.</param>
    /// <returns>True when the text passes.</returns>
    internal static bool IsOf(string value, SearchValues<char> allowed, int min, int max) =>
        value.Length >= min && value.Length <= max && !value.AsSpan().ContainsAnyExcept(allowed);

    // Tells, in one pass of the reader, whether every node is an element, text, whitespace or
    // the declaration at the top, no element lies in a namespace and no node lies deeper than
    // MaxDepth. An attribute that declares a namespace is refused by name in the allow-lists.
    private static bool IsPlain(byte[] content, XmlReaderSettings settings)
    {
        using MemoryStream stream = new(content, writable: false);
        using XmlReader reader = XmlReader.Create(stream, settings);
        while (reader.Read())
        {
            if (reader.Depth > MaxDepth)
            {
                return false;
            }

            bool allowed = reader.NodeType switch
            {
                XmlNodeType.XmlDeclaration => reader.Depth is 0,
                XmlNodeType.Element => reader.NamespaceURI.Length is 0,
                XmlNodeType.EndElement or XmlNodeType.Text or
                    XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace => true,
                _ => false,
            };
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
