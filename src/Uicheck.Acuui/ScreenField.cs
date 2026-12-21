using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// The value element of a field of a screen. The id of a field in the wrapper
/// names the element of the control, and on a Modern UI screen that is a wrapper around the
/// element that holds the value (<c>qp-selector</c>, <c>qp-check-box</c>, a date editor): the
/// value is in the one form control inside it, an <c>input</c> (not a hidden one), a
/// <c>select</c> or a <c>textarea</c>; a selector shows its displayed value there
/// (<c>UPSGROUND - UPS Ground</c>). An element of the id that is a form control itself is
/// the value element. The layer never guesses: a field with more than one shown form
/// control, or none, is said so. The page is untrusted: the scripts only read it, and their
/// answers are JSON the layer parses with caps.
/// </summary>
internal static class ScreenField
{
    // The form controls that hold a value.
    private const string ValueSelector = ":is(input:not([type=\"hidden\"]), select, textarea)";

    // The largest JSON a script of the layer may give back.
    private const int MaxJson = 64 * 1024;

    // The number of fields a find looks at by their labels.
    private const int MaxLabeled = 50;

    // The number of labels of the page a find reads, and the length of the text of one.
    private const int MaxPageLabels = 200;
    private const int MaxLabelText = 200;

    // The time the snapshot of one value element may take.
    private const float SnapshotTimeoutMilliseconds = 2000;

    // The time the page may take to count an element whose snapshot ran out of time.
    private static readonly TimeSpan _countLook = TimeSpan.FromSeconds(2);

    // The value element of an element: the element itself when it is a form control, else
    // the one form control in it, else the one shown of more; with the count of the shown
    // ones when there is no single one. The one form control of a field counts as shown
    // when the field is: a selector that is not edited shows its value as text over it.
    private const string Helpers = """
        const V = 'input:not([type="hidden"]), select, textarea';
        const vis = e => typeof e.checkVisibility === 'function' ? e.checkVisibility() : e.getClientRects().length > 0;
        const value = e => {
          if (!e) {
            return { s: 'missing' };
          }
          if (e.matches(V)) {
            return { s: 'self', v: vis(e) };
          }
          const all = [...e.querySelectorAll(V)];
          if (all.length === 0) {
            return { s: 'none', v: vis(e) };
          }
          if (all.length === 1) {
            return { s: 'one', i: 0, v: vis(all[0]) || vis(e) };
          }
          const shown = all.filter(vis);
          if (shown.length === 1) {
            return { s: 'one', i: all.indexOf(shown[0]), v: true };
          }
          return { s: 'many', n: shown.length > 0 ? shown.length : all.length, v: shown.length > 0 };
        };
        """;

    // The value element of the first element of a selector.
    private const string ValueScript = "(selector) => { HELPERS return JSON.stringify(value(document.querySelector(selector))); }";

    // The message of an element: the tooltip the page itself names for it, the title of the
    // element, else the text of the first element its aria-describedby names that has any,
    // and whether the element says that its value is invalid. The element and, when it wraps
    // one, the form control in it are both read: the message may ride either.
    private const string MessageScript = """
        (element) => {
          const clean = t => (t || '').replace(/\s+/g, ' ').trim().slice(0, 512);
          const text = e => {
            const t = clean(e.getAttribute('title'));
            if (t) {
              return t;
            }
            const ids = (e.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean);
            for (const id of ids) {
              const d = document.getElementById(id);
              if (d) {
                const x = clean(d.textContent);
                if (x) {
                  return x;
                }
              }
            }
            return null;
          };
          const V = 'input:not([type="hidden"]), select, textarea';
          const inner = element.matches(V) ? null : element.querySelector(V);
          const t = text(element) || (inner ? text(inner) : null);
          const i = element.getAttribute('aria-invalid') === 'true' || (inner ? inner.getAttribute('aria-invalid') === 'true' : false);
          return JSON.stringify({ t, i });
        }
        """;

    // The most characters of the text of a message: the rest is cut, as the text of the page is.
    private const int MaxMessageChars = 512;

    // The value elements of the elements of ids, in their order.
    private const string ValuesScript = "(ids) => { HELPERS return JSON.stringify(ids.map(id => value(document.getElementById(id)))); }";

