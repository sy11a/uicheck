using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Uicheck.Fixture;

// SO301500 "Sales Orders (large)": a fake Modern UI entry screen of the size of a real Acumatica sales order (issue #120).
// The sizes come from public sources only (the sizing note of the issue, its "Fixture spec"): a summary of 23 visible
// fields (8 selector, 1 drop-down, 3 date, 3 text, 8 number) in 3 fieldsets 8/8/7 plus 6 hidden ones, 16 tabs all in
// the DOM with only Details shown, a Details grid of 98 columns (15 shown) and 20 rows, the other tab grids and forms
// with the column and field counts of the wrapper, a toolbar of 10 buttons plus a More menu of 39 actions, 24 closed
// dialogs (3 with grids of 26, 26 and 18 columns), a left main menu of 120 links and a side panel of 3 tabs.
// Everything is deterministic (SplitMix64 from one seed). The other screens (ScreenDef) are not touched by it.
internal static class LargeScreen
{
    public const string Id = "SO301500";
    public const string Title = "Sales Orders (large)";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;
    public const string SaveRoute = "/api/screen/" + Id + "/save";
    public const string SummaryView = "Document";
    public const string DescriptionName = "OrderDesc";
    public const string DetailsView = "Transactions";
    public const string ShippingTab = "Shipping";
    public const string ShipViaView = "DeliverySettings";
    public const string ShipViaName = "ShipVia";
    public const int DetailsRows = 20;

    private const ulong Seed = 20261117;
    private const string Selector = "qp-selector";
    private const string DropDown = "qp-drop-down";
    private const string DateEdit = "qp-date-time-edit";
    private const string TextEdit = "qp-text-editor";
    private const string NumberEdit = "qp-number-editor";
    private const string CheckBox = "qp-check-box";

    // The summary (wrapper Document_form): 3 fieldsets of 8/8/7 visible fields, the currency toggle and the five
    // helper flags hidden.
    private static readonly string[] _summaryA =
    [
        "OrderType:Order Type|S|SO", "OrderNbr:Order Nbr.|S|SO-007315", "Status:Status|D|Open", "OrderDate:Date|A|2026-11-17",
        "RequestDate:Requested On|A|2026-11-24", "ExpireDate:Expires On|A|2026-12-17",
        "CustomerOrderNbr:Customer Order Nbr.|T|PO-55120", "CustomerRefNbr:External Reference|T|EXT-88213",
    ];

    private static readonly string[] _summaryB =
    [
        "CustomerID:Customer|S|C-00871", "CustomerLocationID:Location|S|MAIN", "ContactID:Contact|S|Maria Lindqvist",
        "CuryID:Currency|S|USD", "CuryViewState:Currency View|C|false", "DestinationSiteID:Destination Warehouse|S|WH-EAST",
        "ProjectID:Project|S|X", "OrderDesc:Description|T|", "OrderQty:Ordered Qty.|N",
    ];

    private static readonly string[] _summaryC =
    [
        "CuryDetailExtPriceTotal:Detail Total|N", "CuryLineDiscTotal:Line Discounts|N", "CuryDiscTot:Document Discounts|N",
        "CuryFreightTot:Freight Total|N", "CuryTaxTotal:Tax Total|N", "CuryOrderTotal:Order Total|N",
        "CuryControlTotal:Control Total|N", "ArePaymentsApplicable:Are Payments Applicable|C|true",
        "IsFSIntegrated:Is FS Integrated|C|false", "ShowDiscountsTab:Show Discounts Tab|C|true",
        "ShowShipmentsTab:Show Shipments Tab|C|true", "ShowOrdersTab:Show Orders Tab|C|false",
    ];

    private static readonly string[] _summaryHidden =
        ["CuryViewState", "ArePaymentsApplicable", "IsFSIntegrated", "ShowDiscountsTab", "ShowShipmentsTab", "ShowOrdersTab"];

    // The Details grid (wrapper Transactions, 98 of its 107 data columns as documented), 15 of them shown.
    private static readonly string[] _details =
    [
        "Availability|T", "Excluded from Export|C", "Configurable|C", "Branch|S", "Order Type|S", "Order Nbr.|S", "Line Nbr.|N",
        "Associated Order Line Nbr.|N", "Gift Message|T", "Line Order|N", "Line Type|D", "Invoice Nbr.|S", "Operation|D",
        "Inventory ID|S", "Related Items|T", "Substitution Required|C", "Special Order|C", "Equipment Action|D",
        "Target Equipment ID|S", "Component ID|S", "Require Appointment|C", "Subitem|S", "Auto Create Issue|C", "Free Item|C",
        "Warehouse|S", "Location|S", "Line Description|T", "UOM|S", "Quantity|N", "Base Order Qty.|N", "Qty. On Orders|N",
        "Blanket Open Qty.|N", "Unshipped Qty.|N", "Qty. On Shipments|N", "Open Qty.|N", "Unit Cost|N", "Unit Price|N",
        "Manual Price|C", "Ext. Price|N", "Discount Percent|N", "Discount Amount|N", "Discount Code|S", "Discount Sequence|S",
        "Manual Discount|C", "Automatic Discounts Disabled|C", "Disc. Unit Price|N", "Ignore Automatic Line Discounts|C",
        "Average Cost|N", "Amount|N", "Est. Margin (%)|N", "Est. Margin Amount|N", "Sched. Order Date|A",
        "Customer Order Nbr.|T", "Ship-To Location|S", "Location Name|T", "Ship Via|S", "FOB|S", "Shipping Terms|S",
        "Shipping Zone|S", "Sched. Shipment Date|A", "Tax Zone|S", "Term Start Date|A", "Term End Date|A",
        "Unbilled Amount|N", "Requested On|A", "Ship On|A", "Shipping Rule|D", "Undership Threshold (%)|N",
        "Overship Threshold (%)|N", "Completed|C", "Orig. Order Type|S", "Orig. Order Nbr.|S", "Mark for PO|C", "PO Source|D",
        "PO Creation Date|A", "Drop-Ship PO Nbr.|S", "Drop-Ship PO Status|D", "Drop-Ship PO Line Nbr.|N", "PO Linked|C",
        "Lot/Serial Nbr.|S", "Expiration Date|A", "Reason Code|S", "Salesperson ID|S", "Tax Category|S",
        "Entity Usage Type|S", "Commissionable|C", "Blanket SO Ref. Nbr.|S", "Alternate ID|T", "Account|S", "Subaccount|S",
        "Project Task|S", "Cost Code|S", "Mark for Production|C", "Prod. Order Type|S", "Production Nbr.|S", "Estimate ID|S",
        "Est. Revision|S", "Parent Line Nbr.|N",
    ];

    private static readonly string[] _detailsShown =
    [
        "Branch", "InventoryID", "FreeItem", "Warehouse", "LineDescription", "UOM", "Quantity", "QtyOnShipments", "OpenQty",
        "UnitPrice", "ExtPrice", "DiscountPercent", "DiscountAmount", "Amount", "RequestedOn",
    ];

