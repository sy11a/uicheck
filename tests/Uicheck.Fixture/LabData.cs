using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Uicheck.Fixture;

// Deterministic content of the lab page and of the fake Modern UI screens. Shapes only; nothing here is
// taken from a non-public source (docs/research/r1-modern-ui-build-marker-and-wrappers.md).
internal static class LabData
{
    private const int Seed = 20261110;

    private static readonly string[] _modules =
    [
        "Finance", "Purchases", "Sales", "Inventory", "Projects", "Manufacturing",
        "CRM", "HR", "Service", "Admin", "Reporting", "Warehouse", "Logistics",
        "Quality", "Configuration",
    ];

    private static readonly string[] _entities =
    [
        "Orders", "Invoices", "Customers", "Vendors", "Items", "Batches",
        "Contracts", "Reports", "Journal", "Tasks",
    ];

    private static readonly string[] _warehouses = ["WH-EAST", "WH-WEST", "WH-NORTH", "WH-SOUTH", "WH-CENTRAL", "WH-BULK"];
    private static readonly string[] _uoms = ["EA", "KG", "BOX", "HR", "L"];
    private static readonly string[] _taxes = ["VAT10", "VAT20", "VAT0", "NONE"];
    private static readonly string[] _accounts = ["2100-SUB", "2000-PUR", "1400-INV", "4000-SAL", "5200-EXP"];
    private static readonly string[] _notes =
    [
        "confirmed by buyer", "awaiting receipt", "partial shipment", "price agreed", "backordered", "sample only",
    ];

    private static readonly string[] _memos =
    [
        "Purchase of raw material batch 2026-Q3 for the east warehouse, net 30 terms",
        "Service and maintenance contract renewal for the northern distribution hub",
        "Tooling consumables restock for line 4, approved by production planning",
        "Freight surcharge for the inter-company transfer of semi-finished goods",
        "Price correction after the quarterly rebate reconciliation with the vendor",
    ];

    // The 1x1 transparent PNG, so the favicon request does not fail.
    public static readonly byte[] FaviconPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    public static readonly ScreenDef[] Screens =
    [
        new("SO301000", "Order", "Details",
        [
            new("OrderType", "Order Type", "qp-drop-down", "String", "SO"),
            new("OrderNbr", "Order Nbr.", "qp-selector", "String", "SO-000042"),
            new("Status", "Status", "qp-drop-down", "String", "Open"),
            new("OrderDate", "Date", "qp-date-time-edit", "DateTime", "2026-11-02"),
            new("CustomerID", "Customer", "qp-selector", "String", "C-00871"),
            new("CustomerName", "Customer Name", "qp-text-editor", "String", "Northwind Components"),
            new("CurrencyID", "Currency", "qp-selector", "String", "USD"),
            new("Terms", "Terms", "qp-selector", "String", "Net 30"),
            new("OrderTotal", "Order Total", "qp-number-editor", "Decimal", "12480.00"),
            new("Description", "Description", "qp-text-editor", "String", string.Empty),
        ],
        [
            new("InventoryID", "Inventory ID", "qp-selector", "String"),
            new("Description", "Description", "qp-text-editor", "String"),
            new("Warehouse", "Warehouse", "qp-selector", "String"),
            new("Quantity", "Quantity", "qp-number-editor", "Decimal"),
            new("UOM", "UOM", "qp-selector", "String"),
            new("UnitPrice", "Unit Price", "qp-number-editor", "Decimal"),
            new("Amount", "Amount", "qp-number-editor", "Decimal"),
        ]),
        new("AR301000", "Invoice", "Transactions",
        [
            new("DocType", "Type", "qp-drop-down", "String", "INV"),
            new("RefNbr", "Reference Nbr.", "qp-selector", "String", "AR-001207"),
            new("Status", "Status", "qp-drop-down", "String", "Balanced"),
            new("DocDate", "Date", "qp-date-time-edit", "DateTime", "2026-11-03"),
            new("CustomerID", "Customer", "qp-selector", "String", "C-00112"),
            new("CustomerLocationID", "Location", "qp-selector", "String", "MAIN"),
            new("CuryID", "Currency", "qp-selector", "String", "USD"),
            new("TermsID", "Terms", "qp-selector", "String", "Net 45"),
            new("DocBal", "Balance", "qp-number-editor", "Decimal", "3150.50"),
            new("DocDesc", "Description", "qp-text-editor", "String", string.Empty),
            new("BranchID", "Branch", "qp-selector", "String", "MAIN"),
        ],
        [
            new("BranchID", "Branch", "qp-selector", "String"),
            new("InventoryID", "Inventory ID", "qp-selector", "String"),
            new("TranDesc", "Transaction Descr.", "qp-text-editor", "String"),
            new("Qty", "Quantity", "qp-number-editor", "Decimal"),
            new("CuryUnitPrice", "Unit Price", "qp-number-editor", "Decimal"),
            new("CuryTranAmt", "Ext. Price", "qp-number-editor", "Decimal"),
        ]),
        UntrustedScreen(),
    ];