    // The place of the column of a field in a grid: the header th of the grid's own header
    // table whose key is the field name (exact, else in any case), counted among the cells
    // of its row. Only the grid's own tables count, not those of a grid inside it: the grid
    // and the container of a screen tell a grid of a grid apart, as rows of the candidates
    // table. A header row with no th[key] at all names no columns: the grid is flat
    // (td[data-field]). A row the table carries for no build reads as a page that shows none
    // of its markers, and the grid reads as a flat or a pending one.
    private const string ColumnScriptTemplate = """
        ({ id, field }) => {
          MARKERS
          const g = document.getElementById(id);
          if (!g) {
            return JSON.stringify({ s: 'missing' });
          }
          const isBox = BOX ? g.matches(BOX) : false;
          const own = e => !isBox || e.closest(BOX) === g;
          const head = HEAD ? [...g.querySelectorAll(HEAD)].find(own) : undefined;
          if (!head) {
            const content = CONTENT ? [...g.querySelectorAll(CONTENT)].some(own) : false;
            return JSON.stringify({ s: content ? 'pending' : 'flat' });
          }
          const all = CELL ? [...head.querySelectorAll(':scope > thead > tr > ' + CELL)] : [];
          if (all.length === 0) {
            return JSON.stringify({ s: 'flat' });
          }
          let th = all.find(t => t.getAttribute('key') === field);
          if (!th) {
            const low = field.toLowerCase();
            th = all.find(t => (t.getAttribute('key') || '').toLowerCase() === low);
          }
          if (!th) {
            return JSON.stringify({ s: 'hidden', b: isBox });
          }
          return JSON.stringify({ s: 'ok', p: [...th.parentElement.children].indexOf(th) + 1, b: isBox });
        }
        """;

    // The script of the column of a grid, out of the candidates of the read.
    private static string ColumnScript(CandidatesTable table)
    {
        string? grid = table.Selector(Candidates.Grids, Candidates.GridElement);
        string? screenContainer = table.Selector(Candidates.ScreenReady, Candidates.ScreenContainer);
        return ColumnScriptTemplate.Replace("MARKERS",
            "const BOX = " + CandidatesTable.Literal(CandidatesTable.AnyOf(grid, screenContainer))
            + ";\n  const HEAD = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.HeaderTable))
            + ";\n  const CONTENT = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.ContentTable))
            + ";\n  const CELL = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.HeaderCell))
            + ";",
            StringComparison.Ordinal);
    }

    // The labels of the page whose text holds the text of a find, with the id their for
    // names: a Modern UI field ties its label to the id of the control, which is not a form
    // control, so the label gives the value element no name.
    private const string LabelsScript = """
        ({ text, max }) => {
          const want = text.toLowerCase();
          const out = [];
          for (const l of document.querySelectorAll('label[for]')) {
            const n = (l.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 200);
            if (n && n.toLowerCase().includes(want)) {
              out.push({ f: l.getAttribute('for'), n });
              if (out.length >= max) {
                break;
              }
            }
          }
          return JSON.stringify(out);
        }
        """;