    // The 11 documented buttons of the Details grid toolbar, and the dialogs some of them open.
    private static readonly string[] _detailsToolbar =
    [
        "Line Details>LineSplits", "Add Invoice>AddInvoice", "Add Blanket SO Line>AddBlanketLine", "Add Items>AddSiteStatus",
        "Add Matrix Items>MatrixEntry", "PO Link>POSupply", "Item Availability", "Calculate ATP", "Add Lot/Serial Nbr.",
        "Configure", "Link Prod Order>LinkProd",
    ];

    private static readonly string[] _gridToolbar = ["Refresh", "Add Row", "Delete Row", "Adjust Columns", "Export to Excel"];

    // The form toolbar: 10 direct buttons; the record navigation sits in the title bar.
    private static readonly string[] _toolbar =
    [
        "Save:Save", "SaveClose:Save & Close", "Cancel:Cancel", "Insert:Add New Record", "Delete:Delete",
        "CopyDocument:Copy", "PasteDocument:Paste", "SaveTemplate:Save as Template", "Archive:Archive", "Extract:Extract",
    ];

    private static readonly string[] _navigation = ["First:First", "Previous:Previous", "Next:Next", "Last:Last"];

    // The More menu: the 39 business actions of the wrapper, by category; ">X" opens the dialog pnlX.
    private static readonly (string Category, string[] Actions)[] _more =
    [
        ("Processing",
        [
            "ReleaseFromHold:Remove Hold", "PutOnHold:Hold", "OpenOrder:Open Order", "CompleteOrder:Complete Order",
            "CancelOrder:Cancel Order", "ReopenOrder:Reopen Order", "ReleaseFromCreditHold:Remove Credit Hold",
            "PlaceOnBackOrder:Place on Back Order", "QuickProcess:Quick Process>QuickProcess",
            "CreateShipment:Create Shipment>CreateShipment", "CreateShipmentReceipt:Create Receipt",
            "CreateShipmentIssue:Create Shipment Issue", "PrepareInvoice:Prepare Invoice",
            "ProcessExpiredOrder:Process Expired Order", "InitializeState:Initialize State",
            "ApplyAssignmentRules:Apply Assignment Rules",
        ]),
        ("Approval", ["Approve:Approve", "Reject:Reject", "ReassignApproval:Reassign>ReassignApproval"]),
        ("Printing and Emailing",
        [
            "PrintSalesOrder:Print Sales Order", "PrintQuote:Print Quote", "PrintBlanket:Print Blanket Order",
            "EmailSalesOrder:Email Sales Order", "EmailQuote:Email Quote", "EmailBlanket:Email Blanket Order",
        ]),
        ("Replenishment",
        [
            "CreatePurchaseOrder:Create Purchase Order", "CreateTransferOrder:Create Transfer Order",
            "CreateVendorReturn:Create Vendor Return",
        ]),
        ("Services",
        [
            "CreateServiceOrder:Create Service Order>CreateServiceOrder",
            "OpenAppointmentBoard:Schedule on the Calendar Board", "ViewServiceOrder:View Service Order",
        ]),
        ("Other",
        [
            "RecalculateDiscountsAction:Recalculate Prices>RecalcDiscounts", "RecalcExternalTax:Recalculate External Tax",
            "ValidateAddresses:Validate Addresses", "CopyOrder:Copy Order>CopyTo", "CopyOrderQT:Copy to Order",
            "CreateAndAuthorizePayment:Create and Authorize Payment>CreatePayment",
            "CreateAndCapturePayment:Create and Capture Payment", "CreateChildOrders:Create Child Orders",
        ]),
    ];

    // The 16 tabs in the order of the wrapper (t0..t15).
    private static readonly string[] _tabs =
    [
        "Details", "Estimates", "Taxes", "Commissions", "Financial", "Shipping", "Addresses", "Approvals", "Discounts",
        "Shipments", "Child Orders", "Payment Links", "Payments", "Risks", "Relations", "Totals",
    ];

