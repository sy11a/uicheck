using System.Text.Json;

namespace Uicheck.Acuui;

/// <summary>
/// The wrapper of a screen of the stand: its containers, fields and actions. The
/// response is untrusted: an element whose id is not safe counts as
/// missing, so only safe ids ever reach a selector or an answer.
/// </summary>
internal sealed class ScreenWrapper
{
    private ScreenWrapper(IReadOnlyList<WrapperContainer> containers, IReadOnlyList<WrapperAction> actions)
    {
        Containers = containers;
        Actions = actions;
    }

    /// <summary>
    /// The containers of the screen.
    /// </summary>
    public IReadOnlyList<WrapperContainer> Containers { get; }

    /// <summary>
    /// The actions of the screen.
    /// </summary>
    public IReadOnlyList<WrapperAction> Actions { get; }

    /// <summary>
    /// Parses the wrappers response; unknown keys are ignored and missing keys are empty.
    /// </summary>
    /// <param name="json">The body of the response.</param>
    /// <returns>The wrapper, or null when the body is not a JSON object with an array of containers.</returns>
    public static ScreenWrapper? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            // An object without an array of containers is an error or a stranger, not a wrapper.
            if (root.ValueKind is not JsonValueKind.Object
                || !root.TryGetProperty("containers", out JsonElement list)
                || list.ValueKind is not JsonValueKind.Array)
            {
                return null;
            }

            List<WrapperContainer> containers = [];
            foreach (JsonElement item in Items(root, "containers"))
            {
                List<WrapperField> fields = [];
                foreach (JsonElement field in Items(item, "fields"))
                {
                    fields.Add(new(
                        Text(field, "id"),
                        Text(field, "fieldName"),
                        Text(field, "viewName"),
                        Text(field, "displayName")));
                }

                bool collection = item.TryGetProperty("isCollection", out JsonElement flag)
                    && flag.ValueKind is JsonValueKind.True;
                containers.Add(new(
                    Text(item, "id"),
                    Text(item, "graphView"),
                    Text(item, "controlType"),
                    collection,
                    fields));
            }

            return new(containers, ReadActions(root));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The field of a view: a field with the name in a container of the view, or a field
    /// that names the view itself.
    /// </summary>
    /// <param name="view">The name of the view.</param>
    /// <param name="name">The name of the field.</param>
    /// <returns>The field, or null when there is no safe one.</returns>
    public WrapperField? Field(string view, string name)
    {
        foreach (WrapperContainer container in Containers)
        {
            bool viewOfContainer = string.Equals(container.GraphView, view, StringComparison.Ordinal);
            foreach (WrapperField field in container.Fields)
            {
                if (!string.Equals(field.FieldName, name, StringComparison.Ordinal)
                    || !ScreenAddress.IsSafeId(field.Id))
                {
                    continue;
                }

                if (viewOfContainer || string.Equals(field.ViewName, view, StringComparison.Ordinal))
                {
                    return field;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The grid of a view.
    /// </summary>
    /// <param name="view">The name of the view.</param>
    /// <returns>The grid, or null when there is no safe one.</returns>
    public WrapperContainer? Grid(string view)
    {
        foreach (WrapperContainer container in Containers)
        {
            if (container.IsCollection
                && string.Equals(container.GraphView, view, StringComparison.Ordinal)
                && ScreenAddress.IsSafeId(container.Id))
            {
                return container;
            }
        }

        return null;
    }

    /// <summary>
    /// The column of a grid: a field of the grid with the name.
    /// </summary>
    /// <param name="grid">The grid.</param>
    /// <param name="name">The name of the field.</param>
    /// <returns>The column, or null when there is no safe one.</returns>
    public static WrapperField? Column(WrapperContainer grid, string name)
    {
        ArgumentNullException.ThrowIfNull(grid);
        foreach (WrapperField field in grid.Fields)
        {
            if (string.Equals(field.FieldName, name, StringComparison.Ordinal)
                && ScreenAddress.IsSafeId(field.Id))
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>
    /// The action of a word: by action name, else by display name, else by id; the names
    /// ignore the case and match whole (<c>save</c> is Save, never Save &amp; Close). Only an
    /// action the layer can address counts: a safe action name or a safe id.
    /// </summary>
    /// <param name="word">The word the agent typed.</param>
    /// <returns>The action, or null when there is no safe one.</returns>
    public WrapperAction? Action(string word)
    {
        foreach (WrapperAction action in Actions)
        {
            if (string.Equals(action.ActionName, word, StringComparison.OrdinalIgnoreCase) && IsAddressable(action))
            {
                return action;
            }
        }

        foreach (WrapperAction action in Actions)
        {
            if (string.Equals(action.DisplayName, word, StringComparison.OrdinalIgnoreCase) && IsAddressable(action))
            {
                return action;
            }
        }

        foreach (WrapperAction action in Actions)
        {
            if (string.Equals(action.Id, word, StringComparison.Ordinal) && IsAddressable(action))
            {
                return action;
            }
        }

        return null;
    }

    /// <summary>
    /// Tells whether an action can reach a selector: its action name or its id is safe.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>True when the layer can address the action.</returns>
    public static bool IsAddressable(WrapperAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ScreenAddress.IsSafeActionName(action.ActionName) || ScreenAddress.IsSafeId(action.Id);
    }

    // The actions of the wrapper: the toolbar actions of the screen are in allActions,
    // actions holds the ones outside the screen (and all of them in a smaller wrapper). An
    // id is kept once.
    private static List<WrapperAction> ReadActions(JsonElement root)
    {
        List<WrapperAction> actions = [];
        HashSet<string> seen = [with(StringComparer.Ordinal)];
        foreach (JsonElement item in Items(root, "allActions").Concat(Items(root, "actions")))
        {
            string? id = Text(item, "id");
            if (id is not null && !seen.Add(id))
            {
                continue;
            }

            actions.Add(new(id, Text(item, "actionName"), Text(item, "displayName"), Text(item, "parentActionName")));
        }

        return actions;
    }

    // The items of an array property; a missing or wrong-typed property is empty.
    private static IEnumerable<JsonElement> Items(JsonElement element, string name)
    {
        if (element.ValueKind is not JsonValueKind.Object
            || !element.TryGetProperty(name, out JsonElement array)
            || array.ValueKind is not JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind is JsonValueKind.Object)
            {
                yield return item;
            }
        }
    }

    // The text of a string property; a missing or wrong-typed property is null.
    private static string? Text(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String
            ? value.GetString()
            : null;
    }
}