    // The field of a view: View.Field, by its id, else by its label. The id names the
    // element of the control: the value is read and written in the value element of it;
    // a shot shows the field as it is. On the read of the message of the field the answer
    // is the message itself, and no element comes out of the address.
    public static async Task<AddressResolution> FieldAsync(
        IFrame frame,
        string command,
        string text,
        string view,
        string name,
        bool message,
        ScreenWrapper wrapper,
        CancellationToken cancellationToken)
    {
        WrapperField? field = wrapper.Field(view, name);
        if (field?.Id is not { } id)
        {
            return UnknownField(text);
        }

        string concrete = "#" + id;
        ILocator locator = frame.Locator(concrete);
        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        if (message)
        {
            // The read of the message takes the same way to the element the plain value read
            // takes: the element of the id, else the element the label of the field names;
            // an element that names nothing is answered as the plain read answers it, never
            // with a none of its own.
            if (count > 0)
            {
                return await MessageAsync(command, text, locator, string.Empty, cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrEmpty(field.DisplayName))
            {
                ILocator label = frame.GetByLabel(field.DisplayName, new() { Exact = true });
                int labelCount = await PageCall.BoundAsync(label.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
                if (labelCount > 0)
                {
                    return await MessageAsync(command, text, label, string.Empty, cancellationToken).ConfigureAwait(false);
                }
            }

            return AcuuiLayer.Failure("not found: " + text, ExitCode.CheckFalse);
        }

        if (count is 0 && !string.IsNullOrEmpty(field.DisplayName))
        {
            ILocator label = frame.GetByLabel(field.DisplayName, new() { Exact = true });
            int labelCount = await PageCall.BoundAsync(label.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
            if (labelCount > 0)
            {
                // The name is page text: the answer shows it quoted; the locator keeps the raw name.
                return AcuuiLayer.Ok(label, text, "internal:label=" + PageText.Quote(field.DisplayName), labelCount);
            }
        }

        if (string.Equals(command, "shot", StringComparison.Ordinal))
        {
            // No element yet: the id address stays, and the wait of the command answers.
            return AcuuiLayer.Ok(locator, text, concrete, count);
        }

        return await ResolveAsync(frame, command, text, concrete, cell: false, string.Empty, cancellationToken)
            .ConfigureAwait(false);
    }

    // The cell of a row of a grid: View[row].Field. A cell with a form control in it (an
    // open editor, a check box) is read and written there; else the cell shows its value.
    // On the read of the message of the cell the answer is the message itself.
    public static async Task<AddressResolution> CellAsync(
        IFrame frame,
        string command,
        string text,
        string view,
        int row,
        string name,
        bool message,
        ScreenWrapper wrapper,
        Candidates candidates,
        CancellationToken cancellationToken)
    {
        WrapperContainer? grid = wrapper.Grid(view);
        WrapperField? column = grid is null ? null : ScreenWrapper.Column(grid, name);
        if (grid?.Id is not { } gridId || column?.Id is not { } columnId)
        {
            return UnknownField(text);
        }

        // The id of a column names its editor (grid-Lines_Memo_editor); the header of the
        // Modern UI grid holds the field name in its key.
        CandidatesTable table = candidates.Load(frame.Page);
        GridColumn place = await ColumnAsync(frame, table, gridId, column.FieldName ?? name, cancellationToken)
            .ConfigureAwait(false);
        string index = row.ToString(CultureInfo.InvariantCulture);
        string notes = table.Notes(
            (Candidates.Grids, Candidates.GridElement),
            (Candidates.ScreenReady, Candidates.ScreenContainer),
            (Candidates.Grids, Candidates.HeaderTable),
            (Candidates.Grids, Candidates.ContentTable),
            (Candidates.Grids, Candidates.HeaderCell),
            (Candidates.Grids, Candidates.DataRow));
        if (place.State is "hidden")
        {
            return AcuuiLayer.Failure("column not shown: " + text + notes, ExitCode.CheckFalse);
        }

        bool shot = string.Equals(command, "shot", StringComparison.Ordinal);
        if (place.State is "missing" or "pending" && !shot)
        {
            return AcuuiLayer.Failure("not found: " + text + notes, ExitCode.CheckFalse);
        }

        string? concrete = place.State is "ok"
            ? CellOfPlace(table, gridId, place, row)
            : FlatCell(gridId, columnId, index);
        if (concrete is null)
        {
            // The table or the data row of the place is a row the table carries for no build:
            // the cell of the place is named by no selector, and the address names nothing, as
            // a cell of a table the page does not show.
            return AcuuiLayer.Failure("not found: " + text + notes, ExitCode.CheckFalse);
        }

        if (message)
        {
            return await MessageAsync(command, text, frame.Locator(concrete), notes, cancellationToken).ConfigureAwait(false);
        }

        if (shot)
        {
            ILocator locator = frame.Locator(concrete);
            int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
            return AcuuiLayer.Ok(locator, text, concrete, count);
        }

        return await ResolveAsync(frame, command, text, concrete, cell: true, notes, cancellationToken)
            .ConfigureAwait(false);
    }

    // The selector of the cell of a place in the grid of the Modern UI: the content table of
    // the grid itself, not of a grid inside it; the row by its 0-based data-index (buffer rows
    // have none), the cell at the place of the header of the column. Null when the table carries
    // no content table or no data row for the build of the page.
    private static string? CellOfPlace(CandidatesTable candidates, string gridId, GridColumn place, int row)
    {
        string? content = candidates.Selector(Candidates.Grids, Candidates.ContentTable);
        string? at = RowPlace(candidates.Selector(Candidates.Grids, Candidates.DataRow), (row - 1).ToString(CultureInfo.InvariantCulture));
        if (content is null || at is null)
        {
            return null;
        }

        string? box = CandidatesTable.AnyOf(
            candidates.Selector(Candidates.Grids, Candidates.GridElement),
            candidates.Selector(Candidates.ScreenReady, Candidates.ScreenContainer));
        string table = place.Box && box is not null
            ? "#" + gridId + " " + content + ":not(#" + gridId + " :is(" + box + ") table)"
            : "#" + gridId + " " + content;
        return table + " > tbody > " + at + " > td:nth-child(" + place.Position.ToString(CultureInfo.InvariantCulture) + ")";
    }

    // The selector of the cell of a flat grid, by the id of its column.
    private static string FlatCell(string gridId, string columnId, string index) =>
        "#" + gridId + " tbody tr:nth-child(" + index + ") td[data-field=\"" + columnId + "\"]";

    // The place of the column of a field in a grid. A Modern UI grid has a
    // header table of its own: one th per shown column, the field name in its key, after an
    // optional row selector; the cells of a row follow the same order. A grid without a
    // header table, or whose own header row has no th[key], names its cells by data-field (flat). A grid that is not on the page yet,
    // or has its content table but not its header yet, is pending and waited for.
    private static async Task<GridColumn> ColumnAsync(
        IFrame frame,
        CandidatesTable table,
        string gridId,
        string field,
        CancellationToken cancellationToken)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GridColumn? place = await ReadColumnAsync(frame, table, gridId, field, cancellationToken).ConfigureAwait(false);
            if (place is null)
            {
                // The script failed or gave no answer the layer reads: the selector of the flat grid stays, and the wait
                // of the command answers.
                return new("flat", 0, Box: false);
            }

            if (place.State is not ("missing" or "pending")
                || TimeProvider.System.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                return place;
            }

            await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // The place of the column of a field in a grid as the page shows it now; null when the
    // script failed or the answer is not one; a page that does not answer in time throws the
    // timeout of the command.
    private static async Task<GridColumn?> ReadColumnAsync(
        IFrame frame,
        CandidatesTable table,
        string gridId,
        string field,
        CancellationToken cancellationToken)
    {
        using JsonDocument? document = await RunAsync(frame, ColumnScript(table), new { id = gridId, field }, cancellationToken)
            .ConfigureAwait(false);
        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } item
            || !item.TryGetProperty("s", out JsonElement state)
            || state.ValueKind is not JsonValueKind.String
            || state.GetString() is not { } known
            || known is not ("missing" or "pending" or "flat" or "hidden" or "ok"))
        {
            return null;
        }

        int position = Number(item, "p");
        if (known is "ok" && position < 1)
        {
            return null;
        }

        bool box = item.TryGetProperty("b", out JsonElement flag) && flag.ValueKind is JsonValueKind.True;
        return new(known, position, box);
    }

    // The answer of the caller: the screen has no such field.
    private static AddressResolution UnknownField(string text) =>
        AcuuiLayer.Failure("unknown field: " + text, ExitCode.CheckFalse);

    /// <summary>
    /// The address of the value element of a field or a cell: the element of the selector
    /// when it is a form control, else the one form control in it. The element is waited
    /// for as the core waits for an element; a field without a form control is waited for
    /// as well when the command reads or writes a value.
    /// </summary>
    /// <param name="frame">The frame of the screen: its document holds the field or the cell.</param>
    /// <param name="command">The name of the command that asks for the address.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="concrete">The selector of the element of the field or the cell: a CSS selector of safe ids.</param>
    /// <param name="cell">True for the cell of a grid: a cell without a form control is its own value (the text it shows).</param>
    /// <param name="notes">The notes of the candidates of the read that had no row for the build, empty when every row holds.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The address, or the answer of the caller.</returns>
    public static async Task<AddressResolution> ResolveAsync(
        IFrame frame,
        string command,
        string text,
        string concrete,
        bool cell,
        string notes,
        CancellationToken cancellationToken)
    {
        bool needsValue = command is "get" or "set";
        long start = TimeProvider.System.GetTimestamp();
        ValueElement? element;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            element = await ValueAsync(frame, concrete, cancellationToken).ConfigureAwait(false);
            bool waiting = element is { State: "missing" } || (element is { State: "none" } && needsValue && !cell);
            if (!waiting || TimeProvider.System.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                break;
            }

            await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }

        ILocator own = frame.Locator(concrete);
        switch (element)
        {
            case null:
                // The script failed or gave no answer the layer reads: the element of the selector stays, and the wait of
                // the command answers.
                return AcuuiLayer.Ok(own, text, concrete, await PageCall.BoundAsync(own.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false));
            case { State: "missing" }:
                return AcuuiLayer.Failure("not found: " + text + notes, ExitCode.CheckFalse);
            case { State: "self" }:
                return AcuuiLayer.Ok(own, text, concrete, await PageCall.BoundAsync(own.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false));
            case { State: "one" }:
                {
                    string inner = Inner(concrete, element.Index);
                    return AcuuiLayer.Ok(frame.Locator(inner), text, inner, 1);
                }

            case { State: "many" }:
                return AcuuiLayer.Failure(
                    element.Count.ToString(CultureInfo.InvariantCulture) + " value elements in " + text + " (ambiguous)",
                    ExitCode.Usage);
            default:
                {
                    // No form control: a cell shows its value as text, and a command that does not
                    // read or write a value works on the field as it is.
                    if (cell || !needsValue)
                    {
                        return AcuuiLayer.Ok(own, text, concrete, await PageCall.BoundAsync(own.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false));
                    }

                    return AcuuiLayer.Failure("no value element in " + text + notes, ExitCode.CheckFalse);
                }
        }
    }