    // The containers of the tabs other than Details: tab, kind (F form, G grid), view, caption, fields or columns.
    private static readonly (string Tab, char Kind, string View, string Caption, string[] Fields)[] _tabContainers =
    [
        ("Estimates", 'G', "OrderEstimateRecords", "Estimates",
        [
            "Estimate ID|S", "Revision ID|S", "Inventory ID|S", "Item Class|S", "Fixed Labor Cost|N", "Variable Labor Cost|N",
            "Machine Cost|N", "Material Cost|N", "Tool Cost|N", "Fixed Overhead Cost|N", "Variable Overhead Cost|N",
            "Subcontract Cost|N", "Ext. Cost|N", "Order Qty.|N", "UOM|S", "Estimate Status|D", "Primary|C",
        ]),
        ("Taxes", 'G', "Taxes", "Taxes",
        [
            "Tax ID|S", "Tax Rate|N", "Taxable Amount|N", "Tax Amount|N", "Deductible Tax Rate|N", "Expense Amount|N",
            "Retained Tax|N", "Retained Taxable|N", "Tax Type|D", "Pending VAT|C", "Reverse VAT|C",
            "Include in VAT Exempt Total|C", "Statistical Tax|C", "Tax Calculation Rule|D", "Tax Zone|S", "Tax Category|S",
            "Exempt Amount|N",
        ]),
        ("Commissions", 'F', "Commission", "Commissions", ["Default Salesperson|S"]),
        ("Commissions", 'G', "SalesPerTran", "Salespersons",
        [
            "Salesperson ID|S", "Commission (%)|N", "Commission Amount|N", "Commissionable Amount|N", "Currency|S", "Branch|S",
        ]),
        ("Financial", 'F', "FinancialInformation", "Financial Information",
        [
            "Branch|S", "Override Tax Zone|C", "Customer Tax Zone|S", "Tax Calculation Mode|D", "Entity Usage Type|D",
            "Bill Separately|C", "Invoice Nbr.|T", "Invoice Date|A", "Terms|S", "Due Date|A", "Cash Discount Date|A",
            "Post Period|T", "Sales Account|S", "Override Number Series|C", "Orig. Ref. Nbr.|T",
        ]),
        ("Financial", 'F', "PaymentInformation", "Payment Information",
        [
            "Payment Method|S", "Card/Account Nbr.|S", "Cash Account|S", "Payment Ref.|T", "Owner|S", "Workgroup|S",
            "Payment Terms|S", "Processing Center|T", "Prepayment Requirement (%)|N", "Prepayment Amount|N", "Emailed|C",
            "Printed|C", "Don't Email|C", "Don't Print|C",
        ]),
        ("Shipping", 'F', "DeliverySettings", "Delivery Settings",
        [
            "ShipVia:Ship Via|S|FEDEXGROUND", "Ship Separately|C", "Will Call|C", "Use Customer's Account|C",
            "Ground Collect|C", "Insurance|C", "Shipping Terms|S", "Shipping Zone|S", "FOB Point|S", "Priority|N",
            "Residential Delivery|C", "Saturday Delivery|C", "Freight Class|S", "Shipping Rule|D",
        ]),
        ("Shipping", 'F', "IntercompanyInfo", "Intercompany", ["Intercompany Order|C", "Ship-To Branch|S", "Related PO Nbr.|T"]),
        ("Shipping", 'F', "ShippingSettings", "Shipping Settings",
        [
            "Ship Complete|D", "Cancel By|A", "Canceled|C", "Preferred Warehouse|S", "Shipping Instructions|T",
            "Sched. Shipment|A",
        ]),
        ("Addresses", 'F', "BillingAddress", "Bill-To Address",
        [
            "Override Billing Address|C", "Address Line 1|T", "Address Line 2|T", "City|T", "State|S", "Postal Code|T",
            "Country|S", "Address Validated|C",
        ]),
        ("Addresses", 'F', "ShippingAddress", "Ship-To Address",
        [
            "Override Shipping Address|C", "Address Line 1|T", "Address Line 2|T", "Address Line 3|T", "City|T", "State|S",
            "Postal Code|T", "Country|S", "Latitude|N", "Longitude|N",
        ]),
        ("Addresses", 'F', "BillingContact", "Bill-To Contact",
            ["Override Billing Contact|C", "Company Name|T", "Attention|T", "Phone 1|T", "Email|T"]),
        ("Addresses", 'F', "ShippingContact", "Ship-To Contact",
            ["Override Shipping Contact|C", "Company Name|T", "Attention|T", "Phone 1|T", "Email|T"]),
        ("Approvals", 'G', "Approval", "Approvals",
        [
            "Assigned To|S", "Workgroup|S", "Approved By|S", "Approval Date|A", "Status|D", "Reason|T", "Rule|T", "Step|T",
            "Assignment Date|A", "Comment|T", "Is Skipped|C", "Approver Name|T", "Workgroup Name|T", "Map|T",
            "Delegated From|S", "Approved By Name|T",
        ]),
        ("Discounts", 'F', "DiscountParameters", "Discount Parameters", ["Disable Automatic Discount Update|C"]),
        ("Discounts", 'G', "DiscountDetails", "Discounts",
        [
            "Skip Discount|C", "Discount Code|S", "Series ID|S", "Type|D", "Manual Discount|C", "Discountable Amt.|N",
            "Discountable Qty.|N", "Discount Amt.|N", "Discount Percent|N", "Free Item|S", "Free Item Qty.|N",
            "Extended Price|N", "Order Qty.|N", "UOM|S", "Line Nbr.|N", "Is Automatic|C", "Pricing Period|A",
        ]),
        ("Shipments", 'G', "ShipmentList", "Shipments",
        [
            "Shipment Type|D", "Shipment Nbr.|S", "Status|D", "Shipment Date|A", "Shipped Qty.|N", "Shipped Weight|N",
            "Shipped Volume|N", "Invoice Type|D", "Invoice Nbr.|S", "Inventory Doc. Type|D", "Inventory Ref. Nbr.|S",
            "Warehouse|S", "Operation|D", "Ship Via|S", "Tracking Nbr.|T", "Package Count|N", "Confirmed|C", "Released|C",
        ]),
        ("Child Orders", 'G', "BlanketOrderChildrenDisplayList", "Child Orders",
        [
            "Order Type|S", "Order Nbr.|S", "Status|D", "Date|A", "Customer Order Nbr.|T", "Ship Via|S", "Ordered Qty.|N",
            "Order Total|N", "Currency|S", "Location|S", "Requested On|A", "Sched. Shipment|A", "Shipped Qty.|N",
            "Unshipped Qty.|N", "Open Qty.|N", "Billed Amount|N", "Unbilled Amount|N", "Warehouse|S", "Customer|S", "Hold|C",
        ]),
        ("Payment Links", 'F', "PayLinks", "Payment Link", ["Payment Link|T", "Link Status|D"]),
        ("Payments", 'F', "PaymentTotals", "Payment Totals",
        [
            "Payment Total|N", "Applied to Order|N", "Transferred to Invoices|N", "Remaining to Apply|N",
            "Authorized Total|N", "Captured Total|N", "Refunded Total|N", "Unrefunded Total|N", "Pending Total|N",
        ]),
        ("Payments", 'G', "Adjustments", "Payments",
        [
            "Doc. Type|D", "Reference Nbr.|S", "Applied to Order|N", "Transferred to Invoices|N", "Balance|N", "Status|D",
            "Payment Method|S", "Card/Account Nbr.|S", "Payment Ref.|T", "Cash Account|S", "Currency|S", "Payment Amount|N",
            "Authorized|C", "Captured|C", "Refunded|C", "Processing Center|S", "Proc. Center Tran. Nbr.|T",
            "Expiration Date|A", "Date|A", "Validation Status|D", "Can Capture|C", "Can Void|C", "Can Import|C",
        ]),
        ("Risks", 'F', "Risk", "Risk", ["Overall Risk|D"]),
        ("Risks", 'G', "OrderRisks", "Risks", ["Rule|T", "Score|N", "Risk Level|D", "Message|T"]),
        ("Relations", 'G', "Relations", "Relations",
        [
            "Role|D", "Is Primary|C", "Type|D", "Document|S", "Document Status|T", "Owner|S", "Entity|S", "Entity Name|T",
            "Contact|S", "Email|T", "Add to CC|C", "Start Date|A", "End Date|A", "Phone|T", "Account|S", "Note|T",
            "Rel. Type|D",
        ]),
        ("Totals", 'F', "FreightInfo", "Freight Info",
        [
            "Order Weight|N", "Order Volume|N", "Package Weight|N", "Freight Cost|N", "Freight Cost Is Up-to-Date|C",
            "Freight Tax Category|S", "Freight Price|N", "Freight|N", "Premium Freight|N", "Total Freight|N",
        ]),
        ("Totals", 'F', "VATTotals", "VAT Totals", ["VAT Exempt Total|N", "VAT Taxable Total|N"]),
        ("Totals", 'F', "OrderTotals", "Order Totals",
        [
            "Line Total|N", "Misc. Total|N", "Discount Total|N", "Total Tax|N", "Unshipped Quantity|N", "Unshipped Amount|N",
            "Unbilled Quantity|N", "Unbilled Amount|N",
        ]),
        ("Totals", 'F', "CalculatedAmounts", "Calculated Amounts",
        [
            "Paid Amount|N", "Unpaid Balance|N", "Prepayment Required|N", "Prepayment Received|N", "Prepayment Remaining|N",
            "Balance|N", "Payments Applied|N", "Invoices Total|N", "Shipped Total|N",
        ]),
    ];

