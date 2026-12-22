using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// The text of the map command: the summary of a screen and the full map of it. Pure: no
/// input or output. The wrapper is untrusted: only safe names and ids reach the text, and
/// the labels are quoted as page text.
/// </summary>
internal static partial class MapFormat
{
    // The number of the views the summary names.
    private const int TopViews = 3;

    // The time a pattern may take: the names come from the wrappers response.
    private const int TimeoutMilliseconds = 1000;

    /// <summary>
    /// The summary line: <c>&lt;ID&gt;: &lt;v&gt; views, &lt;f&gt; fields; top: V(n) ...</c>.
    /// The fields are the ones the full map shows.
    /// </summary>
    /// <param name="screen">The screen id.</param>
    /// <param name="wrapper">The wrapper of the screen.</param>
    /// <returns>The summary line.</returns>
    public static string Summary(string screen, ScreenWrapper wrapper)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(wrapper);

        List<(string View, int Count)> views = Views(wrapper);
        int fields = 0;
        foreach ((string _, int count) in views)
        {
            fields += count;
        }

        StringBuilder builder = new();
        builder.Append(CultureInfo.InvariantCulture, $"{screen}: {views.Count} views, {fields} fields");

        List<(string View, int Count)> top = [.. views];
        top.Sort(static (left, right) =>
        {
            int byCount = right.Count.CompareTo(left.Count);
            return byCount is not 0 ? byCount : string.CompareOrdinal(left.View, right.View);
        });

        if (top.Count > 0)
        {
            builder.Append("; top:");
            for (int index = 0; index < Math.Min(TopViews, top.Count); index++)
            {
                builder.Append(CultureInfo.InvariantCulture, $" {top[index].View}({top[index].Count})");
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// The full map: one line per field <c>&lt;view&gt;.&lt;fieldName&gt; &lt;id&gt; p"&lt;label&gt;"</c>,
    /// then one line of the actions when there are any: their action names (the id of an
    /// action without a safe one), the words <c>act</c> takes, each followed by <c>(menu)</c> when
    /// the action sits in the menu of another one.
    /// </summary>
    /// <param name="wrapper">The wrapper of the screen.</param>
    /// <returns>The lines of the map.</returns>
    public static IReadOnlyList<string> Lines(ScreenWrapper wrapper)
    {
        ArgumentNullException.ThrowIfNull(wrapper);

        List<string> lines = [];
        foreach (WrapperContainer container in wrapper.Containers)
        {
            foreach (WrapperField field in container.Fields)
            {
                if (IsShown(field) && ViewName(container, field) is { } view)
                {
                    lines.Add(view + "." + field.FieldName + " " + field.Id + " "
                        + PageText.Quote(field.DisplayName));
                }
            }
        }

        // The actions by the name act takes: the action name, else the id. A name is listed once;
        // an action that sits in the menu of another one is marked (menu).
        StringBuilder actions = new();
        HashSet<string> listed = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (WrapperAction action in wrapper.Actions)
        {
            if (ActName(action) is { } name && listed.Add(name))
            {
                actions.Append(' ').Append(name);
                if (!string.IsNullOrEmpty(action.ParentActionName))
                {
                    actions.Append(" (menu)");
                }
            }
        }

        if (actions.Length > 0)
        {
            lines.Add("actions:" + actions);
        }

        return lines;
    }

    /// <summary>
    /// The <c>net</c> routes of a screen, the lines that end the spill of the map: the glob of
    /// the POST of a load or a save, then the shapes of a field and of a grid cell in the
    /// response. The glob starts with the path of the site without its trailing slash, or
    /// with <c>*</c> when that path holds a character outside <c>A-Z a-z 0-9 _ . / -</c>:
    /// the path never brings a quote or a shell character into the line.
    /// </summary>
    /// <param name="site">The site of the profile.</param>
    /// <param name="screen">The screen id.</param>
    /// <returns>The three route lines.</returns>
    /// <exception cref="ArgumentException">The screen is not a screen id.</exception>
    public static IReadOnlyList<string> Routes(Uri site, string screen)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(screen);

        if (!ScreenAddress.IsScreenId(screen))
        {
            throw new ArgumentException("not a screen id", nameof(screen));
        }

        string path = site.AbsolutePath;
        string root = path.EndsWith('/') ? path[..^1] : path;
        if (!IsSafePath(root))
        {
            root = "*";
        }

        return
        [
            "net '" + root + "/ui/screen/" + screen + "': the POST of a load or a save (a tab click sends none)",
            "net field: fieldStates.<View>[i].fieldState.value; fieldStates.<View>[i].fieldName names i; "
                + "a lookup: .value.id, .value.text",
            "net cell: controlsData.<View>.rows[r].cells.<Field>.value (r from 0; a lookup: .value.id; "
                + "past the last row: missing)",
        ];
    }

    /// <summary>
    /// Tells whether a view or field name may reach an answer.
    /// </summary>
    /// <param name="text">The name to check.</param>
    /// <returns>True when the name is safe.</returns>
    public static bool IsSafeName(string? text) => text is not null && SafeNamePattern.IsMatch(text);

    // The views of the screen, in the order of the wrapper, with the number of the fields
    // the map shows for each.
    private static List<(string View, int Count)> Views(ScreenWrapper wrapper)
    {
        List<(string View, int Count)> views = [];
        Dictionary<string, int> index = [with(StringComparer.Ordinal)];
        foreach (WrapperContainer container in wrapper.Containers)
        {
            foreach (WrapperField field in container.Fields)
            {
                if (!IsShown(field) || ViewName(container, field) is not { } view)
                {
                    continue;
                }

                if (index.TryGetValue(view, out int at))
                {
                    views[at] = (view, views[at].Count + 1);
                }
                else
                {
                    index[view] = views.Count;
                    views.Add((view, 1));
                }
            }
        }

        return views;
    }

    // The view a field is listed under: the view of its container, else the view the
    // field itself names — a header container from the site has no graph view of its
    // own, and its fields reach the layer through their view name. Null when neither
    // name is safe.
    private static string? ViewName(WrapperContainer container, WrapperField field)
    {
        if (IsSafeName(container.GraphView))
        {
            return container.GraphView;
        }

        return IsSafeName(field.ViewName) ? field.ViewName : null;
    }

    // The name act takes for an action: its action name, else its id; null when neither is safe.
    private static string? ActName(WrapperAction action)
    {
        if (ScreenAddress.IsSafeActionName(action.ActionName))
        {
            return action.ActionName;
        }

        return ScreenAddress.IsSafeId(action.Id) ? action.Id : null;
    }

    // A path a route glob may start with: letters, digits and _ . / - only.
    private static bool IsSafePath(string path)
    {
        foreach (char c in path)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '/' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    // A field the map shows: a safe name and a safe id.
    private static bool IsShown(WrapperField field) =>
        IsSafeName(field.FieldName) && ScreenAddress.IsSafeId(field.Id);

    // The pattern ends with \z: a $ would let a trailing line feed through.
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,127}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex SafeNamePattern { get; }
}