    /// <summary>
    /// The fields of the wrapper whose label (its display name in the wrapper, else the label
    /// of the page tied to its id) holds the text and whose value element the page
    /// shows without a name that holds it: the page does not tie the label to the element,
    /// so the snapshot of the page does not find it. Each one by its <c>View.Field</c>
    /// address; the columns of the grids are not fields of the form.
    /// </summary>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="text">The text of the find.</param>
    /// <param name="wrapper">The wrapper of the screen.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The labeled fields, in the order of the wrapper.</returns>
    public static async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(
        IFrame frame,
        string text,
        ScreenWrapper wrapper,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string> pageLabels = await PageLabelsAsync(frame, text, cancellationToken).ConfigureAwait(false);
        List<(string Id, string Label, string Address)> candidates = LabeledCandidates(text, wrapper, pageLabels);
        if (candidates.Count is 0)
        {
            return [];
        }

        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ValueElement?> elements = await ValuesAsync(frame, [.. candidates.Select(c => c.Id)], cancellationToken)
            .ConfigureAwait(false);
        List<LabeledMatch> found = [];
        for (int index = 0; index < candidates.Count && index < elements.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (string id, string label, string address) = candidates[index];
            string? selector = elements[index] switch
            {
                { State: "self", Visible: true } => "#" + id,
                { State: "one", Visible: true } element => Inner("#" + id, element.Index),
                _ => null,
            };
            if (selector is not null && !await NamedAsync(frame, selector, text, cancellationToken).ConfigureAwait(false))
            {
                found.Add(new(label, address));
            }
        }

        return found;
    }