    // The 24 smart panels of the wrapper: key, title, the field count of their form, and the grid of 3 of them.
    private static readonly (string Key, string Title, int Fields, string GridView, string[] Grid)[] _dialogs =
    [
        ("CarrierRates", "Shop for Rates", 6, "Packages",
        [
            "Confirmed|C", "Box ID|S", "Package Type|D", "Weight|N", "Weight UOM|S", "Declared Value|N", "COD Amount|N",
            "Length|N", "Width|N", "Height|N", "Linear UOM|S", "Insurance Amount|N", "Tracking Nbr.|T", "Package Descr.|T",
            "Stamps|N", "Certificate Nbr.|T", "Inventory ID|S", "Qty.|N",
        ]),
        ("POSupply", "Purchasing Details", 4, string.Empty, []),
        ("LineSplits", "Line Details", 3, "Splits",
        [
            "Line Nbr.|N", "Split Line Nbr.|N", "Inventory ID|S", "Subitem|S", "Warehouse|S", "Location|S",
            "Lot/Serial Nbr.|S", "Quantity|N", "Base Qty.|N", "UOM|S", "Expiration Date|A", "Allocated|C", "Completed|C",
            "Qty. On Shipments|N", "Qty. Received|N", "Ship On|A", "Shipment Nbr.|S", "Allocated Qty.|N", "Unit Cost|N",
            "PO Type|D", "PO Nbr.|S", "PO Line Nbr.|N", "PO Receipt Nbr.|S", "Ref. Nbr.|S", "Operation|D", "Is Allocated|C",
        ]),
        ("CreateProdOrder", "Create Production Orders", 4, string.Empty, []),
        ("AddInvoice", "Add Invoice Details", 9, "InvoiceSplits",
        [
            "Selected|C", "Doc. Type|D", "Ref. Nbr.|S", "Line Nbr.|N", "Inventory ID|S", "Subitem|S", "Warehouse|S",
            "Location|S", "Lot/Serial Nbr.|S", "Qty.|N", "UOM|S", "Base Qty.|N", "Unit Price|N", "Ext. Price|N",
            "Discount Percent|N", "Discount Amount|N", "Amount|N", "Expiration Date|A", "Tran. Date|A", "Order Type|S",
            "Order Nbr.|S", "Shipment Nbr.|S", "Drop Ship|C", "Component ID|S", "Kit|C", "Operation|D",
        ]),
        ("RelatedItems", "Add Related Items", 18, string.Empty, []),
        ("AddBlanketLine", "Add Blanket SO Line", 3, string.Empty, []),
        ("AddSiteStatus", "Inventory Lookup", 10, string.Empty, []),
        ("MatrixLookup", "Matrix Items Lookup", 5, string.Empty, []),
        ("MatrixEntry", "Add Matrix Items", 4, string.Empty, []),
        ("LinkProd", "Link Production Order", 3, string.Empty, []),
        ("QuickEstimate", "Quick Estimate", 33, string.Empty, []),
        ("AddEstimate", "Add Estimate", 12, string.Empty, []),
        ("QuickProcess", "Quick Process", 22, string.Empty, []),
        ("CreatePayment", "Create Payment", 15, string.Empty, []),
        ("ImportPayment", "Import Card Payment", 2, string.Empty, []),
        ("CreateShipment", "Create Shipment", 2, string.Empty, []),
        ("CopyTo", "Copy To", 8, string.Empty, []),
        ("RecalcDiscounts", "Recalculate Prices", 5, string.Empty, []),
        ("CreateServiceOrder", "Create Service Order", 4, string.Empty, []),
        ("OverrideTaxZone", "Override Tax Zone", 1, string.Empty, []),
        ("AddressLookup", "Address Lookup", 5, string.Empty, []),
        ("Reason", "Reason", 1, string.Empty, []),
        ("ReassignApproval", "Reassign Approval", 2, string.Empty, []),
    ];

    // The labels of the dialog fields, none of them a label of the summary or of the facts.
    private static readonly string[] _dialogLabels =
    [
        "Warehouse ID|S", "Location ID|S", "Lot/Serial Number|S", "Expires|A", "Unit of Measure|S", "Qty. to Add|N",
        "Item Class ID|S", "Inventory Item|S", "Subitem ID|S", "Vendor|S", "Vendor Location|S", "Order Date|A",
        "Promised On|A", "Price Class|S", "Reason Code ID|S", "Comment Text|T", "Cash Account ID|S", "Amount to Pay|N",
        "Ref. Number|T", "Document Type|D", "Carrier|S", "Service Method|D", "Package Kind|D", "Gross Weight|N",
        "Insured Value|N", "Rate Amount|N", "Days in Transit|N", "Delivery Date|A", "Mode|D", "Only Available|C",
        "Show All Items|C", "Template ID|S", "Copy Notes|C", "Copy Files|C", "Override Prices|C", "Recalculate Discounts|C",
        "New Tax Zone|S", "Street|T", "Town|T", "Zip|T", "Search Text|T", "New Approver|S", "Employee ID|S",
        "Service Order Type|S", "Assigned Branch|S", "Estimate Revision|S", "Lead Time|N", "Qty. to Produce|N",
    ];

    // The workspaces of the left main menu, and the kinds of their collapsed entries.
    private static readonly string[] _workspaces =
    [
        "Favorites", "Data Views", "Time and Expenses", "Financial", "Banking", "Payables", "Receivables", "Sales Orders",
        "Purchases", "Inventory", "Dashboards", "Organization", "Customization", "Configuration", "Commerce", "Projects",
        "Customer Management", "Manufacturing", "Services", "Payroll", "Fixed Assets", "Taxes", "Deferred Revenue",
        "Cash Management", "System Management",
    ];

    private static readonly string[] _entryKinds = ["Transactions", "Profiles", "Processes", "Inquiries", "Reports"];
    private static readonly string[] _sideTabs = ["Customer", "Item Availability", "Activities"];
    private static readonly string[] _itemPrefixes = ["AACOMPUT", "CONGRILL", "DESKCHR", "MONITOR", "ROUTERX", "CABLECAT", "PRNTLASR", "KBDWRLS"];
    private static readonly string[] _warehouses = ["WH-EAST", "WH-WEST", "WH-NORTH", "WH-SOUTH", "WH-CENTRAL"];
    private static readonly string[] _uoms = ["EA", "BOX", "KG", "PACK"];
    private static readonly string[] _phrases =
    [
        "Standard delivery", "Customer requested split", "Price per contract", "Seasonal item", "Fragile, handle with care",
        "Replacement part", "Promo bundle", "Back-ordered line",
    ];

    private static readonly string[] _options = ["Default", "Normal", "Standard", "Open", "Manual"];
    private static readonly string[] _statusOptions = ["On Hold", "Open", "Pending Approval", "Back Order", "Completed", "Cancelled"];

    private static readonly Box[] _containers = BuildContainers();
    private static readonly Lazy<string> _template = new(() => BuildTemplate());
    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _save = new(() => BuildSave());

    public static int TabCount => _tabs.Length;

    public static int ToolbarButtonCount => _toolbar.Length;

    public static int MoreActionCount => _more.Sum(m => m.Actions.Length);

    public static int DialogCount => _dialogs.Length;

    public static int SummaryVisibleFieldCount => Summary.Sum(b => b.Fields.Length - b.Hidden.Count);

    public static int DetailsColumnCount => Details.Fields.Length;

    public static int DetailsVisibleColumnCount => Details.Fields.Length - Details.Hidden.Count;

    public static string DetailsGridId => Details.Id;

    public static string DescriptionId => FieldId(SummaryView, DescriptionName);

    public static string ShipViaId => FieldId(ShipViaView, ShipViaName);

    public static string ShipViaValue => Container(ShipViaView).Fields.Single(f => f.Name is ShipViaName).Value;

    public static string TabId(string caption) => "tab" + NameOf(caption);

    private static Box[] Summary => [.. _containers.Where(b => b.View is SummaryView)];