    // A screen whose display name holds a quote, a line feed and two invisible code points (U+200B, U+E0041),
    // with enough fields for the map to spill.
    public static ScreenDef UntrustedScreen()
    {
        string memoName = "Say \"hi\"\nnow" + char.ConvertFromUtf32(0x200B) + char.ConvertFromUtf32(0xE0041);
        return new("UT100000", "Doc", "Lines",
            [
                new("Memo", memoName, "qp-text-editor", "String", string.Empty),
                .. Enumerable.Range(1, 21).Select(i =>
                    new ScreenField(
                        string.Create(CultureInfo.InvariantCulture, $"F{i:00}"),
                        string.Create(CultureInfo.InvariantCulture, $"Field {i:00}"),
                        "qp-text-editor",
                        "String",
                        string.Empty)),
            ],
            [new("Code", "Code", "qp-text-editor", "String")]);
    }

    public static string Resource(string name)
    {
        Assembly assembly = typeof(LabData).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Missing embedded resource " + name);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string Html(string value) => System.Net.WebUtility.HtmlEncode(value);

    public static string NavLinks()
    {
        StringBuilder sb = new();
        int i = 0;
        foreach (string module in _modules)
        {
            foreach (string entity in _entities)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<a href=\"#m{i}\">{module} {entity}</a>");
                i++;
            }
        }

        return sb.ToString();
    }

    public static string GridRows()
    {
        SplitMix64 rnd = new(Seed);
        StringBuilder sb = new();
        for (int i = 1; i <= 300; i++)
        {
            double qty = Uniform(rnd, 1, 500);
            double price = Uniform(rnd, 1, 9999.99);
            string[] cells =
            [
                i.ToString(CultureInfo.InvariantCulture),
                string.Create(CultureInfo.InvariantCulture, $"ITM-{rnd.NextInt(1, 5000):00000}"),
                Pick(rnd, _warehouses),
                Num(qty),
                Pick(rnd, _uoms),
                Num(price),
                Num(Round2(qty * price)),
                Pick(rnd, _taxes),
                Pick(rnd, _accounts),
                Pick(rnd, _notes),
            ];
            sb.Append("<tr>");
            foreach (string cell in cells)
            {
                sb.Append("<td>").Append(cell).Append("</td>");
            }

            sb.Append("</tr>\n");
        }

        return sb.ToString();
    }

    public static string SavePayload(string build)
    {
        SplitMix64 rnd = new(Seed + 1);
        List<object> lines = [];
        for (int i = 1; i <= 300; i++)
        {
            double qty = Uniform(rnd, 1, 500);
            double price = Uniform(rnd, 1, 9999.99);
            lines.Add(new
            {
                line = i,
                item = string.Create(CultureInfo.InvariantCulture, $"ITM-{rnd.NextInt(1, 5000):00000}"),
                warehouse = Pick(rnd, _warehouses),
                qty,
                uom = Pick(rnd, _uoms),
                unitPrice = price,
                amount = Round2(qty * price),
                taxCode = Pick(rnd, _taxes),
                taxAmount = Round2(qty * price * 0.1),
                account = Pick(rnd, _accounts),
                memo = Pick(rnd, _memos),
            });
        }

        return JsonSerializer.Serialize(new { status = "Saved", id = 10042, build, lines });
    }

    public static string ScreenHash(string screenId, string build)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(screenId + ":" + build));
        return Convert.ToHexString(digest, 0, 4).ToLowerInvariant();
    }

    public static ScreenDef? FindScreen(string screenId) =>
        Array.Find(Screens, s => string.Equals(s.Id, screenId, StringComparison.Ordinal));

    private static double Round2(double value) => Math.Round(value, 2, MidpointRounding.ToEven);

    private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static T Pick<T>(SplitMix64 rnd, T[] items) => items[rnd.NextInt(0, items.Length)];

    private static double Uniform(SplitMix64 rnd, double low, double high) =>
        Round2(low + (rnd.NextDouble() * (high - low)));
}