    // The fields of the wrapper whose label holds the text, once each: a safe id, and an
    // address of the layer that names this field. The label is the display name of the
    // wrapper, else the label of the page whose for names the id of the field.
    private static List<(string Id, string Label, string Address)> LabeledCandidates(
        string text,
        ScreenWrapper wrapper,
        IReadOnlyDictionary<string, string> pageLabels)
    {
        List<(string Id, string Label, string Address)> candidates = [];
        HashSet<string> ids = [with(StringComparer.Ordinal)];
        foreach (WrapperContainer container in wrapper.Containers)
        {
            // A grid names its columns, not fields of the form: a cell has a row address.
            if (container.IsCollection)
            {
                continue;
            }

            foreach (WrapperField field in container.Fields)
            {
                if (field is not { Id: { } id, FieldName: { } name } || !ScreenAddress.IsSafeId(id))
                {
                    continue;
                }

                string? label = field.DisplayName is { } display && display.Contains(text, StringComparison.OrdinalIgnoreCase)
                    ? display
                    : pageLabels.GetValueOrDefault(id);
                if (label is null
                    || AddressOf(wrapper, id, name, container.GraphView, field.ViewName) is not { } address
                    || !ids.Add(id))
                {
                    continue;
                }

                candidates.Add((id, label, address));
                if (candidates.Count >= MaxLabeled)
                {
                    return candidates;
                }
            }
        }

        return candidates;
    }

    // The View.Field address that names the field of an id: by the view of its container,
    // else by the view of the field; null when neither names this field.
    private static string? AddressOf(ScreenWrapper wrapper, string id, string name, string? view, string? fieldView)
    {
        foreach (string? candidate in new[] { view, fieldView })
        {
            if (candidate is null)
            {
                continue;
            }

            string address = candidate + "." + name;
            if (ScreenAddress.Parse(address) is { Row: null, Field: not null }
                && wrapper.Field(candidate, name)?.Id == id)
            {
                return address;
            }
        }

        return null;
    }

    // The labels of the page that hold the text, by the id their for names: only safe ids,
    // the first label of an id.
    private static async Task<IReadOnlyDictionary<string, string>> PageLabelsAsync(
        IFrame frame,
        string text,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> labels = [with(StringComparer.Ordinal)];
        using JsonDocument? document = await RunAsync(frame, LabelsScript, new { text, max = MaxPageLabels }, cancellationToken)
            .ConfigureAwait(false);
        foreach (JsonElement item in ScriptAnswer.Items(document, MaxPageLabels))
        {
            if (item.ValueKind is JsonValueKind.Object
                && item.TryGetProperty("f", out JsonElement target)
                && target.ValueKind is JsonValueKind.String
                && target.GetString() is { } id
                && ScreenAddress.IsSafeId(id)
                && item.TryGetProperty("n", out JsonElement name)
                && name.ValueKind is JsonValueKind.String
                && name.GetString() is { Length: > 0 and <= MaxLabelText } label
                && label.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                _ = labels.TryAdd(id, label);
            }
        }

        return labels;
    }