    private static Box Details => Container(DetailsView);

    /// <summary>
    /// The page for a build: the build only moves the bundle hash.
    /// </summary>
    public static string PageHtml(string build) =>
        _template.Value.Replace("__HASH__", LabData.ScreenHash(Id, build), StringComparison.Ordinal);

    public static string WrapperJson() => _wrapper.Value;

    public static string SavePayload() => _save.Value;

    /// <summary>
    /// The longest save body the fixture reads.
    /// </summary>
    public const int MaxSaveBodyBytes = 64 * 1024;

    /// <summary>
    /// The answer of a save for a request body: {"fields":{"&lt;input id&gt;":"&lt;value&gt;"}} puts the posted values of the
    /// form fields this screen knows into the answer (unknown ids are ignored); an empty body, {} and no edits give
    /// <see cref="SavePayload"/>. A body that is not such JSON gives 400. Nothing is kept: the page stays as it was.
    /// </summary>
    public static (int Status, string Json) SaveFor(string body)
    {
        const string error = "{\"status\":\"Error\"}";
        if (string.IsNullOrWhiteSpace(body))
        {
            return (200, SavePayload());
        }

        Dictionary<string, string> edits = [with(StringComparer.Ordinal)];
        try
        {
            using JsonDocument json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind is not JsonValueKind.Object)
            {
                return (400, error);
            }

            if (json.RootElement.TryGetProperty("fields", out JsonElement fields))
            {
                if (fields.ValueKind is not JsonValueKind.Object)
                {
                    return (400, error);
                }

                foreach (JsonProperty p in fields.EnumerateObject())
                {
                    if (p.Value.ValueKind is not JsonValueKind.String)
                    {
                        return (400, error);
                    }

                    edits[p.Name] = p.Value.GetString() ?? string.Empty;
                }
            }
        }
        catch (JsonException)
        {
            return (400, error);
        }