    // Tells whether the element of a selector has an accessible name that holds the text:
    // then the snapshot of the page finds it, and the core names it. An element the
    // snapshot cannot read counts as named: it is not added. A snapshot that ran out of time is
    // checked by a short count, as the wait of an element is: a page that does not answer it is
    // the command's timeout, never a field left out; a page that answers counts the element as
    // named, whether it went (re-rendered or detached) or is there with no snapshot in time.
    private static async Task<bool> NamedAsync(IFrame frame, string selector, string text, CancellationToken cancellationToken)
    {
        ILocator locator = frame.Locator(selector);
        string snapshot;
        try
        {
            snapshot = await locator
                .AriaSnapshotAsync(new() { Timeout = SnapshotTimeoutMilliseconds })
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            return true;
        }
        catch (TimeoutException)
        {
            _ = await PageCall.BoundAsync(locator.CountAsync(), _countLook, cancellationToken).ConfigureAwait(false);
            return true;
        }

        IReadOnlyList<SnapshotLine> lines = Snapshot.Parse(snapshot ?? string.Empty);
        return lines.Count > 0
            && lines[0].Name is { } name
            && name.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    // The selector of the form control of a field: the first element of the selector of the
    // field, then the form control at its place among the ones in it.
    private static string Inner(string concrete, int index) =>
        concrete + " >> nth=0 >> " + ValueSelector + " >> nth=" + index.ToString(CultureInfo.InvariantCulture);

    // The row of a place in the table of a grid: the row of the candidates with the 0-based
    // place in the attribute it names, the value between its brackets. Null when the table
    // carries no row for the build: the reader refuses a data row of another shape, one that
    // does not end in ] or whose last attribute carries a value, at the line it is on, so the
    // read writes the place of the row into the row the table carries.
    private static string? RowPlace(string? row, string index) =>
        row is null ? null : row[..^1] + "=\"" + index + "\"]";

    // The answer of the read of the message of a field or a cell: the direct answer of the
    // layer, for it answers the get without an element. The word is the kind of the message
    // and the text of it, quoted: an error when the element says that its value is invalid
    // (aria-invalid), a warning when it carries a message without that, and none when it
    // carries none. An element that names nothing is answered as the plain value read of the
    // address answers, the not-found failure it gives after its wait, never a none. A message
    // is a read: it answers the get alone, and no other command takes the address.
    private static async Task<AddressResolution> MessageAsync(
        string command,
        string text,
        ILocator locator,
        string notes,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(command, "get", StringComparison.Ordinal))
        {
            return AcuuiLayer.Failure("@message is a read: it answers get only: " + text, ExitCode.Usage);
        }

        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        if (count is 0)
        {
            return AcuuiLayer.Failure("not found: " + text + notes, ExitCode.CheckFalse);
        }

        FieldMessage? message = await ReadMessageAsync(locator, cancellationToken).ConfigureAwait(false);
        string word = message switch
        {
            null or { Text: null } => "none",
            { Text: { } body, Invalid: true } => "error " + PageText.Quote(body, MaxMessageChars),
            { Text: { } body } => "warning " + PageText.Quote(body, MaxMessageChars),
        };
        return new() { Direct = new Answer(word, ExitCode.Ok) };
    }