        return (200, edits.Count is 0 ? SavePayload() : BuildSave(edits));
    }

    /// <summary>
    /// The text of a cell of the Details grid (row from 1).
    /// </summary>
    public static string DetailsCell(int row, string column) =>
        Details.Cells[row - 1][Array.FindIndex(Details.Fields, f => f.Name == column)];

    /// <summary>
    /// The CSS selector of a cell of the Details grid (row from 1), as the acuui layer builds it.
    /// </summary>
    public static string DetailsCellSelector(int row, string column)
    {
        string nth = row.ToString(CultureInfo.InvariantCulture);
        return "#" + Details.Id + " tbody tr:nth-child(" + nth + ") td[data-field=\"" + ColumnId(Details, column) + "\"]";
    }

    private static string FieldId(string view, string name) => "ed" + view + "-" + name;

    private static string Edited(IReadOnlyDictionary<string, string>? edits, string view, ScreenField field) =>
        edits is not null && edits.TryGetValue(FieldId(view, field.Name), out string? value) ? value : field.Value;

    private static string ColumnId(Box grid, string name) => grid.Id + "_" + name + "_editor";

    private static Box Container(string view) => _containers.First(b => b.View == view);

    // Letters and digits of a caption: "Qty. On Orders" -> QtyOnOrders.
    private static string NameOf(string caption) => string.Concat(caption.Where(ch => char.IsAsciiLetterOrDigit(ch)));

    private static string CamelOf(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string Html(string value) => LabData.Html(value);

    private static T Pick<T>(SplitMix64 rnd, T[] items) => items[rnd.NextInt(0, items.Length)];

    private static string Money(SplitMix64 rnd, int low, int high) =>
        (rnd.NextInt(low * 100, high * 100) / 100.0).ToString("0.00", CultureInfo.InvariantCulture);

    private static (string Head, string Tail) Split(string spec, char separator)
    {
        int at = spec.IndexOf(separator, StringComparison.Ordinal);
        return at < 0 ? (spec, string.Empty) : (spec[..at], spec[(at + 1)..]);
    }

    private static ScreenField[] Fields(string[] specs, SplitMix64 rnd)
    {
        HashSet<string> names = [with(StringComparer.Ordinal)];
        List<ScreenField> fields = [];
        foreach (string spec in specs)
        {
            string[] parts = spec.Split('|');
            (string head, string tail) = Split(parts[0], ':');
            string name = tail.Length > 0 ? head : NameOf(head);
            string display = tail.Length > 0 ? tail : head;
            for (int n = 2; !names.Add(name); n++)
            {
                name = NameOf(display) + n.ToString(CultureInfo.InvariantCulture);
            }

            char code = parts[1][0];
            (string control, string data) = code switch
            {
                'S' => (Selector, "String"),
                'D' => (DropDown, "String"),
                'A' => (DateEdit, "DateTime"),
                'N' => (NumberEdit, "Decimal"),
                'C' => (CheckBox, "Boolean"),
                _ => (TextEdit, "String"),
            };
            fields.Add(new(name, display, control, data, parts.Length > 2 ? parts[2] : Value(control, name, rnd)));
        }

        return [.. fields];
    }

    private static string Value(string control, string name, SplitMix64 rnd)
    {
        return control switch
        {
            Selector => string.Create(CultureInfo.InvariantCulture, $"{name.ToUpperInvariant()[..Math.Min(4, name.Length)]}-{rnd.NextInt(10, 1000):000}"),
            DropDown => Pick(rnd, _options),
            DateEdit => string.Create(CultureInfo.InvariantCulture, $"2026-{rnd.NextInt(1, 13):00}-{rnd.NextInt(1, 29):00}"),
            NumberEdit => Money(rnd, 0, 5000),
            CheckBox => rnd.NextInt(0, 2) is 1 ? "true" : "false",
            _ => Pick(rnd, _phrases),
        };
    }

    private static Box[] BuildContainers()
    {
        SplitMix64 rnd = new(Seed);
        HashSet<string> summaryHidden = new(_summaryHidden, StringComparer.Ordinal);
        List<Box> boxes = [];
        foreach ((string slot, string[] specs) in new[] { ("A", _summaryA), ("B", _summaryB), ("C", _summaryC) })
        {
            ScreenField[] fields = Fields(specs, rnd);
            HashSet<string> hidden = new(fields.Select(f => f.Name).Where(n => summaryHidden.Contains(n)), StringComparer.Ordinal);
            boxes.Add(new("fsColumn" + slot + "-" + SummaryView, SummaryView, string.Empty, IsGrid: false, "formDocument", slot, fields, hidden, []));
        }

        ScreenField[] details = Fields(_details, rnd);
        HashSet<string> shown = new(_detailsShown, StringComparer.Ordinal);
        boxes.Add(Grid(DetailsView, "Details", TabId("Details"), details, details.Select(c => c.Name).Where(n => !shown.Contains(n)), DetailsRows, rnd));

        foreach ((string tab, char kind, string view, string caption, string[] specs) in _tabContainers)
        {
            ScreenField[] fields = Fields(specs, rnd);
            boxes.Add(kind is 'G'
                ? Grid(view, caption, TabId(tab), fields, [], rnd.NextInt(0, 6), rnd)
                : new("fs" + view, view, caption, IsGrid: false, TabId(tab), string.Empty, fields, [with(StringComparer.Ordinal)], []));
        }

        foreach ((string key, _, int count, string gridView, string[] grid) in _dialogs)
        {
            int start = rnd.NextInt(0, _dialogLabels.Length);
            string[] specs = [.. Enumerable.Range(0, count).Select(i => _dialogLabels[(start + i) % _dialogLabels.Length])];
            boxes.Add(new("fs" + key, key, string.Empty, IsGrid: false, "pnl" + key, string.Empty, Fields(specs, rnd), [with(StringComparer.Ordinal)], []));
            if (grid.Length > 0)
            {
                boxes.Add(Grid(gridView, gridView, "pnl" + key, Fields(grid, rnd), [], 0, rnd));
            }
        }

        return [.. boxes];
    }

    private static Box Grid(string view, string caption, string parent, ScreenField[] columns, IEnumerable<string> hidden, int rows, SplitMix64 rnd)
    {
        string[][] cells = new string[rows][];
        for (int r = 1; r <= rows; r++)
        {
            double qty = rnd.NextInt(1, 200);
            double price = rnd.NextInt(500, 250000) / 100.0;
            double percent = rnd.NextInt(0, 16);
            double ext = Math.Round(qty * price, 2, MidpointRounding.ToEven);
            double discount = Math.Round(ext * percent / 100, 2, MidpointRounding.ToEven);
            string item = string.Create(CultureInfo.InvariantCulture, $"{Pick(rnd, _itemPrefixes)}{r:00}{rnd.NextInt(10, 100)}");
            string[] row = new string[columns.Length];
            for (int c = 0; c < columns.Length; c++)
            {
                row[c] = columns[c].Name switch
                {
                    "InventoryID" when view is DetailsView => item,
                    "Quantity" => Num(qty),
                    "UnitPrice" => Num(price),
                    "ExtPrice" => Num(ext),
                    "DiscountPercent" => Num(percent),
                    "DiscountAmount" => Num(discount),
                    "Amount" => Num(ext - discount),
                    "LineNbr" => r.ToString(CultureInfo.InvariantCulture),
                    "Warehouse" => Pick(rnd, _warehouses),
                    "UOM" => Pick(rnd, _uoms),
                    _ => Value(columns[c].ControlType, columns[c].Name, rnd),
                };
            }

            cells[r - 1] = row;
        }

        return new("grid-" + view, view, caption, IsGrid: true, parent, string.Empty, columns, new(hidden, StringComparer.Ordinal), cells);
    }

    private static string Num(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string BuildTemplate()
    {
        StringBuilder sb = new();
        sb.Append("<div class=\"qp-shell\">\n");
        AppendMainMenu(sb);
        sb.Append("<main id=\"screen\">\n");
        AppendTitleBar(sb);
        AppendToolbar(sb);
        AppendSummary(sb);
        AppendTabs(sb);
        sb.Append("</main>\n");
        AppendSidePanel(sb);
        sb.Append("</div>\n");
        AppendDialogs(sb);
        return LabData.Resource("large-screen.html")
            .Replace("<!--BODY-->", sb.ToString(), StringComparison.Ordinal)
            .Replace("__SCREEN_ID__", Id, StringComparison.Ordinal)
            .Replace("__TITLE__", Html(Title), StringComparison.Ordinal);
    }

    // 25 workspaces, each with 3 or 4 collapsed entries: 120 links.
    private static void AppendMainMenu(StringBuilder sb)
    {
        sb.Append("<nav id=\"mainMenu\" aria-label=\"Main menu\">\n<input type=\"search\" id=\"menuSearch\" aria-label=\"Search the menu\" placeholder=\"Search\">\n<ul>\n");
        for (int w = 0; w < _workspaces.Length; w++)
        {
            string ws = Html(_workspaces[w]);
            sb.Append(CultureInfo.InvariantCulture,
                $"<li><a href=\"#ws{w}\" aria-expanded=\"false\" aria-controls=\"ws{w}-items\">{ws}</a><ul id=\"ws{w}-items\" hidden>");
            int entries = w % 5 is 4 ? 3 : 4;
            for (int e = 0; e < entries; e++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<li><a href=\"#ws{w}-{e}\">{ws} {_entryKinds[e]}</a></li>");
            }

            sb.Append("</ul></li>\n");
        }

        sb.Append("</ul>\n</nav>\n");
    }

    private static void AppendTitleBar(StringBuilder sb)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<header class=\"qp-title-bar\" id=\"titleBar\"><h1 id=\"screenTitle\">{Html(Title)}</h1>");
        sb.Append(CultureInfo.InvariantCulture, $"<span class=\"qp-screen-id\">{Id}</span>");
        sb.Append("<button type=\"button\" id=\"tbNotes\">Notes</button><button type=\"button\" id=\"tbFiles\">Files (2)</button>");
        sb.Append("<button type=\"button\" id=\"tbFavorites\" aria-pressed=\"false\">Add to Favorites</button>");
        sb.Append("<button type=\"button\" id=\"tbListOfRecords\">List of Records</button>");
        sb.Append("<span class=\"qp-record-nav\" role=\"group\" aria-label=\"Record navigation\">");
        foreach (string spec in _navigation)
        {
            (string name, string display) = Split(spec, ':');
            sb.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" id=\"{CamelOf(name)}\">{display}</button>");
        }

        sb.Append("</span>\n<div class=\"qp-info-area\" id=\"infoArea\"><button type=\"button\" id=\"businessDate\">11/17/2026</button>");
        sb.Append("<button type=\"button\" id=\"openHelp\">Help</button>");
        sb.Append("<button type=\"button\" id=\"userMenu\" aria-expanded=\"false\" aria-controls=\"userMenuList\">admin</button>");
        sb.Append("<div id=\"userMenuList\" hidden><a href=\"#tenant\">Company</a><a href=\"#profile\">My Profile</a><a href=\"#signout\">Sign Out</a></div></div>\n</header>\n");
    }

    private static void AppendToolbar(StringBuilder sb)
    {
        sb.Append("<div class=\"qp-toolbar\" id=\"toolbar\" role=\"toolbar\" aria-label=\"Form toolbar\">");
        foreach (string spec in _toolbar)
        {
            (string name, string display) = Split(spec, ':');
            sb.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" id=\"{CamelOf(name)}\">{Html(display)}</button>");
        }

        sb.Append("<div class=\"qp-toolbar-more\"><button type=\"button\" id=\"toolbarMore\" aria-haspopup=\"menu\" aria-expanded=\"false\" aria-controls=\"menuMore\">More</button>\n");
        sb.Append("<div id=\"menuMore\" role=\"menu\" hidden>\n");
        foreach ((string category, string[] actions) in _more)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<div role=\"group\" aria-label=\"{Html(category)}\"><div class=\"qp-menu-caption\">{Html(category)}</div>");
            foreach (string spec in actions)
            {
                (string name, string rest) = Split(spec, ':');
                (string display, string dialog) = Split(rest, '>');
                string open = dialog.Length > 0 ? " data-open=\"pnl" + dialog + "\"" : string.Empty;
                sb.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" role=\"menuitem\" id=\"{CamelOf(name)}\"{open}>{Html(display)}</button>");
            }

            sb.Append("</div>\n");
        }

        sb.Append("</div></div></div>\n");
    }

    private static void AppendSummary(StringBuilder sb)
    {
        sb.Append("<qp-template id=\"formDocument\" name=\"7-10-7\" wg-container>\n");
        foreach (Box box in Summary)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<qp-fieldset id=\"{box.Id}\" slot=\"{box.Slot}\" view.bind=\"{box.View}\" wg-container=\"{box.View}_{box.Id}\">\n");
            AppendFields(sb, box);
            sb.Append("</qp-fieldset>\n");
        }

        sb.Append("</qp-template>\n");
    }

    private static void AppendFields(StringBuilder sb, Box box)
    {
        foreach (ScreenField f in box.Fields)
        {
            string id = Html(FieldId(box.View, f.Name));
            string value = Html(f.Value);
            string hidden = box.Hidden.Contains(f.Name) ? " hidden" : string.Empty;
            sb.Append(CultureInfo.InvariantCulture,
                $"<field name=\"{Html(f.Name)}\" control-type=\"{f.ControlType}\"{hidden}><label for=\"{id}\">{Html(f.DisplayName)}</label>");
            string check = f.Value is "true" ? " checked" : string.Empty;
            sb.Append(f.ControlType switch
            {
                Selector => $"<qp-selector><input id=\"{id}\" type=\"text\" value=\"{value}\" autocomplete=\"off\"><span class=\"qp-lookup\" aria-hidden=\"true\"></span></qp-selector>",
                DropDown => $"<qp-drop-down><select id=\"{id}\">{Options(f)}</select></qp-drop-down>",
                DateEdit => $"<qp-date-time-edit><input id=\"{id}\" type=\"text\" value=\"{value}\"><span class=\"qp-calendar\" aria-hidden=\"true\"></span></qp-date-time-edit>",
                NumberEdit => $"<qp-number-editor><input id=\"{id}\" type=\"text\" inputmode=\"decimal\" class=\"num\" value=\"{value}\"></qp-number-editor>",
                CheckBox => $"<qp-check-box><input id=\"{id}\" type=\"checkbox\"{check}></qp-check-box>",
                _ => $"<qp-text-editor><input id=\"{id}\" type=\"text\" value=\"{value}\"></qp-text-editor>",
            });
            sb.Append("</field>\n");
        }
    }

    private static string Options(ScreenField field)
    {
        string[] known = field.Name is "Status" ? _statusOptions : _options;
        string[] options = known.Contains(field.Value, StringComparer.Ordinal) ? known : [field.Value, .. known];
        return string.Concat(options.Select(o =>
            (string.Equals(o, field.Value, StringComparison.Ordinal) ? "<option selected>" : "<option>") + Html(o) + "</option>"));
    }

    // All 16 tabs in the DOM; only Details is shown, the others carry the hidden attribute.
    private static void AppendTabs(StringBuilder sb)
    {
        sb.Append("<qp-tabbar id=\"tabsSOOrder\">\n<div class=\"qp-tabbar-header\" role=\"tablist\">");
        foreach (string tab in _tabs)
        {
            bool active = tab == _tabs[0];
            sb.Append(CultureInfo.InvariantCulture,
                $"<button type=\"button\" role=\"tab\" id=\"{TabId(tab)}-header\" aria-controls=\"{TabId(tab)}\" aria-selected=\"{(active ? "true" : "false")}\">{Html(tab)}</button>");
        }

        sb.Append("</div>\n");
        foreach (string tab in _tabs)
        {
            string hidden = tab == _tabs[0] ? string.Empty : " hidden";
            sb.Append(CultureInfo.InvariantCulture, $"<qp-tab id=\"{TabId(tab)}\" caption=\"{Html(tab)}\" role=\"tabpanel\"{hidden}>\n");
            foreach (Box box in _containers.Where(b => b.Parent == TabId(tab)))
            {
                AppendContainer(sb, box);
            }

            sb.Append("</qp-tab>\n");
        }

        sb.Append("</qp-tabbar>\n");
    }

    private static void AppendContainer(StringBuilder sb, Box box)
    {
        if (box.IsGrid)
        {
            AppendGrid(sb, box);
            return;
        }

        sb.Append(CultureInfo.InvariantCulture, $"<qp-fieldset id=\"{box.Id}\" view.bind=\"{box.View}\" wg-container=\"{box.View}_{box.Id}\">");
        if (box.Caption.Length > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<qp-caption caption=\"{Html(box.Caption)}\"><h3>{Html(box.Caption)}</h3></qp-caption>");
        }

        sb.Append('\n');
        AppendFields(sb, box);
        sb.Append("</qp-fieldset>\n");
    }

    private static void AppendGrid(StringBuilder sb, Box box)
    {
        sb.Append(CultureInfo.InvariantCulture,
            $"<qp-grid id=\"{box.Id}\" view.bind=\"{box.View}\" caption=\"{Html(box.Caption)}\" wg-container=\"{box.View}_{box.Id}\">\n");
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"qp-grid-toolbar\" role=\"toolbar\" aria-label=\"{Html(box.Caption)} table toolbar\">");
        foreach (string spec in box.View is DetailsView ? _detailsToolbar : _gridToolbar)
        {
            (string display, string dialog) = Split(spec, '>');
            string open = dialog.Length > 0 ? " data-open=\"pnl" + dialog + "\"" : string.Empty;
            sb.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" id=\"{box.Id}-{NameOf(display)}\"{open}>{Html(display)}</button>");
        }

        sb.Append("</div>\n<div class=\"qp-grid-scroll\"><table class=\"qp-grid-table\"><thead><tr>");
        foreach (ScreenField c in box.Fields)
        {
            string hidden = box.Hidden.Contains(c.Name) ? " hidden" : string.Empty;
            sb.Append(CultureInfo.InvariantCulture, $"<th data-field=\"{ColumnId(box, c.Name)}\"{hidden}>{Html(c.DisplayName)}</th>");
        }

        sb.Append("</tr></thead>\n<tbody>\n");
        for (int r = 0; r < box.Cells.Length; r++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr data-row=\"{r + 1}\">");
            for (int c = 0; c < box.Fields.Length; c++)
            {
                ScreenField column = box.Fields[c];
                string hidden = box.Hidden.Contains(column.Name) ? " hidden" : string.Empty;
                string cell = box.Cells[r][c];
                string text = column.ControlType is CheckBox
                    ? "<input type=\"checkbox\" disabled" + (cell is "true" ? " checked>" : ">")
                    : Html(cell);
                sb.Append(CultureInfo.InvariantCulture, $"<td data-field=\"{ColumnId(box, column.Name)}\"{hidden}>{text}</td>");
            }

            sb.Append("</tr>\n");
        }

        sb.Append("</tbody></table></div>\n");
        int rows = box.Cells.Length;
        string range = rows is 0 ? "No records" : string.Create(CultureInfo.InvariantCulture, $"1-{rows} of {rows}");
        sb.Append("<div class=\"qp-grid-footer\"><button type=\"button\" aria-label=\"First page\" disabled>&laquo;</button>");
        sb.Append("<button type=\"button\" aria-label=\"Previous page\" disabled>&lsaquo;</button>");
        sb.Append(CultureInfo.InvariantCulture, $"<span class=\"qp-page-info\">{range}</span>");
        sb.Append("<button type=\"button\" aria-label=\"Next page\" disabled>&rsaquo;</button>");
        sb.Append("<button type=\"button\" aria-label=\"Last page\" disabled>&raquo;</button></div>\n</qp-grid>\n");
    }

    private static void AppendSidePanel(StringBuilder sb)
    {
        sb.Append("<aside id=\"sidePanel\" aria-label=\"Side panel\">\n<div role=\"tablist\" aria-orientation=\"vertical\">");
        foreach (string tab in _sideTabs)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<button type=\"button\" role=\"tab\" id=\"side{NameOf(tab)}-header\" aria-controls=\"side{NameOf(tab)}\" aria-selected=\"false\">{Html(tab)}</button>");
        }

        sb.Append("</div>\n");
        foreach (string tab in _sideTabs)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<section id=\"side{NameOf(tab)}\" class=\"qp-side-content\" hidden><h3>{Html(tab)}</h3><p>No data to display.</p></section>\n");
        }

        sb.Append("</aside>\n");
    }

    // The 24 smart panels: in the DOM, closed (hidden) until a button with data-open shows them.
    private static void AppendDialogs(StringBuilder sb)
    {
        foreach ((string key, string title, _, _, _) in _dialogs)
        {
            string id = "pnl" + key;
            sb.Append(CultureInfo.InvariantCulture,
                $"<qp-panel id=\"{id}\" class=\"qp-dialog\" role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"{id}-title\" hidden>\n");
            sb.Append(CultureInfo.InvariantCulture,
                $"<header><h2 id=\"{id}-title\">{Html(title)}</h2><button type=\"button\" data-close aria-label=\"Close\">&times;</button></header>\n");
            foreach (Box box in _containers.Where(b => b.Parent == id))
            {
                AppendContainer(sb, box);
            }

            sb.Append("<footer><button type=\"button\" data-close>OK</button><button type=\"button\" data-close>Cancel</button></footer>\n</qp-panel>\n");
        }
    }

    private static string BuildWrapper()
    {
        IEnumerable<object> containers = _containers.Select(box => box.IsGrid
            ? (object)new
            {
                id = box.Id,
                name = $"{box.View}_{box.Id}",
                graphView = box.View,
                controlType = "QP-GRID",
                isCollection = true,
                containerPath = new[] { box.Parent },
                fields = box.Fields.Select(c => new
                {
                    id = ColumnId(box, c.Name),
                    fieldName = c.Name,
                    viewName = box.View,
                    displayName = c.DisplayName,
                    controlType = c.ControlType,
                    dataType = c.DataType,
                    supportLocalizationPanel = false,
                }).ToArray(),
                actions = (box.View is DetailsView ? _detailsToolbar : _gridToolbar).Select(spec => Split(spec, '>').Head).Select(display => Action(box.Id + "-" + NameOf(display), NameOf(display), display)).ToArray(),
            }
            : new
            {
                id = box.Id,
                name = $"{box.View}_{box.Id}",
                graphView = box.View,
                controlType = "QP-FIELDSET",
                isCollection = false,
                fields = box.Fields.Select(f => new
                {
                    id = FieldId(box.View, f.Name),
                    fieldName = f.Name,
                    viewName = box.View,
                    displayName = f.DisplayName,
                    controlType = f.ControlType,
                    dataType = f.DataType,
                    containerPath = new[] { box.Parent, box.Id },
                    supportLocalizationPanel = false,
                    hasOptions = f.ControlType is DropDown,
                }).ToArray(),
                actions = Array.Empty<object>(),
            });
        IEnumerable<string> specs = _toolbar.Concat(_navigation).Concat(_more.SelectMany(m => m.Actions));
        IEnumerable<object> actions = specs.Select(spec =>
        {
            (string name, string rest) = Split(spec, ':');
            return Action(CamelOf(name), name, Split(rest, '>').Head);
        });
        return JsonSerializer.Serialize(new { containers, fields = Array.Empty<object>(), actions, wrapperType = "screen" });
    }

    private static object Action(string id, string name, string display)
    {
        return new
        {
            id,
            actionName = name,
            displayName = display,
            controlType = "QP-BUTTON",
            dialogResult = "None",
            mergeWithScreenActions = false,
            isSystemControlAction = false,
            nonScreenAction = false,
        };
    }

    // The answer of a save: the whole document as the server sends it back, the Details rows under "rows".
    private static string BuildSave(IReadOnlyDictionary<string, string>? edits = null)
    {
        SplitMix64 rnd = new(Seed + 1);
        Dictionary<string, object> document = [with(StringComparer.Ordinal)];
        foreach (Box box in Summary)
        {
            foreach (ScreenField f in box.Fields)
            {
                document[f.Name] = Edited(edits, box.View, f);
            }
        }

        document["NoteID"] = NoteId(rnd);
        document["LastModifiedDateTime"] = "2026-11-17T10:42:00";
        Dictionary<string, object> forms = [with(StringComparer.Ordinal)];
        Dictionary<string, object> grids = [with(StringComparer.Ordinal)];
        foreach (Box box in _containers.Where(b => b.View is not SummaryView && b.Parent.StartsWith("tab", StringComparison.Ordinal)))
        {
            if (box.IsGrid)
            {
                grids[box.View] = Rows(box, rnd);
            }
            else
            {
                forms[box.View] = box.Fields.ToDictionary(f => f.Name, f => Edited(edits, box.View, f), StringComparer.Ordinal);
            }
        }

        object rows = grids[DetailsView];
        _ = grids.Remove(DetailsView);
        return JsonSerializer.Serialize(new { status = "Saved", screen = Id, document, rows, forms, grids, messages = Array.Empty<string>() });
    }

    private static List<Dictionary<string, object>> Rows(Box grid, SplitMix64 rnd)
    {
        List<Dictionary<string, object>> rows = [];
        for (int r = 0; r < grid.Cells.Length; r++)
        {
            Dictionary<string, object> row = new(StringComparer.Ordinal) { ["row"] = r + 1, ["NoteID"] = NoteId(rnd) };
            for (int c = 0; c < grid.Fields.Length; c++)
            {
                row[grid.Fields[c].Name] = grid.Cells[r][c];
            }

            rows.Add(row);
        }

        return rows;
    }

    private static string NoteId(SplitMix64 rnd)
    {
        string hex = rnd.NextUInt64().ToString("x16", CultureInfo.InvariantCulture) + rnd.NextUInt64().ToString("x16", CultureInfo.InvariantCulture);
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    // A container of the page: a fieldset or a grid (its cells by row and column), on the summary (Parent formDocument,
    // Slot A-C), a tab (Parent tab...) or a dialog (Parent pnl...).
    private sealed record Box(
        string Id,
        string View,
        string Caption,
        bool IsGrid,
        string Parent,
        string Slot,
        ScreenField[] Fields,
        HashSet<string> Hidden,
        string[][] Cells);
}