    // The message of the first element of a locator; null when the script failed or its
    // answer is not one. A page that does not answer in time throws the timeout of the
    // command.
    private static async Task<FieldMessage?> ReadMessageAsync(
        ILocator locator,
        CancellationToken cancellationToken)
    {
        string? json;
        try
        {
            json = await PageCall
                .BoundAsync(
                    locator.EvaluateAsync<string?>(MessageScript),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            // A script that failed has no answer; a page that did not answer in time is the
            // command's timeout, never a miss.
            return null;
        }

        if (string.IsNullOrEmpty(json) || json.Length > MaxJson)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind is not JsonValueKind.Object || !root.TryGetProperty("i", out JsonElement invalid))
            {
                return null;
            }

            bool error = invalid.ValueKind is JsonValueKind.True;
            string? text = root.TryGetProperty("t", out JsonElement value) && value.ValueKind is JsonValueKind.String
                ? value.GetString()
                : null;
            return new(text, error);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The value element of the first element of a selector; null when the script failed or its
    // answer is not one. A page that does not answer in time throws the timeout of the command.
    private static async Task<ValueElement?> ValueAsync(IFrame frame, string selector, CancellationToken cancellationToken)
    {
        using JsonDocument? document = await RunAsync(frame, ValueScript, selector, cancellationToken).ConfigureAwait(false);
        return document is null ? null : Read(document.RootElement);
    }

    // The value elements of the elements of ids, in their order; empty when the script failed. A
    // page that does not answer in time throws the timeout of the command.
    private static async Task<IReadOnlyList<ValueElement?>> ValuesAsync(
        IFrame frame,
        string[] ids,
        CancellationToken cancellationToken)
    {
        using JsonDocument? document = await RunAsync(frame, ValuesScript, ids, cancellationToken).ConfigureAwait(false);
        return [.. ScriptAnswer.Items(document, ids.Length).Select(item => Read(item))];
    }

    // The value element of an answer of a script; null when the answer is not one.
    private static ValueElement? Read(JsonElement item)
    {
        if (item.ValueKind is not JsonValueKind.Object
            || !item.TryGetProperty("s", out JsonElement state)
            || state.ValueKind is not JsonValueKind.String
            || state.GetString() is not { } known
            || known is not ("missing" or "self" or "one" or "many" or "none"))
        {
            return null;
        }

        int index = Number(item, "i");
        int count = Number(item, "n");
        if ((known is "one" && index < 0) || (known is "many" && count < 2))
        {
            return null;
        }

        bool visible = item.TryGetProperty("v", out JsonElement flag) && flag.ValueKind is JsonValueKind.True;
        return new(known, index, count, visible);
    }

    // A whole number of an answer that is not negative; -1 otherwise.
    private static int Number(JsonElement item, string name)
    {
        return item.TryGetProperty(name, out JsonElement value)
            && value.ValueKind is JsonValueKind.Number
            && value.TryGetInt32(out int number)
            && number >= 0
                ? number
                : -1;
    }

    // Runs a script of the layer and parses its JSON; null when the script failed, the answer
    // is too long, or it is not JSON. A page that does not answer in time throws the timeout.
    private static async Task<JsonDocument?> RunAsync(IFrame frame, string script, object arg, CancellationToken cancellationToken)
    {
        string? json;
        try
        {
            json = await PageCall
                .BoundAsync(
                    frame.EvaluateAsync<string?>(script.Replace("HELPERS", Helpers, StringComparison.Ordinal), arg),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            // A script that failed has no answer; a page that did not answer in time is the
            // command's timeout, never a miss.
            return null;
        }

        if (string.IsNullOrEmpty(json) || json.Length > MaxJson)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The state of the control wrapper of a field, read on the page: a Modern UI control
    // holds its value in a form control inside the element of the field id, and the disabled
    // or read-only state may sit on that wrapper or on a container of the control inside it,
    // not on the form control the address resolved to. The set and the act read it before
    // they work, so such a control answers at once instead of running into the timeout of
    // the driver. The page is untrusted: the scripts only read it, and their answers are
    // capped.

    /// <summary>
    /// The word of a control whose wrapper says <c>aria-disabled="true"</c>.
    /// </summary>
    internal const string Disabled = "disabled";

    /// <summary>
    /// The word of a control whose wrapper says <c>aria-readonly="true"</c>.
    /// </summary>
    internal const string ReadOnly = "read-only";

    // The most form controls of a wrapper whose containers are read, the most containers read
    // between a form control and its wrapper, the most options of a dropdown the read gives
    // back and the most characters of one option or of the quoted value.
    private const int MaxControls = 8;
    private const int MaxChain = 4;
    private const int MaxOptions = 24;
    private const int MaxOptionText = 80;

    // The state the wrapper of the element holds: the word of the wrapper of the field id
    // (the element itself when it carries the id), then the word of the containers between
    // each of its form controls and the wrapper, nearest to the control first. Empty when
    // the wrapper holds no such state; never an answer of the page's own words. The caps of
    // the read are written into it, as the column script of a grid takes its markers.
    private const string WrapperStateScriptTemplate = """
        (element, id) => {
          const word = e => e.getAttribute('aria-disabled') === 'true' ? 'disabled'
            : e.getAttribute('aria-readonly') === 'true' ? 'read-only' : null;
          let wrapper = element.getAttribute('id') === id ? element : null;
          for (let e = element.parentElement; e && wrapper === null; e = e.parentElement) {
            if (e.getAttribute('id') === id) {
              wrapper = e;
            }
          }
          if (!wrapper) {
            return '';
          }
          const own = word(wrapper);
          if (own) {
            return own;
          }
          const controls = [...wrapper.querySelectorAll('VALUE')].slice(0, CONTROLS);
          for (const c of controls) {
            let e = c.parentElement;
            for (let d = 0; e && e !== wrapper && d < CHAIN; d++, e = e.parentElement) {
              const w = word(e);
              if (w) {
                return w;
              }
            }
          }
          return '';
        }
        """;

    // The state script with the selector of the value elements and the caps written into it.
    private static readonly string _wrapperStateScript = WrapperStateScriptTemplate
        .Replace("VALUE", ValueSelector, StringComparison.Ordinal)
        .Replace("CONTROLS", MaxControls.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("CHAIN", MaxChain.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    // The options of the dropdown the wrapper of the element carries: the text of every
    // element of the role option inside the wrapper of the field id, in the order of the
    // page, each trimmed and cut. An empty array when the wrapper carries none. The caps of
    // the read are written into it.
    private const string WrapperOptionsScriptTemplate = """
        (element, id) => {
          let wrapper = element.getAttribute('id') === id ? element : null;
          for (let e = element.parentElement; e && wrapper === null; e = e.parentElement) {
            if (e.getAttribute('id') === id) {
              wrapper = e;
            }
          }
          if (!wrapper) {
            return '[]';
          }
          const options = [...wrapper.querySelectorAll('[role="option"]')].slice(0, COUNT)
            .map(o => (o.textContent || '').trim().slice(0, TEXT))
            .filter(t => t.length > 0);
          return JSON.stringify(options);
        }
        """;

    // The options script with the caps written into it.
    private static readonly string _wrapperOptionsScript = WrapperOptionsScriptTemplate
        .Replace("COUNT", MaxOptions.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("TEXT", MaxOptionText.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// The word the wrapper of a field's control holds: <see cref="Disabled"/>,
    /// <see cref="ReadOnly"/>, or null when the wrapper holds none (or the page did not
    /// answer the read: a read that failed refuses nothing, and the driver keeps its path).
    /// </summary>
    /// <param name="locator">The locator of the element the address resolved to.</param>
    /// <param name="id">The id of the field, which names the wrapper of the control.</param>
    /// <param name="cancellationToken">The token that stops the read.</param>
    /// <returns>The word of the wrapper, or null when there is none.</returns>
    public static async Task<string?> WrapperStateAsync(
        ILocator locator,
        string id,
        CancellationToken cancellationToken)
    {
        string? word = await RunStringAsync(locator, _wrapperStateScript, id, cancellationToken).ConfigureAwait(false);
        return word is Disabled or ReadOnly ? word : null;
    }

    /// <summary>
    /// The refusal of a value a dropdown does not hold: the wrapper of the field carries
    /// elements of the role option, and none of them says the value. Null when the wrapper
    /// carries no options (the control is no dropdown, or its list is not on the page yet),
    /// when the value is empty (there is nothing to match), or when an option says it.
    /// </summary>
    /// <param name="locator">The locator of the element the address resolved to.</param>
    /// <param name="id">The id of the field, which names the wrapper of the control.</param>
    /// <param name="value">The value as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the read.</param>
    /// <returns>The answer of the refusal, or null when the value may be written.</returns>
    public static async Task<Answer?> WrapperOptionRefusalAsync(
        ILocator locator,
        string id,
        string value,
        CancellationToken cancellationToken)
    {
        if (value.Trim().Length is 0)
        {
            return null;
        }

        string? json = await RunStringAsync(locator, _wrapperOptionsScript, id, cancellationToken).ConfigureAwait(false);
        List<string> options = [];
        if (json is { Length: <= MaxJson })
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind is JsonValueKind.Array)
                {
                    foreach (JsonElement item in document.RootElement.EnumerateArray())
                    {
                        if (item.ValueKind is JsonValueKind.String && item.GetString() is { Length: > 0 } option)
                        {
                            options.Add(option);
                            if (options.Count >= MaxOptions)
                            {
                                break;
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // A stranger's answer: no options are known, and the write goes on.
            }
        }

        if (options.Count is 0)
        {
            return null;
        }

        // A dropdown takes the value it shows: the match is the text of an option, whole and
        // without its case, so a value the agent spelled in another case is not refused.
        foreach (string option in options)
        {
            if (string.Equals(option, value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        // The value is one of the agent, the options are text of the page: each is quoted as
        // it may reach an answer, and the line stays on one line whatever they hold.
        string line = "no option: " + PageText.QuoteOwn(value, MaxOptionText)
            + "; options: " + string.Join(", ", options.Select(o => PageText.Quote(o, MaxOptionText)));
        return new Answer(line, ExitCode.CheckFalse);
    }

    // Runs a script of the layer on the first element of a locator; null when the script
    // failed. A page that did not answer in time is the command's timeout, never a miss.
    private static async Task<string?> RunStringAsync(
        ILocator locator,
        string script,
        string id,
        CancellationToken cancellationToken)
    {
        try
        {
            return await PageCall
                .BoundAsync(
                    locator.EvaluateAsync<string>(script, id),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            return null;
        }
    }

    // The value element of an element: its state (missing, self, one, many, none), the place
    // of the one form control among the ones in the element, the number of the shown ones
    // when there are more, and whether the value element is shown.
    private sealed record ValueElement(string State, int Index, int Count, bool Visible);

    // The message of a field or a cell: the text the page names for its element, and whether
    // the element says that its value is invalid. The text is null when the page names none.
    private sealed record FieldMessage(string? Text, bool Invalid);

    // The place of a column in a grid: its state (missing, pending, flat, hidden, ok), the
    // 1-based place of its header among the cells of the header row, and whether the grid
    // is a grid box (qp-grid, wg-container) whose own tables exclude those of grids in it.
    private sealed record GridColumn(string State, int Position, bool Box);
}
